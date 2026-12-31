using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ObsClipsCompanion
{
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

                        int parsed;
                        if (section == "[Video]")
                        {
                            if (line.StartsWith("BaseCX=") && int.TryParse(line.Substring(7).Trim(), out parsed))
                                settings.CanvasWidth = parsed;
                            else if (line.StartsWith("BaseCY=") && int.TryParse(line.Substring(7).Trim(), out parsed))
                                settings.CanvasHeight = parsed;
                            else if (line.StartsWith("FPSCommon=") && int.TryParse(line.Substring(10).Trim(), out parsed) && (parsed == 30 || parsed == 60))
                                settings.Fps = parsed;
                        }
                        else if (section == "[AdvOut]")
                        {
                            if (line.StartsWith("RecRBTime=") && int.TryParse(line.Substring(10).Trim(), out parsed) && parsed >= 60)
                                settings.BufferMinutes = Math.Max(1, Math.Min(30, (int)Math.Round(parsed / 60.0)));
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
                            else if (line.StartsWith("RecFormat2="))
                            {
                                string fmt = line.Substring(11).Trim();
                                if (fmt == "hybrid_mp4" || fmt == "mkv" || fmt == "mp4" || fmt == "mov")
                                    settings.RecordingFormat = fmt;
                            }
                            else if (line.StartsWith("RecTracks=") && int.TryParse(line.Substring(10).Trim(), out parsed))
                            {
                                settings.SeparateAudioTracks = (parsed & 6) != 0;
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
                        if (enc.ContainsKey("cqp")) int.TryParse(enc["cqp"].ToString(), out q);
                        else if (enc.ContainsKey("crf")) int.TryParse(enc["crf"].ToString(), out q);
                        if (q >= 25) settings.QualityPreset = "Light";
                        else if (q > 0 && q <= 20) settings.QualityPreset = "High";
                        else if (q > 0) settings.QualityPreset = "Balanced";
                    }
                }

                string sceneFile = Path.Combine(ObsAppData, @"basic\scenes\Clips.json");
                if (File.Exists(sceneFile))
                {
                    var js = new JavaScriptSerializer();
                    var doc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(sceneFile));
                    if (doc != null && doc.ContainsKey("DesktopAudioDevice1"))
                    {
                        var desk = doc["DesktopAudioDevice1"] as Dictionary<string, object>;
                        if (desk != null)
                        {
                            bool muted = desk.ContainsKey("muted") && Convert.ToBoolean(desk["muted"]);
                            if (muted)
                                settings.DesktopAudioDeviceId = "none";
                            else if (desk.ContainsKey("settings"))
                            {
                                var st = desk["settings"] as Dictionary<string, object>;
                                if (st != null && st.ContainsKey("device_id") && st["device_id"] != null)
                                    settings.DesktopAudioDeviceId = st["device_id"].ToString();
                            }
                        }
                    }
                    if (doc != null && doc.ContainsKey("AuxAudioDevice1"))
                    {
                        var aux = doc["AuxAudioDevice1"] as Dictionary<string, object>;
                        if (aux != null)
                        {
                            bool muted = aux.ContainsKey("muted") && Convert.ToBoolean(aux["muted"]);
                            if (muted)
                                settings.MicDeviceId = "none";
                            else if (aux.ContainsKey("settings"))
                            {
                                var st = aux["settings"] as Dictionary<string, object>;
                                if (st != null && st.ContainsKey("device_id") && st["device_id"] != null)
                                    settings.MicDeviceId = st["device_id"].ToString();
                            }
                        }
                    }
                }

                PlayerHelper.EnsureCanvasLayoutLoaded(settings);
                if (settings.CanvasMonitors != null && settings.CanvasMonitors.Count > 0)
                    settings.SelectedMonitorIds = settings.CanvasMonitors.Select(m => m.HardwareId).ToList();

                settings.Save();
                AppLog.Info("Recovered companion settings from existing OBS Clips profile.");
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed syncing settings from OBS Clips profile", ex);
            }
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
            catch (Exception ex)
            {
                AppLog.Error("Failed reading OBS global.ini for previous profile", ex);
            }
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
            if (settings.BufferMinutes >= 5 && ramCapMb < 1536) ramCapMb = 1536;

            int audioKbps = settings.QualityPreset == "Light" ? 128 : 192;
            int recTracks = settings.SeparateAudioTracks ? 7 : 1; // 7 = Tracks 1+2+3 (Mix/Desktop/Mic), 1 = Track 1 only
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
RecTracks={9}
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
Track2Bitrate={4}
Track3Bitrate={4}
Track4Bitrate=192
Track5Bitrate=192
Track6Bitrate=192
ApplyServiceSettings=true
UseRescale=false
RecFilePath={5}
RecFormat2={8}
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
RecFormat2={8}
RecEncoder=nvenc
RecRB=true
RecRBTime={6}
RecRBSize={7}
RecRBPrefix=Clip
",
                canvas.Width, canvas.Height, settings.Fps, settings.Codec, audioKbps, escapedFolder, bufferSec, ramCapMb, settings.RecordingFormat, recTracks);

            File.WriteAllText(Path.Combine(profileDir, "basic.ini"), basicIni, new UTF8Encoding(false));

            string recEncJson = BuildEncoderJson(settings.Codec, settings.QualityPreset, gpu);
            File.WriteAllText(Path.Combine(profileDir, "recordEncoder.json"), recEncJson, new UTF8Encoding(false));

            File.WriteAllText(Path.Combine(profileDir, "service.json"), "{\"type\":\"rtmp_custom\",\"settings\":{\"server\":\"\",\"key\":\"\"}}", new UTF8Encoding(false));

            string existingMicId = !string.IsNullOrEmpty(settings.MicDeviceId) ? settings.MicDeviceId : "default";
            bool micMuted = existingMicId.Equals("none", StringComparison.OrdinalIgnoreCase);
            string obsMicId = micMuted ? "default" : existingMicId;

            string existingDesktopId = !string.IsNullOrEmpty(settings.DesktopAudioDeviceId) ? settings.DesktopAudioDeviceId : "default";
            bool desktopMuted = existingDesktopId.Equals("none", StringComparison.OrdinalIgnoreCase);
            string obsDesktopId = desktopMuted ? "default" : existingDesktopId;
            string sceneFilePath = Path.Combine(scenesDir, "Clips.json");
            var js = new JavaScriptSerializer();

            // Load existing Clips.json if present so manual OBS tweaks (filters, gain, extra overlays) are preserved
            Dictionary<string, object> sceneDoc = null;
            if (File.Exists(sceneFilePath))
            {
                try { sceneDoc = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(sceneFilePath)); }
                catch (Exception ex) { AppLog.Warn("Could not parse existing Clips.json; regenerating: " + ex.Message); }
            }

            string sceneName = "Clips Canvas";
            if (sceneDoc != null && sceneDoc.ContainsKey("current_scene") && sceneDoc["current_scene"] != null)
                sceneName = sceneDoc["current_scene"].ToString();

            var preservedSources = new List<Dictionary<string, object>>();
            var preservedItems = new List<Dictionary<string, object>>();
            var oldMonitorSourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, object> existingSceneObj = null;

            if (sceneDoc != null && sceneDoc.ContainsKey("sources"))
            {
                var oldSources = sceneDoc["sources"] as System.Collections.ArrayList;
                if (oldSources != null)
                {
                    foreach (object rawSrc in oldSources)
                    {
                        var src = rawSrc as Dictionary<string, object>;
                        if (src == null) continue;
                        string id = src.ContainsKey("id") ? src["id"].ToString() : "";
                        string name = src.ContainsKey("name") ? src["name"].ToString() : "";
                        if (id == "monitor_capture")
                            oldMonitorSourceNames.Add(name);
                        else if (id == "scene" && name == sceneName)
                            existingSceneObj = src;
                        else
                            preservedSources.Add(src);
                    }
                }
            }

            if (existingSceneObj != null && existingSceneObj.ContainsKey("settings"))
            {
                var st = existingSceneObj["settings"] as Dictionary<string, object>;
                if (st != null && st.ContainsKey("items"))
                {
                    var oldItems = st["items"] as System.Collections.ArrayList;
                    if (oldItems != null)
                    {
                        foreach (object rawItem in oldItems)
                        {
                            var it = rawItem as Dictionary<string, object>;
                            if (it == null) continue;
                            string itemName = it.ContainsKey("name") ? it["name"].ToString() : "";
                            if (!oldMonitorSourceNames.Contains(itemName))
                                preservedItems.Add(it);
                        }
                    }
                }
            }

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
                            { "method", 1 },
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

            // Re-attach preserved user overlays on top of monitor captures
            foreach (var extraItem in preservedItems)
            {
                extraItem["id"] = itemId++;
                items.Add(extraItem);
            }
            sources.AddRange(preservedSources);

            if (existingSceneObj != null)
            {
                var st = existingSceneObj["settings"] as Dictionary<string, object> ?? new Dictionary<string, object>();
                st["id_counter"] = itemId - 1;
                st["items"] = items;
                existingSceneObj["settings"] = st;
                sources.Add(existingSceneObj);
            }
            else
            {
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
            }

            if (sceneDoc == null)
            {
                sceneDoc = new Dictionary<string, object>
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
                    { "scaling_off_y", 0.0 }
                };
            }

            int deskMixers = settings.SeparateAudioTracks ? 3 : 1; // Track 1 (Mix) + Track 2 (Desktop)
            int micMixers = settings.SeparateAudioTracks ? 5 : 1;  // Track 1 (Mix) + Track 3 (Mic)

            sceneDoc["DesktopAudioDevice1"] = UpdateAudioDeviceNode(
                sceneDoc.ContainsKey("DesktopAudioDevice1") ? sceneDoc["DesktopAudioDevice1"] as Dictionary<string, object> : null,
                "Desktop Audio", "wasapi_output_capture", obsDesktopId, !desktopMuted, desktopMuted, deskMixers);

            sceneDoc["AuxAudioDevice1"] = UpdateAudioDeviceNode(
                sceneDoc.ContainsKey("AuxAudioDevice1") ? sceneDoc["AuxAudioDevice1"] as Dictionary<string, object> : null,
                "Mic/Aux", "wasapi_input_capture", obsMicId, !micMuted, micMuted, micMixers);

            sceneDoc["sources"] = sources;

            File.WriteAllText(sceneFilePath, js.Serialize(sceneDoc), new UTF8Encoding(false));

            string wsCfg = Path.Combine(ObsAppData, @"plugin_config\obs-websocket\config.json");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(wsCfg));
                if (File.Exists(wsCfg))
                {
                    var ws = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(wsCfg));
                    if (ws != null)
                    {
                        ws["server_enabled"] = true;
                        File.WriteAllText(wsCfg, js.Serialize(ws), new UTF8Encoding(false));
                    }
                }
                else
                {
                    // Fresh OBS install never opened before: create default obs-websocket v5 config with auth enabled
                    var defaultWs = new Dictionary<string, object>
                    {
                        { "alerts_enabled", false },
                        { "auth_required", true },
                        { "first_load", false },
                        { "server_enabled", true },
                        { "server_password", GenerateRandomPassword(16) },
                        { "server_port", 4455 }
                    };
                    File.WriteAllText(wsCfg, js.Serialize(defaultWs), new UTF8Encoding(false));
                    AppLog.Info("Created initial obs-websocket config.json for fresh OBS install.");
                }
            }
            catch (Exception ex) { AppLog.Error("Failed configuring obs-websocket config.json", ex); }

            settings.Save();
            AppLog.Info(string.Format("Applied settings: {0}x{1} @ {2}fps, {3}, {4}, {5} min buffer, cap {6} MB",
                canvas.Width, canvas.Height, settings.Fps, settings.Codec, settings.QualityPreset, settings.BufferMinutes, ramCapMb));
        }

        private static string GenerateRandomPassword(int length)
        {
            const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            var bytes = new byte[length];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
                sb.Append(chars[bytes[i] % chars.Length]);
            return sb.ToString();
        }

        private static Dictionary<string, object> UpdateAudioDeviceNode(
            Dictionary<string, object> existing, string defaultName, string sourceId,
            string deviceId, bool enabled, bool muted, int mixers)
        {
            if (existing == null)
            {
                existing = new Dictionary<string, object>
                {
                    { "prev_ver", 537001986 }, { "name", defaultName }, { "uuid", Guid.NewGuid().ToString() },
                    { "id", sourceId }, { "versioned_id", sourceId },
                    { "mixers", mixers }, { "sync", 0 }, { "flags", 0 }, { "volume", 1.0 }, { "balance", 0.5 },
                    { "monitoring_type", 0 }, { "private_settings", new Dictionary<string, object>() }
                };
            }

            var st = existing.ContainsKey("settings") ? existing["settings"] as Dictionary<string, object> : null;
            if (st == null) st = new Dictionary<string, object>();
            st["device_id"] = deviceId;
            existing["settings"] = st;
            existing["enabled"] = enabled;
            existing["muted"] = muted;
            existing["mixers"] = mixers;
            return existing;
        }

        public static string BuildEncoderJson(string codec, string preset, GpuInfo gpu)
        {
            int cqp = preset == "Light" ? 26 : (preset == "High" ? 19 : 23);
            int keyint = preset == "Light" ? 3 : 2;
            // H.264 supports B-frames on all modern/older hardware encoders; only HEVC/AV1 need the capability flag
            bool isH264 = codec.Contains("h264") || codec == "obs_qsv11_v2";
            int bf = isH264 ? 2 : (gpu.SupportsHevcBFrames ? 2 : 0);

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
            if (codec.StartsWith("obs_qsv11_"))
            {
                string targetUsage = preset == "Light" ? "TU7" : (preset == "High" ? "TU2" : "TU4");
                return string.Format(
                    "{{\"rate_control\":\"ICQ\",\"icq_quality\":{0},\"keyint_sec\":{1},\"target_usage\":\"{2}\",\"bframes\":{3}}}",
                    cqp, keyint, targetUsage, bf);
            }
            return string.Format(
                "{{\"rate_control\":\"CRF\",\"crf\":{0},\"keyint_sec\":{1},\"preset\":\"veryfast\"}}",
                cqp, keyint);
        }

        public static double EstimateTypicalMbps(int width, int height, int fps, string preset, string codec)
        {
            double mp = (width * (double)height) / 1000000.0;
            double baseRate = mp * 0.52;
            if (fps == 30) baseRate *= 0.62;
            if (preset == "Light") baseRate *= 0.72;
            else if (preset == "High") baseRate *= 1.65;
            if (codec.Contains("av1")) baseRate *= 0.78;
            else if (codec.Contains("h264") || codec == "obs_qsv11_v2") baseRate *= 1.45;
            return Math.Max(2.0, baseRate);
        }

        public static double EstimateMaxMbps(int width, int height, int fps, string preset, string codec)
        {
            return EstimateTypicalMbps(width, height, fps, preset, codec) * 2.6;
        }
    }
}
