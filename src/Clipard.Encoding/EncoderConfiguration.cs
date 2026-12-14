using System;
using Clipard.Core.Models;

namespace Clipard.Encoding
{
    /// <summary>
    /// Everything the MP4 writer needs to know about one output stream.
    /// </summary>
    public sealed class EncoderConfiguration
    {
        public int Width { get; set; } = 1920;
        public int Height { get; set; } = 1080;
        public int FrameRate { get; set; } = 60;
        public int BitrateKbps { get; set; } = 40000;
        public int KeyframeIntervalSeconds { get; set; } = 2;
        public VideoCodec Codec { get; set; } = VideoCodec.H264;
        public ColorSpace ColorSpace { get; set; } = ColorSpace.BT709;
        public ColorRange ColorRange { get; set; } = ColorRange.Limited;
        public ColorFormat ColorFormat { get; set; } = ColorFormat.NV12;
        public DownscaleFilter DownscaleFilter { get; set; } = DownscaleFilter.Bilinear;

        /// <summary>Write a mixed AAC audio track (48 kHz stereo) next to the video.</summary>
        public bool AudioEnabled { get; set; }

        /// <summary>AAC bitrate in kbps used when AudioEnabled.</summary>
        public int AudioBitrateKbps { get; set; } = 192;

        public int AudioBitrateBitsPerSecond => Math.Max(64000, AudioBitrateKbps * 1000);

        public int BitrateBitsPerSecond => Math.Max(500000, BitrateKbps * 1000);

        public long GopSize
        {
            get { return Math.Max(1, (long)FrameRate * Math.Max(1, KeyframeIntervalSeconds)); }
        }

        public EncoderConfiguration Validate()
        {
            if (Width < 2 || Height < 2) throw new ArgumentException("The video size is invalid.");
            if (Width % 2 != 0 || Height % 2 != 0) throw new ArgumentException("Video width and height must be even.");
            if (FrameRate < 1) throw new ArgumentException("The frame rate is invalid.");
            if (BitrateKbps < 100) throw new ArgumentException("The bitrate is invalid.");
            if (AudioEnabled)
            {
                AudioBitrateKbps = AudioBitrateKbps < 64 ? 64 : AudioBitrateKbps > 320 ? 320 : AudioBitrateKbps;
            }
            return this;
        }

        public static EncoderConfiguration FromSettings(int width, int height, EncodingSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return new EncoderConfiguration
            {
                Width = width,
                Height = height,
                FrameRate = settings.FrameRate,
                BitrateKbps = settings.EffectiveBitrateKbps,
                KeyframeIntervalSeconds = settings.KeyframeIntervalSeconds,
                Codec = settings.Codec,
                ColorSpace = settings.ColorSpace,
                ColorRange = settings.ColorRange,
                ColorFormat = settings.ColorFormat,
                DownscaleFilter = settings.DownscaleFilter
            }.Validate();
        }
    }
}
