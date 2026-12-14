using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.Capture;
using Clipard.Capture.Interop;
using Clipard.Core.Models;
using Clipard.Core.Services;

namespace Clipard.App.Pages
{
    /// <summary>
    /// The capture dashboard: choose what to capture, arm it, save an instant
    /// clip or start a recording, and watch live performance.
    /// </summary>
    public sealed class HomePage : PageBase
    {
        private StudioController _studio;

        private DarkSelect _sourceKind;
        private DarkSelect _target;
        private FlatButton _refresh;
        private FlatButton _arm;
        private FlatButton _save;
        private FlatButton _record;
        private Pill _status;
        private Pill _hotkey;
        private Label _targetInfo;
        private Label _notice;

        private MetricTile _fpsTile;
        private MetricTile _latencyTile;
        private MetricTile _bufferTile;
        private MetricTile _memoryTile;
        private Sparkline _graph;
        private CardPanel _performanceCard;
        private Label _planLabel;
        private Label _planNote;
        private Panel _recentList;

        private bool _updatingLists;

        public HomePage(StudioController studio)
        {
            _studio = studio ?? throw new ArgumentNullException(nameof(studio));

            var header = new Panel { Height = 64, Dock = DockStyle.Fill, BackColor = Theme.Theme.Background };
            var title = Heading("Capture");
            title.Location = new Point(0, 0);
            var subtitle = Label("Arm a window or display, then keep it running. Clips come from the last seconds.",
                9f, Theme.Theme.TextMuted);
            subtitle.Location = new Point(2, 38);
            _status = new Pill { Text = "IDLE", Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _status.SetColors(Theme.Theme.SurfaceAlt, Theme.Theme.TextMuted);
            _status.Location = new Point(header.Width - _status.Width - 40, 8);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);
            header.Controls.Add(_status);
            header.Resize += (sender, args) => _status.Location = new Point(Math.Max(0, header.Width - _status.Width - 40), 8);
            Add(header, 10);

            Add(BuildTargetCard());
            Add(BuildActionCard());
            Add(BuildMetrics());
            Add(BuildPerformanceCard());
            Add(BuildEncoderCard());
            Add(BuildRecentCard());

            Load += (sender, args) => RefreshTargets();
            _studio.StateChanged += (sender, args) => Post(RefreshState);
            _studio.ClipSaved += (sender, args) => Post(RefreshRecent);
        }

        private void Post(Action action)
        {
            if (IsHandleCreated && InvokeRequired) BeginInvoke(action);
            else action();
        }

        private Control BuildTargetCard()
        {
            var card = new CardPanel { Height = 132, Padding = new Padding(20) };

            var heading = Label("CAPTURE TARGET", 8f, Theme.Theme.TextMuted, FontStyle.Bold);
            heading.Location = new Point(20, 16);

            _sourceKind = new DarkSelect { Width = 130, Height = 32, Location = new Point(20, 44) };
            _sourceKind.Items.Add("Window");
            _sourceKind.Items.Add("Display");
            _sourceKind.SelectedIndex = _studio.Settings.Capture.SourceKind == CaptureSourceKind.Monitor ? 1 : 0;
            _sourceKind.SelectedIndexChanged += (sender, args) => RefreshTargets();

            _target = new DarkSelect { Width = 470, Height = 32, Location = new Point(158, 44) };

            _refresh = Button("Refresh", FlatButtonStyle.Ghost, 92);
            _refresh.Height = 32;
            _refresh.Location = new Point(636, 42);
            _refresh.Click += (sender, args) => RefreshTargets();

            _arm = Button("Start capture", FlatButtonStyle.Primary, 148);
            _arm.Height = 32;
            _arm.Location = new Point(736, 42);
            _arm.Click += (sender, args) => ToggleCapture();

            _targetInfo = Label("No target selected.", 8.5f, Theme.Theme.TextFaint);
            _targetInfo.Location = new Point(20, 88);

            card.Controls.Add(heading);
            card.Controls.Add(_sourceKind);
            card.Controls.Add(_target);
            card.Controls.Add(_refresh);
            card.Controls.Add(_arm);
            card.Controls.Add(_targetInfo);

            card.Resize += (sender, args) =>
            {
                _arm.Location = new Point(card.Width - _arm.Width - 20, 42);
                _refresh.Location = new Point(_arm.Left - _refresh.Width - 8, 42);
                _target.Width = Math.Max(160, _refresh.Left - _target.Left - 8);
            };
            return card;
        }

        private Control BuildActionCard()
        {
            var card = new GradientCard { Height = 205, Padding = new Padding(24) };

            var tag = new Pill { Text = "INSTANT REPLAY", Location = new Point(24, 22) };
            tag.SetColors(Color.FromArgb(55, 255, 255, 255), Color.White);

            var title = Label("Save the last few seconds", 17f, Color.White, FontStyle.Bold);
            title.Font = Theme.Theme.Heading(17f);
            title.Location = new Point(24, 56);
            // On the gradient card there is no solid surface colour to inherit,
            // so these labels must be transparent or they show a dark box.
            title.BackColor = Color.Transparent;

            var body = Label("The replay buffer keeps recent gameplay in memory, so a clip is ready before you are.",
                9f, Color.FromArgb(224, 228, 255));
            body.Location = new Point(26, 87);
            body.BackColor = Color.Transparent;

            _save = Button("Save instant clip", FlatButtonStyle.OnGradient, 178);
            _save.Height = 42;
            _save.Location = new Point(24, 112);
            _save.Click += async (sender, args) => await SaveClipAsync();

            _record = Button("Record", FlatButtonStyle.GhostLight, 120);
            _record.Height = 42;
            _record.Location = new Point(210, 112);
            _record.Click += async (sender, args) => await ToggleRecordingAsync();

            _hotkey = new Pill { Text = "CTRL + ALT + C", Location = new Point(0, 0) };
            _hotkey.Text = Hotkeys.FormatSpaced(_studio.Settings.Ui.ClipHotkeyModifiers, _studio.Settings.Ui.ClipHotkeyKey);
            _hotkey.SetColors(Color.FromArgb(50, 255, 255, 255), Color.White);

            _notice = Label(string.Empty, 8.5f, Color.FromArgb(140, 255, 225));
            _notice.BackColor = Color.Transparent;
            _notice.Location = new Point(26, 170);
            _notice.MaximumSize = new Size(520, 0);
            _notice.Visible = false;

            card.Controls.Add(tag);
            card.Controls.Add(title);
            card.Controls.Add(body);
            card.Controls.Add(_save);
            card.Controls.Add(_record);
            card.Controls.Add(_hotkey);
            card.Controls.Add(_notice);

            card.Resize += (sender, args) =>
            {
                _hotkey.Location = new Point(card.Width - _hotkey.Width - 24, 24);
                _notice.Location = new Point(26, 170);
            };
            return card;
        }

        private Control BuildMetrics()
        {
            var grid = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 1,
                Dock = DockStyle.Fill,
                Height = 92,
                BackColor = Theme.Theme.Background,
                Margin = new Padding(0)
            };
            for (int i = 0; i < 4; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            _fpsTile = new MetricTile("Capture rate") { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0), ValueColor = Theme.Theme.Teal };
            _latencyTile = new MetricTile("Frame cost") { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 6, 0) };
            _bufferTile = new MetricTile("Replay buffer") { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 6, 0), ValueColor = Theme.Theme.Accent };
            _memoryTile = new MetricTile("Process memory") { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 0, 0) };

            grid.Controls.Add(_fpsTile, 0, 0);
            grid.Controls.Add(_latencyTile, 1, 0);
            grid.Controls.Add(_bufferTile, 2, 0);
            grid.Controls.Add(_memoryTile, 3, 0);

            return grid;
        }

        private Control BuildPerformanceCard()
        {
            var card = new CardPanel { Height = 220, Padding = new Padding(20) };

            var title = Label("Performance", 11f, Theme.Theme.Text, FontStyle.Bold);
            title.Font = Theme.Theme.Title(11f);
            title.Location = new Point(20, 16);
            var hint = Label("Captured frames per second, sampled live", 8.5f, Theme.Theme.TextMuted);
            hint.Location = new Point(20, 38);

            _graph = new Sparkline
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                LineColor = Theme.Theme.Teal,
                FillColor = Theme.Theme.WithAlpha(Theme.Theme.Teal, 38),
                Maximum = 120,
                Unit = "fps"
            };

            var graphHost = new Panel
            {
                Location = new Point(20, 66),
                Height = 130,
                BackColor = Theme.Theme.Surface
            };
            graphHost.Controls.Add(_graph);

            card.Controls.Add(title);
            card.Controls.Add(hint);
            card.Controls.Add(graphHost);
            card.Resize += (sender, args) => graphHost.Width = card.Width - 40;
            _performanceCard = card;
            return card;
        }

        private Control BuildEncoderCard()
        {
            var card = new CardPanel { Height = 112, Padding = new Padding(20) };

            var title = Label("ENCODER", 8f, Theme.Theme.TextMuted, FontStyle.Bold);
            title.Location = new Point(20, 16);

            _planLabel = Label("Detecting…", 13f, Theme.Theme.Text, FontStyle.Bold);
            _planLabel.Font = Theme.Theme.Title(12f);
            _planLabel.Location = new Point(20, 40);

            _planNote = Label(string.Empty, 8.5f, Theme.Theme.TextMuted);
            _planNote.Location = new Point(20, 70);
            // Two wrapped lines, then an ellipsis. A fixed MaximumSize of 900
            // let the note run past the card and the visible window, so the
            // sentence was cut off mid-word at the right edge.
            _planNote.AutoSize = false;
            _planNote.AutoEllipsis = true;
            _planNote.Height = 34;
            _planNote.Width = 520;
            card.Controls.Add(title);
            card.Controls.Add(_planLabel);
            card.Controls.Add(_planNote);
            card.Resize += (sender, args) => _planNote.Width = Math.Max(160, card.Width - 50);
            return card;
        }

        private Control BuildRecentCard()
        {
            var card = new CardPanel { Height = 190, Padding = new Padding(20) };

            var title = Label("Recent clips", 11f, Theme.Theme.Text, FontStyle.Bold);
            title.Font = Theme.Theme.Title(11f);
            title.Location = new Point(20, 16);

            var open = Button("Open folder", FlatButtonStyle.Ghost, 108);
            open.Height = 28;
            open.Location = new Point(card.Width - 128, 14);
            open.Click += (sender, args) => _studio.OpenOutputFolder();

            _recentList = new Panel { Location = new Point(20, 52), BackColor = Theme.Theme.Surface };
            card.Controls.Add(title);
            card.Controls.Add(open);
            card.Controls.Add(_recentList);
            card.Resize += (sender, args) =>
            {
                open.Location = new Point(card.Width - open.Width - 20, 14);
                _recentList.Width = card.Width - 40;
                _recentList.Height = card.Height - 68;
            };
            return card;
        }

        private void RefreshTargets()
        {
            if (_updatingLists) return;
            _updatingLists = true;
            try
            {
                var kind = _sourceKind.SelectedIndex == 1 ? CaptureSourceKind.Monitor : CaptureSourceKind.Window;
                var previous = (_target.SelectedItem as CaptureTargetInfo)?.Id ??
                               _studio.Settings.Capture.SourceId;

                _target.Items.Clear();
                foreach (var target in CaptureTargetEnumerator.GetTargets(kind))
                {
                    _target.Items.Add(target);
                }

                if (_target.Items.Count > 0)
                {
                    int index = 0;
                    if (!string.IsNullOrEmpty(previous))
                    {
                        for (int i = 0; i < _target.Items.Count; i++)
                        {
                            if (((CaptureTargetInfo)_target.Items[i]).Id == previous) { index = i; break; }
                        }
                    }
                    _target.SelectedIndex = index;
                }
                else
                {
                    _targetInfo.Text = kind == CaptureSourceKind.Monitor
                        ? "No displays were found."
                        : "No capturable windows were found. Open a game or app first.";
                }
            }
            finally
            {
                _updatingLists = false;
            }
            UpdateTargetInfo();
        }

        private void UpdateTargetInfo()
        {
            if (_target.SelectedItem is CaptureTargetInfo info)
            {
                _targetInfo.Text = info.Subtitle;
            }
        }

        private async void ToggleCapture()
        {
            if (_arm.Busy) return;
            if (_studio.IsCapturing)
            {
                _studio.StopCapture();
                return;
            }

            if (!(_target.SelectedItem is CaptureTargetInfo info))
            {
                ShowNotice("Pick a window or display first.", true);
                return;
            }

            _studio.RememberTarget(info);
            _arm.Text = "Starting…";
            _arm.Busy = true;
            try
            {
                _studio.StartCapture(info);
                await Task.Delay(150);
            }
            finally
            {
                _arm.Busy = false;
                RefreshState();
            }
        }

        private async Task SaveClipAsync()
        {
            if (_save.Busy) return;
            _save.Busy = true;
            try
            {
                var plan = _studio.CurrentPlan;
                var clip = await _studio.SaveClipAsync();
                if (clip != null)
                {
                    ShowNotice("Saved " + clip.FileName + " · " + clip.DurationText + " · " + clip.SizeText + " · " + plan.Summary, false);
                }
            }
            finally
            {
                _save.Busy = false;
                RefreshState();
            }
        }

        private async Task ToggleRecordingAsync()
        {
            if (_record.Busy) return;
            if (_studio.IsRecording)
            {
                _record.Busy = true;
                try
                {
                    var clip = await _studio.StopRecordingAsync();
                    if (clip != null) ShowNotice("Recording saved · " + clip.DurationText, false);
                }
                finally
                {
                    _record.Busy = false;
                    RefreshState();
                }
            }
            else
            {
                _studio.StartRecording();
                RefreshState();
            }
        }

        public void ShowNotice(string message, bool isError)
        {
            _notice.Text = message;
            _notice.ForeColor = isError ? Color.FromArgb(255, 176, 176) : Color.FromArgb(140, 255, 225);
            _notice.Visible = !string.IsNullOrEmpty(message);
        }

        public void RefreshState()
        {
            if (_performanceCard != null)
            {
                _performanceCard.Visible = _studio.Settings.Ui.ShowPerformanceGraph;
            }
            _hotkey.Text = Hotkeys.FormatSpaced(_studio.Settings.Ui.ClipHotkeyModifiers, _studio.Settings.Ui.ClipHotkeyKey);
            bool capturing = _studio.IsCapturing;
            bool recording = _studio.IsRecording;

            _arm.Text = capturing ? "Stop capture" : "Start capture";
            _arm.Style = capturing ? FlatButtonStyle.Ghost : FlatButtonStyle.Primary;
            _save.Enabled = capturing && !_studio.IsExporting;
            _record.Text = recording ? "Stop" : "Record";
            _record.Style = recording ? FlatButtonStyle.Danger : FlatButtonStyle.GhostLight;
            _record.Enabled = capturing || recording;

            if (recording)
            {
                _status.Text = "RECORDING";
                _status.SetColors(Theme.Theme.RedDim, Theme.Theme.Red);
            }
            else if (capturing)
            {
                _status.Text = "ARMED";
                _status.SetColors(Theme.Theme.TealDim, Theme.Theme.Teal);
            }
            else
            {
                _status.Text = "IDLE";
                _status.SetColors(Theme.Theme.SurfaceAlt, Theme.Theme.TextMuted);
            }

            if (_status.Parent != null)
            {
                _status.Location = new Point(Math.Max(0, _status.Parent.Width - _status.Width - 40), 8);
            }

            if (_studio.Target != null)
            {
                _targetInfo.Text = _studio.Target.Title + " · " +
                                   _studio.CaptureWidth + " × " + _studio.CaptureHeight;
            }

            var plan = _studio.CurrentPlan;
            _planLabel.Text = "Planned: " + plan.Summary;
            string outputLine = "Output: " + _studio.OutputSummary + ". ";
            _planNote.Text = outputLine + (string.IsNullOrEmpty(plan.Note)
                ? "This is the encoder your next clip will use. If it cannot be used, Clipard falls back and says so here."
                : plan.Note);

            RefreshRecent();
        }

        public void UpdateMetrics(PerformanceSnapshot snapshot)
        {
            string fpsDetail = snapshot.DroppedFrames > 0
                ? snapshot.DroppedFrames + " dropped"
                : snapshot.TargetFps > 0 ? "target " + snapshot.TargetFps + " fps" : "source rate";
            _fpsTile.SetValue(snapshot.CaptureFps.ToString("0"), fpsDetail);
            if (snapshot.TargetFps > 0)
            {
                _graph.Maximum = Math.Max(120, snapshot.TargetFps * 1.25);
            }
            _latencyTile.SetValue(snapshot.AverageFrameLatencyMs.ToString("0.0") + " ms", "per frame");
            _bufferTile.SetValue(snapshot.BufferSeconds.ToString("0") + " s", snapshot.BufferMemoryMb.ToString("0") + " MB held");
            _memoryTile.SetValue(snapshot.ProcessMemoryMb.ToString("0") + " MB", snapshot.EncodeFps > 0 ? snapshot.EncodeFps.ToString("0") + " enc fps" : "working set");
            _graph.Push(snapshot.CaptureFps);
        }

        private void RefreshRecent()
        {
            if (_recentList == null) return;

            _recentList.SuspendLayout();
            foreach (Control control in _recentList.Controls.Cast<Control>().ToList())
            {
                control.Dispose();
            }

            try
            {
                var clips = _studio.Library.List(3);
                if (clips.Count == 0)
                {
                    _recentList.Controls.Add(Label("No clips yet. Your saved clips will appear here.",
                        9f, Theme.Theme.TextFaint));
                }
                else
                {
                    int top = 8;
                    foreach (var clip in clips)
                    {
                        var name = Label(clip.FileName, 9.5f, Theme.Theme.Text);
                        name.Location = new Point(10, top);
                        name.MaximumSize = new Size(_recentList.Width - 240, 0);

                        var meta = Label(clip.DurationText + "  ·  " + clip.SizeText + "  ·  " + clip.CreatedAt.ToString("MMM d, HH:mm"),
                            8.5f, Theme.Theme.TextMuted);
                        meta.Location = new Point(10, top + 20);

                        _recentList.Controls.Add(name);
                        _recentList.Controls.Add(meta);
                        top += 42;
                    }
                }
            }
            catch
            {
                // The library is best-effort; the main window stays usable.
            }
            _recentList.ResumeLayout();
        }
    }
}
