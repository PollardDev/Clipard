using System;
using Clipard.Core.Models;

namespace Clipard.Capture
{
    /// <summary>
    /// One captured frame in the requested 4:2:0 layout (NV12 by default).
    /// The byte array belongs to a <see cref="FrameBufferPool"/> and must be
    /// returned when the frame is no longer needed.
    /// </summary>
    public sealed class VideoFrame : IDisposable
    {
        private FrameBufferPool _pool;
        private byte[] _data;

        public VideoFrame(byte[] data, int width, int height, TimeSpan timestamp, TimeSpan duration, FrameBufferPool pool,
            ColorFormat colorFormat = ColorFormat.NV12)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            Width = width;
            Height = height;
            Timestamp = timestamp;
            Duration = duration;
            ColorFormat = colorFormat;
            _pool = pool;
        }

        public byte[] Data => _data;
        public int Width { get; }
        public int Height { get; }
        public TimeSpan Timestamp { get; }
        public TimeSpan Duration { get; }
        public ColorFormat ColorFormat { get; }

        public long ByteSize => _data?.LongLength ?? 0;

        public static int Nv12Size(int width, int height)
        {
            return width * height + (width * height) / 2;
        }

        public void Dispose()
        {
            var data = _data;
            var pool = _pool;
            _data = null;
            _pool = null;
            if (data != null && pool != null)
            {
                pool.Return(data);
            }
        }
    }
}
