using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Clipard.Capture;
using Clipard.Capture.Audio;
using Clipard.Core.Models;

namespace Clipard.Encoding
{
    public sealed class ClipExportResult
    {
        public string Path { get; set; }
        public int Frames { get; set; }
        public TimeSpan Duration { get; set; }
        public bool HasAudio { get; set; }
        public long AudioBlocksWritten { get; set; }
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
            return ExportAsync(frames, path, configuration, preferHardware, progress, cancellationToken, null, TimeSpan.Zero);
        }

        /// <summary>
        /// Exports frames with one contiguous PCM slice (48 kHz stereo 16-bit,
        /// timestamps on the capture clock). Audio is interleaved in time
        /// order with the frames so the muxer sees samples in sequence.
        /// </summary>
        public Task<ClipExportResult> ExportAsync(
            IReadOnlyList<VideoFrame> frames,
            string path,
            EncoderConfiguration configuration,
            bool preferHardware,
            IProgress<double> progress,
            CancellationToken cancellationToken,
            byte[] audioPcm,
            TimeSpan audioStart)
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

                    // Audio cursor: blocks of 10 ms carved out of the slice,
                    // flushed just before the first frame at or after them.
                    int audioOffset = 0;
                    const int audioChunkBytes = AudioBlock.SampleRate / 100 * AudioBlock.Channels * 2;
                    bool hasAudio = audioPcm != null && audioPcm.Length > 0 && configuration.AudioEnabled && encoder.HasAudio;
                    byte[] SliceBytes(int offset, int count)
                    {
                        var slice = new byte[count];
                        Buffer.BlockCopy(audioPcm, offset, slice, 0, count);
                        return slice;
                    }
                    void FlushAudioUntil(TimeSpan when)
                    {
                        if (!hasAudio) return;
                        while (audioOffset + 4 <= audioPcm.Length)
                        {
                            var at = audioStart + AudioBlock.DurationFor(audioOffset);
                            if (at >= when) break;
                            int count = Math.Min(audioChunkBytes, audioPcm.Length - audioOffset) & ~3;
                            if (count <= 0) break;
                            encoder.WriteAudio(
                                new AudioBlock(SliceBytes(audioOffset, count), at, AudioBlock.DurationFor(count)));
                            audioOffset += count;
                        }
                    }

                    foreach (var frame in frames)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        FlushAudioUntil(frame.Timestamp);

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

                    // Whatever audio remains belongs to the tail of the clip.
                    if (frames.Count > 0)
                    {
                        var last = frames[frames.Count - 1];
                        FlushAudioUntil(last.Timestamp + last.Duration + TimeSpan.FromSeconds(1));
                    }

                    encoder.FinalizeFile();
                    return new ClipExportResult
                    {
                        Path = path,
                        Frames = written,
                        Duration = encoder.Duration,
                        HasAudio = encoder.HasAudio,
                        AudioBlocksWritten = encoder.AudioBlocksWritten
                    };
                }
            }, cancellationToken);
        }
    }
}
