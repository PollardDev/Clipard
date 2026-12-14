using System;
using System.IO;
using Clipard.Core;
using Newtonsoft.Json;

namespace Clipard.Core.Models
{
    /// <summary>
    /// Everything the user can tune. One object, serialized as one readable JSON file.
    /// Unknown members are ignored so an older build can open a newer settings file.
    /// </summary>
    public sealed class AppSettings
    {
        public const int CurrentVersion = 1;

        public int Version { get; set; } = CurrentVersion;
        public CaptureSettings Capture { get; set; } = new CaptureSettings();
        public EncodingSettings Encoding { get; set; } = new EncodingSettings();
        public ReplaySettings Replay { get; set; } = new ReplaySettings();
        public OutputSettings Output { get; set; } = new OutputSettings();
        public UiSettings Ui { get; set; } = new UiSettings();
        public ThemeSettings Theme { get; set; } = new ThemeSettings();

        public AppSettings Normalize()
        {
            Version = CurrentVersion;
            Capture = Capture ?? new CaptureSettings();
            Encoding = Encoding ?? new EncodingSettings();
            Replay = Replay ?? new ReplaySettings();
            Output = Output ?? new OutputSettings();
            Ui = Ui ?? new UiSettings();
            Theme = Theme ?? new ThemeSettings();

            Capture.Normalize();
            Encoding.Normalize();
            Replay.Normalize();
            Output.Normalize();
            Ui.Normalize();
            return this;
        }

        public AppSettings Clone()
        {
            var json = JsonConvert.SerializeObject(this);
            return JsonConvert.DeserializeObject<AppSettings>(json) ?? new AppSettings();
        }
    }

    public sealed class CaptureSettings
    {
        public CaptureSourceKind SourceKind { get; set; } = CaptureSourceKind.Window;
        public string SourceId { get; set; } = string.Empty;
        public bool CaptureCursor { get; set; } = true;
        public bool CaptureBorder { get; set; }

        /// <summary>
        /// Colour conversion applied to captured frames (OBS-style video colour
        /// settings). The UI edits these as Encoding settings; StudioController
        /// copies them here when capture starts so a buffered frame's layout
        /// always matches what the encoder is told. TargetFrameRate is the
        /// capture cadence cap: frames arriving faster are skipped before any
        /// GPU readback or colour conversion. 0 means follow the source rate.
        /// </summary>
        public ColorSpace ColorSpace { get; set; } = ColorSpace.BT709;
        public ColorRange ColorRange { get; set; } = ColorRange.Limited;
        public ColorFormat ColorFormat { get; set; } = ColorFormat.NV12;
        public int TargetFrameRate { get; set; } = 60;

        public void Normalize()
        {
            SourceId = SourceId ?? string.Empty;
            if (!Enum.IsDefined(typeof(CaptureSourceKind), SourceKind))
            {
                SourceKind = CaptureSourceKind.Window;
            }
            TargetFrameRate = TargetFrameRate == 0 ? 0 : Clamp(TargetFrameRate, 15, 480);
            if (!Enum.IsDefined(typeof(ColorSpace), ColorSpace)) ColorSpace = ColorSpace.BT709;
            if (!Enum.IsDefined(typeof(ColorRange), ColorRange)) ColorRange = ColorRange.Limited;
            if (!Enum.IsDefined(typeof(ColorFormat), ColorFormat)) ColorFormat = ColorFormat.NV12;
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }

    public sealed class EncodingSettings
    {
        public EncoderBackend Backend { get; set; } = EncoderBackend.Auto;
        public VideoCodec Codec { get; set; } = VideoCodec.H264;
        // Ultra by default: hardware encoders handle the higher bitrate at
        // full speed, so the extra detail costs disk space, not performance.
        public QualityPreset Quality { get; set; } = QualityPreset.Ultra;
        public int BitrateKbps { get; set; } = 40000;
        public int FrameRate { get; set; } = 60;
        public int ResolutionScalePercent { get; set; } = 100;

        /// <summary>
        /// Explicit output size cap in pixels (OBS "Output Resolution"): the
        /// captured frame is fitted inside this box keeping its aspect ratio.
        /// 0x0 means use ResolutionScalePercent instead.
        /// </summary>
        public int OutputWidth { get; set; }
        public int OutputHeight { get; set; }

        public ColorSpace ColorSpace { get; set; } = ColorSpace.BT709;
        public ColorRange ColorRange { get; set; } = ColorRange.Limited;
        public ColorFormat ColorFormat { get; set; } = ColorFormat.NV12;
        public DownscaleFilter DownscaleFilter { get; set; } = DownscaleFilter.Bilinear;
        public int KeyframeIntervalSeconds { get; set; } = 2;

        public void Normalize()
        {
            if (!Enum.IsDefined(typeof(EncoderBackend), Backend)) Backend = EncoderBackend.Auto;
            if (!Enum.IsDefined(typeof(VideoCodec), Codec)) Codec = VideoCodec.H264;
            if (!Enum.IsDefined(typeof(QualityPreset), Quality)) Quality = QualityPreset.Ultra;
            BitrateKbps = Clamp(BitrateKbps, 2000, 200000);
            FrameRate = Clamp(FrameRate, 15, 240);
            ResolutionScalePercent = Clamp(ResolutionScalePercent, 25, 100);
            OutputWidth = OutputWidth <= 0 ? 0 : Clamp(OutputWidth & ~1, 320, 7680);
            OutputHeight = OutputHeight <= 0 ? 0 : Clamp(OutputHeight & ~1, 240, 4320);
            if (!Enum.IsDefined(typeof(ColorSpace), ColorSpace)) ColorSpace = ColorSpace.BT709;
            if (!Enum.IsDefined(typeof(ColorRange), ColorRange)) ColorRange = ColorRange.Limited;
            if (!Enum.IsDefined(typeof(ColorFormat), ColorFormat)) ColorFormat = ColorFormat.NV12;
            if (!Enum.IsDefined(typeof(DownscaleFilter), DownscaleFilter)) DownscaleFilter = DownscaleFilter.Bilinear;
            KeyframeIntervalSeconds = Clamp(KeyframeIntervalSeconds, 1, 10);
        }

        /// <summary>
        /// Bitrate actually handed to the encoder. Presets nudge the user's number
        /// up or down so "Fast" really is cheaper than "Ultra".
        /// </summary>
        [JsonIgnore]
        public int EffectiveBitrateKbps
        {
            get
            {
                switch (Quality)
                {
                    case QualityPreset.Fast: return (int)(BitrateKbps * 0.65);
                    case QualityPreset.Balanced: return (int)(BitrateKbps * 0.85);
                    case QualityPreset.Ultra: return (int)(BitrateKbps * 1.35);
                    default: return BitrateKbps;
                }
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }

    public sealed class ReplaySettings
    {
        /// <summary>How many seconds of gameplay the instant-replay buffer tries to keep.</summary>
        public int BufferSeconds { get; set; } = 30;

        /// <summary>Hard memory ceiling for the frame buffer. The buffer keeps the newest frames.</summary>
        public int MemoryBudgetMb { get; set; } = 1024;

        public void Normalize()
        {
            BufferSeconds = Clamp(BufferSeconds, 5, 300);
            MemoryBudgetMb = Clamp(MemoryBudgetMb, 128, 8192);
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }

    public sealed class OutputSettings
    {
        public string Folder { get; set; } = string.Empty;
        public string FileNamePattern { get; set; } = "Clipard {date} {time}";

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(Folder))
            {
                Folder = AppInfo.DefaultOutputFolder;
            }
            try
            {
                Directory.CreateDirectory(Folder);
            }
            catch
            {
                Folder = AppInfo.DefaultOutputFolder;
            }
            if (string.IsNullOrWhiteSpace(FileNamePattern))
            {
                FileNamePattern = "Clipard {date} {time}";
            }
        }
    }

    public sealed class UiSettings
    {
        public bool ShowPerformanceGraph { get; set; } = true;
        public bool ConfirmOnDelete { get; set; } = true;
        public bool RunInBackground { get; set; } = true;
        public string LastPage { get; set; } = "Home";

        public void Normalize()
        {
            LastPage = string.IsNullOrWhiteSpace(LastPage) ? "Home" : LastPage;
        }
    }

    /// <summary>
    /// Optional custom theme colors as "#RRGGBB" strings. Null or empty means "use the default".
    /// </summary>
    public sealed class ThemeSettings
    {
        public string Background { get; set; }
        public string Surface { get; set; }
        public string Accent { get; set; }
        public string Text { get; set; }
        public string Border { get; set; }
    }
}
