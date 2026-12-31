using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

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

    public class CompanionSettings
    {
        public string ClipsFolder { get; set; }
        public int BufferMinutes { get; set; }
        public int Fps { get; set; }
        public string QualityPreset { get; set; } // "Light", "Balanced", "High"
        public string Codec { get; set; }
        public List<string> SelectedMonitorIds { get; set; }
        public string PreviousProfile { get; set; }
        public string PreviousCollection { get; set; }
        public int CanvasWidth { get; set; }
        public int CanvasHeight { get; set; }
        public List<CanvasMonitorLayout> CanvasMonitors { get; set; }
        public string TrayIconColor { get; set; } // "Green" or "Red"
        public string ObsExePath { get; set; }    // Optional override for custom/portable OBS
        public string RecordingFormat { get; set; } // "hybrid_mp4", "mkv", "mp4", "mov"
        public string MicDeviceId { get; set; }   // "default", "none", or WASAPI endpoint ID
        public string DesktopAudioDeviceId { get; set; } // "default", "none", or WASAPI endpoint ID
        public bool AllowPcSleep { get; set; }
        public string SaveHotkey { get; set; }           // e.g. "Ctrl+Alt+S", "F10", "None"
        public bool SeparateAudioTracks { get; set; }    // True = Track 1 Mixed, Track 2 Desktop, Track 3 Mic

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
            ObsExePath = "";
            RecordingFormat = "hybrid_mp4";
            MicDeviceId = "default";
            DesktopAudioDeviceId = "default";
            AllowPcSleep = false;
            SaveHotkey = "Ctrl+Alt+S";
            SeparateAudioTracks = true;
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
            string pathToRead = File.Exists(SettingsPath)
                ? SettingsPath
                : (File.Exists(LegacySettingsPath) ? LegacySettingsPath : null);

            if (pathToRead != null)
            {
                try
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
                        if (s.ObsExePath == null) s.ObsExePath = "";
                        if (s.RecordingFormat != "hybrid_mp4" && s.RecordingFormat != "mkv" && s.RecordingFormat != "mp4" && s.RecordingFormat != "mov")
                            s.RecordingFormat = "hybrid_mp4";
                        if (string.IsNullOrEmpty(s.MicDeviceId)) s.MicDeviceId = "default";
                        if (string.IsNullOrEmpty(s.DesktopAudioDeviceId)) s.DesktopAudioDeviceId = "default";
                        if (string.IsNullOrEmpty(s.SaveHotkey)) s.SaveHotkey = "Ctrl+Alt+S";
                        result = s;
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Error("Failed to read settings from " + pathToRead, ex);
                }
            }

            if (result == null) result = new CompanionSettings();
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
            catch (Exception ex)
            {
                AppLog.Error("Failed to save settings to " + SettingsPath, ex);
            }
        }
    }

    public class AudioDeviceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }

        public override string ToString() { return Name; }
    }

    public class GpuInfo
    {
        public string Name { get; set; }
        public string Vendor { get; set; }       // "NVIDIA", "AMD", "Intel", "Other"
        public string Generation { get; set; }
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
}
