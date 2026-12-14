using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Clipard.Capture;
using Clipard.Capture.Audio;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using SharpDX.MediaFoundation;

namespace Clipard.Encoding
{
    /// <summary>
    /// Writes NV12 frames into an MP4 through the Media Foundation Sink Writer.
    /// The Sink Writer picks the best available encoder (hardware first when
    /// enabled), handles rate control and muxes the file. One writer per file.
    /// </summary>
    public sealed class Mp4Encoder : IDisposable
    {
        private readonly object _gate = new object();
        private readonly SinkWriter _writer;
        private readonly int _streamIndex;
        private readonly long _gopSize;
        private readonly string _path;
        private bool _began;
        private bool _finalized;
        private bool _disposed;
        private readonly ColorFormat _frameFormat;
        private readonly int _frameRate;
        private byte[] _i420Scratch;
        private long _framesWritten;
        private TimeSpan _firstTimestamp = TimeSpan.MinValue;

        // Constant-frame-rate writer state. Capture delivers frames only when
        // the source updates, so a 25 fps video (or a static stretch) used to
        // produce a 25 fps file even though the user asked for 60. Like OBS,
        // the writer repeats the previous sample on the target cadence so the
        // file is always the requested frame rate and stays in real time.
        private const double MaxGapFillSeconds = 2.0;
        private byte[] _lastFrame;
        private double _sampleCursorSeconds = -1;
        private double _lastWrittenEndSeconds;
        private bool _hasWritten;

        // Optional AAC audio stream (48 kHz stereo). AudioBlock timestamps use
        // the capture clock, same as frames, so sample times are converted
        // against the first video timestamp. Blocks that arrive before the
        // first frame are held briefly and flushed once it lands.
        private int _audioStreamIndex = -1;
        private bool _hasAudio;
        private long _audioBlocksWritten;
        private long _nextAudioTicks;
        private readonly System.Collections.Generic.List<AudioBlock> _pendingAudio =
            new System.Collections.Generic.List<AudioBlock>();

        public Mp4Encoder(string path, EncoderConfiguration configuration, bool preferHardware, bool lowLatency = true)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("An output path is required.", nameof(path));
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            configuration.Validate();

            _path = path;
            _frameFormat = configuration.ColorFormat;
            _gopSize = configuration.GopSize;
            _frameRate = Math.Max(1, configuration.FrameRate);

            MediaAttributes attributes = null;
            try
            {
                attributes = new MediaAttributes(4);
                attributes.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, preferHardware ? 1 : 0);
                attributes.Set(SinkWriterAttributeKeys.DisableThrottling, 1);
                attributes.Set(SinkWriterAttributeKeys.LowLatency, lowLatency);

                _writer = MediaFactory.CreateSinkWriterFromURL(path, null, attributes);

                using (var output = CreateOutputType(configuration))
                {
                    _writer.AddStream(output, out _streamIndex);
                }

                using (var input = CreateInputType(configuration))
                {
                    _writer.SetInputMediaType(_streamIndex, input, null);
                }

                if (configuration.AudioEnabled)
                {
                    // A recording with no usable audio encoder must still
                    // succeed as video-only, so failure here only logs.
                    try
                    {
                        using (var audioOutput = CreateAudioOutputType(configuration))
                        {
                            _writer.AddStream(audioOutput, out _audioStreamIndex);
                        }
                        using (var audioInput = CreateAudioInputType())
                        {
                            _writer.SetInputMediaType(_audioStreamIndex, audioInput, null);
                        }
                        _hasAudio = true;
                    }
                    catch (Exception error)
                    {
                        Log.Warning("Audio track could not be added; writing video only.", error);
                        _audioStreamIndex = -1;
                        _hasAudio = false;
                    }
                }

                _writer.BeginWriting();
                _began = true;

                Log.Info("Encoder opened: " + path + " " + configuration.Width + "x" + configuration.Height +
                         " " + configuration.Codec + " " + configuration.BitrateKbps + " kbps, hardware=" +
                         (preferHardware ? "preferred" : "off") + ".");
            }
            finally
            {
                attributes?.Dispose();
            }
        }

        public string Path => _path;
        public long FramesWritten => _framesWritten;
        public bool HasAudio => _hasAudio;
        public long AudioBlocksWritten
        {
            get { lock (_gate) return _audioBlocksWritten; }
        }

        /// <summary>Writes one captured audio block (48 kHz stereo 16-bit PCM).</summary>
        public void WriteAudio(AudioBlock block)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            WriteAudio(block.Data, block.Timestamp, block.Duration);
        }

        /// <summary>
        /// Writes raw PCM. Timestamps use the capture clock, exactly like
        /// video frames. Anything before the first video frame is trimmed,
        /// and overlaps are trimmed to keep sample times strictly increasing.
        /// </summary>
        public void WriteAudio(byte[] pcm, TimeSpan timestamp, TimeSpan duration)
        {
            if (pcm == null || pcm.Length == 0) return;

            lock (_gate)
            {
                if (!_hasAudio || _disposed || _finalized) return;

                if (_firstTimestamp == TimeSpan.MinValue)
                {
                    // Audio can start a few milliseconds before the first
                    // frame lands; hold it until the video clock is known.
                    if (_pendingAudio.Count < 600)
                    {
                        _pendingAudio.Add(new AudioBlock(pcm, timestamp, duration));
                    }
                    return;
                }

                WriteAudioLocked(pcm, timestamp, duration);
            }
        }

        private void FlushPendingAudioLocked()
        {
            if (_pendingAudio.Count == 0) return;
            var pending = _pendingAudio.ToList();
            _pendingAudio.Clear();
            foreach (var block in pending)
            {
                WriteAudioLocked(block.Data, block.Timestamp, block.Duration);
            }
        }

        private void WriteAudioLocked(byte[] pcm, TimeSpan timestamp, TimeSpan duration)
        {
            long relativeTicks = (timestamp - _firstTimestamp).Ticks;
            long durationTicks = duration.Ticks;
            int offset = 0;
            int length = pcm.Length;

            if (relativeTicks + durationTicks <= 0) return;
            if (relativeTicks < 0)
            {
                int skip = (int)Math.Ceiling(-relativeTicks / (double)TimeSpan.TicksPerSecond * AudioBlock.BytesPerSecond);
                skip = (skip + 3) & ~3;
                offset = Math.Min(length, skip);
                length -= offset;
                durationTicks -= -relativeTicks;
                relativeTicks = 0;
                if (length <= 0) return;
            }

            if (relativeTicks < _nextAudioTicks)
            {
                long skipTicks = _nextAudioTicks - relativeTicks;
                int skip = (int)Math.Ceiling(skipTicks / (double)TimeSpan.TicksPerSecond * AudioBlock.BytesPerSecond);
                skip = (skip + 3) & ~3;
                offset += skip;
                if (offset >= pcm.Length) return;
                length = pcm.Length - offset;
                relativeTicks = _nextAudioTicks;
                durationTicks = Math.Max(0, durationTicks - skipTicks);
                if (length <= 0 || durationTicks <= 0) return;
            }

            length &= ~3;
            if (length <= 0) return;

            WriteSampleTo(_audioStreamIndex, pcm, offset, length, relativeTicks, durationTicks);
            _nextAudioTicks = relativeTicks + durationTicks;
            _audioBlocksWritten++;
        }

        public TimeSpan Duration
        {
            get
            {
                lock (_gate)
                {
                    if (!_hasWritten) return TimeSpan.Zero;
                    return TimeSpan.FromSeconds(_lastWrittenEndSeconds);
                }
            }
        }

        private static MediaType CreateOutputType(EncoderConfiguration configuration)
        {
            var type = new MediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            type.Set(MediaTypeAttributeKeys.Subtype,
                configuration.Codec == VideoCodec.Hevc ? VideoFormatGuids.Hevc : VideoFormatGuids.H264);
            type.Set(MediaTypeAttributeKeys.AvgBitrate, configuration.BitrateBitsPerSecond);
            type.Set(MediaTypeAttributeKeys.FrameSize, Pack(configuration.Width, configuration.Height));
            type.Set(MediaTypeAttributeKeys.FrameRate, Pack(configuration.FrameRate, 1));
            type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
            type.Set(MediaTypeAttributeKeys.InterlaceMode, 2); // Progressive
            type.Set(MediaTypeAttributeKeys.MaxKeyframeSpacing, (int)configuration.GopSize);
            type.Set(MediaTypeAttributeKeys.AllSamplesIndependent, 0);
            // Signal the pixel range so players do not misread it and crush
            // colours. Only the nominal-range attribute is set: setting
            // primaries / transfer / matrix together made the MF Sink Writer
            // reject the stream on this machine (verified earlier). The value
            // mapping is the inverted one measured below.
            type.Set(MediaTypeAttributeKeys.VideoNominalRange,
                configuration.ColorRange == ColorRange.Full ? 1 : 2);
            return type;
        }

        private static MediaType CreateInputType(EncoderConfiguration configuration)
        {
            var type = new MediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            // Hardware MF encoders negotiate NV12 input; offering I420 here makes
            // the Sink Writer reject the stream (verified live: MF_E_INVALIDREQUEST).
            // I420 frames are converted to NV12 at write time instead.
            type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
            type.Set(MediaTypeAttributeKeys.FrameSize, Pack(configuration.Width, configuration.Height));
            type.Set(MediaTypeAttributeKeys.FrameRate, Pack(configuration.FrameRate, 1));
            type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
            type.Set(MediaTypeAttributeKeys.InterlaceMode, 2); // Progressive
            // The encoder derives the H.264 VUI full-range flag from the INPUT
            // type. Without this the pixels are limited-range but the stream is
            // flagged full, so players stretch them and colours look washed
            // out. Verified live on this machine: the nominal-range values act
            // inverted (2 produces yuv420p/tv, 1 produces yuvj420p/pc), so ask
            // for Limited with 2 and Full with 1.
            type.Set(MediaTypeAttributeKeys.VideoNominalRange,
                configuration.ColorRange == ColorRange.Full ? 1 : 2);
            return type;
        }

        private static MediaType CreateAudioOutputType(EncoderConfiguration configuration)
        {
            var type = new MediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            type.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Aac);
            type.Set(MediaTypeAttributeKeys.AvgBitrate, configuration.AudioBitrateBitsPerSecond);
            type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, AudioBlock.SampleRate);
            type.Set(MediaTypeAttributeKeys.AudioNumChannels, AudioBlock.Channels);
            type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, AudioBlock.BitsPerSample);
            return type;
        }

        private static MediaType CreateAudioInputType()
        {
            var type = new MediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            type.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Pcm);
            type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, AudioBlock.SampleRate);
            type.Set(MediaTypeAttributeKeys.AudioNumChannels, AudioBlock.Channels);
            type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, AudioBlock.BitsPerSample);
            type.Set(MediaTypeAttributeKeys.AudioBlockAlignment, AudioBlock.Channels * (AudioBlock.BitsPerSample / 8));
            type.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, AudioBlock.BytesPerSecond);
            return type;
        }

        private static long Pack(int high, int low)
        {
            return ((long)high << 32) | (uint)low;
        }

        public void WriteFrame(VideoFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            WriteFrame(frame.Data, frame.Width, frame.Height, frame.Timestamp, frame.Duration);
        }

        /// <summary>Writes one raw NV12 frame. Dimensions must match the configured stream.</summary>
        public void WriteFrame(byte[] data, int width, int height, TimeSpan timestamp, TimeSpan duration)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            lock (_gate)
            {
                ThrowIfUnusable();
                if (data.Length != width * height * 3 / 2)
                {
                    throw new ArgumentException("The frame is not valid NV12 data.", nameof(data));
                }

                if (_frameFormat == ColorFormat.I420)
                {
                    data = ConvertI420ToNv12(data, width, height);
                }

                if (_firstTimestamp == TimeSpan.MinValue)
                {
                    _firstTimestamp = timestamp;
                    FlushPendingAudioLocked();
                }

                double interval = 1.0 / _frameRate;
                double incoming = Math.Max(0, (timestamp - _firstTimestamp).TotalSeconds);

                if (!_hasWritten)
                {
                    WriteSample(data, 0, interval);
                    _sampleCursorSeconds = interval;
                    _lastWrittenEndSeconds = interval;
                    _hasWritten = true;
                }
                else
                {
                    // If the source went quiet for a moment, repeat the previous
                    // frame at the target cadence until the new frame is due.
                    // The cap keeps a long stall (screen off, capture paused)
                    // from turning into thousands of duplicate samples.
                    int maxFills = Math.Max(1, (int)Math.Ceiling(MaxGapFillSeconds * _frameRate));
                    int fills = 0;
                    while (_lastFrame != null && incoming > _sampleCursorSeconds + interval * 0.5 && fills < maxFills)
                    {
                        WriteSample(_lastFrame, _sampleCursorSeconds, interval);
                        _sampleCursorSeconds += interval;
                        fills++;
                    }

                    // A gap longer than the fill cap means capture genuinely
                    // stopped; jump the timeline forward instead of pretending
                    // the missing seconds were video.
                    if (incoming > _sampleCursorSeconds + interval)
                    {
                        _sampleCursorSeconds = incoming;
                    }

                    WriteSample(data, _sampleCursorSeconds, interval);
                    _sampleCursorSeconds += interval;
                    _lastWrittenEndSeconds = _sampleCursorSeconds;
                }

                // Keep a private copy: callers recycle their frame/scratch
                // buffers immediately after WriteFrame returns.
                if (_lastFrame == null || _lastFrame.Length != data.Length)
                {
                    _lastFrame = new byte[data.Length];
                }
                Buffer.BlockCopy(data, 0, _lastFrame, 0, data.Length);
            }
        }

        private void WriteSample(byte[] data, double sampleSeconds, double durationSeconds)
        {
            WriteSampleTo(_streamIndex, data, 0, data.Length,
                (long)Math.Round(sampleSeconds * TimeSpan.TicksPerSecond),
                (long)Math.Round(durationSeconds * TimeSpan.TicksPerSecond));
            _framesWritten++;
        }

        private void WriteSampleTo(int streamIndex, byte[] data, int offset, int length, long sampleTicks, long durationTicks)
        {
            using (var buffer = MediaFactory.CreateMemoryBuffer(length))
            {
                IntPtr pointer = buffer.Lock(out int maxLength, out int currentLength);
                try
                {
                    if (maxLength < length)
                    {
                        throw new InvalidOperationException("The Media Foundation buffer is smaller than the sample.");
                    }
                    Marshal.Copy(data, offset, pointer, length);
                }
                finally
                {
                    buffer.Unlock();
                }
                buffer.CurrentLength = length;

                using (var sample = MediaFactory.CreateSample())
                {
                    sample.AddBuffer(buffer);
                    sample.SampleTime = sampleTicks;
                    sample.SampleDuration = durationTicks;
                    _writer.WriteSample(streamIndex, sample);
                }
            }
        }

        // Planar I420 -> interleaved NV12 into a reused scratch buffer.
        // Caller holds _gate (WriteFrame), so no synchronisation needed here.
        private byte[] ConvertI420ToNv12(byte[] data, int width, int height)
        {
            int ySize = width * height;
            int chromaSamples = (width / 2) * (height / 2);
            if (_i420Scratch == null || _i420Scratch.Length != data.Length)
            {
                _i420Scratch = new byte[data.Length];
            }
            Buffer.BlockCopy(data, 0, _i420Scratch, 0, ySize);
            for (int i = 0; i < chromaSamples; i++)
            {
                _i420Scratch[ySize + i * 2] = data[ySize + i];
                _i420Scratch[ySize + i * 2 + 1] = data[ySize + chromaSamples + i];
            }
            return _i420Scratch;
        }

        /// <summary>Finishes the file. Safe to call more than once.</summary>
        public void FinalizeFile()
        {
            lock (_gate)
            {
                if (_finalized || _disposed) return;
                _finalized = true;
                try
                {
                    if (_firstTimestamp != TimeSpan.MinValue) FlushPendingAudioLocked();
                    _pendingAudio.Clear();
                    if (_began)
                    {
                        _writer.Finalize();
                    }
                }
                catch (Exception error)
                {
                    Log.Error("Finalizing the video file failed.", error);
                    throw;
                }
            }
        }

        public SinkWriterStatistics GetStatistics()
        {
            lock (_gate)
            {
                if (_disposed) return default(SinkWriterStatistics);
                _writer.GetStatistics(_streamIndex, out SinkWriterStatistics stats);
                return stats;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                try
                {
                    if (_began && !_finalized)
                    {
                        _writer.Finalize();
                        _finalized = true;
                    }
                }
                catch (Exception error)
                {
                    Log.Warning("Encoder dispose could not finalize the file.", error);
                }
                finally
                {
                    _writer.Dispose();
                    _disposed = true;
                }
            }
        }

        private void ThrowIfUnusable()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(Mp4Encoder));
            if (_finalized) throw new InvalidOperationException("The encoder has already been finalized.");
        }
    }
}
