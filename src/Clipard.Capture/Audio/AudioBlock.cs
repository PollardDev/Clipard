using System;

namespace Clipard.Capture.Audio
{
    public sealed class AudioBlock
    {
        public AudioBlock(byte[] data, TimeSpan timestamp, TimeSpan duration)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Timestamp = timestamp;
            Duration = duration;
        }

        public AudioBlock(byte[] data, TimeSpan timestamp)
            : this(data, timestamp, DurationFor(data == null ? 0 : data.Length))
        {
        }

        public byte[] Data { get; }
        public TimeSpan Timestamp { get; }
        public TimeSpan Duration { get; }

        public const int SampleRate = 48000;
        public const int Channels = 2;
        public const int BitsPerSample = 16;
        public const int BytesPerSecond = SampleRate * Channels * (BitsPerSample / 8);

        public static TimeSpan DurationFor(int bytes)
        {
            return TimeSpan.FromSeconds(bytes / (double)BytesPerSecond);
        }
    }
}
