using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.App.Pages;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using Clipard.Core.Services;

namespace Clipard.App
{
    public sealed class MainForm : Form
    {
        private const int HotkeyClip = 1;
        private const int HotkeyRecord = 2;
        private const int WmHotkey = 0x0312;
        private const int ModAlt = 0x0001;
        private const int ModControl = 0x0002;
        private const int ModNoRepeat = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, int modifiers, int key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // Lets a minimized/tray window hand its unused pages back to Windows,
        // so the visible app costs almost nothing while it is out of sight.
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, int minimumWorkingSetSize, int maximumWorkingSetSize);

        private readonly SettingsService _settings;
        private readonly StudioController _studio;
        private readonly Panel _content;
        private readonly Dictionary<AppPage, Control> _pages = new Dictionary<AppPage, Control>();
        private readonly Dictionary<AppPage, NavButton> _navigation = new Dictionary<AppPage, NavButton>();
        private readonly HomePage _home;
        private readonly LibraryPage _library;
        private readonly Label _footerStatus;
        private readonly Label _footerDetail;
        private readonly UpdateService _updateService = new UpdateService();
        private FlatButton _updateButton;
        private bool _updating;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private AppPage _currentPage;
        private bool _clipHotkey;
        private bool _recordHotkey;
        private int _registeredClipModifiers = -1;
        private int _registeredClipKey = -1;
        private int _registeredRecordModifiers = -1;
        private int _registeredRecordKey = -1;
        private EventHandler _settingsChangedHandler;
        private bool _inTray;
        private bool _uiDirty;
        private bool _exiting;
        private bool _trayHintShown;
        private NotifyIcon _tray;
        private ToolStripMenuItem _trayCaptureItem;
        private ToolStripMenuItem _trayRecordItem;
        private ToolStripMenuItem _trayClipItem;

        public MainForm(SettingsService settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));

            // Custom theme colors from settings, if any.
            Theme.Theme.Apply(_settings.Current.Theme);
            Theme.Theme.AnimationsEnabled = _settings.Current.Ui.AnimationsEnabled;

            // Ensure events from the capture threads come back to this UI thread.
            if (SynchronizationContext.Current == null)
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            }

            _studio = new StudioController(_settings);

            Text = "Clipard";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1080, 700);
            Size = new Size(1280, 840);
            BackColor = Theme.Theme.Background;
            ForeColor = Theme.Theme.Text;
            Font = Theme.Theme.Body(9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            KeyPreview = true;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception error)
            {
                Log.Debug("Application icon was not available: " + error.Message);
            }

            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 232,
                BackColor = Theme.Theme.Sidebar,
                Padding = new Padding(16, 22, 16, 16)
            };

            var logo = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Theme.Sidebar };
            var logoMark = new Panel
            {
                Size = new Size(32, 32),
                Location = new Point(0, 2),
                BackColor = Theme.Theme.Sidebar
            };
            logoMark.Paint += (sender, args) =>
            {
                Theme.Theme.Prepare(args.Graphics);
                var bounds = new Rectangle(0, 0, logoMark.Width - 1, logoMark.Height - 1);
                using (var path = Theme.Theme.RoundedRect(bounds, 8))
                using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(bounds,
                    Theme.Theme.Accent, Color.FromArgb(59, 101, 246), System.Drawing.Drawing2D.LinearGradientMode.ForwardDiagonal))
                {
                    args.Graphics.FillPath(brush, path);
                }
                TextRenderer.DrawText(args.Graphics, "C", Theme.Theme.Heading(13f),
                    logoMark.ClientRectangle, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            var logoText = new Label
            {
                Text = "CLIPARD",
                AutoSize = true,
                Font = Theme.Theme.Heading(15f),
                ForeColor = Theme.Theme.Text,
                BackColor = Theme.Theme.Sidebar,
                Location = new Point(40, 2)
            };
            var logoSub = new Label
            {
                Text = "GAME CLIPPING",
                AutoSize = true,
                Font = Theme.Theme.Body(7.5f, FontStyle.Bold),
                ForeColor = Theme.Theme.TextFaint,
                BackColor = Theme.Theme.Sidebar,
                Location = new Point(41, 27)
            };
            logo.Controls.Add(logoMark);
            logo.Controls.Add(logoText);
            logo.Controls.Add(logoSub);

            var navHost = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = Theme.Theme.Sidebar,
                Margin = new Padding(0)
            };
            AddNav(navHost, AppPage.Home, "Home", "⌂");
            AddNav(navHost, AppPage.Library, "Library", "▤");
            AddNav(navHost, AppPage.Settings, "Settings", "⚙");
            AddNav(navHost, AppPage.About, "About", "ⓘ");

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 124, BackColor = Theme.Theme.Sidebar };
            _footerDetail = new Label
            {
                Text = "v" + Core.AppInfo.Version,
                AutoSize = true,
                Font = Theme.Theme.Body(8f),
                ForeColor = Theme.Theme.TextFaint,
                BackColor = Theme.Theme.Sidebar,
                Location = new Point(2, 54)
            };
            _footerStatus = new Label
            {
                Text = "Ready",
                AutoSize = true,
                Font = Theme.Theme.Body(8.5f, FontStyle.Bold),
                ForeColor = Theme.Theme.Teal,
                BackColor = Theme.Theme.Sidebar,
                Location = new Point(2, 30)
            };
            var footerCaption = new Label
            {
                Text = "STATUS",
                AutoSize = true,
                Font = Theme.Theme.Body(7f, FontStyle.Bold),
                ForeColor = Theme.Theme.TextFaint,
                BackColor = Theme.Theme.Sidebar,
                Location = new Point(2, 12)
            };
            _updateButton = new FlatButton
            {
                Text = "Update available",
                Style = FlatButtonStyle.Primary,
                Width = 196,
                Height = 32,
                Location = new Point(2, 82),
                Visible = false
            };
            _updateButton.Click += (sender, args) => { _ = RunUpdateFromFooterAsync(); };

            footer.Controls.Add(footerCaption);
            footer.Controls.Add(_footerStatus);
            footer.Controls.Add(_footerDetail);
            footer.Controls.Add(_updateButton);

            sidebar.Controls.Add(footer);
            sidebar.Controls.Add(navHost);
            sidebar.Controls.Add(logo);

            _content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Theme.Background,
                Padding = new Padding(26, 20, 22, 16)
            };

            Controls.Add(_content);
            Controls.Add(sidebar);

            _home = new HomePage(_studio);
            _library = new LibraryPage(_studio);
            var settingsPage = new SettingsPage(_settings, _studio);
            var aboutPage = new AboutPage(_studio);

            _pages[AppPage.Home] = _home;
            _pages[AppPage.Library] = _library;
            _pages[AppPage.Settings] = settingsPage;
            _pages[AppPage.About] = aboutPage;

            foreach (var page in _pages.Values)
            {
                page.Dock = DockStyle.Fill;
                page.Visible = false;
                _content.Controls.Add(page);
            }

            _studio.StateChanged += (sender, args) => OnUi(RefreshStudioState);
            _studio.Error += (sender, args) => OnUi(() =>
            {
                _home.ShowNotice(args.Message, true);
                SetFooter("Needs attention", Theme.Theme.Red, args.Message);
            });
            _studio.ClipSaved += (sender, args) => OnUi(() =>
            {
                _library.RefreshList();
                _home.RefreshState();
                SetFooter("Clip saved", Theme.Theme.Teal, args.FileName + " · " + args.DurationText);
            });
            _studio.ExportProgress += (sender, args) => OnUi(() =>
            {
                SetFooter("Saving clip", Theme.Theme.Accent, (args * 100).ToString("0") + "%");
            });

            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (sender, args) =>
            {
                // Hidden or minimized: the timer is stopped entirely (see
                // HideToTray/Resize), and this guard is the belt-and-braces
                // for the in-between states.
                if (_inTray || !Visible || WindowState == FormWindowState.Minimized) return;
                if (_currentPage == AppPage.Home && _studio.IsCapturing)
                {
                    _home.UpdateMetrics(_studio.GetSnapshot());
                }
            };
            _timer.Start();

            // Gentle fade-in on first show (skipped when animations are off).
            // Restoring from the tray always lands at full opacity.
            _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _fadeTimer.Tick += (sender, args) =>
            {
                Opacity = Math.Min(1.0, Opacity + 0.08);
                if (Opacity >= 1.0) _fadeTimer.Stop();
            };
            if (_settings.Current.Ui.AnimationsEnabled)
            {
                Opacity = 0;
                _fadeTimer.Start();
            }

            _settingsChangedHandler = (sender, args) =>
            {
                ReregisterHotkeys();
                ApplyThemeIfChanged();
                Theme.Theme.AnimationsEnabled = _settings.Current.Ui.AnimationsEnabled;
            };
            _settings.SettingsChanged += _settingsChangedHandler;

            BuildTray();
            Resize += (sender, args) =>
            {
                if (WindowState == FormWindowState.Minimized && _settings.Current.Ui.RunInBackground)
                {
                    HideToTray();
                }
                else if (WindowState == FormWindowState.Minimized)
                {
                    _timer.Stop();
                }
                else if (!_inTray)
                {
                    _timer.Start();
                    if (_uiDirty) { _uiDirty = false; RefreshStudioState(); }
                }
            };

            Navigate(ParsePage(_settings.Current.Ui.LastPage));
            RefreshStudioState();
            _ = CheckForUpdatesInBackgroundAsync();
        }

        private void BuildTray()
        {
            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Open Clipard");
            openItem.Click += (sender, args) => ShowFromTray();

            _trayCaptureItem = new ToolStripMenuItem("Start capture…");
            _trayCaptureItem.Click += (sender, args) =>
            {
                if (_studio.IsCapturing)
                {
                    _studio.StopCapture();
                }
                else
                {
                    ShowFromTray();
                    Navigate(AppPage.Home);
                    _home.ShowNotice("Pick a window or display, then press Start capture.", false);
                }
            };

            _trayClipItem = new ToolStripMenuItem("Save instant clip");
            _trayClipItem.Click += (sender, args) => { _ = _studio.SaveClipAsync(); };

            _trayRecordItem = new ToolStripMenuItem("Record");
            _trayRecordItem.Click += (sender, args) => { _ = RecordFromHotkeyAsync(); };

            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += (sender, args) => ExitApp();

            menu.Items.AddRange(new ToolStripItem[]
            {
                openItem,
                new ToolStripSeparator(),
                _trayCaptureItem,
                _trayClipItem,
                _trayRecordItem,
                new ToolStripSeparator(),
                exitItem
            });

            _tray = new NotifyIcon
            {
                Text = "Clipard",
                ContextMenuStrip = menu,
                Visible = true
            };
            try
            {
                var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) _tray.Icon = icon;
            }
            catch (Exception error)
            {
                Log.Debug("Tray icon was not available: " + error.Message);
            }
            _tray.DoubleClick += (sender, args) => ShowFromTray();
            UpdateTray();
        }

        private void UpdateTray()
        {
            if (_tray == null) return;
            string state;
            if (_studio.IsRecording) state = "Recording";
            else if (_studio.IsExporting) state = "Saving clip";
            else if (_studio.IsCapturing) state = "Armed" + (_studio.Target != null ? ": " + _studio.Target.Title : string.Empty);
            else state = "Ready";
            var text = "Clipard - " + state;
            _tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            _trayCaptureItem.Text = _studio.IsCapturing ? "Stop capture" : "Start capture…";
            _trayClipItem.Enabled = _studio.IsCapturing && !_studio.IsExporting;
            _trayRecordItem.Text = _studio.IsRecording ? "Stop recording" : "Record";
            _trayRecordItem.Enabled = _studio.IsCapturing || _studio.IsRecording;
        }

        private void HideToTray()
        {
            DarkSelect.ClosePopupsIn(this);
            _inTray = true;
            _timer.Stop();
            Hide();
            ShowInTaskbar = false;
            if (_tray != null) _tray.Visible = true;
            TrimWorkingSet();
            if (!_trayHintShown && _studio.IsCapturing && _tray != null)
            {
                _trayHintShown = true;
                try
                {
                    _tray.ShowBalloonTip(3000, "Clipard is running in the tray",
                        "Capture keeps running. " + _studio.HotkeyText + " saves an instant clip, " + _studio.RecordHotkeyText + " records.", ToolTipIcon.Info);
                }
                catch { }
            }
        }

        private void ShowFromTray()
        {
            _inTray = false;
            if (_fadeTimer != null) _fadeTimer.Stop();
            Opacity = 1.0;
            Show();
            ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            _timer.Start();
            if (_uiDirty)
            {
                _uiDirty = false;
                RefreshStudioState();
                _library.RefreshList();
            }
        }

        /// <summary>
        /// Hands spare memory back to Windows and collects garbage, so a
        /// window sitting in the tray costs almost nothing. Capture and
        /// encoding keep running; only the visible UI goes quiet.
        /// </summary>
        private static void TrimWorkingSet()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
            }
            catch (Exception error)
            {
                Log.Debug("Working set trim was not available: " + error.Message);
            }
        }

        private void ExitApp()
        {
            _exiting = true;
            if (_tray != null) _tray.Visible = false;
            Close();
        }

        private void AddNav(FlowLayoutPanel host, AppPage page, string text, string glyph)
        {
            var button = new NavButton(text, glyph)
            {
                Width = 200,
                Margin = new Padding(0, 0, 0, 4)
            };
            button.Click += (sender, args) => Navigate(page);
            host.Controls.Add(button);
            _navigation[page] = button;
        }

        private static AppPage ParsePage(string value)
        {
            return Enum.TryParse(value, true, out AppPage page) ? page : AppPage.Home;
        }

        private void Navigate(AppPage page)
        {
            DarkSelect.ClosePopupsIn(this);
            if (!_pages.ContainsKey(page)) page = AppPage.Home;
            _currentPage = page;

            foreach (var pair in _navigation) pair.Value.Active = pair.Key == page;
            foreach (var pair in _pages) pair.Value.Visible = pair.Key == page;

            if (page == AppPage.Library)
            {
                _library.RefreshList();
            }
            else if (page == AppPage.Home)
            {
                _home.RefreshState();
            }

            var settings = _settings.Current;
            settings.Ui.LastPage = page.ToString();
            try { _settings.Save(settings); }
            catch (Exception error) { Log.Debug("Could not persist the last page: " + error.Message); }
        }

        private void RefreshStudioState()
        {
            if (_inTray)
            {
                // Out of sight: remember to refresh once when reopened, but
                // still keep the tray label truthful.
                _uiDirty = true;
                UpdateTray();
                return;
            }
            _home.RefreshState();

            if (_studio.IsRecording)
            {
                SetFooter("Recording", Theme.Theme.Red, "Frames are being written to disk");
            }
            else if (_studio.IsExporting)
            {
                SetFooter("Saving clip", Theme.Theme.Accent, "Encoding the replay buffer");
            }
            else if (_studio.IsCapturing)
            {
                SetFooter("Armed", Theme.Theme.Teal, _studio.Target?.Title ?? "Capturing");
            }
            else
            {
                SetFooter("Ready", Theme.Theme.TextMuted, "Choose a target to start");
            }
            UpdateTray();
        }

        private void SetFooter(string status, Color color, string detail)
        {
            _footerStatus.Text = status;
            _footerStatus.ForeColor = color;
            _footerDetail.Text = string.IsNullOrEmpty(detail) ? "v" + Core.AppInfo.Version : detail;
        }

        /// <summary>Closes for real (no tray) so the update helper can replace the files. Used by AboutPage too.</summary>
        public void ExitForUpdate()
        {
            if (_fadeTimer != null) _fadeTimer.Stop();
            _exiting = true;
            Close();
        }

        private async Task CheckForUpdatesInBackgroundAsync()
        {
            try
            {
                await Task.Delay(2000); // let the window settle first; failures stay silent
                string latest = await _updateService.CheckAsync();
                if (latest != null && _updateService.UpdateAvailable)
                {
                    // Not via OnUi: the button must be ready even if the window
                    // was hidden to the tray while the check was running.
                    Action show = () =>
                    {
                        if (_updateButton == null) return;
                        _updateButton.Text = "Update to v" + latest;
                        _updateButton.Visible = true;
                    };
                    if (InvokeRequired) BeginInvoke(show);
                    else show();
                }
            }
            catch (Exception error)
            {
                Log.Debug("Background update check failed: " + error.Message);
            }
        }

        private async Task RunUpdateFromFooterAsync()
        {
            if (_updating) return;
            string latest = _updateService.LatestVersion ?? string.Empty;
            var confirm = MessageBox.Show(this,
                "Clipard v" + latest + " is ready.\n\n" +
                "Clipard will download the update, close, replace its files (the old version is not kept), and reopen.",
                "Clipard update", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (confirm != DialogResult.OK) return;

            _updating = true;
            _updateButton.Enabled = false;
            try
            {
                await _updateService.InstallUpdateAsync(
                    percent => { if (_updateButton != null) _updateButton.Text = "Updating... " + percent + "%"; },
                    ExitForUpdate);
            }
            catch (Exception error)
            {
                _updating = false;
                _updateButton.Enabled = true;
                _updateButton.Text = "Update to v" + latest;
                Log.Warning("Update could not be completed.", error);
                MessageBox.Show(this,
                    "The update could not be completed:\n\n" + error.Message +
                    "\n\nNothing was changed. You can try again, or download the latest version from the About page link.",
                    "Clipard update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnUi(Action action)
        {
            // While hidden in the tray, painting is pointless work: note
            // that a refresh is due and do it in one go on reopen.
            if (_inTray)
            {
                _uiDirty = true;
                return;
            }
            if (IsHandleCreated && InvokeRequired) BeginInvoke(action);
            else action();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
            ReregisterHotkeys();
        }

        /// <summary>
        /// Re-applies the theme palette and remaps colors already baked into
        /// created controls (labels, panels, card fills), so a preset or
        /// custom-color change re-skins the whole window without a restart.
        /// Owner-drawn controls read the palette at paint time and are
        /// covered by the invalidate at the end.
        /// </summary>
        private void ApplyThemeIfChanged()
        {
            var before = Theme.Theme.PaletteSnapshot();
            Theme.Theme.Apply(_settings.Current.Theme);
            var after = Theme.Theme.PaletteSnapshot();

            var map = new Dictionary<Color, Color>();
            for (int i = 0; i < before.Length && i < after.Length; i++)
            {
                if (before[i] != after[i]) map[before[i]] = after[i];
            }
            if (map.Count == 0) return;

            BackColor = Theme.Theme.Background;
            ForeColor = Theme.Theme.Text;
            RemapColors(this, map);
            ApplyDarkTitleBar();
            Invalidate(true);
        }

        private static void RemapColors(Control control, Dictionary<Color, Color> map)
        {
            foreach (Control child in control.Controls)
            {
                Color replacement;
                if (child.BackColor != Color.Transparent && map.TryGetValue(child.BackColor, out replacement))
                {
                    child.BackColor = replacement;
                }
                if (map.TryGetValue(child.ForeColor, out replacement))
                {
                    child.ForeColor = replacement;
                }
                var card = child as CardPanel;
                if (card != null)
                {
                    if (map.TryGetValue(card.FillColor, out replacement)) card.FillColor = replacement;
                    if (map.TryGetValue(card.BorderColor, out replacement)) card.BorderColor = replacement;
                }
                RemapColors(child, map);
            }
        }

        /// <summary>
        /// (Re)registers the global hotkeys from settings. Runs at startup and
        /// whenever settings change, so a new combo works immediately without
        /// restarting. Unchanged combos are left alone.
        /// </summary>
        private void ReregisterHotkeys()
        {
            if (!IsHandleCreated) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(ReregisterHotkeys));
                return;
            }

            var ui = _settings.Current.Ui;
            if (_clipHotkey && ui.ClipHotkeyModifiers == _registeredClipModifiers && ui.ClipHotkeyKey == _registeredClipKey
                && _recordHotkey && ui.RecordHotkeyModifiers == _registeredRecordModifiers && ui.RecordHotkeyKey == _registeredRecordKey)
            {
                return;
            }

            if (_clipHotkey) UnregisterHotKey(Handle, HotkeyClip);
            if (_recordHotkey) UnregisterHotKey(Handle, HotkeyRecord);
            _clipHotkey = false;
            _recordHotkey = false;

            _registeredClipModifiers = ui.ClipHotkeyModifiers;
            _registeredClipKey = ui.ClipHotkeyKey;
            _registeredRecordModifiers = ui.RecordHotkeyModifiers;
            _registeredRecordKey = ui.RecordHotkeyKey;

            _clipHotkey = RegisterHotKey(Handle, HotkeyClip, ui.ClipHotkeyModifiers | ModNoRepeat, ui.ClipHotkeyKey);
            _recordHotkey = RegisterHotKey(Handle, HotkeyRecord, ui.RecordHotkeyModifiers | ModNoRepeat, ui.RecordHotkeyKey);

            if (!_clipHotkey) Log.Warning(_studio.HotkeyText + " is already used by another application.");
            if (!_recordHotkey) Log.Warning(_studio.RecordHotkeyText + " is already used by another application.");
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_clipHotkey) UnregisterHotKey(Handle, HotkeyClip);
            if (_recordHotkey) UnregisterHotKey(Handle, HotkeyRecord);
            base.OnHandleDestroyed(e);
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                int enabled = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
                }

                int caption = ColorTranslator.ToWin32(Theme.Theme.Sidebar);
                DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
                int text = ColorTranslator.ToWin32(Theme.Theme.Text);
                DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
            }
            catch (Exception error)
            {
                Log.Debug("Dark title bar was not available: " + error.Message);
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmHotkey)
            {
                int id = message.WParam.ToInt32();
                if (id == HotkeyClip) _ = ClipFromHotkeyAsync();
                else if (id == HotkeyRecord) _ = RecordFromHotkeyAsync();
            }
            base.WndProc(ref message);
        }

        private async Task ClipFromHotkeyAsync()
        {
            if (!_studio.IsCapturing)
            {
                _home.ShowNotice("Start capture before using the clip hotkey.", true);
                return;
            }
            await _studio.SaveClipAsync();
        }

        private async Task RecordFromHotkeyAsync()
        {
            if (_studio.IsRecording)
            {
                await _studio.StopRecordingAsync();
            }
            else
            {
                _studio.StartRecording();
            }
            RefreshStudioState();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && _settings.Current.Ui.RunInBackground)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            DarkSelect.ClosePopupsIn(this);
            _settings.SettingsChanged -= _settingsChangedHandler;
            if (_fadeTimer != null) { _fadeTimer.Stop(); _fadeTimer.Dispose(); }
            _timer.Stop();
            _timer.Dispose();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            _studio.Dispose();
            base.OnFormClosing(e);
        }
    }
}
