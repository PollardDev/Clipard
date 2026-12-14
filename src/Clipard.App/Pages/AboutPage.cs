using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.Core;
using Clipard.Encoding;

namespace Clipard.App.Pages
{
    /// <summary>Identity, detected encoders, folders and logs.</summary>
    public sealed class AboutPage : PageBase
    {
        private readonly StudioController _studio;

        public AboutPage(StudioController studio)
        {
            _studio = studio ?? throw new ArgumentNullException(nameof(studio));

            var header = new Panel { Height = 64, BackColor = Theme.Theme.Background };
            var title = Heading("About");
            title.Location = new Point(0, 0);
            var subtitle = Label("What Clipard is, what it uses, and where it keeps things.",
                9f, Theme.Theme.TextMuted);
            subtitle.Location = new Point(2, 38);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);
            Add(header, 10);

            Add(BuildIdentityCard());
            Add(BuildEncoderCard());
            Add(BuildFoldersCard());
        }

        private Control BuildIdentityCard()
        {
            var card = new CardPanel { Height = 150, Padding = new Padding(24) };
            var name = Label("Clipard", 24f, Theme.Theme.Text, FontStyle.Bold);
            name.Font = Theme.Theme.Heading(24f);
            name.Location = new Point(24, 20);

            var version = new Pill { Text = "VERSION " + AppInfo.Version, Location = new Point(160, 32) };
            version.SetColors(Theme.Theme.AccentDim, Theme.Theme.Accent);

            var tagline = Label(AppInfo.Tagline, 10.5f, Theme.Theme.TextMuted);
            tagline.Location = new Point(26, 66);

            var detail = Label(
                "Windows desktop clipping for games and apps. Capture uses Windows.Graphics.Capture; " +
                "encoding uses Media Foundation with the GPU's hardware encoder when available, " +
                "and a software encoder otherwise.",
                9f, Theme.Theme.TextFaint);
            detail.Location = new Point(26, 94);
            detail.MaximumSize = new Size(820, 0);

            card.Controls.Add(name);
            card.Controls.Add(version);
            card.Controls.Add(tagline);
            card.Controls.Add(detail);
            return card;
        }

        private Control BuildEncoderCard()
        {
            var card = new CardPanel { Height = 186, Padding = new Padding(20) };
            var title = Label("Detected encoders", 11f, Theme.Theme.Text, FontStyle.Bold);
            title.Font = Theme.Theme.Title(11f);
            title.Location = new Point(20, 16);

            var lines = new Panel { Location = new Point(20, 46), BackColor = Theme.Theme.Surface };
            int top = 2;
            try
            {
                foreach (var capability in EncoderCapabilities.Probe())
                {
                    var name = Label(capability.DisplayName, 9.5f, Theme.Theme.Text);
                    name.Location = new Point(0, top);
                    var detail = Label(
                        (capability.IsHardware ? "Hardware" : "Software") + "  ·  " +
                        (capability.SupportsH264 ? "H.264" : "") +
                        (capability.SupportsH264 && capability.SupportsHevc ? " + " : "") +
                        (capability.SupportsHevc ? "HEVC" : ""),
                        8.5f, Theme.Theme.TextMuted);
                    detail.Location = new Point(0, top + 20);
                    lines.Controls.Add(name);
                    lines.Controls.Add(detail);
                    top += 44;
                }
            }
            catch
            {
                lines.Controls.Add(Label("Encoder detection was not available.", 9f, Theme.Theme.TextFaint));
            }

            var plan = _studio.CurrentPlan;
            var planLabel = Label("Current plan: " + plan.Summary, 8.5f, Theme.Theme.Teal);
            planLabel.Location = new Point(20, 152);

            card.Controls.Add(title);
            card.Controls.Add(lines);
            card.Controls.Add(planLabel);
            card.Resize += (sender, args) =>
            {
                lines.Width = card.Width - 40;
                planLabel.MaximumSize = new Size(card.Width - 40, 0);
            };
            return card;
        }

        private Control BuildFoldersCard()
        {
            var card = new CardPanel { Height = 190, Padding = new Padding(20) };
            var title = Label("Folders", 11f, Theme.Theme.Text, FontStyle.Bold);
            title.Font = Theme.Theme.Title(11f);
            title.Location = new Point(20, 16);

            var settings = PathRow("Settings", AppInfo.DataFolder, 46);
            var logs = PathRow("Logs", AppInfo.LogFolder, 86);
            var clips = PathRow("Clips", _studio.Settings.Output.Folder, 126);

            card.Controls.Add(title);
            card.Controls.Add(settings);
            card.Controls.Add(logs);
            card.Controls.Add(clips);

            var footer = Label("Built in Poland. Coffee optional; pierogi recommended after a long session.",
                8.5f, Theme.Theme.TextFaint);
            footer.Location = new Point(20, 162);
            card.Controls.Add(footer);
            card.Resize += (sender, args) =>
            {
                foreach (var row in new[] { settings, logs, clips })
                {
                    row.Width = card.Width - 40;
                }
            };
            return card;
        }

        private Control PathRow(string name, string path, int top)
        {
            var panel = new Panel { Location = new Point(20, top), Height = 32, BackColor = Theme.Theme.Surface };
            var label = Label(name, 8.5f, Theme.Theme.TextMuted, FontStyle.Bold);
            label.Location = new Point(0, 8);
            var value = Label(path, 9f, Theme.Theme.Text);
            value.Location = new Point(80, 8);
            value.MaximumSize = new Size(560, 0);

            var open = Button("Open", FlatButtonStyle.Subtle, 60);
            open.Height = 26;
            open.Click += (sender, args) =>
            {
                try
                {
                    Directory.CreateDirectory(path);
                    Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                }
                catch
                {
                    // The path is visible even if it cannot be opened.
                }
            };

            panel.Controls.Add(label);
            panel.Controls.Add(value);
            panel.Controls.Add(open);
            panel.Resize += (sender, args) =>
            {
                open.Location = new Point(panel.Width - open.Width - 8, 3);
                value.MaximumSize = new Size(Math.Max(120, open.Left - value.Left - 12), 0);
            };
            return panel;
        }
    }
}
