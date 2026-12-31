using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace ObsClipsCompanion
{
    public static class ClipLayoutStore
    {
        private static string StorePath
        {
            get { return Path.Combine(CompanionSettings.DataDir, "clips_layouts.json"); }
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try { return Path.GetFullPath(path.Replace('/', '\\')); }
            catch { return path.Replace('/', '\\'); }
        }

        private static Dictionary<string, SavedClipLayout> LoadRaw()
        {
            var js = new JavaScriptSerializer();
            var normalized = new Dictionary<string, SavedClipLayout>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(StorePath))
                {
                    var dict = js.Deserialize<Dictionary<string, SavedClipLayout>>(File.ReadAllText(StorePath));
                    if (dict != null)
                    {
                        foreach (var kv in dict)
                        {
                            // Normalize OBS forward-slash paths (Q:/...) to Windows backslash paths (Q:\...)
                            // so DirectoryInfo.GetFiles() lookups always match!
                            string key = NormalizePath(kv.Key);
                            if (!string.IsNullOrEmpty(key) && kv.Value != null)
                                normalized[key] = kv.Value;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed reading clips_layouts.json", ex);
            }
            return normalized;
        }

        private static void SaveRaw(Dictionary<string, SavedClipLayout> dict)
        {
            try
            {
                Directory.CreateDirectory(CompanionSettings.DataDir);
                var js = new JavaScriptSerializer();
                File.WriteAllText(StorePath, js.Serialize(dict), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed saving clips_layouts.json", ex);
            }
        }

        public static void RecordClip(string clipPath, CompanionSettings settings)
        {
            if (string.IsNullOrEmpty(clipPath)) return;
            PlayerHelper.EnsureCanvasLayoutLoaded(settings);
            if (settings.CanvasMonitors == null || settings.CanvasMonitors.Count == 0) return;

            var dict = LoadRaw();
            PruneMissing(dict);
            dict[NormalizePath(clipPath)] = new SavedClipLayout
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
                if (dict.TryGetValue(NormalizePath(clipPath), out found) && found != null && found.Monitors != null && found.Monitors.Count > 0)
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
            bool removed = dict.Remove(NormalizePath(clipPath));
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
            catch (Exception ex)
            {
                AppLog.Warn("Thumbnail extraction failed for " + Path.GetFileName(filePath) + ": " + ex.Message);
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
                uint hr = AssocQueryString(0, 2, ".mp4", "open", sb, ref len);
                if (hr == 0 && sb.Length > 0 && File.Exists(sb.ToString()))
                    return sb.ToString();
            }
            catch (Exception ex) { AppLog.Warn("Failed querying .mp4 association: " + ex.Message); }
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
                        int parsed;
                        if (line.StartsWith("BaseCX=") && int.TryParse(line.Substring(7).Trim(), out parsed))
                            settings.CanvasWidth = parsed;
                        else if (line.StartsWith("BaseCY=") && int.TryParse(line.Substring(7).Trim(), out parsed))
                            settings.CanvasHeight = parsed;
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
                            double dx, dy;
                            if (pos.ContainsKey("x") && double.TryParse(pos["x"].ToString(), out dx)) px = (int)Math.Round(dx);
                            if (pos.ContainsKey("y") && double.TryParse(pos["y"].ToString(), out dy)) py = (int)Math.Round(dy);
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
            catch (Exception ex)
            {
                AppLog.Error("Failed loading canvas layout from Clips.json", ex);
            }
        }

        public static void PlayClip(string clipPath, CanvasMonitorLayout monitor, int canvasW, int canvasH, string preferredPlayer)
        {
            if (string.IsNullOrEmpty(clipPath) || !File.Exists(clipPath)) return;

            try
            {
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
            catch (Exception ex)
            {
                AppLog.Error("Failed launching player for " + clipPath, ex);
            }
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
}
