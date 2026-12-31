using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ObsClipsCompanion
{
    public static class ThumbnailHelper
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int w, int h) { cx = w; cy = h; }
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private const int SIIGBF_RESIZETOFIT = 0x00;
        private const int SIIGBF_BIGGERSIZEOK = 0x01;
        private const int SIIGBF_THUMBNAILONLY = 0x08;

        public static Bitmap GetVideoThumbnail(string filePath, int width, int height)
        {
            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                IShellItemImageFactory factory;
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, iid, out factory);
                if (hr != 0 || factory == null) return CreatePlaceholder(width, height);

                hr = factory.GetImage(new SIZE(width, height), SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    hr = factory.GetImage(new SIZE(width, height), SIIGBF_RESIZETOFIT, out hBitmap);
                }

                Marshal.ReleaseComObject(factory);

                if (hr != 0 || hBitmap == IntPtr.Zero) return CreatePlaceholder(width, height);

                using (var raw = Image.FromHbitmap(hBitmap))
                {
                    return Letterbox(raw, width, height);
                }
            }
            catch
            {
                return CreatePlaceholder(width, height);
            }
            finally
            {
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            }
        }

        public static Bitmap CreatePlaceholder(int width, int height)
        {
            var bmp = new Bitmap(width, height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(30, 33, 42));
                int cx = width / 2;
                int cy = height / 2;
                int r = Math.Min(width, height) / 6;
                var pts = new[]
                {
                    new Point(cx - r / 2, cy - r),
                    new Point(cx - r / 2, cy + r),
                    new Point(cx + r, cy)
                };
                using (var b = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                    g.FillPolygon(b, pts);
            }
            return bmp;
        }

        private static Bitmap Letterbox(Image src, int targetW, int targetH)
        {
            var dst = new Bitmap(targetW, targetH);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(20, 22, 28));

                float scale = Math.Min((float)targetW / src.Width, (float)targetH / src.Height);
                int w = (int)Math.Round(src.Width * scale);
                int h = (int)Math.Round(src.Height * scale);
                int x = (targetW - w) / 2;
                int y = (targetH - h) / 2;
                g.DrawImage(src, x, y, w, h);
            }
            return dst;
        }
    }

    public static class PlayerHelper
    {
        public static string FindMpvPath()
        {
            string fromPath = FindInPath("mpv.exe");
            if (fromPath != null) return fromPath;

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            string[] candidates = new[]
            {
                Path.Combine(localApp, @"Programs\mpv\mpv.exe"),
                Path.Combine(localApp, @"mpv\mpv.exe"),
                Path.Combine(progFiles, @"mpv\mpv.exe"),
                Path.Combine(progFiles, @"mpv.net\mpvnet.exe"),
                Path.Combine(progFilesX86, @"mpv\mpv.exe"),
                Path.Combine(userProfile, @"scoop\apps\mpv\current\mpv.exe"),
                Path.Combine(userProfile, @"scoop\shims\mpv.exe"),
                @"C:\ProgramData\chocolatey\bin\mpv.exe",
                @"C:\mpv\mpv.exe"
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        public static string FindVlcPath()
        {
            string fromPath = FindInPath("vlc.exe");
            if (fromPath != null) return fromPath;

            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            string[] candidates = new[]
            {
                Path.Combine(progFiles, @"VideoLAN\VLC\vlc.exe"),
                Path.Combine(progFilesX86, @"VideoLAN\VLC\vlc.exe")
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        private static string FindInPath(string exeName)
        {
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var dir in pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }

        public static void EnsureCanvasLayoutLoaded(CompanionSettings settings)
        {
            if (settings.CanvasMonitors != null && settings.CanvasMonitors.Count > 0 &&
                settings.CanvasWidth > 0 && settings.CanvasHeight > 0)
                return;

            try
            {
                string basicIni = Path.Combine(ObsConfigWriter.ObsAppData, @"basic\profiles\Clips\basic.ini");
                if (File.Exists(basicIni))
                {
                    foreach (var line in File.ReadAllLines(basicIni))
                    {
                        if (line.StartsWith("BaseCX=")) settings.CanvasWidth = int.Parse(line.Substring(7).Trim());
                        else if (line.StartsWith("BaseCY=")) settings.CanvasHeight = int.Parse(line.Substring(7).Trim());
                    }
                }

                string sceneFile = Path.Combine(ObsConfigWriter.ObsAppData, @"basic\scenes\Clips.json");
                if (!File.Exists(sceneFile)) return;

                var js = new JavaScriptSerializer();
                var doc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(sceneFile));
                if (doc == null || !doc.ContainsKey("sources")) return;

                var detectedMonitors = HardwareDetector.DetectMonitors();
                var monById = detectedMonitors.ToDictionary(m => m.HardwareId, m => m, StringComparer.OrdinalIgnoreCase);

                var sourcesObj = doc["sources"] as System.Collections.ArrayList;
                if (sourcesObj == null) return;

                var sourceHwIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                System.Collections.ArrayList sceneItems = null;

                foreach (Dictionary<string, object> src in sourcesObj)
                {
                    string id = src.ContainsKey("id") ? src["id"].ToString() : "";
                    string name = src.ContainsKey("name") ? src["name"].ToString() : "";
                    var st = src.ContainsKey("settings") ? src["settings"] as Dictionary<string, object> : null;
                    if (st == null) continue;

                    if (id == "monitor_capture" && st.ContainsKey("monitor_id"))
                        sourceHwIds[name] = st["monitor_id"].ToString();
                    else if (id == "scene" && st.ContainsKey("items"))
                        sceneItems = st["items"] as System.Collections.ArrayList;
                }

                if (sceneItems == null) return;
                var list = new List<CanvasMonitorLayout>();

                foreach (Dictionary<string, object> item in sceneItems)
                {
                    string name = item.ContainsKey("name") ? item["name"].ToString() : "";
                    string hwId;
                    if (!sourceHwIds.TryGetValue(name, out hwId)) continue;

                    MonitorInfo mon;
                    if (!monById.TryGetValue(hwId, out mon)) continue;

                    int px = 0, py = 0;
                    if (item.ContainsKey("pos"))
                    {
                        var pos = item["pos"] as Dictionary<string, object>;
                        if (pos != null)
                        {
                            if (pos.ContainsKey("x")) px = (int)Math.Round(Convert.ToDouble(pos["x"]));
                            if (pos.ContainsKey("y")) py = (int)Math.Round(Convert.ToDouble(pos["y"]));
                        }
                    }

                    list.Add(new CanvasMonitorLayout
                    {
                        Name = !string.IsNullOrEmpty(mon.FriendlyName) ? mon.FriendlyName : mon.DeviceName.Replace(@"\\.\", ""),
                        HardwareId = hwId,
                        X = px,
                        Y = py,
                        Width = mon.Width,
                        Height = mon.Height
                    });
                }

                if (list.Count > 0)
                {
                    settings.CanvasMonitors = list;
                    if (settings.CanvasWidth <= 0) settings.CanvasWidth = list.Max(m => m.X + m.Width);
                    if (settings.CanvasHeight <= 0) settings.CanvasHeight = list.Max(m => m.Y + m.Height);
                }
            }
            catch { }
        }

        public static void PlayClip(string clipPath, CanvasMonitorLayout monitor, int canvasW, int canvasH, string preferredPlayer)
        {
            if (string.IsNullOrEmpty(clipPath) || !File.Exists(clipPath)) return;

            if (monitor == null || preferredPlayer == "default")
            {
                if (preferredPlayer == "mpv")
                {
                    string mpv = FindMpvPath();
                    if (mpv != null)
                    {
                        Process.Start(new ProcessStartInfo(mpv, "\"" + clipPath + "\"") { UseShellExecute = false });
                        return;
                    }
                }
                else if (preferredPlayer == "vlc")
                {
                    string vlc = FindVlcPath();
                    if (vlc != null)
                    {
                        Process.Start(new ProcessStartInfo(vlc, "\"" + clipPath + "\"") { UseShellExecute = false });
                        return;
                    }
                }
                Process.Start(new ProcessStartInfo(clipPath) { UseShellExecute = true });
                return;
            }

            if (preferredPlayer == "mpv")
            {
                string mpv = FindMpvPath();
                if (mpv != null)
                {
                    string crop = string.Format("--video-crop={0}x{1}+{2}+{3}", monitor.Width, monitor.Height, monitor.X, monitor.Y);
                    Process.Start(new ProcessStartInfo(mpv, crop + " \"" + clipPath + "\"") { UseShellExecute = false });
                    return;
                }
            }
            else if (preferredPlayer == "vlc")
            {
                string vlc = FindVlcPath();
                if (vlc != null)
                {
                    int left = Math.Max(0, monitor.X);
                    int top = Math.Max(0, monitor.Y);
                    int right = Math.Max(0, canvasW - (monitor.X + monitor.Width));
                    int bottom = Math.Max(0, canvasH - (monitor.Y + monitor.Height));
                    string args = string.Format(
                        "--video-filter=croppadd --croppadd-cropleft={0} --croppadd-croptop={1} --croppadd-cropright={2} --croppadd-cropbottom={3} \"{4}\"",
                        left, top, right, bottom, clipPath);
                    Process.Start(new ProcessStartInfo(vlc, args) { UseShellExecute = false });
                    return;
                }
            }

            Process.Start(new ProcessStartInfo(clipPath) { UseShellExecute = true });
        }

        public static string BuildMpvInputConf(CompanionSettings settings)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# OBS Clips Companion — mpv view hotkeys");
            sb.AppendLine("# Paste into %APPDATA%\\mpv\\input.conf");
            int keyNum = 1;
            foreach (var m in settings.CanvasMonitors)
            {
                sb.AppendFormat("F{0} set video-crop {1}x{2}+{3}+{4}   # {5}{6}",
                    keyNum, m.Width, m.Height, m.X, m.Y, m.Name, Environment.NewLine);
                keyNum++;
            }
            sb.AppendFormat("F{0} set video-crop \"\"   # All monitors ({1}x{2}){3}",
                keyNum, settings.CanvasWidth, settings.CanvasHeight, Environment.NewLine);
            return sb.ToString();
        }
    }

    public class ClipsBrowserForm : Form
    {
        private const int ThumbW = 160;
        private const int ThumbH = 90;

        private readonly CompanionSettings _settings;
        private readonly ListView _listView;
        private readonly ImageList _thumbList;
        private readonly ComboBox _viewBox;
        private readonly ComboBox _playerBox;
        private readonly Label _hintLabel;
        private readonly string _mpvPath;
        private readonly string _vlcPath;
        private int _loadGeneration = 0;

        private class ViewOption
        {
            public string Label { get; set; }
            public CanvasMonitorLayout Monitor { get; set; }
            public override string ToString() { return Label; }
        }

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

            Text = "OBS Clips Companion — Recorded Clips";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(780, 560);
            MinimumSize = new Size(640, 420);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(248, 249, 251);

            var topPanel = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 10, 12, 6) };
            topPanel.Controls.Add(new Label { Text = "View:", Location = new Point(12, 14), AutoSize = true });
            _viewBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(56, 10), Size = new Size(270, 26) };
            _viewBox.Items.Add(new ViewOption
            {
                Label = _settings.CanvasWidth > 0
                    ? string.Format("All Monitors ({0}×{1})", _settings.CanvasWidth, _settings.CanvasHeight)
                    : "All Monitors",
                Monitor = null
            });
            foreach (var m in _settings.CanvasMonitors)
            {
                _viewBox.Items.Add(new ViewOption
                {
                    Label = string.Format("{0} ({1}×{2})", m.Name, m.Width, m.Height),
                    Monitor = m
                });
            }
            _viewBox.SelectedIndex = 0;
            topPanel.Controls.Add(_viewBox);

            topPanel.Controls.Add(new Label { Text = "Player:", Location = new Point(342, 14), AutoSize = true });
            _playerBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(396, 10), Size = new Size(210, 26) };
            if (_mpvPath != null) _playerBox.Items.Add(new PlayerOption { Id = "mpv", Label = "mpv (instant crop)" });
            if (_vlcPath != null) _playerBox.Items.Add(new PlayerOption { Id = "vlc", Label = "VLC (croppadd filter)" });
            _playerBox.Items.Add(new PlayerOption { Id = "default", Label = "Default Player (full canvas)" });
            _playerBox.SelectedIndex = 0;
            topPanel.Controls.Add(_playerBox);

            var refreshBtn = new Button { Text = "Refresh", Location = new Point(660, 9), Size = new Size(92, 28), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            refreshBtn.Click += (s, e) => LoadClips();
            topPanel.Controls.Add(refreshBtn);

            _thumbList = new ImageList
            {
                ImageSize = new Size(ThumbW, ThumbH),
                ColorDepth = ColorDepth.Depth32Bit
            };
            _thumbList.Images.Add("placeholder", ThumbnailHelper.CreatePlaceholder(ThumbW, ThumbH));

            _listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Tile,
                TileSize = new Size(360, 106),
                LargeImageList = _thumbList,
                FullRowSelect = true,
                MultiSelect = false,
                BackColor = Color.White
            };
            _listView.Columns.Add("Clip");
            _listView.Columns.Add("Date");
            _listView.Columns.Add("Size");
            _listView.DoubleClick += (s, e) => PlaySelected();

            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(12, 8, 12, 10) };
            _hintLabel = new Label
            {
                Location = new Point(12, 6),
                Size = new Size(736, 20),
                ForeColor = Color.FromArgb(90, 100, 115),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            bottomPanel.Controls.Add(_hintLabel);

            var playBtn = new Button
            {
                Text = "Play",
                Location = new Point(12, 32),
                Size = new Size(92, 30),
                BackColor = Color.FromArgb(46, 204, 113),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            playBtn.FlatAppearance.BorderSize = 0;
            playBtn.Click += (s, e) => PlaySelected();
            bottomPanel.Controls.Add(playBtn);

            var hotkeysBtn = new Button { Text = "Copy mpv Hotkeys", Location = new Point(112, 32), Size = new Size(140, 30) };
            hotkeysBtn.Click += (s, e) =>
            {
                string conf = PlayerHelper.BuildMpvInputConf(_settings);
                Clipboard.SetText(conf);
                MessageBox.Show("Copied exact F-key crop bindings to clipboard.\nPaste them into %APPDATA%\\mpv\\input.conf.",
                    "mpv Hotkeys Copied", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            bottomPanel.Controls.Add(hotkeysBtn);

            var folderBtn = new Button { Text = "Open Folder", Location = new Point(260, 32), Size = new Size(105, 30) };
            folderBtn.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(_settings.ClipsFolder);
                    Process.Start("explorer.exe", "\"" + _settings.ClipsFolder + "\"");
                }
                catch { }
            };
            bottomPanel.Controls.Add(folderBtn);

            var deleteBtn = new Button { Text = "Delete", Location = new Point(373, 32), Size = new Size(80, 30) };
            deleteBtn.Click += (s, e) => DeleteSelected();
            bottomPanel.Controls.Add(deleteBtn);

            Controls.Add(_listView);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);

            _viewBox.SelectedIndexChanged += (s, e) => UpdateHint();
            _playerBox.SelectedIndexChanged += (s, e) => UpdateHint();

            UpdateHint();
            LoadClips();
        }

        private void UpdateHint()
        {
            var view = _viewBox.SelectedItem as ViewOption;
            var player = _playerBox.SelectedItem as PlayerOption;
            if (view != null && view.Monitor != null && player != null && player.Id == "default")
            {
                _hintLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _hintLabel.Text = "Single-monitor cropping needs mpv or VLC. Install mpv for instant F-key switching between monitors.";
            }
            else if (_mpvPath == null && _vlcPath == null)
            {
                _hintLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _hintLabel.Text = "Neither mpv nor VLC was detected. Install mpv (recommended) or VLC to watch individual monitors.";
            }
            else
            {
                _hintLabel.ForeColor = Color.FromArgb(90, 100, 115);
                _hintLabel.Text = "Double-click any clip to play. Use the View selector to watch all monitors or a single monitor.";
            }
        }

        private void LoadClips()
        {
            int gen = ++_loadGeneration;
            _listView.Items.Clear();

            // Clear old thumbnails except index 0 (placeholder)
            while (_thumbList.Images.Count > 1)
                _thumbList.Images.RemoveAt(_thumbList.Images.Count - 1);

            var itemsToThumb = new List<Tuple<ListViewItem, string>>();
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
                    var item = new ListViewItem(f.Name, 0);
                    item.SubItems.Add(f.LastWriteTime.ToString("yyyy-MM-dd  HH:mm"));
                    item.SubItems.Add(string.Format("{0:0.0} MB", f.Length / (1024.0 * 1024.0)));
                    item.Tag = f.FullName;
                    _listView.Items.Add(item);
                    itemsToThumb.Add(Tuple.Create(item, f.FullName));
                }

                if (_listView.Items.Count > 0) _listView.Items[0].Selected = true;
            }
            catch { }

            if (itemsToThumb.Count == 0) return;

            Task.Run(() =>
            {
                foreach (var pair in itemsToThumb)
                {
                    if (gen != _loadGeneration || IsDisposed) break;
                    var bmp = ThumbnailHelper.GetVideoThumbnail(pair.Item2, ThumbW, ThumbH);
                    if (gen != _loadGeneration || IsDisposed)
                    {
                        bmp.Dispose();
                        break;
                    }
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (gen != _loadGeneration || IsDisposed)
                            {
                                bmp.Dispose();
                                return;
                            }
                            string key = pair.Item2;
                            _thumbList.Images.Add(key, bmp);
                            pair.Item1.ImageKey = key;
                        }));
                    }
                    catch
                    {
                        bmp.Dispose();
                    }
                }
            });
        }

        private void PlaySelected()
        {
            if (_listView.SelectedItems.Count == 0) return;
            string path = _listView.SelectedItems[0].Tag as string;
            var view = _viewBox.SelectedItem as ViewOption;
            var player = _playerBox.SelectedItem as PlayerOption;
            if (string.IsNullOrEmpty(path) || player == null) return;

            PlayerHelper.PlayClip(path, view != null ? view.Monitor : null,
                _settings.CanvasWidth, _settings.CanvasHeight, player.Id);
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
                LoadClips();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not delete clip: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
