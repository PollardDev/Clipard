using System;
using System.IO;
using System.Linq;
using System.Threading;
using Clipard.Capture;
using Clipard.Capture.Interop;
using Clipard.Core;
using Clipard.Core.Models;
using Clipard.Encoding;

namespace Clipard.Smoke
{
    /// <summary>
    /// End-to-end pipeline check without the UI: capture the primary display
    /// for a few seconds, keep frames in the replay buffer, encode them to MP4,
    /// and verify the file exists with a plausible size.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            try
            {
                Console.WriteLine("WGC supported: " + GraphicsCaptureService.IsSupported());
                Console.WriteLine("Encoders:");
                foreach (var capability in EncoderCapabilities.Probe())
                {
                    Console.WriteLine("  - " + capability.DisplayName + " hw=" + capability.IsHardware +
                                      " h264=" + capability.SupportsH264 + " hevc=" + capability.SupportsHevc);
                }

                var monitors = CaptureTargetEnumerator.GetMonitors();
                if (monitors.Count == 0)
                {
                    Console.WriteLine("No monitors found.");
                    return 2;
                }

                var target = monitors[0];
                Console.WriteLine("Capturing: " + target.Title + " " + target.Subtitle);

                using (var capture = new GraphicsCaptureService())
                using (var replay = new ReplayBuffer())
                {
                    replay.Configure(TimeSpan.FromSeconds(15), 768L * 1024 * 1024);
                    Exception failure = null;

                    capture.FrameArrived += (sender, args) => replay.Push(args.Frame);
                    capture.CaptureError += (sender, args) => failure = args.Error;
                    capture.Start(target, new CaptureSettings());
                    Thread.Sleep(4000);
                    capture.Stop();

                    if (failure != null) throw failure;

                    var snapshot = capture.GetSnapshot();
                    Console.WriteLine("Capture fps=" + snapshot.CaptureFps +
                                      " latency=" + snapshot.AverageFrameLatencyMs + "ms" +
                                      " frames=" + replay.FrameCount +
                                      " buffered=" + replay.BufferedSeconds.ToString("0.0") + "s" +
                                      " memory=" + (replay.MemoryBytes / (1024 * 1024)) + "MB" +
                                      " dropped=" + snapshot.DroppedFrames);

                    if (replay.FrameCount < 5)
                    {
                        Console.WriteLine("Not enough frames captured.");
                        return 3;
                    }

                    var frames = replay.Drain();
                    var plan = EncoderPlan.Create(new EncodingSettings
                    {
                        Backend = EncoderBackend.Auto,
                        Codec = VideoCodec.H264,
                        BitrateKbps = 25000,
                        FrameRate = 60,
                        Quality = QualityPreset.High
                    });

                    var configuration = new EncoderConfiguration
                    {
                        Width = frames[0].Width,
                        Height = frames[0].Height,
                        FrameRate = 60,
                        BitrateKbps = 25000,
                        KeyframeIntervalSeconds = 2,
                        Codec = plan.Codec
                    };

                    var path = Path.Combine(AppInfo.DefaultOutputFolder, "smoke-" + DateTime.Now.ToString("HHmmss") + ".mp4");
                    Console.WriteLine("Plan: " + plan.Summary + (plan.Note == null ? "" : " (" + plan.Note + ")"));

                    var started = DateTime.UtcNow;
                    try
                    {
                        var result = new ClipExporter()
                            .ExportAsync(frames, path, configuration, plan.PreferHardware, null, CancellationToken.None)
                            .GetAwaiter().GetResult();
                        var elapsed = DateTime.UtcNow - started;
                        var info = new FileInfo(path);
                        Console.WriteLine("Encoded " + result.Frames + " frames in " + elapsed.TotalSeconds.ToString("0.00") +
                                          "s (" + (result.Frames / Math.Max(0.001, elapsed.TotalSeconds)).ToString("0") +
                                          " fps), file=" + (info.Exists ? info.Length / 1024 : 0) + "KB -> " + path);
                        return info.Exists && info.Length > 1024 ? 0 : 4;
                    }
                    finally
                    {
                        foreach (var frame in frames) frame.Dispose();
                    }
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("SMOKE TEST FAILED: " + error);
                return 1;
            }
        }
    }
}
