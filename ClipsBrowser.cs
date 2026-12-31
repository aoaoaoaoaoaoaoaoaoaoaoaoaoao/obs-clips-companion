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
    public class SavedClipLayout
    {
        public int CanvasWidth { get; set; }
        public int CanvasHeight { get; set; }
        public List<CanvasMonitorLayout> Monitors { get; set; }

        public SavedClipLayout()
        {
            Monitors = new List<CanvasMonitorLayout>();
        }
    }

    public static class ClipLayoutStore
    {
        private static string StorePath
        {
            get { return Path.Combine(CompanionSettings.DataDir, "clips_layouts.json"); }
        }

        private static Dictionary<string, SavedClipLayout> LoadRaw()
        {
            var js = new JavaScriptSerializer();
            try
            {
                if (File.Exists(StorePath))
                {
                    var dict = js.Deserialize<Dictionary<string, SavedClipLayout>>(File.ReadAllText(StorePath));
                    if (dict != null)
                        return new Dictionary<string, SavedClipLayout>(dict, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
            return new Dictionary<string, SavedClipLayout>(StringComparer.OrdinalIgnoreCase);
        }

        private static void SaveRaw(Dictionary<string, SavedClipLayout> dict)
        {
            try
            {
                Directory.CreateDirectory(CompanionSettings.DataDir);
                var js = new JavaScriptSerializer();
                File.WriteAllText(StorePath, js.Serialize(dict), new UTF8Encoding(false));
            }
            catch { }
        }

        public static void RecordClip(string clipPath, CompanionSettings settings)
        {
            if (string.IsNullOrEmpty(clipPath)) return;
            PlayerHelper.EnsureCanvasLayoutLoaded(settings);
            if (settings.CanvasMonitors == null || settings.CanvasMonitors.Count == 0) return;

            var dict = LoadRaw();
            PruneMissing(dict);
            dict[clipPath] = new SavedClipLayout
            {
                CanvasWidth = settings.CanvasWidth,
                CanvasHeight = settings.CanvasHeight,
                Monitors = settings.CanvasMonitors.Select(m => new CanvasMonitorLayout
                {
                    Name = m.Name,
                    HardwareId = m.HardwareId,
                    X = m.X,
                    Y = m.Y,
                    Width = m.Width,
                    Height = m.Height
                }).ToList()
            };
            SaveRaw(dict);
        }

        public static SavedClipLayout GetForClip(string clipPath, CompanionSettings fallbackSettings)
        {
            if (!string.IsNullOrEmpty(clipPath))
            {
                var dict = LoadRaw();
                SavedClipLayout found;
                if (dict.TryGetValue(clipPath, out found) && found != null && found.Monitors != null && found.Monitors.Count > 0)
                    return found;
            }

            PlayerHelper.EnsureCanvasLayoutLoaded(fallbackSettings);
            return new SavedClipLayout
            {
                CanvasWidth = fallbackSettings.CanvasWidth,
                CanvasHeight = fallbackSettings.CanvasHeight,
                Monitors = fallbackSettings.CanvasMonitors ?? new List<CanvasMonitorLayout>()
            };
        }

        public static void RemoveClip(string clipPath)
        {
            if (string.IsNullOrEmpty(clipPath)) return;
            var dict = LoadRaw();
            bool removed = dict.Remove(clipPath);
            int pruned = PruneMissing(dict);
            if (removed || pruned > 0) SaveRaw(dict);
        }

        public static void PruneNow()
        {
            var dict = LoadRaw();
            if (dict.Count == 0) return;
            if (PruneMissing(dict) > 0) SaveRaw(dict);
        }

        private static int PruneMissing(Dictionary<string, SavedClipLayout> dict)
        {
            var dead = dict.Keys.Where(k => !File.Exists(k)).ToList();
            foreach (var k in dead) dict.Remove(k);
            return dead.Count;
        }
    }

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
                    hr = factory.GetImage(new SIZE(width, height), SIIGBF_RESIZETOFIT, out hBitmap);

                Marshal.ReleaseComObject(factory);
                if (hr != 0 || hBitmap == IntPtr.Zero) return CreatePlaceholder(width, height);

                using (var raw = Image.FromHbitmap(hBitmap))
                    return Letterbox(raw, width, height);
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
                g.Clear(Color.FromArgb(26, 29, 36));
                int cx = width / 2;
                int cy = height / 2;
                int r = Math.Min(width, height) / 6;
                var pts = new[]
                {
                    new Point(cx - r / 2, cy - r),
                    new Point(cx - r / 2, cy + r),
                    new Point(cx + r, cy)
                };
                using (var b = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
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
                g.Clear(Color.FromArgb(18, 20, 26));

                float scale = Math.Min((float)targetW / src.Width, (float)targetH / src.Height);
                int w = (int)Math.Round(src.Width * scale);
                int h = (int)Math.Round(src.Height * scale);
                g.DrawImage(src, (targetW - w) / 2, (targetH - h) / 2, w, h);
            }
            return dst;
        }
    }

    public static class PlayerHelper
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint AssocQueryString(uint flags, uint str, string pszAssoc, string pszExtra, StringBuilder pszOut, ref uint pcchOut);

        private static string GetDefaultMp4Exe()
        {
            try
            {
                var sb = new StringBuilder(512);
                uint len = (uint)sb.Capacity;
                uint hr = AssocQueryString(0, 2 /* ASSOCSTR_EXECUTABLE */, ".mp4", "open", sb, ref len);
                if (hr == 0 && sb.Length > 0)
                {
                    string path = sb.ToString();
                    if (File.Exists(path)) return path;
                }
            }
            catch { }
            return null;
        }

        public static string FindMpvPath()
        {
            string assoc = GetDefaultMp4Exe();
            if (assoc != null && Path.GetFileName(assoc).IndexOf("mpv", StringComparison.OrdinalIgnoreCase) >= 0)
                return assoc;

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
            string assoc = GetDefaultMp4Exe();
            if (assoc != null && Path.GetFileName(assoc).IndexOf("vlc", StringComparison.OrdinalIgnoreCase) >= 0)
                return assoc;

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
            sb.AppendLine("# OBS Clips Companion - mpv view hotkeys");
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

            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.5f);
            Text = "OBS Clips Companion - Recorded Clips";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(860, 520);
            MinimumSize = new Size(760, 440);
            BackColor = Color.FromArgb(248, 249, 251);

            // Right side: Preview + One-click Watch buttons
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
                Size = new Size(PreviewW, 130),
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
                Location = new Point(16, 398),
                Size = new Size(PreviewW, 34),
                Font = new Font("Segoe UI", 8.25f),
                ForeColor = Color.FromArgb(95, 105, 120)
            };
            rightPanel.Controls.Add(_hintLabel);

            var hotkeysBtn = new Button
            {
                Text = "Copy mpv Hotkeys",
                Location = new Point(16, 438),
                Size = new Size(156, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            hotkeysBtn.Click += (s, e) =>
            {
                Clipboard.SetText(PlayerHelper.BuildMpvInputConf(_settings));
                MessageBox.Show("Copied F-key crop bindings to clipboard.\nPaste into %APPDATA%\\mpv\\input.conf.",
                    "mpv Hotkeys Copied", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            rightPanel.Controls.Add(hotkeysBtn);

            var folderBtn = new Button
            {
                Text = "Open Folder",
                Location = new Point(180, 438),
                Size = new Size(156, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            folderBtn.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(_settings.ClipsFolder);
                    Process.Start("explorer.exe", "\"" + _settings.ClipsFolder + "\"");
                }
                catch { }
            };
            rightPanel.Controls.Add(folderBtn);

            // Left side: Crisp Details ListView + toolbar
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
            catch { }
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
                MessageBox.Show("Could not delete clip: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
