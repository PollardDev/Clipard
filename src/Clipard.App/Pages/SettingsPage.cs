using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.Capture;
using Clipard.Capture.Audio;
using Clipard.Core;
using Clipard.Core.Models;
using Clipard.Core.Services;

namespace Clipard.App.Pages
{
    /// <summary>
    /// All advanced options, grouped into plain sections. Every change is saved
    /// immediately; the encoder plan on the Home page updates with it.
    /// </summary>
    public sealed class SettingsPage : PageBase
    {
        private readonly SettingsService _settings;
        private readonly StudioController _studio;
        private bool _loading;

        private ToggleSwitch _cursor;
        private ToggleSwitch _border;
        private ToggleSwitch _background;
        private DarkNumber _bufferSeconds;
        private DarkNumber _memoryBudget;
        private Label _estimate;

        private DarkSelect _captureFps;
        private Label _baseResolution;
        private DarkSelect _outputResolution;
        private DarkSelect _fpsPreset;
        private DarkSelect _downscaleFilter;

        private DarkSelect _colorFormat;
        private DarkSelect _colorSpace;
        private DarkSelect _colorRange;

        private DarkSelect _backend;
        private DarkSelect _codec;
        private DarkSelect _quality;
        private DarkNumber _bitrate;
        private DarkNumber _frameRate;
        private DarkNumber _keyframe;

        private TextBox _folder;
        private TextBox _pattern;

        private DarkSelect _clipSound;
        private DarkNumber _clipSoundVolume;

        private ToggleSwitch _audioEnabled;
        private ToggleSwitch _audioDesktop;
        private DarkNumber _audioDesktopVolume;
        private ToggleSwitch _audioMicrophone;
        private DarkNumber _audioMicrophoneVolume;
        private ToggleSwitch _audioInClips;
        private DarkSelect _audioDesktopDevice;
        private DarkSelect _audioMicDevice;
        private DarkSelect _audioBitrate;
        private readonly List<string> _desktopDeviceIds = new List<string>();
        private readonly List<string> _micDeviceIds = new List<string>();

        private DarkSelect _themePreset;
        private ToggleSwitch _animations;
        private ToggleSwitch _confirmDelete;
        private ToggleSwitch _showPerformance;

        private FlatButton _modeBasicButton;
        private FlatButton _modeAdvancedButton;
        private bool _advancedMode;
        private readonly HashSet<Control> _advancedRows = new HashSet<Control>();

        private sealed class SectionInfo
        {
            public CardPanel Card;
            public List<Control> Rows;
            public int HeaderHeight;
        }

        private readonly List<SectionInfo> _sections = new List<SectionInfo>();

        private FlatButton _clipHotkeyButton;
        private FlatButton _recordHotkeyButton;
        private int _capturingHotkey; // 0 none, 1 clip, 2 record

        private TextBox _themeBackground;
        private TextBox _themeSurface;
        private TextBox _themeBorder;
        private TextBox _themeText;
        private TextBox _themeAccent;

        public SettingsPage(SettingsService settings, StudioController studio)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _studio = studio ?? throw new ArgumentNullException(nameof(studio));

            var header = new Panel { Height = 64, BackColor = Theme.Theme.Background };
            var title = Heading("Settings");
            title.Location = new Point(0, 0);
            var subtitle = Label("Capture, video, colour, encoding, audio, sound and output. Changes apply immediately.",
                9f, Theme.Theme.TextMuted);
            subtitle.Location = new Point(2, 38);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);

            _modeBasicButton = Button("Basic", FlatButtonStyle.Ghost, 86);
            _modeBasicButton.Height = 32;
            _modeBasicButton.Click += (sender, args) => SetSettingsMode(false);
            _modeAdvancedButton = Button("Advanced", FlatButtonStyle.Ghost, 110);
            _modeAdvancedButton.Height = 32;
            _modeAdvancedButton.Click += (sender, args) => SetSettingsMode(true);
            header.Controls.Add(_modeBasicButton);
            header.Controls.Add(_modeAdvancedButton);
            header.Resize += (sender, args) =>
            {
                _modeAdvancedButton.Location = new Point(Math.Max(0, header.Width - _modeAdvancedButton.Width - 2), 6);
                _modeBasicButton.Location = new Point(Math.Max(0, _modeAdvancedButton.Left - _modeBasicButton.Width - 8), 6);
            };
            Add(header, 10);

            Add(BuildCaptureSection());
            Add(BuildVideoSection());
            Add(BuildColorSection());
            Add(BuildThemeSection());
            Add(BuildEncodingSection());
            Add(BuildOutputSection());
            Add(BuildAudioSection());
            Add(BuildSoundSection());
            Add(BuildMaintenanceSection());

            LoadFromSettings();
        }

        private CardPanel Section(string title, string subtitle, params Control[] rows)
        {
            var header = new SectionHeader(title, subtitle) { Location = new Point(20, 18) };
            var card = new CardPanel
            {
                Padding = new Padding(20),
                Height = 20 + header.Height + 12 + rows.Length * 58 + 6
            };
            card.Controls.Add(header);

            int y = 18 + header.Height + 12;
            foreach (var row in rows)
            {
                row.Location = new Point(20, y);
                row.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                card.Controls.Add(row);
                y += 58;
            }

            card.Resize += (sender, args) =>
            {
                header.Width = card.Width - 40;
                foreach (var row in rows) row.Width = card.Width - 40;
            };
            _sections.Add(new SectionInfo
            {
                Card = card,
                Rows = new List<Control>(rows),
                HeaderHeight = header.Height
            });
            return card;
        }

        /// <summary>Marks one row as Advanced-only (hidden in Basic mode). Returns the row for inline use.</summary>
        private Control Adv(Control row)
        {
            _advancedRows.Add(row);
            return row;
        }

        private void SetSettingsMode(bool advanced)
        {
            _advancedMode = advanced;
            Apply(s => s.Ui.SettingsMode = advanced ? "Advanced" : "Basic");
            UpdateModeButtons();
            ApplySettingsMode();
        }

        private void UpdateModeButtons()
        {
            if (_modeBasicButton == null) return;
            _modeBasicButton.Style = _advancedMode ? FlatButtonStyle.Ghost : FlatButtonStyle.Primary;
            _modeAdvancedButton.Style = _advancedMode ? FlatButtonStyle.Primary : FlatButtonStyle.Ghost;
        }

        /// <summary>Shows or hides Advanced rows (and whole cards that have nothing basic left).</summary>
        private void ApplySettingsMode()
        {
            foreach (var section in _sections)
            {
                int y = 18 + section.HeaderHeight + 12;
                int visible = 0;
                foreach (var row in section.Rows)
                {
                    bool show = !_advancedRows.Contains(row) || _advancedMode;
                    row.Visible = show;
                    if (show)
                    {
                        row.Location = new Point(20, y);
                        y += 58;
                        visible++;
                    }
                }
                section.Card.Visible = visible > 0;
                section.Card.Height = 20 + section.HeaderHeight + 12 + visible * 58 + 6;
            }
            if (IsHandleCreated)
            {
                BeginInvoke(new Action(() =>
                {
                    SyncStackHeight();
                    Stack.PerformLayout();
                }));
            }
            else
            {
                SyncStackHeight();
            }
        }

        private void SyncStackHeight()
        {
            int content = 0;
            foreach (Control child in Stack.Controls)
            {
                if (child.Visible) content = Math.Max(content, child.Bottom + child.Margin.Bottom);
            }
            if (Stack.Height != content) Stack.Height = Math.Max(0, content);
        }

        private Control BuildCaptureSection()
        {
            _cursor = new ToggleSwitch();
            _cursor.CheckedChanged += (sender, args) => Apply(s => s.Capture.CaptureCursor = _cursor.Checked);

            _border = new ToggleSwitch();
            _border.CheckedChanged += (sender, args) => Apply(s => s.Capture.CaptureBorder = _border.Checked);

            _background = new ToggleSwitch();
            _background.CheckedChanged += (sender, args) => Apply(s => s.Ui.RunInBackground = _background.Checked);

            _captureFps = DropDown(170, "Source (unlimited)", "30 fps", "60 fps", "120 fps", "144 fps", "240 fps");
            _captureFps.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                int[] rates = { 0, 30, 60, 120, 144, 240 };
                int rate = rates[Math.Max(0, Math.Min(rates.Length - 1, _captureFps.SelectedIndex))];
                Apply(s => s.Capture.TargetFrameRate = rate);
                UpdateEstimate();
            };

            _bufferSeconds = Number(5, 300, 30);
            _bufferSeconds.ValueChanged += (sender, args) =>
            {
                Apply(s => s.Replay.BufferSeconds = (int)_bufferSeconds.Value);
                UpdateEstimate();
            };

            _memoryBudget = Number(128, 8192, 1024, 128);
            _memoryBudget.ValueChanged += (sender, args) =>
            {
                Apply(s => s.Replay.MemoryBudgetMb = (int)_memoryBudget.Value);
                UpdateEstimate();
            };

            _estimate = Label("", 8.5f, Theme.Theme.TextMuted);

            return Section("Capture and replay buffer",
                "How much recent gameplay stays in memory, and what gets drawn into it.",
                new SettingRow("Capture the mouse cursor", "Show the pointer in clips.", _cursor),
                Adv(new SettingRow("Capture window border", "Include the yellow capture outline when Windows allows it.", _border)),
                new SettingRow("Run in background", "Closing or minimizing hides Clipard to the tray. Hotkeys keep working.", _background),
                new SettingRow("Capture frame rate", "Frames above this rate are skipped.", _captureFps),
                new SettingRow("Replay length", "Seconds kept for instant clips.", _bufferSeconds),
                Adv(new SettingRow("Memory budget", "Hard ceiling in megabytes; the newest frames win.", _memoryBudget)),
                new SettingRow("Estimated retention", "At your current capture size.", _estimate));
        }

        // OBS-style Video settings: base (source) size, output size, downscale
        // filter and output frame rate.
        private Control BuildVideoSection()
        {
            _baseResolution = Label("1920 × 1080 (capture size)", 9f, Theme.Theme.Text);

            _outputResolution = DropDown(190,
                "Source (100%)", "1920 × 1080", "1366 × 768", "1280 × 720", "854 × 480", "Scale 75%", "Scale 50%");
            _outputResolution.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s =>
                {
                    switch (Math.Max(0, _outputResolution.SelectedIndex))
                    {
                        case 1: s.Encoding.OutputWidth = 1920; s.Encoding.OutputHeight = 1080; break;
                        case 2: s.Encoding.OutputWidth = 1366; s.Encoding.OutputHeight = 768; break;
                        case 3: s.Encoding.OutputWidth = 1280; s.Encoding.OutputHeight = 720; break;
                        case 4: s.Encoding.OutputWidth = 854; s.Encoding.OutputHeight = 480; break;
                        case 5: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 75; break;
                        case 6: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 50; break;
                        default: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 100; break;
                    }
                });
            };

            _downscaleFilter = DropDown(150, "Bilinear", "Bicubic", "Lanczos");
            _downscaleFilter.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.DownscaleFilter = (DownscaleFilter)Math.Max(0, _downscaleFilter.SelectedIndex));
            };

            _frameRate = Number(15, 240, 60);
            _frameRate.ValueChanged += (sender, args) => Apply(s => s.Encoding.FrameRate = (int)_frameRate.Value);

            _fpsPreset = DropDown(110, "30 fps", "60 fps", "120 fps", "144 fps", "240 fps");
            _fpsPreset.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                int[] rates = { 30, 60, 120, 144, 240 };
                _frameRate.Value = rates[Math.Max(0, Math.Min(rates.Length - 1, _fpsPreset.SelectedIndex))];
            };

            // Explicit size/positions: an AutoSize flow panel reports the wrong
            // height when SettingRow first positions the editor, which pushed
            // this row's controls below the card edge.
            var fpsEditor = new Panel
            {
                Width = _fpsPreset.Width + 8 + _frameRate.Width,
                Height = 32,
                BackColor = Theme.Theme.Surface,
                Margin = new Padding(0)
            };
            _fpsPreset.Location = new Point(0, 0);
            _frameRate.Location = new Point(_fpsPreset.Width + 8, 1);
            fpsEditor.Controls.Add(_fpsPreset);
            fpsEditor.Controls.Add(_frameRate);

            return Section("Video",
                "Output size fits the chosen box, keeping aspect ratio. Source keeps full size.",
                Adv(new SettingRow("Base (capture) resolution", "The size Windows hands us for the selected window or display.", _baseResolution)),
                new SettingRow("Output resolution", "Source (100%) is sharpest; smaller sizes can look soft.", _outputResolution),
                Adv(new SettingRow("Downscale filter", "Sharper filters cost a little more while saving or recording.", _downscaleFilter)),
                new SettingRow("Output frame rate", "Frames per second written to the file. Preset or type a value.", fpsEditor));
        }

        // OBS-style colour settings: format, colour space and range. Applied to
        // the conversion when capture starts and signalled in the MP4 stream.
        private Control BuildColorSection()
        {
            _colorFormat = DropDown(150, "NV12", "I420");
            _colorFormat.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var format = _colorFormat.SelectedIndex == 1 ? ColorFormat.I420 : ColorFormat.NV12;
                Apply(s => { s.Encoding.ColorFormat = format; s.Capture.ColorFormat = format; });
            };

            _colorSpace = DropDown(150, "Rec. 709", "Rec. 601");
            _colorSpace.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var space = _colorSpace.SelectedIndex == 1 ? ColorSpace.BT601 : ColorSpace.BT709;
                Apply(s => { s.Encoding.ColorSpace = space; s.Capture.ColorSpace = space; });
            };

            // Only Limited is offered: MP4 files written by Media Foundation
            // carry no colour-range label (verified: no colr box is written),
            // so Full-range pixels play back crushed in normal players.
            // Limited pixels are what every player assumes, so they are
            // always correct. StudioController also forces Limited when
            // building capture/encoder settings.
            _colorRange = DropDown(170, "Limited (Partial)");
            _colorRange.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => { s.Encoding.ColorRange = ColorRange.Limited; s.Capture.ColorRange = ColorRange.Limited; });
            };

            return Section("Color",
                "Rec. 709 + Limited is the HD standard.",
                Adv(new SettingRow("Color format", "Captured-frame layout. I420 is converted to NV12 for hardware encoders.", _colorFormat)),
                Adv(new SettingRow("Color space", "Rec. 709 for HD sources; Rec. 601 for older SD material.", _colorSpace)),
                Adv(new SettingRow("Color range", "Written as Limited so clips play back with correct colours in every player.", _colorRange)));
        }

        private Control BuildThemeSection()
        {
            var background = TextField(140);
            _themeBackground = background;
            background.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Background = background.Text);

            var surface = TextField(140);
            _themeSurface = surface;
            surface.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Surface = surface.Text);

            var border = TextField(140);
            _themeBorder = border;
            border.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Border = border.Text);

            var text = TextField(140);
            _themeText = text;
            text.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Text = text.Text);

            var accent = TextField(140);
            _themeAccent = accent;
            accent.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Accent = accent.Text);

            _themePreset = DropDown(200, "Obsidian", "Ocean", "Forest", "Sunset", "Light");
            _themePreset.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                string[] names = { "Obsidian", "Ocean", "Forest", "Sunset", "Light" };
                string preset = names[Math.Max(0, Math.Min(names.Length - 1, _themePreset.SelectedIndex))];
                ApplyTheme(s => s.Theme.Preset = preset);
            };

            _animations = new ToggleSwitch();
            _animations.CheckedChanged += (sender, args) => Apply(s => s.Ui.AnimationsEnabled = _animations.Checked);

            _confirmDelete = new ToggleSwitch();
            _confirmDelete.CheckedChanged += (sender, args) => Apply(s => s.Ui.ConfirmOnDelete = _confirmDelete.Checked);

            _showPerformance = new ToggleSwitch();
            _showPerformance.CheckedChanged += (sender, args) => Apply(s => s.Ui.ShowPerformanceGraph = _showPerformance.Checked);

            return Section("Appearance and theme",
                "Pick a ready-made look, or (Advanced) fine-tune single colors. Applies everywhere at once.",
                new SettingRow("Theme", "Ready-made color schemes for the whole app.", _themePreset),
                new SettingRow("Smooth animations", "Sliding toggles and smooth scrolling. Turn off for instant controls.", _animations),
                Adv(new SettingRow("Performance graph", "Show the live frame-rate chart on the Home page.", _showPerformance)),
                Adv(new SettingRow("Confirm before deleting", "Ask before a clip file is deleted from the Library.", _confirmDelete)),
                Adv(new SettingRow("Background (custom)", "Main window background as #RRGGBB. Empty keeps the theme color.", background)),
                Adv(new SettingRow("Surface (custom)", "Cards and panels. Empty keeps the theme color.", surface)),
                Adv(new SettingRow("Border (custom)", "Lines and outlines. Empty keeps the theme color.", border)),
                Adv(new SettingRow("Text (custom)", "Label and value text. Empty keeps the theme color.", text)),
                Adv(new SettingRow("Accent (custom)", "Buttons and highlights. Empty keeps the theme color.", accent)));
        }

        private Control BuildEncodingSection()
        {
            _backend = DropDown(180, "Auto (best available)", "NVIDIA NVENC", "AMD AMF", "Intel Quick Sync", "Software only");
            _backend.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var backend = (EncoderBackend)Math.Max(0, _backend.SelectedIndex);
                Apply(s => s.Encoding.Backend = backend);
            };

            _codec = DropDown(150, "H.264", "HEVC (H.265)");
            _codec.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.Codec = _codec.SelectedIndex == 1 ? VideoCodec.Hevc : VideoCodec.H264);
            };

            _quality = DropDown(150, "Fast", "Balanced", "High", "Ultra");
            _quality.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.Quality = (QualityPreset)Math.Max(0, _quality.SelectedIndex));
            };

            _bitrate = Number(2000, 200000, 40000, 1000);
            _bitrate.ValueChanged += (sender, args) => Apply(s => s.Encoding.BitrateKbps = (int)_bitrate.Value);

            _keyframe = Number(1, 10, 2);
            _keyframe.ValueChanged += (sender, args) => Apply(s => s.Encoding.KeyframeIntervalSeconds = (int)_keyframe.Value);

            return Section("Encoding",
                "Bitrate is in kilobits per second. Quality presets adjust it slightly up or down.",
                Adv(new SettingRow("Preferred encoder", "Hardware is used first; software is the fallback.", _backend)),
                new SettingRow("Codec", "HEVC needs a hardware encoder that supports it.", _codec),
                new SettingRow("Quality preset", "Fast trades detail for lower load.", _quality),
                new SettingRow("Bitrate (kbps)", "Higher means sharper and larger files.", _bitrate),
                Adv(new SettingRow("Keyframe interval", "Seconds between keyframes.", _keyframe)));
        }

        private Control BuildOutputSection()
        {
            _folder = TextField(320);
            _folder.Leave += (sender, args) => Apply(s => s.Output.Folder = _folder.Text);
            var browse = Button("Browse", FlatButtonStyle.Ghost, 84);
            browse.Height = 28;
            browse.Click += (sender, args) => BrowseFolder();

            var folderEditor = new Panel
            {
                Width = _folder.Width + 8 + browse.Width,
                Height = 32,
                BackColor = Theme.Theme.Surface,
                Margin = new Padding(0)
            };
            _folder.Location = new Point(0, 2);
            browse.Location = new Point(_folder.Width + 8, 1);
            folderEditor.Controls.Add(_folder);
            folderEditor.Controls.Add(browse);

            _pattern = TextField(320);
            _pattern.TextChanged += (sender, args) => Apply(s => s.Output.FileNamePattern = _pattern.Text);

            return Section("Output",
                "Where clips go and what they are called. Tokens: {date} and {time}.",
                new SettingRow("Clip folder", "Created if it does not exist.", folderEditor),
                new SettingRow("File name pattern", "For example: Clipard {date} {time}", _pattern));
        }

        // Recorded sound: desktop audio plus an optional microphone, mixed
        // into each clip and recording. Changes restart capture right away.
        private Control BuildAudioSection()
        {
            _audioEnabled = new ToggleSwitch();
            _audioEnabled.CheckedChanged += (sender, args) =>
            {
                Apply(s => s.Audio.Enabled = _audioEnabled.Checked);
                UpdateAudioEditorsEnabled();
            };

            _audioDesktop = new ToggleSwitch();
            _audioDesktop.CheckedChanged += (sender, args) =>
            {
                if (!_loading && !_audioDesktop.Checked && !_audioMicrophone.Checked)
                {
                    _audioDesktop.Checked = true; // keep at least one source on
                    return;
                }
                Apply(s => s.Audio.CaptureSystemAudio = _audioDesktop.Checked);
            };

            _audioDesktopVolume = Number(0, 200, 100, 5, 110);
            _audioDesktopVolume.ValueChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Audio.SystemVolumePercent = (int)_audioDesktopVolume.Value);
            };

            _audioMicrophone = new ToggleSwitch();
            _audioMicrophone.CheckedChanged += (sender, args) =>
            {
                if (!_loading && !_audioMicrophone.Checked && !_audioDesktop.Checked)
                {
                    _audioMicrophone.Checked = true; // keep at least one source on
                    return;
                }
                Apply(s => s.Audio.CaptureMicrophone = _audioMicrophone.Checked);
                UpdateAudioEditorsEnabled();
            };

            _audioMicrophoneVolume = Number(0, 200, 100, 5, 110);
            _audioMicrophoneVolume.ValueChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Audio.MicrophoneVolumePercent = (int)_audioMicrophoneVolume.Value);
            };

            _audioInClips = new ToggleSwitch();
            _audioInClips.CheckedChanged += (sender, args) =>
                Apply(s => s.Audio.AudioInClips = _audioInClips.Checked);

            _audioDesktopDevice = DropDown(320, "Windows default output");
            _audioDesktopDevice.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                string id = DeviceIdAt(_desktopDeviceIds, _audioDesktopDevice.SelectedIndex);
                Apply(s => s.Audio.SystemAudioDevice = id);
            };

            _audioMicDevice = DropDown(320, "Windows default microphone");
            _audioMicDevice.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                string id = DeviceIdAt(_micDeviceIds, _audioMicDevice.SelectedIndex);
                Apply(s => s.Audio.MicrophoneDevice = id);
                UpdateAudioEditorsEnabled();
            };

            _audioBitrate = DropDown(150, "96 kbps", "128 kbps", "160 kbps", "192 kbps", "256 kbps", "320 kbps");
            _audioBitrate.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                int[] rates = { 96, 128, 160, 192, 256, 320 };
                int rate = rates[Math.Max(0, Math.Min(rates.Length - 1, _audioBitrate.SelectedIndex))];
                Apply(s => s.Audio.AudioBitrateKbps = rate);
            };

            var refreshDevices = Button("Refresh devices", FlatButtonStyle.Subtle, 140);
            refreshDevices.Height = 28;
            refreshDevices.Click += (sender, args) => RefreshAudioDevices();

            return Section("Audio",
                "Sound recorded into clips. Pick which speakers/headphones and which microphone to record from.",
                new SettingRow("Record audio", "Turn sound in clips and recordings on or off.", _audioEnabled),
                new SettingRow("Desktop sound", "Game, music and app sound from the chosen output device.", _audioDesktop),
                new SettingRow("Desktop device", "Speakers or headphones whose sound is captured. Windows default follows your system choice.", _audioDesktopDevice),
                new SettingRow("Desktop volume (%)", "100 keeps the original level. Up to 200 makes it louder.", _audioDesktopVolume),
                new SettingRow("Microphone", "Record your voice or commentary as well.", _audioMicrophone),
                new SettingRow("Microphone device", "The input device recorded. Windows default follows your system choice.", _audioMicDevice),
                new SettingRow("Microphone volume (%)", "How loud the microphone is in the mix.", _audioMicrophoneVolume),
                new SettingRow("Audio in instant clips", "Include sound in clips saved from the replay buffer.", _audioInClips),
                Adv(new SettingRow("Sound quality (bitrate)", "Higher sounds better and makes slightly bigger files. 192 is the sweet spot.", _audioBitrate)),
                Adv(new SettingRow("Devices", "Re-scan after plugging in headphones or a new microphone.", refreshDevices)));
        }

        private static string DeviceIdAt(List<string> ids, int index)
        {
            return index >= 0 && index < ids.Count ? ids[index] : string.Empty;
        }

        /// <summary>Rebuilds both device pickers from Windows. Index 0 is always "Windows default" (empty id).</summary>
        private void RefreshAudioDevices()
        {
            bool wasLoading = _loading;
            _loading = true;
            try
            {
                FillDeviceSelect(_audioDesktopDevice, _desktopDeviceIds,
                    AudioDeviceEnumerator.GetOutputDevices(), _settings.Current.Audio.SystemAudioDevice,
                    "Windows default output");
                FillDeviceSelect(_audioMicDevice, _micDeviceIds,
                    AudioDeviceEnumerator.GetInputDevices(), _settings.Current.Audio.MicrophoneDevice,
                    "Windows default microphone");
            }
            catch
            {
                // Enumeration problems leave the "Windows default" entry in place.
            }
            finally
            {
                _loading = wasLoading;
            }
            UpdateAudioEditorsEnabled();
        }

        private static void FillDeviceSelect(DarkSelect select, List<string> ids, List<AudioDeviceInfo> devices, string savedId, string defaultLabel)
        {
            select.Items.Clear();
            ids.Clear();
            select.Items.Add(defaultLabel);
            ids.Add(string.Empty);
            int selected = 0;
            bool foundSaved = string.IsNullOrEmpty(savedId);
            foreach (var device in devices)
            {
                select.Items.Add(device.IsDefault ? device.FriendlyName + " (system default)" : device.FriendlyName);
                ids.Add(device.Id);
                if (!foundSaved && device.Id == savedId) { selected = ids.Count - 1; foundSaved = true; }
            }
            if (!foundSaved)
            {
                // The saved device is unplugged right now; keep it selectable
                // so unplugging never silently rewrites the user's choice.
                select.Items.Add("Saved device (not connected)");
                ids.Add(savedId);
                selected = ids.Count - 1;
            }
            select.SelectedIndex = selected;
        }

        private void UpdateAudioEditorsEnabled()
        {
            if (_audioEnabled == null) return;
            bool on = _audioEnabled.Checked;
            _audioDesktop.Enabled = on;
            _audioDesktopVolume.Enabled = on;
            _audioMicrophone.Enabled = on;
            _audioMicrophoneVolume.Enabled = on && _audioMicrophone.Checked;
            if (_audioMicDevice != null) _audioMicDevice.Enabled = on && _audioMicrophone.Checked;
            if (_audioDesktopDevice != null) _audioDesktopDevice.Enabled = on && _audioDesktop.Checked;
            if (_audioBitrate != null) _audioBitrate.Enabled = on;
            _audioInClips.Enabled = on;
        }

        // Sound played when an instant clip is saved or a recording starts.
        // Labels are in ClipSoundKind order; SoapBubble (the default) is first.
        private Control BuildSoundSection()
        {
            _clipSound = DropDown(230,
                "Soap bubble (default)", "Bubble popping",
                "Digital quick tone", "Confirmation tone", "Ding - small bell",
                "Ding", "None (silent)");
            _clipSound.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Ui.ClipSound = (ClipSoundKind)Math.Max(0, _clipSound.SelectedIndex));
                _studio.PlayClipSound(); // hear the new pick right away
            };

            _clipSoundVolume = Number(0, 100, 20, 5);
            _clipSoundVolume.ValueChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Ui.ClipSoundVolumePercent = (int)_clipSoundVolume.Value);
            };

            var preview = Button("Play preview", FlatButtonStyle.Subtle, 130);
            preview.Height = 28;
            preview.Click += (sender, args) => _studio.PlayClipSound();

            return Section("Clip sound",
                "Played when you save an instant clip or start recording. The supplied sounds are loud, so they start turned down.",
                new SettingRow("Sound", "Soap bubble is the default.", _clipSound),
                new SettingRow("Volume (%)", "Percent of the sound file's own level. 20 is the quiet default.", _clipSoundVolume),
                new SettingRow("Preview", "Hear the current sound at the current volume.", preview));
        }

        private Control BuildMaintenanceSection()
        {
            var openSettings = Button("Open settings folder", FlatButtonStyle.Subtle, 170);
            openSettings.Click += (sender, args) => OpenFolder(AppInfo.DataFolder);

            var openLogs = Button("Open logs", FlatButtonStyle.Subtle, 120);
            openLogs.Click += (sender, args) => OpenFolder(AppInfo.LogFolder);

            var reset = Button("Reset to defaults", FlatButtonStyle.Danger, 150);
            reset.Click += (sender, args) => ResetDefaults();

            var buttons = Row(openSettings, openLogs, reset);

            _clipHotkeyButton = HotkeyButton(1);
            _recordHotkeyButton = HotkeyButton(2);

            return Section("Maintenance",
                "Everyday tools. Hotkeys work while Clipard is running, and a new combo applies straight away.",
                new SettingRow("Instant clip hotkey", "Click, hold down the keys you want, then let go. One key alone works too. Esc cancels.", _clipHotkeyButton),
                new SettingRow("Record toggle hotkey", "Click, hold down the keys you want, then let go. Esc cancels.", _recordHotkeyButton),
                new SettingRow("Folders && reset", "Settings live in AppData.", buttons));
        }

        // A button that shows the current hotkey. Click it, hold down every
        // key you want (for example L-Alt and L together), and the combo is
        // saved the moment you lift one key off. A single key alone is fine
        // too. kind: 1 = instant clip, 2 = record.
        //
        // Capture runs through a message filter, not the button's KeyDown:
        // Alt arrives as WM_SYSKEYDOWN and the button would eat Space/Enter
        // as clicks, both of which made the old capture unreliable.
        private readonly List<int> _heldKeys = new List<int>();
        private HotkeyCaptureFilter _hotkeyFilter;
        private FlatButton _captureButton;

        private FlatButton HotkeyButton(int kind)
        {
            var button = Button(string.Empty, FlatButtonStyle.Subtle, 210);
            button.Height = 32;
            button.Click += (sender, args) => StartHotkeyCapture(kind, button);
            button.LostFocus += (sender, args) =>
            {
                if (_capturingHotkey == kind) CancelHotkeyCapture();
            };
            return button;
        }

        private void StartHotkeyCapture(int kind, FlatButton button)
        {
            if (_capturingHotkey == kind)
            {
                // The press that opened capture also lands as a button click
                // on mouse-up; a second click while capturing means "again".
                CancelHotkeyCapture();
                return;
            }
            if (_capturingHotkey != 0) CancelHotkeyCapture();
            _capturingHotkey = kind;
            _captureButton = button;
            _heldKeys.Clear();
            button.Text = "Hold keys, then let go...";
            button.Focus();
            if (_hotkeyFilter == null) _hotkeyFilter = new HotkeyCaptureFilter(this);
            Application.AddMessageFilter(_hotkeyFilter);
        }

        private void CancelHotkeyCapture()
        {
            StopHotkeyFilter();
            _capturingHotkey = 0;
            _heldKeys.Clear();
            _captureButton = null;
            UpdateHotkeyButtons();
        }

        private void StopHotkeyFilter()
        {
            if (_hotkeyFilter != null) Application.RemoveMessageFilter(_hotkeyFilter);
        }

        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const int WmHotkeyMessage = 0x0312;
        private const int VkEscape = 0x1B;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkLWin = 0x5B;
        private const int VkRWin = 0x5C;

        private static bool IsModifierKey(int vk)
        {
            return vk == VkShift || vk == VkControl || vk == VkMenu
                || vk == 0xA0 || vk == 0xA1   // L/R Shift
                || vk == 0xA2 || vk == 0xA3   // L/R Control
                || vk == 0xA4 || vk == 0xA5   // L/R Alt
                || vk == VkLWin || vk == VkRWin;
        }

        private static int ModifiersFromHeld(List<int> held)
        {
            int modifiers = 0;
            foreach (int vk in held)
            {
                if (vk == VkControl || vk == 0xA2 || vk == 0xA3) modifiers |= UiSettings.HotkeyModControl;
                else if (vk == VkMenu || vk == 0xA4 || vk == 0xA5) modifiers |= UiSettings.HotkeyModAlt;
                else if (vk == VkShift || vk == 0xA0 || vk == 0xA1) modifiers |= UiSettings.HotkeyModShift;
                else if (vk == VkLWin || vk == VkRWin) modifiers |= UiSettings.HotkeyModWin;
            }
            return modifiers;
        }

        private void UpdateCapturePreview()
        {
            if (_captureButton == null) return;
            if (_heldKeys.Count == 0)
            {
                _captureButton.Text = "Hold keys, then let go...";
                return;
            }
            var names = new List<string>();
            foreach (int vk in _heldKeys) names.Add(Hotkeys.PreviewKeyName(vk));
            _captureButton.Text = string.Join("+", names);
        }

        /// <returns>true when the message is swallowed (everything, while capturing).</returns>
        private bool CaptureKeyMessage(int msg, int vk)
        {
            if (_capturingHotkey == 0) return false;
            if (msg == WmHotkeyMessage) return true; // the old combo must not fire mid-capture

            if (msg == WmKeyDown || msg == WmSysKeyDown)
            {
                if (vk == VkEscape && _heldKeys.Count == 0)
                {
                    CancelHotkeyCapture();
                    return true;
                }
                if (!_heldKeys.Contains(vk)) _heldKeys.Add(vk);
                UpdateCapturePreview();
                return true;
            }

            if (msg == WmKeyUp || msg == WmSysKeyUp)
            {
                // The combo is complete when the first key comes back up:
                // everything still held at that moment belongs to it
                // (hold L-Alt + L, release L -> "L-Alt+L").
                int mainKey = 0;
                for (int i = _heldKeys.Count - 1; i >= 0; i--)
                {
                    if (!IsModifierKey(_heldKeys[i])) { mainKey = _heldKeys[i]; break; }
                }

                if (mainKey != 0 && UiSettings.IsUsableKey(mainKey))
                {
                    int modifiers = ModifiersFromHeld(_heldKeys);
                    CommitHotkeyCapture(_capturingHotkey, modifiers, mainKey);
                    return true;
                }

                _heldKeys.Remove(vk);
                if (mainKey != 0)
                {
                    _captureButton.Text = "That key can't be a hotkey. Keep holding and add another...";
                }
                else
                {
                    UpdateCapturePreview();
                }
                return true;
            }
            return false;
        }

        private void CommitHotkeyCapture(int kind, int modifiers, int key)
        {
            var ui = _settings.Current.Ui;
            bool conflict = kind == 1
                ? modifiers == ui.RecordHotkeyModifiers && key == ui.RecordHotkeyKey
                : modifiers == ui.ClipHotkeyModifiers && key == ui.ClipHotkeyKey;
            StopHotkeyFilter();
            _capturingHotkey = 0;
            _heldKeys.Clear();
            _captureButton = null;

            if (conflict)
            {
                MessageBox.Show(FindForm(),
                    "That combo already runs the other hotkey. Pick a different one.",
                    "Clipard", MessageBoxButtons.OK, MessageBoxIcon.Information);
                UpdateHotkeyButtons();
                return;
            }

            bool bareTypingKey = modifiers == 0
                && ((key >= 0x41 && key <= 0x5A) || (key >= 0x30 && key <= 0x39));
            if (bareTypingKey &&
                MessageBox.Show(FindForm(),
                    Hotkeys.Format(modifiers, key) + " on its own will fire this hotkey whenever you press it, " +
                    "including while typing in other apps. Use it anyway?",
                    "Clipard", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                UpdateHotkeyButtons();
                return;
            }

            if (kind == 1)
            {
                Apply(s => { s.Ui.ClipHotkeyModifiers = modifiers; s.Ui.ClipHotkeyKey = key; });
            }
            else
            {
                Apply(s => { s.Ui.RecordHotkeyModifiers = modifiers; s.Ui.RecordHotkeyKey = key; });
            }
            UpdateHotkeyButtons();
        }

        private sealed class HotkeyCaptureFilter : IMessageFilter
        {
            private readonly SettingsPage _page;

            public HotkeyCaptureFilter(SettingsPage page) { _page = page; }

            public bool PreFilterMessage(ref Message m)
            {
                return _page.CaptureKeyMessage(m.Msg, m.WParam.ToInt32());
            }
        }

        private void UpdateHotkeyButtons()
        {
            if (_clipHotkeyButton == null || _recordHotkeyButton == null) return;
            var ui = _settings.Current.Ui;
            if (_capturingHotkey != 1) _clipHotkeyButton.Text = Hotkeys.Format(ui.ClipHotkeyModifiers, ui.ClipHotkeyKey);
            if (_capturingHotkey != 2) _recordHotkeyButton.Text = Hotkeys.Format(ui.RecordHotkeyModifiers, ui.RecordHotkeyKey);
        }

        private void BrowseFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose where Clipard saves clips";
                dialog.SelectedPath = _settings.Current.Output.Folder;
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    _folder.Text = dialog.SelectedPath;
                    Apply(s => s.Output.Folder = dialog.SelectedPath);
                }
            }
        }

        private void ResetDefaults()
        {
            if (MessageBox.Show(FindForm(),
                    "Reset every setting to its default value?",
                    "Clipard",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            var defaults = new AppSettings().Normalize();
            _settings.Update(s =>
            {
                s.Capture = defaults.Capture;
                s.Encoding = defaults.Encoding;
                s.Replay = defaults.Replay;
                s.Output = defaults.Output;
                s.Audio = defaults.Audio;
                s.Ui = defaults.Ui;
                s.Theme = defaults.Theme;
            });
            LoadFromSettings();
        }

        private void ApplyTheme(Action<AppSettings> change)
        {
            Apply(change);
            Theme.Theme.Apply(_settings.Current.Theme);
        }

        private void Apply(Action<AppSettings> change)
        {
            if (_loading) return;
            _settings.Update(change);
        }

        private void LoadFromSettings()
        {
            _loading = true;
            try
            {
                var settings = _settings.Current;
                _cursor.Checked = settings.Capture.CaptureCursor;
                _border.Checked = settings.Capture.CaptureBorder;
                _background.Checked = settings.Ui.RunInBackground;
                _bufferSeconds.Value = Clamp(_bufferSeconds, settings.Replay.BufferSeconds);
                _memoryBudget.Value = Clamp(_memoryBudget, settings.Replay.MemoryBudgetMb);

                _captureFps.SelectedIndex = settings.Capture.TargetFrameRate switch
                {
                    30 => 1,
                    120 => 3,
                    144 => 4,
                    240 => 5,
                    0 => 0,
                    _ => 2
                };

                _outputResolution.SelectedIndex =
                    settings.Encoding.OutputWidth == 1920 && settings.Encoding.OutputHeight == 1080 ? 1 :
                    settings.Encoding.OutputWidth == 1366 && settings.Encoding.OutputHeight == 768 ? 2 :
                    settings.Encoding.OutputWidth == 1280 && settings.Encoding.OutputHeight == 720 ? 3 :
                    settings.Encoding.OutputWidth == 854 && settings.Encoding.OutputHeight == 480 ? 4 :
                    settings.Encoding.OutputWidth == 0 && settings.Encoding.ResolutionScalePercent == 75 ? 5 :
                    settings.Encoding.OutputWidth == 0 && settings.Encoding.ResolutionScalePercent == 50 ? 6 : 0;
                _downscaleFilter.SelectedIndex = (int)settings.Encoding.DownscaleFilter;
                _frameRate.Value = Clamp(_frameRate, settings.Encoding.FrameRate);
                _fpsPreset.SelectedIndex = settings.Encoding.FrameRate switch
                {
                    30 => 0,
                    120 => 2,
                    144 => 3,
                    240 => 4,
                    _ => 1
                };

                _colorFormat.SelectedIndex = settings.Encoding.ColorFormat == ColorFormat.I420 ? 1 : 0;
                _colorSpace.SelectedIndex = settings.Encoding.ColorSpace == ColorSpace.BT601 ? 1 : 0;
                _colorRange.SelectedIndex = 0; // Limited only (see BuildColorSection)

                _backend.SelectedIndex = (int)settings.Encoding.Backend;
                _codec.SelectedIndex = settings.Encoding.Codec == VideoCodec.Hevc ? 1 : 0;
                _quality.SelectedIndex = (int)settings.Encoding.Quality;
                _bitrate.Value = Clamp(_bitrate, settings.Encoding.BitrateKbps);
                _keyframe.Value = Clamp(_keyframe, settings.Encoding.KeyframeIntervalSeconds);

                _folder.Text = settings.Output.Folder;
                _pattern.Text = settings.Output.FileNamePattern;

                _clipSound.SelectedIndex = (int)settings.Ui.ClipSound;
                _clipSoundVolume.Value = Clamp(_clipSoundVolume, settings.Ui.ClipSoundVolumePercent);

                _audioEnabled.Checked = settings.Audio.Enabled;
                _audioDesktop.Checked = settings.Audio.CaptureSystemAudio;
                _audioDesktopVolume.Value = Clamp(_audioDesktopVolume, settings.Audio.SystemVolumePercent);
                _audioMicrophone.Checked = settings.Audio.CaptureMicrophone;
                _audioMicrophoneVolume.Value = Clamp(_audioMicrophoneVolume, settings.Audio.MicrophoneVolumePercent);
                _audioInClips.Checked = settings.Audio.AudioInClips;
                _audioBitrate.SelectedIndex = settings.Audio.AudioBitrateKbps switch
                {
                    96 => 0,
                    128 => 1,
                    160 => 2,
                    256 => 4,
                    320 => 5,
                    _ => 3
                };
                RefreshAudioDevices();
                UpdateAudioEditorsEnabled();
                UpdateHotkeyButtons();

                _themePreset.SelectedIndex = (settings.Theme.Preset ?? "Obsidian") switch
                {
                    "Ocean" => 1,
                    "Forest" => 2,
                    "Sunset" => 3,
                    "Light" => 4,
                    _ => 0
                };
                _animations.Checked = settings.Ui.AnimationsEnabled;
                _confirmDelete.Checked = settings.Ui.ConfirmOnDelete;
                _showPerformance.Checked = settings.Ui.ShowPerformanceGraph;

                _advancedMode = string.Equals(settings.Ui.SettingsMode, "Advanced", StringComparison.OrdinalIgnoreCase);
                UpdateModeButtons();

                _themeBackground.Text = settings.Theme.Background ?? string.Empty;
                _themeSurface.Text = settings.Theme.Surface ?? string.Empty;
                _themeBorder.Text = settings.Theme.Border ?? string.Empty;
                _themeText.Text = settings.Theme.Text ?? string.Empty;
                _themeAccent.Text = settings.Theme.Accent ?? string.Empty;
            }
            finally
            {
                _loading = false;
            }
            ApplySettingsMode();
            UpdateEstimate();
        }

        private void UpdateEstimate()
        {
            if (_estimate == null) return;
            int width = _studio.CaptureWidth > 0 ? _studio.CaptureWidth : 1920;
            int height = _studio.CaptureHeight > 0 ? _studio.CaptureHeight : 1080;
            int fps = _settings.Current.Capture.TargetFrameRate > 0
                ? _settings.Current.Capture.TargetFrameRate
                : _settings.Current.Encoding.FrameRate;
            long budget = (long)_memoryBudget.Value * 1024 * 1024;
            double seconds = ReplayBuffer.EstimateSeconds(width, height, fps, budget);
            _estimate.Text = "About " + seconds.ToString("0") + " s at " + width + " × " + height + " and " + fps + " fps";
            if (_baseResolution != null)
            {
                _baseResolution.Text = width + " × " + height +
                    (_studio.CaptureWidth > 0 ? " (armed capture)" : " (example until capture starts)");
            }
        }

        private static decimal Clamp(DarkNumber control, decimal value)
        {
            return Math.Max(control.Minimum, Math.Min(control.Maximum, value));
        }

        private static DarkNumber Number(int min, int max, int value, int step = 1, int width = 110)
        {
            var number = new DarkNumber
            {
                Minimum = min,
                Maximum = max,
                Increment = step,
                Width = width,
                Height = 30
            };
            number.Value = Math.Max(min, Math.Min(max, value));
            return number;
        }

        private static DarkSelect DropDown(int width, params string[] items)
        {
            var combo = new DarkSelect { Width = width, Height = 32 };
            combo.Items.AddRange(items);
            combo.SelectedIndex = 0;
            return combo;
        }

        private static TextBox TextField(int width)
        {
            return new TextBox
            {
                Width = width,
                Height = 26,
                BackColor = Theme.Theme.SurfaceAlt,
                ForeColor = Theme.Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.Theme.Body(9f)
            };
        }

        private static void OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            }
            catch
            {
                // Nothing useful to add here; the path is shown in the row.
            }
        }
    }
}
