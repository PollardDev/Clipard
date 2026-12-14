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
        // 2: audio capture settings added; "Hard pop click" clip sound removed.
        public const int CurrentVersion = 2;

        public int Version { get; set; } = CurrentVersion;
        public CaptureSettings Capture { get; set; } = new CaptureSettings();
        public EncodingSettings Encoding { get; set; } = new EncodingSettings();
        public ReplaySettings Replay { get; set; } = new ReplaySettings();
        public OutputSettings Output { get; set; } = new OutputSettings();
        public AudioSettings Audio { get; set; } = new AudioSettings();
        public UiSettings Ui { get; set; } = new UiSettings();
        public ThemeSettings Theme { get; set; } = new ThemeSettings();

        public AppSettings Normalize()
        {
            int previousVersion = Version;
            Version = CurrentVersion;
            Capture = Capture ?? new CaptureSettings();
            Encoding = Encoding ?? new EncodingSettings();
            Replay = Replay ?? new ReplaySettings();
            Output = Output ?? new OutputSettings();
            Audio = Audio ?? new AudioSettings();
            Ui = Ui ?? new UiSettings();
            Theme = Theme ?? new ThemeSettings();

            Capture.Normalize();
            Encoding.Normalize();
            Replay.Normalize();
            Output.Normalize();
            Audio.Normalize();
            Ui.Normalize();
            if (previousVersion < 2) MigrateClipSound(previousVersion);
            return this;
        }

        /// <summary>
        /// Version 1 had an extra clip sound (HardPopClick = 2) between Bubble
        /// popping and Digital quick tone. The member is gone, so every sound
        /// after it moves down by one; without this shift a saved
        /// Confirmation tone would silently become Digital quick tone.
        /// </summary>
        private void MigrateClipSound(int previousVersion)
        {
            int sound = (int)Ui.ClipSound;
            if (previousVersion < 2 && sound >= 2)
            {
                Ui.ClipSound = (ClipSoundKind)Math.Max(0, sound - 1);
            }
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

    /// <summary>
    /// Desktop-audio (and optional microphone) capture, mixed into one stereo
    /// track inside the MP4. OBS-style: game sound plus an optional mic, with
    /// independent volume for each.
    /// </summary>
    public sealed class AudioSettings
    {
        /// <summary>Master switch for sound in clips and recordings.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Capture what the PC plays (game, movie, music).</summary>
        public bool CaptureSystemAudio { get; set; } = true;

        /// <summary>System-audio level, percent. 100 keeps the file's own level.</summary>
        public int SystemVolumePercent { get; set; } = 100;

        /// <summary>
        /// Desktop/game sound device id (the output endpoint to loop back).
        /// Empty means the Windows default output device.
        /// </summary>
        public string SystemAudioDevice { get; set; } = string.Empty;

        /// <summary>Capture the microphone as well.</summary>
        public bool CaptureMicrophone { get; set; }

        /// <summary>Microphone (input) device id. Empty means the Windows default device.</summary>
        public string MicrophoneDevice { get; set; } = string.Empty;

        /// <summary>Microphone level, percent.</summary>
        public int MicrophoneVolumePercent { get; set; } = 100;

        /// <summary>Include audio in instant clips saved from the replay buffer.</summary>
        public bool AudioInClips { get; set; } = true;

        /// <summary>AAC bitrate for the recorded sound track, kbps (64-320).</summary>
        public int AudioBitrateKbps { get; set; } = 192;

        public void Normalize()
        {
            SystemAudioDevice = SystemAudioDevice ?? string.Empty;
            MicrophoneDevice = MicrophoneDevice ?? string.Empty;
            SystemVolumePercent = ClampPercent(SystemVolumePercent);
            MicrophoneVolumePercent = ClampPercent(MicrophoneVolumePercent);
            AudioBitrateKbps = AudioBitrateKbps < 64 ? 64 : AudioBitrateKbps > 320 ? 320 : AudioBitrateKbps;
            // Nothing to capture with both sources off.
            if (!CaptureSystemAudio && !CaptureMicrophone) CaptureSystemAudio = true;
        }

        private static int ClampPercent(int value)
        {
            return value < 0 ? 0 : value > 200 ? 200 : value;
        }
    }

    public sealed class UiSettings
    {
        public bool ShowPerformanceGraph { get; set; } = true;
        public bool ConfirmOnDelete { get; set; } = true;
        public bool RunInBackground { get; set; } = true;
        public string LastPage { get; set; } = "Home";

        /// <summary>
        /// Settings page mode: "Basic" shows only everyday choices,
        /// "Advanced" shows every row including colour, encoder internals
        /// and custom theme hex values.
        /// </summary>
        public string SettingsMode { get; set; } = "Basic";

        /// <summary>Smooth UI motion (toggle slides, smooth scrolling). Off keeps everything instant.</summary>
        public bool AnimationsEnabled { get; set; } = true;

        /// <summary>Sound played when clipping. Soap bubble by default.</summary>
        public ClipSoundKind ClipSound { get; set; } = ClipSoundKind.SoapBubble;

        /// <summary>
        /// Clip-sound volume, percent of the file's own level. The supplied
        /// sounds are loud, so the default is turned well down.
        /// </summary>
        public int ClipSoundVolumePercent { get; set; } = 20;

        // Global hotkeys, stored as Windows virtual-key codes plus modifier
        // bits (Alt=1, Ctrl=2, Shift=4, Win=8). Defaults: Ctrl+Alt+C clips,
        // Ctrl+Alt+R records. Letters are 0x41-0x5A, digits 0x30-0x39,
        // F1-F12 are 0x70-0x7B.
        public const int HotkeyModAlt = 1;
        public const int HotkeyModControl = 2;
        public const int HotkeyModShift = 4;
        public const int HotkeyModWin = 8;
        public const int DefaultHotkeyModifiers = HotkeyModControl | HotkeyModAlt;

        public int ClipHotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
        public int ClipHotkeyKey { get; set; } = 0x43; // C
        public int RecordHotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
        public int RecordHotkeyKey { get; set; } = 0x52; // R

        public void Normalize()
        {
            LastPage = string.IsNullOrWhiteSpace(LastPage) ? "Home" : LastPage;
            if (!string.Equals(SettingsMode, "Advanced", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(SettingsMode, "Basic", StringComparison.OrdinalIgnoreCase))
            {
                SettingsMode = "Basic";
            }
            else
            {
                SettingsMode = string.Equals(SettingsMode, "Advanced", StringComparison.OrdinalIgnoreCase) ? "Advanced" : "Basic";
            }
            if (!Enum.IsDefined(typeof(ClipSoundKind), ClipSound)) ClipSound = ClipSoundKind.SoapBubble;
            ClipSoundVolumePercent = ClipSoundVolumePercent < 0 ? 0
                : ClipSoundVolumePercent > 100 ? 100 : ClipSoundVolumePercent;

            ClipHotkeyModifiers = NormalizeModifiers(ClipHotkeyModifiers);
            RecordHotkeyModifiers = NormalizeModifiers(RecordHotkeyModifiers);
            if (!IsUsableKey(ClipHotkeyKey)) ClipHotkeyKey = 0x43;
            if (!IsUsableKey(RecordHotkeyKey)) RecordHotkeyKey = 0x52;
            if (ClipHotkeyModifiers == RecordHotkeyModifiers && ClipHotkeyKey == RecordHotkeyKey)
            {
                // Same combo twice: keep the clip one, put recording back on its default.
                RecordHotkeyModifiers = DefaultHotkeyModifiers;
                RecordHotkeyKey = 0x52;
                if (ClipHotkeyModifiers == RecordHotkeyModifiers && ClipHotkeyKey == RecordHotkeyKey)
                {
                    ClipHotkeyModifiers = DefaultHotkeyModifiers;
                    ClipHotkeyKey = 0x43;
                }
            }
        }

        /// <summary>
        /// Levels for modifier bits. Zero modifiers is allowed on purpose:
        /// pressing one key on its own (an F key, say) can be the whole
        /// hotkey. The capture UI warns before such a silent letter hotkey
        /// is saved, since it would fire while typing that letter.
        /// </summary>
        public static bool IsUsableKey(int virtualKey)
        {
            return (virtualKey >= 0x41 && virtualKey <= 0x5A)      // A-Z
                || (virtualKey >= 0x30 && virtualKey <= 0x39)      // 0-9
                || (virtualKey >= 0x60 && virtualKey <= 0x69)      // numpad 0-9
                || (virtualKey >= 0x70 && virtualKey <= 0x87)      // F1-F24
                || virtualKey == 0x20                              // Space
                || virtualKey == 0x2D                              // Insert
                || virtualKey == 0x2E                              // Delete
                || virtualKey == 0x24                              // Home
                || virtualKey == 0x23                              // End
                || virtualKey == 0x21                              // Page Up
                || virtualKey == 0x22                              // Page Down
                || virtualKey == 0x25 || virtualKey == 0x26        // Left, Up
                || virtualKey == 0x27 || virtualKey == 0x28        // Right, Down
                || (virtualKey >= 0xBA && virtualKey <= 0xBF)      // ; = , - . /
                || virtualKey == 0xC0                              // `
                || (virtualKey >= 0xDB && virtualKey <= 0xDE);     // [ \ ] '
        }

        private static int NormalizeModifiers(int modifiers)
        {
            return modifiers & (HotkeyModAlt | HotkeyModControl | HotkeyModShift | HotkeyModWin);
        }
    }

    /// <summary>
    /// <summary>
    /// Named palette preset (see Theme.Presets in the app) plus optional
    /// custom color overrides as "#RRGGBB" strings. Null or empty override
    /// fields keep the preset's color for that part.
    /// </summary>
    public sealed class ThemeSettings
    {
        public string Preset { get; set; } = "Obsidian";

        public string Background { get; set; }
        public string Surface { get; set; }
        public string Accent { get; set; }
        public string Text { get; set; }
        public string Border { get; set; }
    }
}
