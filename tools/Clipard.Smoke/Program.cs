using System;
using System.IO;
using System.Linq;
using System.Threading;
using Clipard.Capture;
using Clipard.Capture.Audio;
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
        private static int Main(string[] args)
        {
            try
            {
                if (args != null && args.Any(a => string.Equals(a, "--record", StringComparison.OrdinalIgnoreCase)))
                {
                    return RecordLive(args);
                }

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

                    bool withAudio = args != null && args.Any(a => string.Equals(a, "--audio", StringComparison.OrdinalIgnoreCase));
                    var audioReplay = new AudioReplayBuffer();
                    audioReplay.Configure(TimeSpan.FromSeconds(15));
                    AudioCaptureService audio = null;
                    if (withAudio)
                    {
                        audio = new AudioCaptureService();
                        audio.BlockAvailable += (sender, e) => audioReplay.Push(e.Block);
                        Console.WriteLine("Audio capture started: " + audio.Start(
                            new AudioCaptureOptions { Desktop = true, Microphone = false },
                            () => capture.ClockElapsed));
                    }

                    Thread.Sleep(4000);
                    capture.Stop();
                    if (audio != null)
                    {
                        audio.Stop();
                        audio.Dispose();
                    }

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
                        Codec = plan.Codec,
                        AudioEnabled = withAudio,
                        AudioBitrateKbps = 192
                    };

                    byte[] clipAudio = null;
                    var audioStart = frames[0].Timestamp;
                    if (withAudio)
                    {
                        var lastFrame = frames[frames.Count - 1];
                        clipAudio = audioReplay.Slice(frames[0].Timestamp, lastFrame.Timestamp + lastFrame.Duration);
                        if (clipAudio == null || clipAudio.Length == 0)
                        {
                            configuration.AudioEnabled = false;
                            clipAudio = null;
                        }
                        Console.WriteLine("Clip audio slice: " + (clipAudio == null ? 0 : clipAudio.Length) + " bytes at " + audioStart);
                    }

                    var path = Path.Combine(AppInfo.DefaultOutputFolder, "smoke-" + DateTime.Now.ToString("HHmmss") + ".mp4");
                    Console.WriteLine("Plan: " + plan.Summary + (plan.Note == null ? "" : " (" + plan.Note + ")"));

                    var started = DateTime.UtcNow;
                    try
                    {
                        var result = new ClipExporter()
                            .ExportAsync(frames, path, configuration, plan.PreferHardware, null, CancellationToken.None, clipAudio, audioStart)
                            .GetAwaiter().GetResult();
                        Console.WriteLine("Export audio blocks=" + result.AudioBlocksWritten + " hasAudio=" + result.HasAudio);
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

        /// <summary>
        /// Live-recording check: capture the primary display for six seconds
        /// through the same RecordingSession the app uses, then report how many
        /// frames reached the file. This is the end-to-end frame-rate test.
        /// </summary>
        private static int RecordLive(string[] args)
        {
            int seconds = 6;
            bool withAudio = args != null && args.Any(a => string.Equals(a, "--audio", StringComparison.OrdinalIgnoreCase));
            foreach (var arg in args)
            {
                int value;
                if (arg.StartsWith("--seconds=", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(arg.Substring("--seconds=".Length), out value) && value > 0)
                {
                    seconds = Math.Min(120, value);
                }
            }

            var monitors = CaptureTargetEnumerator.GetMonitors();
            if (monitors.Count == 0)
            {
                Console.WriteLine("No monitors found.");
                return 2;
            }

            var target = monitors[0];
            var plan = EncoderPlan.Create(new EncodingSettings
            {
                Backend = EncoderBackend.Auto,
                Codec = VideoCodec.H264,
                BitrateKbps = 40000,
                FrameRate = 60,
                Quality = QualityPreset.Ultra
            });

            using (var capture = new GraphicsCaptureService())
            {
                Exception failure = null;
                capture.CaptureError += (sender, e) => failure = e.Error;
                capture.Start(target, new CaptureSettings { TargetFrameRate = 60 });

                int width = capture.FrameWidth;
                int height = capture.FrameHeight;
                if (width <= 0 || height <= 0)
                {
                    Console.WriteLine("Capture has no frame size.");
                    return 3;
                }

                var configuration = new EncoderConfiguration
                {
                    Width = width,
                    Height = height,
                    FrameRate = 60,
                    BitrateKbps = 40000,
                    KeyframeIntervalSeconds = 2,
                    Codec = plan.Codec,
                    AudioEnabled = withAudio,
                    AudioBitrateKbps = 192
                };

                var path = Path.Combine(AppInfo.DefaultOutputFolder, "livetest-" + DateTime.Now.ToString("HHmmss") + ".mp4");
                var session = new RecordingSession(path, configuration, plan.PreferHardware);
                capture.FrameArrived += (sender, e) => session.Enqueue(e.Frame);

                AudioCaptureService audio = null;
                if (withAudio)
                {
                    audio = new AudioCaptureService();
                    audio.BlockAvailable += (sender, e) => session.EnqueueAudio(e.Block);
                    bool audioStarted = audio.Start(new AudioCaptureOptions
                    {
                        Desktop = true,
                        Microphone = false,
                        DesktopVolumePercent = 100
                    }, () => capture.ClockElapsed);
                    Console.WriteLine("Audio capture started: " + audioStarted);
                }

                var started = DateTime.UtcNow;
                Thread.Sleep(seconds * 1000);
                var snapshot = capture.GetSnapshot();
                capture.Stop();
                if (audio != null)
                {
                    audio.Stop();
                    audio.Dispose();
                }
                var result = session.Stop();

                var elapsed = (DateTime.UtcNow - started).TotalSeconds;
                session.Dispose();
                if (failure != null) throw failure;

                Console.WriteLine("Capture fps=" + snapshot.CaptureFps +
                                  " latency=" + snapshot.AverageFrameLatencyMs + "ms" +
                                  " dropped=" + snapshot.DroppedFrames);
                Console.WriteLine("Recorded " + result.FramesWritten + " frames, dropped " + result.FramesDropped +
                                  " in " + elapsed.ToString("0.00") + "s -> " +
                                  (result.FramesWritten / elapsed).ToString("0.0") + " fps file, dur=" +
                                  result.Duration.TotalSeconds.ToString("0.00") + "s, audio=" +
                                  result.AudioBlocksWritten + " blocks hasAudio=" + result.HasAudio + ", " + result.Path);
                return result.FramesWritten > 0 ? 0 : 4;
            }
        }
    }
}
