using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ObsClipsCompanion
{
    public class ClipsBrowserForm : Form
    {
        private const int PreviewW = 320;
        private const int PreviewH = 180;

        private readonly CompanionSettings _settings;
        private readonly ListView _listView;
        private readonly PictureBox _previewBox;
        private readonly Label _previewTitle;
        private readonly ComboBox _playerBox;
        private readonly Label _hintLabel;
        private readonly FlowLayoutPanel _watchButtonsPanel;
        private readonly string _mpvPath;
        private readonly string _vlcPath;
        private int _thumbGen = 0;
        private SavedClipLayout _activeLayout;

        private class PlayerOption
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }

        public ClipsBrowserForm(CompanionSettings settings)
        {
            _settings = settings;
            PlayerHelper.EnsureCanvasLayoutLoaded(_settings);

            _mpvPath = PlayerHelper.FindMpvPath();
            _vlcPath = PlayerHelper.FindVlcPath();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            Text = "OBS Clips Companion - Recorded Clips";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(860, 520);
            MinimumSize = new Size(760, 440);
            BackColor = Color.FromArgb(248, 249, 251);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var rightPanel = new Panel
            {
                Dock = DockStyle.Right,
                Width = 352,
                Padding = new Padding(14, 12, 14, 12),
                BackColor = Color.FromArgb(242, 244, 248)
            };

            _previewBox = new PictureBox
            {
                Location = new Point(16, 14),
                Size = new Size(PreviewW, PreviewH),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(20, 22, 28),
                Image = ThumbnailHelper.CreatePlaceholder(PreviewW, PreviewH)
            };
            rightPanel.Controls.Add(_previewBox);

            _previewTitle = new Label
            {
                Location = new Point(16, 200),
                Size = new Size(PreviewW, 22),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 45, 55),
                Text = "Select a clip"
            };
            rightPanel.Controls.Add(_previewTitle);

            rightPanel.Controls.Add(new Label
            {
                Text = "Player:",
                Location = new Point(16, 230),
                AutoSize = true
            });
            _playerBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(70, 226),
                Size = new Size(266, 26)
            };
            if (_mpvPath != null) _playerBox.Items.Add(new PlayerOption { Id = "mpv", Label = "mpv" });
            if (_vlcPath != null) _playerBox.Items.Add(new PlayerOption { Id = "vlc", Label = "VLC" });
            _playerBox.Items.Add(new PlayerOption { Id = "default", Label = "Default Player" });
            _playerBox.SelectedIndex = 0;
            rightPanel.Controls.Add(_playerBox);

            _watchButtonsPanel = new FlowLayoutPanel
            {
                Location = new Point(16, 262),
                Size = new Size(PreviewW, 158),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true
            };
            _activeLayout = new SavedClipLayout
            {
                CanvasWidth = _settings.CanvasWidth,
                CanvasHeight = _settings.CanvasHeight,
                Monitors = _settings.CanvasMonitors ?? new List<CanvasMonitorLayout>()
            };
            BuildWatchButtons(_activeLayout);
            rightPanel.Controls.Add(_watchButtonsPanel);

            _hintLabel = new Label
            {
                Location = new Point(16, 424),
                Size = new Size(PreviewW, 34),
                Font = new Font("Segoe UI", 8.25f),
                ForeColor = Color.FromArgb(95, 105, 120)
            };
            rightPanel.Controls.Add(_hintLabel);

            var rightBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                BackColor = Color.FromArgb(242, 244, 248)
            };
            var hotkeysBtn = new Button
            {
                Text = "Copy mpv Hotkeys",
                Location = new Point(16, 7),
                Size = new Size(150, 30)
            };
            hotkeysBtn.Click += (s, e) =>
            {
                var layoutSettings = new CompanionSettings
                {
                    CanvasWidth = _activeLayout != null && _activeLayout.CanvasWidth > 0 ? _activeLayout.CanvasWidth : _settings.CanvasWidth,
                    CanvasHeight = _activeLayout != null && _activeLayout.CanvasHeight > 0 ? _activeLayout.CanvasHeight : _settings.CanvasHeight,
                    CanvasMonitors = _activeLayout != null && _activeLayout.Monitors != null && _activeLayout.Monitors.Count > 0
                        ? _activeLayout.Monitors
                        : _settings.CanvasMonitors
                };
                Clipboard.SetText(PlayerHelper.BuildMpvInputConf(layoutSettings));
                MessageBox.Show("Copied F-key crop bindings to clipboard.\nPaste into %APPDATA%\\mpv\\input.conf.",
                    "mpv Hotkeys Copied", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            rightBottom.Controls.Add(hotkeysBtn);

            var folderBtn = new Button
            {
                Text = "Open Folder",
                Location = new Point(174, 7),
                Size = new Size(150, 30)
            };
            folderBtn.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(_settings.ClipsFolder);
                    Process.Start("explorer.exe", "\"" + _settings.ClipsFolder + "\"");
                }
                catch (Exception ex) { AppLog.Error("Failed opening clips folder", ex); }
            };
            rightBottom.Controls.Add(folderBtn);
            rightPanel.Controls.Add(rightBottom);

            var leftBottom = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(10, 6, 10, 6) };
            var refreshBtn = new Button { Text = "Refresh", Location = new Point(10, 7), Size = new Size(88, 29) };
            refreshBtn.Click += (s, e) => LoadClips();
            leftBottom.Controls.Add(refreshBtn);

            var deleteBtn = new Button { Text = "Delete Clip", Location = new Point(106, 7), Size = new Size(96, 29) };
            deleteBtn.Click += (s, e) => DeleteSelected();
            leftBottom.Controls.Add(deleteBtn);

            _listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = false,
                HideSelection = false,
                BackColor = Color.White
            };
            _listView.Columns.Add("Clip", 240);
            _listView.Columns.Add("Date", 132);
            _listView.Columns.Add("Size", 80);
            _listView.SelectedIndexChanged += (s, e) => UpdatePreview();
            _listView.DoubleClick += (s, e) => PlaySelected(null);

            var leftPanel = new Panel { Dock = DockStyle.Fill };
            leftPanel.Controls.Add(_listView);
            leftPanel.Controls.Add(leftBottom);

            Controls.Add(leftPanel);
            Controls.Add(rightPanel);

            _playerBox.SelectedIndexChanged += (s, e) => UpdateHint();

            UpdateHint();
            LoadClips();
        }

        private void BuildWatchButtons(SavedClipLayout layout)
        {
            _watchButtonsPanel.Controls.Clear();
            var monitors = (layout != null && layout.Monitors != null) ? layout.Monitors : new List<CanvasMonitorLayout>();
            int cw = layout != null ? layout.CanvasWidth : 0;
            int ch = layout != null ? layout.CanvasHeight : 0;

            if (monitors.Count <= 1)
            {
                string label = cw > 0
                    ? string.Format("Watch Clip  ({0}×{1})", cw, ch)
                    : "Watch Clip";
                var watchBtn = MakeWatchButton(label, true);
                watchBtn.Click += (s, e) => PlaySelected(null);
                _watchButtonsPanel.Controls.Add(watchBtn);
                return;
            }

            string allText = cw > 0
                ? string.Format("Watch All Monitors  ({0}×{1})", cw, ch)
                : "Watch All Monitors";
            var allBtn = MakeWatchButton(allText, true);
            allBtn.Click += (s, e) => PlaySelected(null);
            _watchButtonsPanel.Controls.Add(allBtn);

            foreach (var mon in monitors)
            {
                var captured = mon;
                string txt = string.Format("Watch {0}  ({1}×{2})", mon.Name, mon.Width, mon.Height);
                var btn = MakeWatchButton(txt, false);
                btn.Click += (s, e) => PlaySelected(captured);
                _watchButtonsPanel.Controls.Add(btn);
            }
        }

        private static Button MakeWatchButton(string text, bool primary)
        {
            var btn = new Button
            {
                Text = text,
                Width = PreviewW - 4,
                Height = 32,
                Margin = new Padding(0, 0, 0, 6),
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleCenter
            };
            if (primary)
            {
                btn.BackColor = Color.FromArgb(46, 204, 113);
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderSize = 0;
            }
            else
            {
                btn.BackColor = Color.White;
                btn.ForeColor = Color.FromArgb(35, 42, 54);
                btn.FlatAppearance.BorderColor = Color.FromArgb(205, 212, 222);
            }
            return btn;
        }

        private void UpdateHint()
        {
            var player = _playerBox.SelectedItem as PlayerOption;
            if (player != null && player.Id == "default" && _mpvPath == null && _vlcPath == null)
            {
                _hintLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _hintLabel.Text = "Install mpv (recommended) or VLC to watch a single monitor directly.";
            }
            else if (player != null && player.Id == "default")
            {
                _hintLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _hintLabel.Text = "Default Player opens the full canvas. Pick mpv or VLC for a single monitor.";
            }
            else
            {
                _hintLabel.ForeColor = Color.FromArgb(95, 105, 120);
                _hintLabel.Text = "Click a monitor button to open just that screen. Double-click a clip to open all monitors.";
            }
        }

        private void LoadClips()
        {
            ClipLayoutStore.PruneNow();
            _listView.Items.Clear();
            try
            {
                if (!Directory.Exists(_settings.ClipsFolder)) return;
                var dir = new DirectoryInfo(_settings.ClipsFolder);
                var files = dir.GetFiles()
                    .Where(f => f.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                                f.Extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
                                f.Extension.Equals(".mov", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTimeUtc);

                foreach (var f in files)
                {
                    var item = new ListViewItem(f.Name);
                    item.SubItems.Add(f.LastWriteTime.ToString("yyyy-MM-dd  HH:mm"));
                    item.SubItems.Add(string.Format("{0:0.0} MB", f.Length / (1024.0 * 1024.0)));
                    item.Tag = f.FullName;
                    _listView.Items.Add(item);
                }

                if (_listView.Items.Count > 0) _listView.Items[0].Selected = true;
                else UpdatePreview();
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed listing clips in " + _settings.ClipsFolder, ex);
            }
        }

        private void UpdatePreview()
        {
            int gen = ++_thumbGen;
            if (_listView.SelectedItems.Count == 0)
            {
                _previewTitle.Text = "Select a clip";
                var old = _previewBox.Image;
                _previewBox.Image = ThumbnailHelper.CreatePlaceholder(PreviewW, PreviewH);
                if (old != null) old.Dispose();
                return;
            }

            string path = _listView.SelectedItems[0].Tag as string;
            _previewTitle.Text = Path.GetFileName(path);
            _activeLayout = ClipLayoutStore.GetForClip(path, _settings);
            BuildWatchButtons(_activeLayout);

            Task.Run(() =>
            {
                var bmp = ThumbnailHelper.GetVideoThumbnail(path, PreviewW, PreviewH);
                if (gen != _thumbGen || IsDisposed)
                {
                    bmp.Dispose();
                    return;
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (gen != _thumbGen || IsDisposed)
                        {
                            bmp.Dispose();
                            return;
                        }
                        var old = _previewBox.Image;
                        _previewBox.Image = bmp;
                        if (old != null) old.Dispose();
                    }));
                }
                catch { bmp.Dispose(); }
            });
        }

        private void PlaySelected(CanvasMonitorLayout monitor)
        {
            if (_listView.SelectedItems.Count == 0) return;
            string path = _listView.SelectedItems[0].Tag as string;
            var player = _playerBox.SelectedItem as PlayerOption;
            if (string.IsNullOrEmpty(path) || player == null) return;

            PlayerHelper.PlayClip(path, monitor, _activeLayout.CanvasWidth, _activeLayout.CanvasHeight, player.Id);
        }

        private void DeleteSelected()
        {
            if (_listView.SelectedItems.Count == 0) return;
            string path = _listView.SelectedItems[0].Tag as string;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var res = MessageBox.Show("Delete this clip?\n\n" + Path.GetFileName(path),
                "Delete Clip", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (res != DialogResult.Yes) return;

            try
            {
                File.Delete(path);
                ClipLayoutStore.RemoveClip(path);
                LoadClips();
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed deleting clip " + path, ex);
                MessageBox.Show("Could not delete clip: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
