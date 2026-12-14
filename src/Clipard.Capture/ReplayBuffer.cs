using System;
using System.Collections.Generic;
using System.Linq;

namespace Clipard.Capture
{
    /// <summary>
    /// The instant-replay memory: a queue of NV12 frames bounded by both a
    /// duration and a hard memory budget. When either limit is exceeded the
    /// oldest frame is returned to the pool, so memory never runs away.
    /// </summary>
    public sealed class ReplayBuffer : IDisposable
    {
        private readonly object _gate = new object();
        private readonly Queue<VideoFrame> _frames = new Queue<VideoFrame>();

        private TimeSpan _maxDuration = TimeSpan.FromSeconds(30);
        private long _maxBytes = 1024L * 1024 * 1024;
        private long _bytes;
        private long _totalPushed;
        private long _totalDropped;
        private TimeSpan _newestEnd;

        public TimeSpan MaxDuration
        {
            get { lock (_gate) return _maxDuration; }
        }

        public long MaxBytes
        {
            get { lock (_gate) return _maxBytes; }
        }

        public int FrameCount
        {
            get { lock (_gate) return _frames.Count; }
        }

        public long MemoryBytes
        {
            get { lock (_gate) return _bytes; }
        }

        public long TotalPushed
        {
            get { lock (_gate) return _totalPushed; }
        }

        public long TotalDropped
        {
            get { lock (_gate) return _totalDropped; }
        }

        public double BufferedSeconds
        {
            get
            {
                lock (_gate)
                {
                    if (_frames.Count < 2) return 0;
                    var first = _frames.Peek();
                    return Math.Max(0, (_newestEnd - first.Timestamp).TotalSeconds);
                }
            }
        }

        public void Configure(TimeSpan maxDuration, long maxBytes)
        {
            lock (_gate)
            {
                _maxDuration = maxDuration < TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : maxDuration;
                _maxBytes = Math.Max(64L * 1024 * 1024, maxBytes);
                Trim();
            }
        }

        public void Push(VideoFrame frame)
        {
            if (frame == null) return;
            lock (_gate)
            {
                _frames.Enqueue(frame);
                _bytes += frame.ByteSize;
                _totalPushed++;
                var end = frame.Timestamp + frame.Duration;
                if (end > _newestEnd) _newestEnd = end;
                Trim();
            }
        }

        /// <summary>
        /// Removes every buffered frame and hands ownership to the caller
        /// (used by the exporter). Capture can continue immediately.
        /// </summary>
        public IReadOnlyList<VideoFrame> Drain()
        {
            lock (_gate)
            {
                var result = _frames.ToList();
                _frames.Clear();
                _bytes = 0;
                return result;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                while (_frames.Count > 0)
                {
                    _frames.Dequeue().Dispose();
                }
                _bytes = 0;
            }
        }

        public void Dispose()
        {
            Clear();
        }

        private void Trim()
        {
            while (_frames.Count > 1)
            {
                bool tooMuchMemory = _bytes > _maxBytes;
                bool tooLong = (BufferedSecondsUnsafe() > _maxDuration.TotalSeconds);
                if (!tooMuchMemory && !tooLong) break;

                var oldest = _frames.Dequeue();
                _bytes -= oldest.ByteSize;
                oldest.Dispose();
                _totalDropped++;
            }
        }

        private double BufferedSecondsUnsafe()
        {
            if (_frames.Count < 2) return 0;
            var first = _frames.Peek();
            return Math.Max(0, (_newestEnd - first.Timestamp).TotalSeconds);
        }

        /// <summary>How many seconds fit in a memory budget at a given frame size and rate.</summary>
        public static double EstimateSeconds(int width, int height, int fps, long budgetBytes)
        {
            long frameBytes = VideoFrame.Nv12Size(width, height);
            if (frameBytes <= 0 || fps <= 0) return 0;
            return budgetBytes / (double)frameBytes / fps;
        }
    }
}
