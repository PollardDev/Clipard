using System;
using System.Threading;

namespace Clipard.Capture
{
    public sealed class FrameBufferPool
    {
        private readonly object _gate = new object();
        private readonly System.Collections.Generic.Stack<byte[]> _free = new System.Collections.Generic.Stack<byte[]>();
        private int _bufferSize;
        private long _outstandingBytes;
        private long _peakBytes;

        public FrameBufferPool(int bufferSize)
        {
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(bufferSize));
            _bufferSize = bufferSize;
        }

        public int BufferSize
        {
            get { lock (_gate) return _bufferSize; }
        }

        public long OutstandingBytes
        {
            get { lock (_gate) return _outstandingBytes; }
        }

        public long PeakBytes
        {
            get { lock (_gate) return _peakBytes; }
        }

        public byte[] Rent()
        {
            lock (_gate)
            {
                var buffer = _free.Count > 0 ? _free.Pop() : new byte[_bufferSize];
                _outstandingBytes += buffer.Length;
                if (_outstandingBytes > _peakBytes) _peakBytes = _outstandingBytes;
                return buffer;
            }
        }

        public void Return(byte[] buffer)
        {
            if (buffer == null) return;
            lock (_gate)
            {
                if (buffer.Length != _bufferSize)
                {
                    return;
                }
                _outstandingBytes -= buffer.Length;
                if (_outstandingBytes < 0) _outstandingBytes = 0;
                _free.Push(buffer);
            }
        }

        public void Reset(int bufferSize)
        {
            lock (_gate)
            {
                _bufferSize = bufferSize;
                _free.Clear();
                _outstandingBytes = 0;
                _peakBytes = 0;
            }
        }
    }
}
