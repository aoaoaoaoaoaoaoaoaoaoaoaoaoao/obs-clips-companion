using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ObsClipsCompanion
{
    public class CanvasMonitorLayout
    {
        public string Name { get; set; }
        public string HardwareId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public class CompanionSettings
    {
        public string ClipsFolder { get; set; }
        public int BufferMinutes { get; set; }
        public int Fps { get; set; }
        public string QualityPreset { get; set; } // "Light", "Balanced", "High"
        public string Codec { get; set; }         // "obs_nvenc_hevc_tex", "obs_nvenc_h264_tex", "obs_nvenc_av1_tex", "amd_amf_hevc", "amd_amf_av1", "amd_amf_h264", "obs_x264"
        public List<string> SelectedMonitorIds { get; set; }
        public string PreviousProfile { get; set; }
        public string PreviousCollection { get; set; }
        public int CanvasWidth { get; set; }
        public int CanvasHeight { get; set; }
        public List<CanvasMonitorLayout> CanvasMonitors { get; set; }
        public string TrayIconColor { get; set; } // "Green" or "Red"

        public CompanionSettings()
        {
            ClipsFolder = GetDefaultClipsFolder();
            BufferMinutes = 2;
            Fps = 60;
            QualityPreset = "Balanced";
            Codec = "obs_nvenc_hevc_tex";
            SelectedMonitorIds = new List<string>();
            PreviousProfile = "";
            PreviousCollection = "";
            CanvasWidth = 0;
            CanvasHeight = 0;
            CanvasMonitors = new List<CanvasMonitorLayout>();
            TrayIconColor = "Green";
        }

        public static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "OBSClipsCompanion");
            }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(DataDir, "companion_settings.json"); }
        }

        public static string LegacySettingsPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "companion_settings.json"); }
        }

        public static string GetDefaultClipsFolder()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clips");
        }

        public static CompanionSettings Load()
        {
            var js = new JavaScriptSerializer();
            CompanionSettings result = null;
            try
            {
                string pathToRead = File.Exists(SettingsPath)
                    ? SettingsPath
                    : (File.Exists(LegacySettingsPath) ? LegacySettingsPath : null);

                if (pathToRead != null)
                {
                    var s = js.Deserialize<CompanionSettings>(File.ReadAllText(pathToRead));
                    if (s != null)
                    {
                        if (string.IsNullOrEmpty(s.ClipsFolder)) s.ClipsFolder = GetDefaultClipsFolder();
                        if (s.BufferMinutes < 1) s.BufferMinutes = 2;
                        if (s.Fps != 30 && s.Fps != 60) s.Fps = 60;
                        if (string.IsNullOrEmpty(s.QualityPreset)) s.QualityPreset = "Balanced";
                        if (s.SelectedMonitorIds == null) s.SelectedMonitorIds = new List<string>();
                        if (s.CanvasMonitors == null) s.CanvasMonitors = new List<CanvasMonitorLayout>();
                        if (s.TrayIconColor != "Red" && s.TrayIconColor != "Green") s.TrayIconColor = "Green";
                        result = s;
                    }
                }
            }
            catch { }

            if (result == null) result = new CompanionSettings();

            // If OBS Clips profile exists but settings are empty/reset, recover real values from OBS
            ObsConfigWriter.SyncFromObsIfMissing(result);
            return result;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var js = new JavaScriptSerializer();
                File.WriteAllText(SettingsPath, js.Serialize(this), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public class GpuInfo
    {
        public string Name { get; set; }
        public string Vendor { get; set; }       // "NVIDIA", "AMD", "Other"
        public string Generation { get; set; }   // "Pascal", "Turing", "Ampere", "Ada", "Blackwell", "RDNA1/2", "RDNA3/4", "Polaris", "Unknown"
        public string DefaultCodec { get; set; }
        public List<CodecOption> SupportedCodecs { get; set; }
        public bool SupportsHevcBFrames { get; set; }

        public GpuInfo()
        {
            Name = "Unknown GPU";
            Vendor = "Other";
            Generation = "Unknown";
            DefaultCodec = "obs_x264";
            SupportedCodecs = new List<CodecOption>();
            SupportsHevcBFrames = false;
        }
    }

    public class CodecOption
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public int MaxWidth { get; set; }
        public int MaxHeight { get; set; }

        public override string ToString() { return Label; }
    }

    public class MonitorInfo
    {
        public string DeviceName { get; set; }
        public string HardwareId { get; set; }
        public string FriendlyName { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRate { get; set; }
        public int PosX { get; set; }
        public int PosY { get; set; }
        public bool IsPrimary { get; set; }

        public override string ToString()
        {
            string prim = IsPrimary ? " [Primary]" : "";
            string label = !string.IsNullOrEmpty(FriendlyName) && !FriendlyName.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
                ? FriendlyName
                : DeviceName.Replace(@"\\.\", "");
            return string.Format("{0} — {1}×{2} @ {3}Hz{4}", label, Width, Height, RefreshRate, prim);
        }
    }

    public class PackedMonitor
    {
        public MonitorInfo Monitor { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
    }

    public class PackedCanvas
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public List<PackedMonitor> Items { get; set; }
        public bool UsedTwoRows { get; set; }

        public PackedCanvas() { Items = new List<PackedMonitor>(); }
    }

    public static class HardwareDetector
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        public static GpuInfo DetectGpu()
        {
            var info = new GpuInfo();
            var names = new List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        var n = obj["Name"] != null ? obj["Name"].ToString() : "";
                        if (!string.IsNullOrEmpty(n) &&
                            n.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) < 0 &&
                            n.IndexOf("Parsec", StringComparison.OrdinalIgnoreCase) < 0 &&
                            n.IndexOf("SudoMaker", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            names.Add(n);
                        }
                    }
                }
            }
            catch { }

            string picked = names.FirstOrDefault(n => n.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault(n => n.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault()
                         ?? "Unknown GPU";

            info.Name = picked;
            string upper = picked.ToUpperInvariant();

            if (upper.Contains("NVIDIA") || upper.Contains("GEFORCE") || upper.Contains("RTX") || upper.Contains("GTX"))
            {
                info.Vendor = "NVIDIA";
                if (upper.Contains("RTX 50") || upper.Contains("RTX50"))
                {
                    info.Generation = "Blackwell (RTX 50)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max, best compatibility", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_av1_tex", Label = "NVENC AV1 — 8K max, smallest RAM buffer", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (upper.Contains("RTX 40") || upper.Contains("RTX40"))
                {
                    info.Generation = "Ada Lovelace (RTX 40)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max, best compatibility", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_av1_tex", Label = "NVENC AV1 — 8K max, smallest RAM buffer", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (upper.Contains("RTX 30") || upper.Contains("RTX30"))
                {
                    info.Generation = "Ampere (RTX 30)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (upper.Contains("RTX 20") || upper.Contains("RTX20") || upper.Contains("GTX 16"))
                {
                    info.Generation = "Turing (RTX 20 / GTX 16)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (upper.Contains("GTX 10") || upper.Contains("1050") || upper.Contains("1060") || upper.Contains("1070") || upper.Contains("1080"))
                {
                    info.Generation = "Pascal (GTX 10)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max, no B-frames", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else
                {
                    info.Generation = "NVIDIA NVENC";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) — 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 — 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
            }
            else if (upper.Contains("AMD") || upper.Contains("RADEON"))
            {
                info.Vendor = "AMD";
                if (upper.Contains("RX 7") || upper.Contains("RX 8") || upper.Contains("RX 9"))
                {
                    info.Generation = "RDNA 3/4 (AMD AMF)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) — 8K×4K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_av1", Label = "AMF AV1 — 8K×4K max, smallest RAM buffer", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 — 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_hevc";
                }
                else if (upper.Contains("RX 5") || upper.Contains("RX 6"))
                {
                    info.Generation = "RDNA 1/2 (AMD AMF)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) — 8K×4K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 — 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_hevc";
                }
                else
                {
                    info.Generation = "Legacy AMD (AMF)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 — 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) — 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_h264";
                }
            }
            else
            {
                info.Vendor = "Other";
                info.Generation = "Software fallback (x264)";
                info.SupportedCodecs.Add(new CodecOption { Id = "obs_x264", Label = "x264 (CPU — higher usage!)", MaxWidth = 8192, MaxHeight = 8192 });
                info.DefaultCodec = "obs_x264";
            }

            return info;
        }

        private static Dictionary<string, string> ReadEdidMonitorNames()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string inst = obj["InstanceName"] != null ? obj["InstanceName"].ToString() : "";
                        var chars = obj["UserFriendlyName"] as ushort[];
                        if (string.IsNullOrEmpty(inst) || chars == null) continue;

                        var sb = new StringBuilder();
                        foreach (ushort c in chars)
                        {
                            if (c == 0) break;
                            sb.Append((char)c);
                        }
                        string name = sb.ToString().Trim();
                        if (string.IsNullOrEmpty(name)) continue;

                        // Normalize "DISPLAY\MON1234\5&abc&3&UID4355_0" -> "MON1234\5&abc&3&UID4355"
                        string key = inst.ToUpperInvariant();
                        if (key.StartsWith("DISPLAY\\")) key = key.Substring("DISPLAY\\".Length);
                        int under = key.LastIndexOf('_');
                        if (under > 0) key = key.Substring(0, under);
                        map[key] = name;
                    }
                }
            }
            catch { }
            return map;
        }

        private static string MatchEdidName(Dictionary<string, string> edidMap, string hwId, string fallback)
        {
            if (edidMap.Count == 0 || string.IsNullOrEmpty(hwId)) return fallback;
            // "\\?\DISPLAY#MON1234#5&abc&3&UID4355#{e6f07b5f-...}" -> "MON1234\5&abc&3&UID4355"
            string norm = hwId.ToUpperInvariant();
            if (norm.StartsWith(@"\\?\DISPLAY#")) norm = norm.Substring(@"\\?\DISPLAY#".Length);
            int brace = norm.IndexOf("#{");
            if (brace > 0) norm = norm.Substring(0, brace);
            norm = norm.Replace('#', '\\');

            string name;
            if (edidMap.TryGetValue(norm, out name)) return name;
            return fallback;
        }

        public static List<MonitorInfo> DetectMonitors()
        {
            var edidNames = ReadEdidMonitorNames();
            var list = new List<MonitorInfo>();
            foreach (var s in Screen.AllScreens)
            {
                var dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(dm);
                if (!EnumDisplaySettings(s.DeviceName, -1, ref dm)) continue;

                var dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(dd);
                string hwId = s.DeviceName;
                string friendly = s.DeviceName.Replace(@"\\.\", "");
                if (EnumDisplayDevices(s.DeviceName, 0, ref dd, 1))
                {
                    if (!string.IsNullOrEmpty(dd.DeviceID)) hwId = dd.DeviceID;
                    if (!string.IsNullOrEmpty(dd.DeviceString)) friendly = dd.DeviceString;
                }
                friendly = MatchEdidName(edidNames, hwId, friendly);

                list.Add(new MonitorInfo
                {
                    DeviceName = s.DeviceName,
                    HardwareId = hwId,
                    FriendlyName = friendly,
                    Width = dm.dmPelsWidth,
                    Height = dm.dmPelsHeight,
                    RefreshRate = dm.dmDisplayFrequency,
                    PosX = dm.dmPositionX,
                    PosY = dm.dmPositionY,
                    IsPrimary = s.Primary
                });
            }

            return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.DeviceName).ToList();
        }

        public static PackedCanvas PackMonitors(List<MonitorInfo> monitors, int maxWidth)
        {
            var result = new PackedCanvas();
            if (monitors == null || monitors.Count == 0) return result;

            // Try single horizontal row first (with shorter monitors vertically centered)
            int totalW = monitors.Sum(m => m.Width);
            int maxH = monitors.Max(m => m.Height);

            if (totalW <= maxWidth || monitors.Count <= 2)
            {
                int x = 0;
                foreach (var m in monitors)
                {
                    int y = (maxH - m.Height) / 2;
                    result.Items.Add(new PackedMonitor { Monitor = m, X = x, Y = y });
                    x += m.Width;
                }
                result.Width = totalW;
                result.Height = maxH;
                result.UsedTwoRows = false;
                return result;
            }

            // Fallback: 2-row packing (put tallest on the right or split cleanly)
            var sorted = monitors.OrderByDescending(m => m.Height).ToList();
            if (sorted.Count == 3)
            {
                // Right column = tallest, left column = stack the other two
                var tall = sorted[0];
                var a = sorted[1];
                var b = sorted[2];
                int leftW = Math.Max(a.Width, b.Width);
                result.Items.Add(new PackedMonitor { Monitor = a, X = 0, Y = 0 });
                result.Items.Add(new PackedMonitor { Monitor = b, X = 0, Y = a.Height });
                result.Items.Add(new PackedMonitor { Monitor = tall, X = leftW, Y = 0 });
                result.Width = leftW + tall.Width;
                result.Height = Math.Max(a.Height + b.Height, tall.Height);
                result.UsedTwoRows = true;
                return result;
            }

            // General 2-row shelf pack for 4+ monitors
            int row1W = 0, row1H = 0, row2W = 0, row2H = 0;
            foreach (var m in monitors)
            {
                if (row1W + m.Width <= maxWidth || row2W >= row1W)
                {
                    result.Items.Add(new PackedMonitor { Monitor = m, X = row1W, Y = 0 });
                    row1W += m.Width;
                    if (m.Height > row1H) row1H = m.Height;
                }
                else
                {
                    result.Items.Add(new PackedMonitor { Monitor = m, X = row2W, Y = row1H });
                    row2W += m.Width;
                    if (m.Height > row2H) row2H = m.Height;
                }
            }
            // Shift row2 items down to final row1H
            foreach (var it in result.Items)
            {
                if (it.Y > 0) it.Y = row1H;
            }
            result.Width = Math.Max(row1W, row2W);
            result.Height = row1H + row2H;
            result.UsedTwoRows = true;
            return result;
        }
    }

    public static class ObsConfigWriter
    {
        public static string ObsAppData
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio"); }
        }

        public static bool ClipsProfileExists()
        {
            return File.Exists(Path.Combine(ObsAppData, @"basic\profiles\Clips\basic.ini")) &&
                   File.Exists(Path.Combine(ObsAppData, @"basic\scenes\Clips.json"));
        }

        public static void SyncFromObsIfMissing(CompanionSettings settings)
        {
            if (!ClipsProfileExists()) return;
            if (settings.SelectedMonitorIds != null && settings.SelectedMonitorIds.Count > 0) return;

            try
            {
                string basicIni = Path.Combine(ObsAppData, @"basic\profiles\Clips\basic.ini");
                if (File.Exists(basicIni))
                {
                    string section = "";
                    foreach (var rawLine in File.ReadAllLines(basicIni))
                    {
                        string line = rawLine.Trim();
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            section = line;
                            continue;
                        }
                        if (section == "[Video]")
                        {
                            if (line.StartsWith("BaseCX=")) settings.CanvasWidth = int.Parse(line.Substring(7).Trim());
                            else if (line.StartsWith("BaseCY=")) settings.CanvasHeight = int.Parse(line.Substring(7).Trim());
                            else if (line.StartsWith("FPSCommon="))
                            {
                                int fps = int.Parse(line.Substring(10).Trim());
                                if (fps == 30 || fps == 60) settings.Fps = fps;
                            }
                        }
                        else if (section == "[AdvOut]")
                        {
                            if (line.StartsWith("RecRBTime="))
                            {
                                int secs = int.Parse(line.Substring(10).Trim());
                                if (secs >= 60) settings.BufferMinutes = Math.Max(1, Math.Min(30, (int)Math.Round(secs / 60.0)));
                            }
                            else if (line.StartsWith("RecFilePath="))
                            {
                                string fp = line.Substring(12).Trim().Replace("\\\\", "\\");
                                if (!string.IsNullOrEmpty(fp)) settings.ClipsFolder = fp;
                            }
                            else if (line.StartsWith("RecEncoder="))
                            {
                                string enc = line.Substring(11).Trim();
                                if (!string.IsNullOrEmpty(enc) && enc != "none") settings.Codec = enc;
                            }
                        }
                    }
                }

                string recEncFile = Path.Combine(ObsAppData, @"basic\profiles\Clips\recordEncoder.json");
                if (File.Exists(recEncFile))
                {
                    var js = new JavaScriptSerializer();
                    var enc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(recEncFile));
                    if (enc != null)
                    {
                        int q = -1;
                        if (enc.ContainsKey("cqp")) q = Convert.ToInt32(enc["cqp"]);
                        else if (enc.ContainsKey("crf")) q = Convert.ToInt32(enc["crf"]);
                        if (q >= 25) settings.QualityPreset = "Light";
                        else if (q > 0 && q <= 20) settings.QualityPreset = "High";
                        else if (q > 0) settings.QualityPreset = "Balanced";
                    }
                }

                PlayerHelper.EnsureCanvasLayoutLoaded(settings);
                if (settings.CanvasMonitors != null && settings.CanvasMonitors.Count > 0)
                {
                    settings.SelectedMonitorIds = settings.CanvasMonitors.Select(m => m.HardwareId).ToList();
                }

                settings.Save();
            }
            catch { }
        }

        public static void CapturePreviousProfileIfNeeded(CompanionSettings settings)
        {
            string globalIni = Path.Combine(ObsAppData, "global.ini");
            if (!File.Exists(globalIni)) return;
            try
            {
                string prof = "", col = "";
                foreach (var line in File.ReadAllLines(globalIni))
                {
                    if (line.StartsWith("Profile=") && !line.StartsWith("ProfileDir="))
                        prof = line.Substring("Profile=".Length).Trim();
                    else if (line.StartsWith("SceneCollection=") && !line.StartsWith("SceneCollectionFile="))
                        col = line.Substring("SceneCollection=".Length).Trim();
                }
                if (!string.IsNullOrEmpty(prof) && !prof.Equals("Clips", StringComparison.OrdinalIgnoreCase))
                {
                    settings.PreviousProfile = prof;
                    settings.PreviousCollection = col;
                    settings.Save();
                }
            }
            catch { }
        }

        public static void ApplySettings(CompanionSettings settings, GpuInfo gpu, PackedCanvas canvas, out int ramCapMb)
        {
            string profileDir = Path.Combine(ObsAppData, @"basic\profiles\Clips");
            string scenesDir = Path.Combine(ObsAppData, @"basic\scenes");
            Directory.CreateDirectory(profileDir);
            Directory.CreateDirectory(scenesDir);
            Directory.CreateDirectory(settings.ClipsFolder);

            int bufferSec = settings.BufferMinutes * 60;
            double estMbps = EstimateMaxMbps(canvas.Width, canvas.Height, settings.Fps, settings.QualityPreset, settings.Codec);
            ramCapMb = Math.Max(512, Math.Min(8192, (int)Math.Ceiling((estMbps * bufferSec) / 8.0 * 1.25)));
            // Keep sensible minimum for 5+ min high-res buffers
            if (settings.BufferMinutes >= 5 && ramCapMb < 1536) ramCapMb = 1536;

            int audioKbps = settings.QualityPreset == "Light" ? 128 : 192;
            string escapedFolder = settings.ClipsFolder.Replace("\\", "\\\\");

            string basicIni = string.Format(
@"[General]
Name=Clips

[Video]
BaseCX={0}
BaseCY={1}
OutputCX={0}
OutputCY={1}
FPSType=0
FPSInt={2}
ScaleType=lanczos
FPSCommon={2}
FPSNum={2}
FPSDen=1
ColorFormat=NV12
ColorSpace=709
ColorRange=Partial
SdrWhiteLevel=300
HdrNominalPeakLevel=1000

[Output]
Mode=Advanced
FilenameFormatting=%CCYY-%MM-%DD %hh-%mm-%ss
DelayEnable=false
DelaySec=20
DelayPreserve=true
Reconnect=false
RetryDelay=2
MaxRetries=0
BindIP=default
NewSocketLoopEnable=false
LowLatencyEnable=false
IPFamily=IPv4+IPv6

[AdvOut]
TrackIndex=1
RecType=Standard
RecSplitFileType=Time
RecTracks=1
FLVTrack=1
FFOutputToFile=true
FFFormat=
FFFormatMimeType=
FFVEncoderId=0
FFVEncoder=
FFAEncoderId=0
FFAEncoder=
FFAudioMixes=1
VodTrackIndex=2
RescaleRes={0}x{1}
RecRescaleRes={0}x{1}
FFRescaleRes={0}x{1}
Encoder={3}
Track1Bitrate={4}
Track2Bitrate=192
Track3Bitrate=192
Track4Bitrate=192
Track5Bitrate=192
Track6Bitrate=192
ApplyServiceSettings=true
UseRescale=false
RecFilePath={5}
RecFormat2=hybrid_mp4
RecUseRescale=false
RecEncoder={3}
FFFilePath={5}
FFExtension=mp4
FFVBitrate=2500
FFVGOPSize=250
FFUseRescale=false
FFIgnoreCompat=false
FFABitrate=160
RecSplitFileTime=15
RecSplitFileSize=2048
RecRB=true
RecRBTime={6}
RecRBSize={7}
RecRBPrefix=Clip
AudioEncoder=ffmpeg_aac
RecAudioEncoder=ffmpeg_aac
StreamMultiTrackAudioMixes=1

[SimpleOutput]
FilePath={5}
RecFormat2=hybrid_mp4
RecEncoder=nvenc
RecRB=true
RecRBTime={6}
RecRBSize={7}
RecRBPrefix=Clip
",
                canvas.Width, canvas.Height, settings.Fps, settings.Codec, audioKbps, escapedFolder, bufferSec, ramCapMb);

            File.WriteAllText(Path.Combine(profileDir, "basic.ini"), basicIni, new UTF8Encoding(false));

            // Encoder JSON
            string recEncJson = BuildEncoderJson(settings.Codec, settings.QualityPreset, gpu);
            File.WriteAllText(Path.Combine(profileDir, "recordEncoder.json"), recEncJson, new UTF8Encoding(false));

            // Empty streaming service so accidental streaming is impossible
            File.WriteAllText(Path.Combine(profileDir, "service.json"), "{\"type\":\"rtmp_custom\",\"settings\":{\"server\":\"\",\"key\":\"\"}}", new UTF8Encoding(false));

            // Preserve existing mic device_id if Clips.json already exists
            string existingMicId = "default";
            string existingSceneFile = Path.Combine(scenesDir, "Clips.json");
            var js = new JavaScriptSerializer();
            try
            {
                if (File.Exists(existingSceneFile))
                {
                    var old = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(existingSceneFile));
                    if (old != null && old.ContainsKey("AuxAudioDevice1"))
                    {
                        var aux = old["AuxAudioDevice1"] as Dictionary<string, object>;
                        if (aux != null && aux.ContainsKey("settings"))
                        {
                            var st = aux["settings"] as Dictionary<string, object>;
                            if (st != null && st.ContainsKey("device_id") && st["device_id"] != null)
                                existingMicId = st["device_id"].ToString();
                        }
                    }
                }
            }
            catch { }

            // Build scene collection JSON
            var sources = new List<Dictionary<string, object>>();
            var items = new List<Dictionary<string, object>>();
            int itemId = 1;

            foreach (var pm in canvas.Items)
            {
                string srcName = string.Format("{0} ({1}x{2})", pm.Monitor.DeviceName.Replace(@"\\.\", ""), pm.Monitor.Width, pm.Monitor.Height);
                string srcUuid = Guid.NewGuid().ToString();
                sources.Add(new Dictionary<string, object>
                {
                    { "prev_ver", 537001986 },
                    { "name", srcName },
                    { "uuid", srcUuid },
                    { "id", "monitor_capture" },
                    { "versioned_id", "monitor_capture" },
                    { "settings", new Dictionary<string, object>
                        {
                            { "method", 1 }, // DXGI Desktop Duplication (smooth when minimized!)
                            { "monitor_id", pm.Monitor.HardwareId },
                            { "capture_cursor", true }
                        }
                    },
                    { "mixers", 0 }, { "sync", 0 }, { "flags", 0 }, { "volume", 1.0 }, { "balance", 0.5 },
                    { "enabled", true }, { "muted", false }, { "monitoring_type", 0 },
                    { "private_settings", new Dictionary<string, object>() }
                });

                items.Add(new Dictionary<string, object>
                {
                    { "name", srcName },
                    { "source_uuid", srcUuid },
                    { "visible", true },
                    { "locked", true },
                    { "rot", 0.0 },
                    { "scale_ref", new Dictionary<string, object> { { "x", (double)canvas.Width }, { "y", (double)canvas.Height } } },
                    { "align", 5 },
                    { "bounds_type", 0 },
                    { "bounds_align", 0 },
                    { "bounds_crop", false },
                    { "crop_left", 0 }, { "crop_top", 0 }, { "crop_right", 0 }, { "crop_bottom", 0 },
                    { "id", itemId++ },
                    { "group_item_backup", false },
                    { "pos", new Dictionary<string, object> { { "x", (double)pm.X }, { "y", (double)pm.Y } } },
                    { "scale", new Dictionary<string, object> { { "x", 1.0 }, { "y", 1.0 } } },
                    { "bounds", new Dictionary<string, object> { { "x", 0.0 }, { "y", 0.0 } } },
                    { "scale_filter", "disable" },
                    { "blend_method", "default" },
                    { "blend_type", "normal" },
                    { "show_transition", new Dictionary<string, object> { { "duration", 0 } } },
                    { "hide_transition", new Dictionary<string, object> { { "duration", 0 } } },
                    { "private_settings", new Dictionary<string, object>() }
                });
            }

            string sceneName = "Clips Canvas";
            sources.Add(new Dictionary<string, object>
            {
                { "prev_ver", 537001986 },
                { "name", sceneName },
                { "uuid", Guid.NewGuid().ToString() },
                { "id", "scene" },
                { "versioned_id", "scene" },
                { "settings", new Dictionary<string, object>
                    {
                        { "id_counter", itemId - 1 },
                        { "custom_size", false },
                        { "items", items }
                    }
                },
                { "mixers", 0 }, { "sync", 0 }, { "flags", 0 }, { "volume", 1.0 }, { "balance", 0.5 },
                { "enabled", true }, { "muted", false }, { "monitoring_type", 0 },
                { "private_settings", new Dictionary<string, object>() }
            });

            var sceneDoc = new Dictionary<string, object>
            {
                { "name", "Clips" },
                { "current_scene", sceneName },
                { "current_program_scene", sceneName },
                { "scene_order", new[] { new Dictionary<string, object> { { "name", sceneName } } } },
                { "current_transition", "Cut" },
                { "transition_duration", 300 },
                { "transitions", new object[0] },
                { "quick_transitions", new object[0] },
                { "saved_projectors", new object[0] },
                { "scaling_enabled", false },
                { "scaling_level", 0 },
                { "scaling_off_x", 0.0 },
                { "scaling_off_y", 0.0 },
                { "DesktopAudioDevice1", new Dictionary<string, object>
                    {
                        { "prev_ver", 537001986 }, { "name", "Desktop Audio" }, { "uuid", Guid.NewGuid().ToString() },
                        { "id", "wasapi_output_capture" }, { "versioned_id", "wasapi_output_capture" },
                        { "settings", new Dictionary<string, object> { { "device_id", "default" } } },
                        { "mixers", 255 }, { "sync", 0 }, { "flags", 0 }, { "volume", 1.0 }, { "balance", 0.5 },
                        { "enabled", true }, { "muted", false }, { "monitoring_type", 0 },
                        { "private_settings", new Dictionary<string, object>() }
                    }
                },
                { "AuxAudioDevice1", new Dictionary<string, object>
                    {
                        { "prev_ver", 537001986 }, { "name", "Mic/Aux" }, { "uuid", Guid.NewGuid().ToString() },
                        { "id", "wasapi_input_capture" }, { "versioned_id", "wasapi_input_capture" },
                        { "settings", new Dictionary<string, object> { { "device_id", existingMicId } } },
                        { "mixers", 255 }, { "sync", 0 }, { "flags", 0 }, { "volume", 1.0 }, { "balance", 0.5 },
                        { "enabled", true }, { "muted", false }, { "monitoring_type", 0 },
                        { "private_settings", new Dictionary<string, object>() }
                    }
                },
                { "sources", sources }
            };

            File.WriteAllText(existingSceneFile, js.Serialize(sceneDoc), new UTF8Encoding(false));

            // Ensure obs-websocket server is enabled (preserving existing auth & password)
            string wsCfg = Path.Combine(ObsAppData, @"plugin_config\obs-websocket\config.json");
            if (File.Exists(wsCfg))
            {
                try
                {
                    var ws = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(wsCfg));
                    if (ws != null)
                    {
                        ws["server_enabled"] = true;
                        File.WriteAllText(wsCfg, js.Serialize(ws), new UTF8Encoding(false));
                    }
                }
                catch { }
            }

            settings.Save();
        }

        private static string BuildEncoderJson(string codec, string preset, GpuInfo gpu)
        {
            int cqp = preset == "Light" ? 26 : (preset == "High" ? 19 : 23);
            int keyint = preset == "Light" ? 3 : 2;
            int bf = gpu.SupportsHevcBFrames ? 2 : 0;

            if (codec.StartsWith("obs_nvenc_"))
            {
                string nvPreset = preset == "Light" ? "p2" : (preset == "High" ? "p5" : "p3");
                string multipass = preset == "High" ? "qres" : "disabled";
                return string.Format(
                    "{{\"rate_control\":\"CQP\",\"cqp\":{0},\"keyint_sec\":{1},\"preset\":\"{2}\",\"multipass\":\"{3}\",\"tune\":\"hq\",\"lookahead\":false,\"bf\":{4}}}",
                    cqp, keyint, nvPreset, multipass, bf);
            }
            if (codec.StartsWith("amd_amf_"))
            {
                string quality = preset == "Light" ? "speed" : (preset == "High" ? "quality" : "balanced");
                return string.Format(
                    "{{\"rate_control\":\"CQP\",\"cqp\":{0},\"keyint_sec\":{1},\"preset\":\"{2}\",\"bf\":{3}}}",
                    cqp, keyint, quality, bf);
            }
            // Software x264 fallback
            return string.Format(
                "{{\"rate_control\":\"CRF\",\"crf\":{0},\"keyint_sec\":{1},\"preset\":\"veryfast\"}}",
                cqp, keyint);
        }

        public static double EstimateTypicalMbps(int width, int height, int fps, string preset, string codec)
        {
            double mp = (width * (double)height) / 1000000.0;
            double baseRate = mp * 0.52; // Typical desktop/mixed HEVC Mbps per megapixel at 60fps
            if (fps == 30) baseRate *= 0.62;
            if (preset == "Light") baseRate *= 0.72;
            else if (preset == "High") baseRate *= 1.65;
            if (codec.Contains("av1")) baseRate *= 0.78;
            else if (codec.Contains("h264")) baseRate *= 1.45;
            return Math.Max(2.0, baseRate);
        }

        public static double EstimateMaxMbps(int width, int height, int fps, string preset, string codec)
        {
            return EstimateTypicalMbps(width, height, fps, preset, codec) * 2.6;
        }
    }

    public class SetupWizardForm : Form
    {
        private readonly GpuInfo _gpu;
        private readonly List<MonitorInfo> _monitors;
        private readonly CompanionSettings _settings;

        private readonly ComboBox _codecBox;
        private readonly ComboBox _presetBox;
        private readonly ComboBox _fpsBox;
        private readonly NumericUpDown _bufferMinutesBox;
        private readonly CheckedListBox _monitorList;
        private readonly TextBox _folderBox;
        private readonly CheckBox _startupChk;
        private readonly ComboBox _trayColorBox;
        private readonly Label _canvasInfoLabel;
        private readonly Label _impactLabel;
        private readonly Label _warningLabel;
        private readonly Button _applyButton;

        private static string StartupShortcutPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    "OBS Clips Companion.lnk");
            }
        }

        public SetupWizardForm(CompanionSettings currentSettings, bool isFirstRun)
        {
            _settings = currentSettings ?? new CompanionSettings();
            _gpu = HardwareDetector.DetectGpu();
            _monitors = HardwareDetector.DetectMonitors();

            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.5f);
            Text = isFirstRun ? "OBS Clips Companion - First-Time Setup" : "OBS Clips Companion - Settings";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(558, 570);
            BackColor = Color.FromArgb(248, 249, 251);

            int y = 16;

            // Header
            var title = new Label
            {
                Text = isFirstRun ? "Set Up Your Clip Buffer" : "Clip Buffer Settings",
                Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
                Location = new Point(20, y),
                AutoSize = true
            };
            Controls.Add(title);
            y += 30;

            var gpuLabel = new Label
            {
                Text = string.Format("Detected GPU: {0}  ({1})", _gpu.Name, _gpu.Generation),
                ForeColor = Color.FromArgb(60, 70, 85),
                Location = new Point(22, y),
                Size = new Size(516, 22)
            };
            Controls.Add(gpuLabel);
            y += 30;

            // Codec
            Controls.Add(new Label { Text = "Encoder / Codec:", Location = new Point(22, y + 3), AutoSize = true });
            _codecBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(155, y),
                Size = new Size(380, 26)
            };
            int codecIdx = 0;
            for (int i = 0; i < _gpu.SupportedCodecs.Count; i++)
            {
                _codecBox.Items.Add(_gpu.SupportedCodecs[i]);
                if (_gpu.SupportedCodecs[i].Id == _settings.Codec) codecIdx = i;
            }
            if (_codecBox.Items.Count > 0) _codecBox.SelectedIndex = codecIdx;
            Controls.Add(_codecBox);
            y += 34;

            // Quality Preset & FPS row
            Controls.Add(new Label { Text = "Quality Preset:", Location = new Point(22, y + 3), AutoSize = true });
            _presetBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(155, y),
                Size = new Size(165, 26)
            };
            _presetBox.Items.AddRange(new object[] { "Light", "Balanced", "High" });
            _presetBox.SelectedItem = _presetBox.Items.Contains(_settings.QualityPreset) ? _settings.QualityPreset : "Balanced";
            Controls.Add(_presetBox);

            Controls.Add(new Label { Text = "FPS:", Location = new Point(345, y + 3), AutoSize = true });
            _fpsBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(390, y),
                Size = new Size(145, 26)
            };
            _fpsBox.Items.AddRange(new object[] { "60", "30" });
            _fpsBox.SelectedItem = _settings.Fps == 30 ? "30" : "60";
            Controls.Add(_fpsBox);
            y += 34;

            // Buffer Length
            Controls.Add(new Label { Text = "Buffer Length (min):", Location = new Point(22, y + 3), AutoSize = true });
            _bufferMinutesBox = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 30,
                Value = Math.Max(1, Math.Min(30, _settings.BufferMinutes > 0 ? _settings.BufferMinutes : 2)),
                Location = new Point(155, y),
                Size = new Size(90, 26)
            };
            Controls.Add(_bufferMinutesBox);

            var bufHint = new Label
            {
                Text = "(default 2 min — type any value 1–30)",
                ForeColor = Color.FromArgb(100, 110, 125),
                Location = new Point(255, y + 3),
                AutoSize = true
            };
            Controls.Add(bufHint);
            y += 36;

            // Monitors
            Controls.Add(new Label { Text = "Monitors to Record (auto-packed into one canvas):", Location = new Point(22, y), AutoSize = true });
            y += 22;

            _monitorList = new CheckedListBox
            {
                CheckOnClick = true,
                Location = new Point(22, y),
                Size = new Size(513, 108)
            };
            for (int i = 0; i < _monitors.Count; i++)
            {
                var m = _monitors[i];
                bool check = _settings.SelectedMonitorIds.Count > 0
                    ? _settings.SelectedMonitorIds.Contains(m.HardwareId)
                    : m.IsPrimary;
                _monitorList.Items.Add(m, check);
            }
            Controls.Add(_monitorList);
            y += 116;

            // Save folder
            Controls.Add(new Label { Text = "Clips Folder:", Location = new Point(22, y + 3), AutoSize = true });
            _folderBox = new TextBox
            {
                Text = _settings.ClipsFolder,
                Location = new Point(115, y),
                Size = new Size(340, 26)
            };
            Controls.Add(_folderBox);

            var browseBtn = new Button
            {
                Text = "Browse…",
                Location = new Point(462, y - 1),
                Size = new Size(73, 27)
            };
            browseBtn.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { SelectedPath = _folderBox.Text })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        _folderBox.Text = dlg.SelectedPath;
                }
            };
            Controls.Add(browseBtn);
            y += 34;

            _startupChk = new CheckBox
            {
                Text = "Start automatically with Windows",
                Checked = File.Exists(StartupShortcutPath),
                Location = new Point(22, y),
                AutoSize = true
            };
            Controls.Add(_startupChk);

            Controls.Add(new Label
            {
                Text = "Tray icon when recording:",
                Location = new Point(282, y + 2),
                AutoSize = true
            });
            _trayColorBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(442, y - 2),
                Size = new Size(93, 26)
            };
            _trayColorBox.Items.AddRange(new object[] { "Green", "Red" });
            _trayColorBox.SelectedItem = _settings.TrayIconColor == "Red" ? "Red" : "Green";
            Controls.Add(_trayColorBox);
            y += 32;

            // Summary / Estimate Box
            var infoBox = new GroupBox
            {
                Text = "Estimated Canvas && Performance Impact",
                Location = new Point(22, y),
                Size = new Size(513, 102)
            };
            _canvasInfoLabel = new Label { Location = new Point(14, 24), Size = new Size(485, 22) };
            _impactLabel = new Label { Location = new Point(14, 48), Size = new Size(485, 22) };
            _warningLabel = new Label
            {
                Location = new Point(14, 72),
                Size = new Size(485, 22),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(192, 57, 43)
            };
            infoBox.Controls.Add(_canvasInfoLabel);
            infoBox.Controls.Add(_impactLabel);
            infoBox.Controls.Add(_warningLabel);
            Controls.Add(infoBox);
            y += 116;

            // Buttons
            var cancelBtn = new Button
            {
                Text = isFirstRun ? "Exit" : "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(335, y),
                Size = new Size(92, 32)
            };
            Controls.Add(cancelBtn);

            _applyButton = new Button
            {
                Text = "Save && Apply",
                Location = new Point(435, y),
                Size = new Size(100, 32),
                BackColor = Color.FromArgb(46, 204, 113),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _applyButton.FlatAppearance.BorderSize = 0;
            _applyButton.Click += OnApplyClick;
            Controls.Add(_applyButton);

            AcceptButton = _applyButton;
            CancelButton = cancelBtn;

            // Live updates
            _codecBox.SelectedIndexChanged += (s, e) => UpdatePreview();
            _presetBox.SelectedIndexChanged += (s, e) => UpdatePreview();
            _fpsBox.SelectedIndexChanged += (s, e) => UpdatePreview();
            _bufferMinutesBox.ValueChanged += (s, e) => UpdatePreview();
            _monitorList.ItemCheck += (s, e) => BeginInvoke((Action)UpdatePreview);

            UpdatePreview();
        }

        private List<MonitorInfo> GetSelectedMonitors()
        {
            var sel = new List<MonitorInfo>();
            foreach (var obj in _monitorList.CheckedItems)
            {
                var m = obj as MonitorInfo;
                if (m != null) sel.Add(m);
            }
            return sel;
        }

        private void UpdatePreview()
        {
            var codec = _codecBox.SelectedItem as CodecOption;
            var sel = GetSelectedMonitors();
            if (codec == null || sel.Count == 0)
            {
                _canvasInfoLabel.Text = "Select at least one monitor.";
                _impactLabel.Text = "";
                _warningLabel.Text = "At least one monitor must be checked.";
                _applyButton.Enabled = false;
                return;
            }

            var canvas = HardwareDetector.PackMonitors(sel, codec.MaxWidth);
            int fps = _fpsBox.SelectedItem.ToString() == "30" ? 30 : 60;
            string preset = _presetBox.SelectedItem.ToString();
            int mins = (int)_bufferMinutesBox.Value;

            double typMbps = ObsConfigWriter.EstimateTypicalMbps(canvas.Width, canvas.Height, fps, preset, codec.Id);
            double maxMbps = ObsConfigWriter.EstimateMaxMbps(canvas.Width, canvas.Height, fps, preset, codec.Id);
            int bufLowMb = (int)Math.Round((typMbps * mins * 60) / 8.0);
            int bufHighMb = (int)Math.Round((maxMbps * mins * 60) / 8.0);

            // Real measured OBS baseline footprint (Qt + libobs + NVENC + DXGI canvas textures + loaded plugins)
            // Scales gently with canvas megapixels (~520 MB base at 1080p, ~580 MB at 4880x2560)
            double mp = (canvas.Width * (double)canvas.Height) / 1000000.0;
            int obsBaseMb = (int)Math.Round(500 + mp * 6.5);
            int totalLowMb = obsBaseMb + bufLowMb;
            int totalHighMb = obsBaseMb + bufHighMb;

            string rowNote = canvas.UsedTwoRows ? " (2-row grid)" : " (side-by-side)";
            _canvasInfoLabel.Text = string.Format("Canvas: {0}×{1}{2}   |   Codec limit: {3}×{4}",
                canvas.Width, canvas.Height, rowNote, codec.MaxWidth, codec.MaxHeight);

            string perfEst = EstimateGpuImpactText(canvas.Width, canvas.Height, fps, preset, _gpu);
            _impactLabel.Text = string.Format("Est.: {0}  |  RAM: ~{1}–{2} MB (~{3} MB OBS + ~{4}–{5} MB buf)",
                perfEst, totalLowMb, totalHighMb, obsBaseMb, bufLowMb, bufHighMb);

            if (canvas.Width > codec.MaxWidth || canvas.Height > codec.MaxHeight)
            {
                _warningLabel.ForeColor = Color.FromArgb(192, 57, 43);
                _warningLabel.Text = string.Format("⚠ Exceeds {0} max ({1}×{2})! Uncheck a monitor or switch codec.",
                    codec.Id.Contains("h264") ? "H.264" : "encoder", codec.MaxWidth, codec.MaxHeight);
                _applyButton.Enabled = false;
            }
            else if (_gpu.Vendor == "Other")
            {
                _warningLabel.ForeColor = Color.FromArgb(192, 57, 43);
                _warningLabel.Text = "⚠ No NVIDIA/AMD hardware encoder detected — x264 uses higher CPU.";
                _applyButton.Enabled = true;
            }
            else if (_gpu.Vendor == "AMD" && _gpu.Generation.Contains("RDNA 1/2"))
            {
                _warningLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _warningLabel.Text = "Note: Older AMD AMF is slightly heavier; Light or 30 fps is recommended.";
                _applyButton.Enabled = true;
            }
            else if (_gpu.Generation.Contains("Pascal"))
            {
                _warningLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _warningLabel.Text = "Note: GTX 10-series HEVC has no B-frames; buffer RAM may be slightly higher.";
                _applyButton.Enabled = true;
            }
            else if (canvas.Width * (double)canvas.Height > 16000000 && fps == 60 && preset == "High")
            {
                _warningLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _warningLabel.Text = "Heavy canvas + High preset @ 60 fps — Balanced or Light recommended.";
                _applyButton.Enabled = true;
            }
            else
            {
                _warningLabel.ForeColor = Color.FromArgb(39, 174, 96);
                _warningLabel.Text = "✓ Fits comfortably within your GPU's hardware encoder limits.";
                _applyButton.Enabled = true;
            }
        }

        private static string EstimateGpuImpactText(int width, int height, int fps, string preset, GpuInfo gpu)
        {
            double mp = (width * (double)height) / 1000000.0;
            if (gpu.Vendor == "Other") return "10–25% CPU (software)";
            double basePct = 1.0 + (mp / 12.0) * 1.2;
            if (fps == 30) basePct *= 0.65;
            if (preset == "Light") basePct *= 0.75;
            else if (preset == "High") basePct *= 1.45;
            if (gpu.Vendor == "AMD") basePct *= 1.3;
            if (gpu.Generation.Contains("Pascal")) basePct *= 1.25;
            int low = Math.Max(1, (int)Math.Floor(basePct));
            int high = Math.Max(low + 1, (int)Math.Ceiling(basePct + 1.5));
            return string.Format("~{0}–{1}% GPU", low, high);
        }

        private void OnApplyClick(object sender, EventArgs e)
        {
            var codec = _codecBox.SelectedItem as CodecOption;
            var sel = GetSelectedMonitors();
            if (codec == null || sel.Count == 0) return;

            var canvas = HardwareDetector.PackMonitors(sel, codec.MaxWidth);
            _settings.Codec = codec.Id;
            _settings.QualityPreset = _presetBox.SelectedItem.ToString();
            _settings.Fps = _fpsBox.SelectedItem.ToString() == "30" ? 30 : 60;
            _settings.BufferMinutes = (int)_bufferMinutesBox.Value;
            _settings.ClipsFolder = _folderBox.Text.Trim();
            _settings.SelectedMonitorIds = sel.Select(m => m.HardwareId).ToList();
            _settings.TrayIconColor = _trayColorBox.SelectedItem.ToString();
            _settings.CanvasWidth = canvas.Width;
            _settings.CanvasHeight = canvas.Height;
            _settings.CanvasMonitors = canvas.Items.Select(pm => new CanvasMonitorLayout
            {
                Name = !string.IsNullOrEmpty(pm.Monitor.FriendlyName) ? pm.Monitor.FriendlyName : pm.Monitor.DeviceName.Replace(@"\\.\", ""),
                HardwareId = pm.Monitor.HardwareId,
                X = pm.X,
                Y = pm.Y,
                Width = pm.Monitor.Width,
                Height = pm.Monitor.Height
            }).ToList();

            int ramCapMb;
            ObsConfigWriter.ApplySettings(_settings, _gpu, canvas, out ramCapMb);
            ApplyStartupToggle(_startupChk.Checked);
            DialogResult = DialogResult.OK;
            Close();
        }

        private static void ApplyStartupToggle(bool enable)
        {
            string lnkPath = StartupShortcutPath;
            try
            {
                if (enable)
                {
                    string exePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipsCompanion.exe");
                    if (!File.Exists(exePath)) return;
                    Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                    if (shellType == null) return;
                    dynamic shell = Activator.CreateInstance(shellType);
                    dynamic sc = shell.CreateShortcut(lnkPath);
                    sc.TargetPath = exePath;
                    sc.WorkingDirectory = Path.GetDirectoryName(exePath);
                    sc.IconLocation = exePath + ",0";
                    sc.Description = "Instant replay clipping companion for OBS Studio";
                    sc.Save();
                    Marshal.ReleaseComObject(sc);
                    Marshal.ReleaseComObject(shell);
                }
                else if (File.Exists(lnkPath))
                {
                    File.Delete(lnkPath);
                }
            }
            catch { }
        }
    }
}
