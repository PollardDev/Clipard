using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Clipard.Capture;
using Clipard.Core.Models;

namespace Clipard.Encoding
{
    public sealed class ClipExportResult
    {
        public string Path { get; set; }
        public int Frames { get; set; }
        public TimeSpan Duration { get; set; }
    }

    /// <summary>
    /// Turns a drained replay buffer into one MP4, off the UI thread.
    /// The caller keeps ownership of the frames and must dispose them.
    /// </summary>
    public sealed class ClipExporter
    {
        public Task<ClipExportResult> ExportAsync(
            IReadOnlyList<VideoFrame> frames,
            string path,
            EncoderConfiguration configuration,
            bool preferHardware,
            IProgress<double> progress,
            CancellationToken cancellationToken)
        {
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (frames.Count == 0) throw new ArgumentException("There are no frames to export.", nameof(frames));
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));

            return Task.Run(() =>
            {
                using (new MediaFoundationScope())
                using (var encoder = new Mp4Encoder(path, configuration, preferHardware, lowLatency: false))
                {
                    int written = 0;
                    byte[] scratch = null;
                    foreach (var frame in frames)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (frame.Width != configuration.Width || frame.Height != configuration.Height
                            || frame.ColorFormat != configuration.ColorFormat)
                        {
                            if (scratch == null) scratch = new byte[configuration.Width * configuration.Height * 3 / 2];
                            Nv12Scaler.Resize(frame.Data, frame.Width, frame.Height, frame.ColorFormat,
                                scratch, configuration.Width, configuration.Height,
                                configuration.ColorFormat, configuration.DownscaleFilter);
                            encoder.WriteFrame(scratch, configuration.Width, configuration.Height,
                                frame.Timestamp, frame.Duration);
                        }
                        else
                        {
                            encoder.WriteFrame(frame);
                        }

                        written++;
                        // Report sparsely: Progress<T> marshals to the UI
                        // thread, and an encoder can finish hundreds of
                        // frames a second. Every 16th frame is plenty for a
                        // progress bar and keeps the UI thread free.
                        if (progress != null && (written & 15) == 0)
                        {
                            progress.Report((double)written / frames.Count);
                        }
                    }

                    encoder.FinalizeFile();
                    return new ClipExportResult
                    {
                        Path = path,
                        Frames = written,
                        Duration = encoder.Duration
                    };
                }
            }, cancellationToken);
        }
    }
}
