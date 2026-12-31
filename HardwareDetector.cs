using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ObsClipsCompanion
{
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

        public static string FindObsExePath(string configuredOverride = null)
        {
            // 1. User-configured override
            if (!string.IsNullOrEmpty(configuredOverride) && File.Exists(configuredOverride))
                return configuredOverride;

            // 2. Currently running obs64.exe
            try
            {
                foreach (var p in Process.GetProcessesByName("obs64"))
                {
                    try
                    {
                        if (p.MainModule != null && File.Exists(p.MainModule.FileName))
                            return p.MainModule.FileName;
                    }
                    catch { }
                }
            }
            catch (Exception ex) { AppLog.Error("Failed probing running OBS process", ex); }

            // 3. Official Windows Registry key (installer sets this on any drive)
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var sub in new[] { @"SOFTWARE\OBS Studio", @"SOFTWARE\WOW6432Node\OBS Studio" })
                {
                    try
                    {
                        using (var key = root.OpenSubKey(sub))
                        {
                            if (key != null)
                            {
                                var installDir = key.GetValue("") as string;
                                if (!string.IsNullOrEmpty(installDir))
                                {
                                    string exe = Path.Combine(installDir, @"bin\64bit\obs64.exe");
                                    if (File.Exists(exe)) return exe;
                                }
                            }
                        }
                    }
                    catch (Exception ex) { AppLog.Error("Failed reading OBS registry key " + sub, ex); }
                }
            }

            // 4. Common install folders (Program Files, x86, Steam default)
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string[] candidates = new[]
            {
                Path.Combine(progFiles, @"obs-studio\bin\64bit\obs64.exe"),
                Path.Combine(progFilesX86, @"obs-studio\bin\64bit\obs64.exe"),
                Path.Combine(progFilesX86, @"Steam\steamapps\common\OBS Studio\bin\64bit\obs64.exe"),
                Path.Combine(progFiles, @"Steam\steamapps\common\OBS Studio\bin\64bit\obs64.exe")
            };
            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }

            // 5. Steam libraryfolders.vdf (non-C: Steam libraries)
            string steamLibVdf = Path.Combine(progFilesX86, @"Steam\steamapps\libraryfolders.vdf");
            if (File.Exists(steamLibVdf))
            {
                try
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(steamLibVdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string libPath = m.Groups[1].Value.Replace(@"\\", @"\");
                        string exe = Path.Combine(libPath, @"steamapps\common\OBS Studio\bin\64bit\obs64.exe");
                        if (File.Exists(exe)) return exe;
                    }
                }
                catch (Exception ex) { AppLog.Error("Failed parsing Steam libraryfolders.vdf", ex); }
            }

            // 6. PATH
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var dir in pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string exe = Path.Combine(dir.Trim(), "obs64.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }

            return null;
        }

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
            catch (Exception ex)
            {
                AppLog.Error("GPU WMI detection failed", ex);
            }

            string picked = names.FirstOrDefault(n => n.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault(n => n.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault(n => n.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault(n => n.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0)
                         ?? names.FirstOrDefault()
                         ?? "Unknown GPU";

            info.Name = picked;
            string upper = picked.ToUpperInvariant();

            if (upper.Contains("NVIDIA") || upper.Contains("GEFORCE") || upper.Contains("RTX") || upper.Contains("GTX"))
            {
                info.Vendor = "NVIDIA";
                if (Regex.IsMatch(upper, @"\bRTX\s*50\d\d"))
                {
                    info.Generation = "Blackwell (RTX 50)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_av1_tex", Label = "NVENC AV1 - 8K max, smallest buffer", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (Regex.IsMatch(upper, @"\bRTX\s*40\d\d"))
                {
                    info.Generation = "Ada Lovelace (RTX 40)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_av1_tex", Label = "NVENC AV1 - 8K max, smallest buffer", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (Regex.IsMatch(upper, @"\bRTX\s*30\d\d"))
                {
                    info.Generation = "Ampere (RTX 30)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (Regex.IsMatch(upper, @"\b(RTX\s*20\d\d|GTX\s*16\d\d)"))
                {
                    info.Generation = "Turing (RTX 20 / GTX 16)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else if (Regex.IsMatch(upper, @"\bGTX\s*10\d\d"))
                {
                    info.Generation = "Pascal (GTX 10)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max, no B-frames", MaxWidth = 8192, MaxHeight = 8192 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_nvenc_hevc_tex";
                }
                else
                {
                    info.Generation = "Legacy NVIDIA (NVENC)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_h264_tex", Label = "NVENC H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_nvenc_hevc_tex", Label = "NVENC HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 8192 });
                    info.DefaultCodec = "obs_nvenc_h264_tex";
                }
            }
            else if (upper.Contains("AMD") || upper.Contains("RADEON"))
            {
                info.Vendor = "AMD";
                // Parse 3-digit vs 4-digit RX model number accurately (RX 570/580 = Polaris, RX 5700 = RDNA 1)
                var rxMatch = Regex.Match(upper, @"\bRX\s*(\d{3,4})");
                int rxNum = 0;
                if (rxMatch.Success) int.TryParse(rxMatch.Groups[1].Value, out rxNum);

                if (rxNum >= 7000)
                {
                    info.Generation = "RDNA 3/4 (AMD AMF)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) - 8K×4K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_av1", Label = "AMF AV1 - 8K×4K max, smallest buffer", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 - 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_hevc";
                }
                else if (rxNum >= 5000)
                {
                    info.Generation = "RDNA 1/2 (AMD AMF)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) - 8K×4K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 - 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_hevc";
                }
                else
                {
                    info.Generation = "Polaris / Legacy AMD (AMF)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_h264", Label = "AMF H.264 - 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "amd_amf_hevc", Label = "AMF HEVC (H.265) - 4K max", MaxWidth = 4096, MaxHeight = 2160 });
                    info.DefaultCodec = "amd_amf_h264";
                }
            }
            else if (upper.Contains("INTEL"))
            {
                info.Vendor = "Intel";
                if (upper.Contains("ARC"))
                {
                    info.Generation = "Intel Arc (QuickSync)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_hevc", Label = "QuickSync HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_av1", Label = "QuickSync AV1 - 8K max, smallest buffer", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_v2", Label = "QuickSync H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_qsv11_hevc";
                }
                else if (upper.Contains("IRIS XE") || Regex.IsMatch(upper, @"\bUHD\s*(GRAPHICS\s*)?7\d\d"))
                {
                    info.Generation = "Intel Iris Xe / UHD 7xx (QuickSync)";
                    info.SupportsHevcBFrames = true;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_hevc", Label = "QuickSync HEVC (H.265) - 8K max", MaxWidth = 8192, MaxHeight = 4352 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_v2", Label = "QuickSync H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_qsv11_hevc";
                }
                else
                {
                    info.Generation = "Older Intel iGPU (QuickSync)";
                    info.SupportsHevcBFrames = false;
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_v2", Label = "QuickSync H.264 - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.SupportedCodecs.Add(new CodecOption { Id = "obs_qsv11_hevc", Label = "QuickSync HEVC (H.265) - 4K max", MaxWidth = 4096, MaxHeight = 4096 });
                    info.DefaultCodec = "obs_qsv11_v2";
                }
            }
            else
            {
                info.Vendor = "Other";
                info.Generation = "Software fallback (x264)";
                info.SupportedCodecs.Add(new CodecOption { Id = "obs_x264", Label = "x264 (CPU - higher usage)", MaxWidth = 8192, MaxHeight = 8192 });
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

                        string key = inst.ToUpperInvariant();
                        if (key.StartsWith("DISPLAY\\")) key = key.Substring("DISPLAY\\".Length);
                        int under = key.LastIndexOf('_');
                        if (under > 0) key = key.Substring(0, under);
                        map[key] = name;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Could not read EDID monitor names: " + ex.Message);
            }
            return map;
        }

        private static string MatchEdidName(Dictionary<string, string> edidMap, string hwId, string fallback)
        {
            if (edidMap.Count == 0 || string.IsNullOrEmpty(hwId)) return fallback;
            string norm = hwId.ToUpperInvariant();
            if (norm.StartsWith(@"\\?\DISPLAY#")) norm = norm.Substring(@"\\?\DISPLAY#".Length);
            int brace = norm.IndexOf("#{");
            if (brace > 0) norm = norm.Substring(0, brace);
            norm = norm.Replace('#', '\\');

            string name;
            return edidMap.TryGetValue(norm, out name) ? name : fallback;
        }

        public static List<int> FindClipsObsPids(int trackedPid)
        {
            var pids = new List<int>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'obs64.exe'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        int pid = Convert.ToInt32(obj["ProcessId"]);
                        string cmd = obj["CommandLine"] != null ? obj["CommandLine"].ToString() : "";
                        bool isClipsCmd = Regex.IsMatch(cmd, @"--profile\s+(""?Clips""?)(\s|$)", RegexOptions.IgnoreCase);
                        if (isClipsCmd || (trackedPid > 0 && pid == trackedPid))
                            pids.Add(pid);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed querying obs64.exe command lines", ex);
                if (trackedPid > 0) pids.Add(trackedPid);
            }
            return pids.Distinct().ToList();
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

            var sorted = monitors.OrderByDescending(m => m.Height).ToList();
            if (sorted.Count == 3)
            {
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
            foreach (var it in result.Items)
            {
                if (it.Y > 0) it.Y = row1H;
            }
            result.Width = Math.Max(row1W, row2W);
            result.Height = row1H + row2H;
            result.UsedTwoRows = true;
            return result;
        }

        // Core Audio COM interfaces to enumerate active capture devices with exact OBS WASAPI endpoint IDs
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr interfacePtr);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pointerValue;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        public static List<AudioDeviceInfo> DetectMicrophones()
        {
            return DetectAudioDevices(1, "Default Microphone", "None (No Mic)");
        }

        public static List<AudioDeviceInfo> DetectSpeakers()
        {
            return DetectAudioDevices(0, "Default Speakers / Output", "None (No Desktop Audio)");
        }

        // dataFlow: 0 = eRender (speakers/output), 1 = eCapture (microphones/input)
        private static List<AudioDeviceInfo> DetectAudioDevices(int dataFlow, string defaultLabel, string noneLabel)
        {
            var list = new List<AudioDeviceInfo>
            {
                new AudioDeviceInfo { Id = "default", Name = defaultLabel },
                new AudioDeviceInfo { Id = "none", Name = noneLabel }
            };

            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDeviceCollection collection;
                // DEVICE_STATE_ACTIVE = 1
                if (enumerator.EnumAudioEndpoints(dataFlow, 1, out collection) != 0 || collection == null)
                    return list;

                int count;
                collection.GetCount(out count);
                // PKEY_Device_FriendlyName
                var nameKey = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };

                for (int i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    IPropertyStore store = null;
                    try
                    {
                        if (collection.Item(i, out dev) != 0 || dev == null) continue;
                        string id;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;

                        string friendly = id;
                        if (dev.OpenPropertyStore(0, out store) == 0 && store != null)
                        {
                            PROPVARIANT val;
                            if (store.GetValue(ref nameKey, out val) == 0)
                            {
                                if (val.vt == 31 && val.pointerValue != IntPtr.Zero) // VT_LPWSTR
                                    friendly = Marshal.PtrToStringUni(val.pointerValue) ?? id;
                                PropVariantClear(ref val);
                            }
                        }

                        list.Add(new AudioDeviceInfo { Id = id, Name = friendly });
                    }
                    finally
                    {
                        if (store != null) Marshal.ReleaseComObject(store);
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }

                Marshal.ReleaseComObject(collection);
                Marshal.ReleaseComObject(enumerator);
            }
            catch (Exception ex)
            {
                string kind = dataFlow == 1 ? "microphones" : "speakers";
                AppLog.Warn("Failed enumerating " + kind + ": " + ex.Message);
            }

            return list;
        }
    }
}
