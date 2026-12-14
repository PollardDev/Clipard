using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.Core.Models;

namespace Clipard.App.Pages
{
    /// <summary>Every clip on disk, with play, reveal and delete actions.</summary>
    public sealed class LibraryPage : PageBase
    {
        private readonly StudioController _studio;
        private readonly CardPanel _listCard;
        private readonly FlowLayoutPanel _list;
        private readonly Label _summary;

        public LibraryPage(StudioController studio)
        {
            _studio = studio ?? throw new ArgumentNullException(nameof(studio));

            var header = new Panel { Height = 64, BackColor = Theme.Theme.Background };
            var title = Heading("Library");
            title.Location = new Point(0, 0);
            _summary = Label("", 9f, Theme.Theme.TextMuted);
            _summary.Location = new Point(2, 38);
            header.Controls.Add(title);
            header.Controls.Add(_summary);
            Add(header, 10);

            var toolbar = new CardPanel { Height = 64, Padding = new Padding(20) };
            var openFolder = Button("Open folder", FlatButtonStyle.Ghost, 120);
            openFolder.Height = 32;
            openFolder.Location = new Point(20, 16);
            openFolder.Click += (sender, args) => _studio.OpenOutputFolder();

            var refresh = Button("Refresh", FlatButtonStyle.Subtle, 96);
            refresh.Height = 32;
            refresh.Location = new Point(148, 16);
            refresh.Click += (sender, args) => RefreshList();

            toolbar.Controls.Add(openFolder);
            toolbar.Controls.Add(refresh);
            Add(toolbar);

            _list = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                BackColor = Theme.Theme.Surface,
                Margin = new Padding(0)
            };

            _listCard = new CardPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(20)
            };
            _listCard.Controls.Add(_list);
            _listCard.Resize += (sender, args) => SyncRowWidths();
            Add(_listCard);

            Load += (sender, args) => RefreshList();
        }

        public void RefreshList()
        {
            var clips = _studio.Library.List(200);

            _list.SuspendLayout();
            foreach (Control control in _list.Controls.Cast<Control>().ToList())
            {
                control.Dispose();
            }

            if (clips.Count == 0)
            {
                _summary.Text = "No clips yet";
                var empty = new Panel { Height = 96, BackColor = Theme.Theme.Surface, Width = 600 };
                var line1 = Label("Nothing here yet.", 11f, Theme.Theme.Text, FontStyle.Bold);
                line1.Location = new Point(4, 24);
                var line2 = Label("Arm capture on the Home page, then save an instant clip or record.",
                    9f, Theme.Theme.TextMuted);
                line2.Location = new Point(4, 50);
                empty.Controls.Add(line1);
                empty.Controls.Add(line2);
                _list.Controls.Add(empty);
            }
            else
            {
                long totalBytes = clips.Sum(c => c.SizeBytes);
                _summary.Text = clips.Count + (clips.Count == 1 ? " clip" : " clips") + "  ·  " +
                                (totalBytes / (1024.0 * 1024.0)).ToString("0") + " MB";

                foreach (var clip in clips)
                {
                    _list.Controls.Add(BuildClipRow(clip));
                }
            }

            _list.ResumeLayout();
            _listCard.Height = Math.Max(120, _list.Height + 40);
            SyncRowWidths();
        }

        private void SyncRowWidths()
        {
            int width = Math.Max(520, _listCard.Width - 40);
            foreach (Control control in _list.Controls)
            {
                control.Width = width;
            }
            _list.Width = width;
        }

        private Control BuildClipRow(ClipInfo clip)
        {
            var row = new Panel { Height = 64, BackColor = Theme.Theme.SurfaceAlt, Margin = new Padding(0, 0, 0, 8) };

            var name = Label(clip.FileName, 9.5f, Theme.Theme.Text, FontStyle.Bold);
            name.Location = new Point(14, 13);
            name.MaximumSize = new Size(520, 20);
            var meta = Label(clip.DurationText + "  ·  " + clip.SizeText + "  ·  " +
                             (clip.Width > 0 ? clip.Width + "×" + clip.Height + "  ·  " : "") +
                             clip.CreatedAt.ToString("MMM d, HH:mm"),
                8.5f, Theme.Theme.TextMuted);
            meta.Location = new Point(14, 36);

            var play = Button("Play", FlatButtonStyle.Subtle, 64);
            play.Height = 28;
            play.Click += (sender, args) => Open(clip.FilePath);

            var folder = Button("Folder", FlatButtonStyle.Ghost, 70);
            folder.Height = 28;
            folder.Click += (sender, args) => Reveal(clip.FilePath);

            var delete = Button("Delete", FlatButtonStyle.Danger, 70);
            delete.Height = 28;
            delete.Click += (sender, args) => Delete(clip);

            row.Controls.Add(name);
            row.Controls.Add(meta);
            row.Controls.Add(play);
            row.Controls.Add(folder);
            row.Controls.Add(delete);

            row.Resize += (sender, args) =>
            {
                delete.Location = new Point(row.Width - delete.Width - 14, 18);
                folder.Location = new Point(delete.Left - folder.Width - 8, 18);
                play.Location = new Point(folder.Left - play.Width - 8, 18);
                name.MaximumSize = new Size(Math.Max(120, play.Left - 28), 20);
            };
            return row;
        }

        private void Delete(ClipInfo clip)
        {
            if (_studio.Settings.Ui.ConfirmOnDelete &&
                MessageBox.Show(FindForm(),
                    "Delete \"" + clip.FileName + "\"? This cannot be undone.",
                    "Clipard",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            _studio.DeleteClip(clip);
            RefreshList();
        }

        private static void Open(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch
            {
                // The file may have been moved by the user; a refresh shows reality.
            }
        }

        private static void Reveal(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "/select,\"" + path + "\"",
                    UseShellExecute = true
                });
            }
            catch
            {
                // Explorer is not essential.
            }
        }
    }
}
