using System;
using System.Linq;
using Clipard.Core.Models;

namespace Clipard.Encoding
{
    /// <summary>
    /// The honest plan for one encode: which encoder we expect, which codec
    /// will actually be used, and a short note when a preference cannot be met.
    /// </summary>
    public sealed class EncoderPlan
    {
        public EncoderCapability Capability { get; set; }
        public bool PreferHardware { get; set; }
        public VideoCodec Codec { get; set; }
        public string Note { get; set; }

        public string Summary
        {
            get
            {
                var name = Capability?.DisplayName ?? "Media Foundation encoder";
                var codec = Codec == VideoCodec.Hevc ? "HEVC" : "H.264";
                return name + " · " + codec;
            }
        }

        public static EncoderPlan Create(EncodingSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            var capabilities = EncoderCapabilities.Probe();
            var requested = EncoderCapabilities.ResolveBackend(settings.Backend);
            var capability = requested;
            string note = null;

            if (settings.Backend != EncoderBackend.Auto && requested.Backend != settings.Backend)
            {
                note = "The requested encoder is not available; using " + requested.DisplayName + ".";
            }

            var codec = settings.Codec;
            if (!capability.Supports(codec))
            {
                note = (note == null ? string.Empty : note + " ") +
                       (codec == VideoCodec.Hevc ? "HEVC" : "H.264") +
                       " is not available on this encoder; using " +
                       (capability.SupportsH264 ? "H.264" : "HEVC") + ".";
                codec = capability.SupportsH264 ? VideoCodec.H264 : VideoCodec.Hevc;
            }

            return new EncoderPlan
            {
                Capability = capability,
                PreferHardware = capability.IsHardware,
                Codec = codec,
                Note = note
            };
        }
    }
}
