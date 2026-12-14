using System;
using System.Collections.Generic;
using System.Linq;

namespace Clipard.Capture.Audio
{
    /// <summary>
    /// Keeps the last stretch of mixed audio for instant clips, bounded by
    /// duration the same way ReplayBuffer bounds frames. Audio is tiny next
    /// to video (about 5.8 MB for 30 s), so one time limit is enough.
    /// </summary>
    public sealed class AudioReplayBuffer
    {
        private readonly object _gate = new object();
        private readonly LinkedList<AudioBlock> _blocks = new LinkedList<AudioBlock>();

        private TimeSpan _maxDuration = TimeSpan.FromSeconds(40);
        private long _bytes;
        private TimeSpan _newestEnd = TimeSpan.MinValue;

        public int BlockCount
        {
            get { lock (_gate) return _blocks.Count; }
        }

        public long MemoryBytes
        {
            get { lock (_gate) return _bytes; }
        }

        public double BufferedSeconds
        {
            get
            {
                lock (_gate)
                {
                    if (_blocks.Count < 2 || _newestEnd == TimeSpan.MinValue) return 0;
                    return Math.Max(0, (_newestEnd - _blocks.First.Value.Timestamp).TotalSeconds);
                }
            }
        }

        public void Configure(TimeSpan maxDuration)
        {
            lock (_gate)
            {
                _maxDuration = maxDuration < TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : maxDuration;
                Trim();
            }
        }

        public void Push(AudioBlock block)
        {
            if (block == null || block.Data.Length == 0) return;
            lock (_gate)
            {
                _blocks.AddLast(block);
                _bytes += block.Data.Length;
                var end = block.Timestamp + block.Duration;
                if (end > _newestEnd) _newestEnd = end;
                Trim();
            }
        }

        /// <summary>
        /// Copies the audio that overlaps [from, to] into one contiguous PCM
        /// buffer, padded with silence at the start when the buffer does not
        /// reach back that far, so it lines up with the video timeline.
        /// </summary>
        public byte[] Slice(TimeSpan from, TimeSpan to)
        {
            if (to <= from) return Array.Empty<byte>();

            int bytesPerSecond = AudioBlock.BytesPerSecond;
            int wanted = Math.Max(0, (int)Math.Round((to - from).TotalSeconds * bytesPerSecond)) & ~3;
            if (wanted <= 0) return Array.Empty<byte>();

            var result = new byte[wanted];
            int written = 0;

            lock (_gate)
            {
                foreach (var block in _blocks)
                {
                    var blockEnd = block.Timestamp + block.Duration;
                    if (blockEnd <= from) continue;
                    if (block.Timestamp >= to) break;

                    int sourceStart = 0;
                    if (block.Timestamp < from)
                    {
                        int skip = (int)Math.Round((from - block.Timestamp).TotalSeconds * bytesPerSecond) & ~3;
                        sourceStart = Math.Min(block.Data.Length, Math.Max(0, skip));
                    }

                    int available = block.Data.Length - sourceStart;
                    if (available <= 0) continue;

                    int target = (int)Math.Round((block.Timestamp + TimeSpan.FromSeconds(sourceStart / (double)bytesPerSecond) - from)
                                                 .TotalSeconds * bytesPerSecond) & ~3;
                    if (target < 0) target = 0;
                    if (target >= wanted) break;

                    int copy = Math.Min(available, wanted - target);
                    Buffer.BlockCopy(block.Data, sourceStart, result, target, copy);
                    written = Math.Max(written, target + copy);
                }
            }

            if (written == 0) return Array.Empty<byte>();
            if (written == wanted) return result;

            var trimmed = new byte[written];
            Buffer.BlockCopy(result, 0, trimmed, 0, written);
            return trimmed;
        }

        /// <summary>Removes every block and hands ownership to the caller.</summary>
        public IReadOnlyList<AudioBlock> Drain()
        {
            lock (_gate)
            {
                var result = _blocks.ToList();
                _blocks.Clear();
                _bytes = 0;
                _newestEnd = TimeSpan.MinValue;
                return result;
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _blocks.Clear();
                _bytes = 0;
                _newestEnd = TimeSpan.MinValue;
            }
        }

        private void Trim()
        {
            while (_blocks.Count > 1)
            {
                var oldest = _blocks.First.Value;
                var newest = _blocks.Last.Value;
                if ((newest.Timestamp + newest.Duration) - oldest.Timestamp <= _maxDuration) break;
                _blocks.RemoveFirst();
                _bytes -= oldest.Data.Length;
            }
        }
    }
}
