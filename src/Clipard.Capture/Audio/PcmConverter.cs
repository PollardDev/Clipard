using System;

namespace Clipard.Capture.Audio
{
    /// <summary>
    /// Converts a device packet (float, 16-bit or 32-bit PCM at the device mix
    /// format) into the one format the encoder wants: 48 kHz stereo 16-bit.
    /// A small linear resampler carries its fractional position across packet
    /// boundaries so 44.1 kHz devices do not click every ten milliseconds.
    /// </summary>
    internal sealed class PcmConverter
    {
        private enum Kind
        {
            Silent,
            Float32,
            Pcm16,
            Pcm24,
            Pcm32
        }

        private readonly Kind _kind;
        private readonly int _channels;
        private readonly double _ratio;
        private readonly double _gain;

        private double _position = 1.0;
        private float _prevLeft;
        private float _prevRight;

        public PcmConverter(int inputRate, int channels, Guid? subFormat, int bitsPerSample, double gain)
        {
            _channels = Math.Max(1, channels);
            _ratio = Math.Max(1, inputRate) / (double)AudioBlock.SampleRate;
            _gain = Math.Max(0, gain);

            bool isFloat = subFormat == WasapiInterop.SubtypeFloat || (subFormat == null && bitsPerSample == 32);
            bool isPcm = subFormat == WasapiInterop.SubtypePcm || subFormat == null;
            if (isFloat && bitsPerSample == 32) _kind = Kind.Float32;
            else if (isPcm && bitsPerSample == 16) _kind = Kind.Pcm16;
            else if (isPcm && bitsPerSample == 24) _kind = Kind.Pcm24;
            else if (isPcm && bitsPerSample == 32) _kind = Kind.Pcm32;
            else _kind = Kind.Silent;
        }

        public bool IsSupported => _kind != Kind.Silent;

        /// <summary>
        /// Converts one packet. Returns a fresh PCM buffer that the caller owns;
        /// it is never reused, because captured blocks are buffered for replay.
        /// </summary>
        public unsafe byte[] Convert(IntPtr data, int frames, bool silent)
        {
            if (frames <= 0) return new byte[0];

            int maxOutput = (int)Math.Ceiling(frames / _ratio) + 2;
            var output = new byte[maxOutput * AudioBlock.Channels * 2];
            int written = 0;

            while (_position < frames)
            {
                int p0 = (int)_position;
                int p1 = p0 + 1;
                double fraction = _position - p0;

                float l0 = silent ? 0f : Sample(data, p0, 0);
                float r0 = silent ? 0f : Sample(data, p0, 1);
                float l1 = silent ? 0f : Sample(data, p1, 0);
                float r1 = silent ? 0f : Sample(data, p1, 1);

                float left = (float)((l0 + (l1 - l0) * fraction) * _gain);
                float right = (float)((r0 + (r1 - r0) * fraction) * _gain);

                int offset = written * 4;
                short sl = ToPcm16(left);
                short sr = ToPcm16(right);
                output[offset] = (byte)sl;
                output[offset + 1] = (byte)(sl >> 8);
                output[offset + 2] = (byte)sr;
                output[offset + 3] = (byte)(sr >> 8);
                written++;

                _position += _ratio;
            }

            _position -= frames;
            _prevLeft = silent ? 0f : Sample(data, frames - 1, 0);
            _prevRight = silent ? 0f : Sample(data, frames - 1, 1);

            if (written == 0) return new byte[0];
            if (written * 4 == output.Length) return output;

            var exact = new byte[written * 4];
            Buffer.BlockCopy(output, 0, exact, 0, exact.Length);
            return exact;
        }

        private static short ToPcm16(float value)
        {
            double scaled = value * 32767.0;
            if (scaled > short.MaxValue) return short.MaxValue;
            if (scaled < short.MinValue) return short.MinValue;
            return (short)Math.Round(scaled);
        }

        private unsafe float Sample(IntPtr data, int frame, int channel)
        {
            // Position 0 addresses the last frame of the previous packet, which
            // the resampler carries explicitly.
            if (frame <= 0) return channel == 0 ? _prevLeft : _prevRight;

            int index = (frame - 1) * _channels + Math.Min(channel, _channels - 1);
            switch (_kind)
            {
                case Kind.Float32:
                    return ((float*)data)[index];
                case Kind.Pcm16:
                    return ((short*)data)[index] / 32768f;
                case Kind.Pcm24:
                {
                    byte* bytes = (byte*)data + index * 3;
                    int value = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
                    if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000);
                    return value / 8388608f;
                }
                case Kind.Pcm32:
                    return (float)(((int*)data)[index] / 2147483648.0);
                default:
                    return 0f;
            }
        }
    }
}
