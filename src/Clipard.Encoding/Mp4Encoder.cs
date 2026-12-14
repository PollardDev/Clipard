using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Clipard.Capture;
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
        private byte[] _i420Scratch;
        private long _framesWritten;
        private TimeSpan _firstTimestamp = TimeSpan.MinValue;
        private TimeSpan _lastTimestamp;

        public Mp4Encoder(string path, EncoderConfiguration configuration, bool preferHardware, bool lowLatency = true)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("An output path is required.", nameof(path));
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            configuration.Validate();

            _path = path;
            _frameFormat = configuration.ColorFormat;
            _gopSize = configuration.GopSize;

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

        public TimeSpan Duration
        {
            get
            {
                if (_firstTimestamp == TimeSpan.MinValue) return TimeSpan.Zero;
                return _lastTimestamp - _firstTimestamp;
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
            // NOTE: VideoPrimaries/TransferFunction/VideoNominalRange attributes
            // were tried here for colour signalling, but the MF Sink Writer on
            // this machine rejects the stream with them (MF_E_INVALIDREQUEST at
            // recording start, verified live). The colour matrix/range conversion
            // still applies to the pixels; the file just carries no colr box,
            // exactly as before these settings existed.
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

                if (_firstTimestamp == TimeSpan.MinValue) _firstTimestamp = timestamp;
                _lastTimestamp = timestamp + duration;

                using (var buffer = MediaFactory.CreateMemoryBuffer(data.Length))
                {
                    IntPtr pointer = buffer.Lock(out int maxLength, out int currentLength);
                    try
                    {
                        if (maxLength < data.Length)
                        {
                            throw new InvalidOperationException("The Media Foundation buffer is smaller than the frame.");
                        }
                        Marshal.Copy(data, 0, pointer, data.Length);
                    }
                    finally
                    {
                        buffer.Unlock();
                    }
                    buffer.CurrentLength = data.Length;

                    using (var sample = MediaFactory.CreateSample())
                    {
                        sample.AddBuffer(buffer);
                        sample.SampleTime = (timestamp - _firstTimestamp).Ticks;
                        sample.SampleDuration = duration.Ticks;
                        _writer.WriteSample(_streamIndex, sample);
                    }
                }

                _framesWritten++;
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
