using System;

namespace Clipard.Core.Models
{
    /// <summary>
    /// One video encoder Media Foundation exposed on this machine.
    /// </summary>
    public sealed class EncoderCapability
    {
        public EncoderCapability(
            string name,
            EncoderBackend backend,
            EncoderVendor vendor,
            bool isHardware,
            bool supportsH264,
            bool supportsHevc)
        {
            Name = name ?? string.Empty;
            Backend = backend;
            Vendor = vendor;
            IsHardware = isHardware;
            SupportsH264 = supportsH264;
            SupportsHevc = supportsHevc;
        }

        public string Name { get; }
        public EncoderBackend Backend { get; }
        public EncoderVendor Vendor { get; }
        public bool IsHardware { get; }
        public bool SupportsH264 { get; }
        public bool SupportsHevc { get; }

        public bool Supports(VideoCodec codec)
        {
            return codec == VideoCodec.Hevc ? SupportsHevc : SupportsH264;
        }

        public string DisplayName
        {
            get
            {
                if (!IsHardware)
                {
                    return "Software (Media Foundation)";
                }
                switch (Vendor)
                {
                    case EncoderVendor.Nvidia: return "NVIDIA NVENC";
                    case EncoderVendor.Amd: return "AMD AMF";
                    case EncoderVendor.Intel: return "Intel Quick Sync";
                    default: return "Hardware encoder";
                }
            }
        }

        public override string ToString() => DisplayName;
    }

    public sealed class CaptureTargetInfo
    {
        public CaptureTargetInfo(string id, string title, string subtitle, CaptureSourceKind kind)
        {
            Id = id ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? "Untitled window" : title;
            Subtitle = subtitle ?? string.Empty;
            Kind = kind;
        }

        public string Id { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public CaptureSourceKind Kind { get; }

        public override string ToString() => Title;
    }

    public sealed class ClipInfo
    {
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public long SizeBytes { get; set; }
        public double DurationSeconds { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public VideoCodec Codec { get; set; }

        public string SizeText
        {
            get
            {
                double mb = SizeBytes / (1024.0 * 1024.0);
                return mb >= 1024 ? (mb / 1024.0).ToString("0.0") + " GB" : mb.ToString("0.0") + " MB";
            }
        }

        public string DurationText
        {
            get
            {
                var span = TimeSpan.FromSeconds(Math.Max(0, DurationSeconds));
                return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"m\:ss");
            }
        }
    }

    public sealed class PerformanceSnapshot
    {
        /// <summary>Requested capture cadence (0 = follow the source). Shown as the fps target.</summary>
        public int TargetFps { get; set; }
        public double CaptureFps { get; set; }
        public double EncodeFps { get; set; }
        public long DroppedFrames { get; set; }
        public double AverageFrameLatencyMs { get; set; }
        public double ProcessMemoryMb { get; set; }
        public double BufferSeconds { get; set; }
        public double BufferMemoryMb { get; set; }
    }
}
