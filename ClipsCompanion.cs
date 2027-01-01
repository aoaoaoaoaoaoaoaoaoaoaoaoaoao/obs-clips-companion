using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ObsClipsCompanion
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\OBSClipsCompanion", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("OBS Clips Companion is already running in the system tray.",
                        "OBS Clips Companion", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var settings = CompanionSettings.Load();
                ObsConfigWriter.CapturePreviousProfileIfNeeded(settings);

                if (!ObsConfigWriter.ClipsProfileExists())
                {
                    using (var wizard = new SetupWizardForm(settings, true))
                    {
                        if (wizard.ShowDialog() != DialogResult.OK)
                            return;
                    }
                }

                Application.Run(new CompanionContext(settings));
            }
        }
    }

    public class CompanionContext : ApplicationContext
    {
        private const string ObsProfile = "Clips";
        private const string ObsCollection = "Clips";
        private static readonly string LastClipStateFile = Path.Combine(CompanionSettings.DataDir, "last_clip.txt");
        private static readonly string[] VideoExtensions = new[] { ".mp4", ".mkv", ".mov" };

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private const int HOTKEY_ID = 0x5142;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const int WM_HOTKEY = 0x0312;

        private readonly CompanionSettings _settings;
        private readonly HotkeyWindow _hotkeyWindow;
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _saveItem;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _openLastItem;
        private readonly ToolStripMenuItem _switchPrevItem;

        private readonly Icon _iconBufferingGreen;
        private readonly Icon _iconBufferingRed;
        private readonly Icon _iconSaving;
        private readonly Icon _iconPerfWarning;
        private readonly Icon _iconConnecting;
        private readonly Icon _iconStopped;

        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

        private ClientWebSocket _ws;
        private volatile bool _connected = false;
        private volatile bool _buffering = false;
        private volatile bool _exiting = false;
        private bool _dialogOpen = false;
        private string _lastClipPath = null;
        private string _lastWsError = null;
        private int _reqCounter = 1;
        private int _launchedObsPid = 0;
        private DateTime? _bufferStartedUtc = null;
        private DateTime? _savingStartedUtc = null;
        private volatile bool _saving = false;
        private volatile bool _perfWarning = false;
        private int _perfSkipPct = 0;
        private int _cleanPollCount = 0;
        private long _prevOutputTotal = -1;
        private long _prevOutputSkipped = -1;
        private long _prevRenderTotal = -1;
        private long _prevRenderSkipped = -1;
        private double _obsMemoryMb = -1;
        private readonly System.Windows.Forms.Timer _tooltipTimer;

        public CompanionContext(CompanionSettings settings)
        {
            _settings = settings ?? CompanionSettings.Load();
            AppLog.Info("Companion started.");

            _iconBufferingGreen = CreateStatusIcon(Color.FromArgb(46, 204, 113));
            _iconBufferingRed = CreateStatusIcon(Color.FromArgb(235, 87, 87));
            _iconSaving = CreateStatusIcon(Color.FromArgb(155, 89, 182));       // Purple while saving
            _iconPerfWarning = CreateStatusIcon(Color.FromArgb(230, 126, 34));  // Orange on frame drops
            _iconConnecting = CreateStatusIcon(Color.FromArgb(241, 196, 15));
            _iconStopped = CreateStatusIcon(Color.FromArgb(149, 165, 166));

            _statusItem = new ToolStripMenuItem("Status: Starting...") { Enabled = false };
            _saveItem = new ToolStripMenuItem("Save Replay (" + _settings.SaveHotkey + ")", null, (s, e) => SaveReplayAsync());
            _saveItem.Font = new Font(_saveItem.Font, FontStyle.Bold);
            _toggleItem = new ToolStripMenuItem("Start Replay Buffer", null, (s, e) => ToggleReplayBufferAsync());
            _openLastItem = new ToolStripMenuItem("Open Last Clip") { Enabled = false };
            _openLastItem.Click += (s, e) => OpenLastClip();
            _openLastItem.DropDownOpening += (s, e) => RebuildViewLastSubmenu();

            string prevLabel = !string.IsNullOrEmpty(_settings.PreviousProfile)
                ? "Stop Clipping → " + _settings.PreviousProfile
                : "Stop Clipping (No Previous Profile)";
            _switchPrevItem = new ToolStripMenuItem(prevLabel, null, (s, e) => SwitchToPreviousProfile())
            {
                Enabled = !string.IsNullOrEmpty(_settings.PreviousProfile)
            };

            var menu = new ContextMenuStrip();
            menu.Opening += (s, e) => RefreshBufferingStatusText();
            menu.Items.Add(_statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_saveItem);
            menu.Items.Add(_toggleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Browse Clips…", null, (s, e) => OpenClipsBrowser());
            menu.Items.Add(_openLastItem);
            menu.Items.Add("Open Clips Folder", null, (s, e) => OpenClipsFolder());
            menu.Items.Add("Settings…", null, (s, e) => OpenSettings());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_switchPrevItem);
            menu.Items.Add("Quit Companion", null, (s, e) => ExitApp(false));
            menu.Items.Add("Quit Companion + Stop OBS", null, (s, e) => ExitApp(true));

            _trayIcon = new NotifyIcon
            {
                Icon = _iconConnecting,
                Text = "OBS Clips Companion - Starting...",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => SaveReplayAsync();

            _hotkeyWindow = new HotkeyWindow(OnHotkeyPressed);
            RegisterConfiguredHotkey();
            _tooltipTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _tooltipTimer.Tick += async (s, e) =>
            {
                if (_saving && _savingStartedUtc.HasValue && (DateTime.UtcNow - _savingStartedUtc.Value).TotalSeconds > 20)
                {
                    _saving = false;
                    _savingStartedUtc = null;
                }
                if (_connected && _buffering)
                {
                    RefreshBufferingStatusText();
                    try { await SendRequest("GetStats", null, _cts.Token); }
                    catch { }
                }
            };
            _tooltipTimer.Start();
            LoadLastClip();

            EnsureObsRunning();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            Task.Run(() => ConnectionLoop(_cts.Token));
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || _exiting) return;
            AppLog.Info("System resumed from sleep — restarting OBS Clips cleanly so NVENC/DXGI/audio recover.");
            UpdateUi("Recovering from sleep...", false, false);
            Task.Run(async () =>
            {
                // Give GPU drivers, displays, and USB audio interfaces a few seconds to re-initialize
                await Task.Delay(4000).ConfigureAwait(false);
                if (_exiting) return;
                await StopObsGracefullyAsync().ConfigureAwait(false);
                if (_exiting) return;
                _bufferStartedUtc = null;
                EnsureObsRunning();
            });
        }

        private void RegisterConfiguredHotkey()
        {
            try { UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID); } catch { }
            string hk = string.IsNullOrEmpty(_settings.SaveHotkey) ? "Ctrl+Alt+S" : _settings.SaveHotkey;
            if (hk.Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                _saveItem.Text = "Save Replay";
                AppLog.Info("Global save hotkey disabled (tray icon only).");
                return;
            }
            _saveItem.Text = "Save Replay (" + hk + ")";

            uint mods, vk;
            if (!HotkeyHelper.TryParse(hk, out mods, out vk))
            {
                AppLog.Warn("Invalid hotkey format: " + hk + "; falling back to Ctrl+Alt+S.");
                hk = "Ctrl+Alt+S";
                HotkeyHelper.TryParse(hk, out mods, out vk);
                _saveItem.Text = "Save Replay (" + hk + ")";
            }

            if (!RegisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID, mods, vk))
            {
                AppLog.Warn("Could not register global hotkey " + hk);
                ShowBalloon("Hotkey Conflict", hk + " is already used by another app. Change it in Settings or double-click the tray icon to save.", ToolTipIcon.Warning);
            }
        }

        private void OnHotkeyPressed()
        {
            SaveReplayAsync();
        }

        private void EnsureObsRunning()
        {
            var clipsPids = HardwareDetector.FindClipsObsPids(_launchedObsPid);
            if (clipsPids.Count > 0)
            {
                _launchedObsPid = clipsPids[0];
                return;
            }

            bool otherObsRunning = Process.GetProcessesByName("obs64").Length > 0;
            if (otherObsRunning)
            {
                AppLog.Warn("Another OBS instance is already running (not on Clips profile). Launching Clips with --multi.");
            }

            string obsExe = HardwareDetector.FindObsExePath(_settings.ObsExePath);
            if (obsExe == null)
            {
                AppLog.Error("Could not locate obs64.exe.");
                ShowBalloon("OBS Not Found", "Could not find obs64.exe. Make sure OBS Studio is installed.", ToolTipIcon.Error);
                UpdateUi("OBS not found", false, false);
                return;
            }

            string args = string.Format(
                "{0}--profile \"{1}\" --collection \"{2}\" --startreplaybuffer --minimize-to-tray --disable-shutdown-check",
                otherObsRunning ? "--multi " : "",
                ObsProfile, ObsCollection);

            var psi = new ProcessStartInfo
            {
                FileName = obsExe,
                WorkingDirectory = Path.GetDirectoryName(obsExe),
                Arguments = args,
                UseShellExecute = false
            };

            try
            {
                var proc = Process.Start(psi);
                if (proc != null) _launchedObsPid = proc.Id;
                AppLog.Info("Launched OBS: " + obsExe + " (PID " + _launchedObsPid + ")");
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed to start OBS at " + obsExe, ex);
                ShowBalloon("Launch Failed", "Could not start OBS: " + ex.Message, ToolTipIcon.Error);
            }
        }

        private async Task StopObsGracefullyAsync()
        {
            var clipsPids = HardwareDetector.FindClipsObsPids(_launchedObsPid);
            if (clipsPids.Count == 0)
            {
                AppLog.Info("No OBS Clips instance found to stop.");
                return;
            }

            if (_connected && _buffering)
            {
                try
                {
                    using (var stopCts = new CancellationTokenSource(1000))
                        await SendRequest("StopReplayBuffer", null, stopCts.Token).ConfigureAwait(false);

                    // Wait for OBS to actually finish stopping the Replay Buffer so it doesn't show "Active Outputs" dialog on exit
                    for (int i = 0; i < 50 && _buffering && _connected; i++)
                        await Task.Delay(50).ConfigureAwait(false);
                }
                catch (Exception ex) { AppLog.Warn("StopReplayBuffer before exit failed: " + ex.Message); }
            }

            foreach (int pid in clipsPids)
            {
                try
                {
                    var psi = new ProcessStartInfo("taskkill", "/PID " + pid)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    var tk = Process.Start(psi);
                    if (tk != null) tk.WaitForExit(3500);
                    AppLog.Info("Sent graceful close to OBS Clips PID " + pid);
                }
                catch (Exception ex)
                {
                    AppLog.Error("taskkill /PID " + pid + " failed", ex);
                }
            }

            // Wait up to 10 seconds for the OBS process(es) to actually exit so they don't overwrite Clips.json afterward
            for (int i = 0; i < 50; i++)
            {
                bool anyAlive = false;
                foreach (int pid in clipsPids)
                {
                    try
                    {
                        using (var p = Process.GetProcessById(pid))
                        {
                            if (!p.HasExited) anyAlive = true;
                        }
                    }
                    catch (ArgumentException)
                    {
                        // Process already exited
                    }
                }
                if (!anyAlive) break;
                await Task.Delay(200).ConfigureAwait(false);
            }
            await Task.Delay(300).ConfigureAwait(false);
            _launchedObsPid = 0;
        }

        private void OpenSettings()
        {
            if (_dialogOpen) return;
            _dialogOpen = true;
            PackedCanvas pendingCanvas = null;
            GpuInfo detectedGpu = null;
            bool wantStartup = false;
            bool wantSleep = false;
            bool restartObs = true;
            try
            {
                // deferWrite=true so we stop OBS FIRST before writing basic.ini / Clips.json
                // (prevents OBS from overwriting our new Clips.json with its old in-memory scene on exit!)
                using (var dlg = new SetupWizardForm(_settings, false, true))
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    pendingCanvas = dlg.PendingCanvas;
                    detectedGpu = dlg.DetectedGpu;
                    wantStartup = dlg.WantsStartup;
                    wantSleep = dlg.WantsSleepOverride;
                    restartObs = dlg.ObsRestartRequired;
                }
            }
            finally
            {
                _dialogOpen = false;
            }

            // Run shortcut/COM/UAC extras on the UI (STA) thread so WScript.Shell never fails on a background thread
            SetupWizardForm.ApplyDeferredExtras(_settings, wantStartup, wantSleep);
            RegisterConfiguredHotkey();

            if (!restartObs)
            {
                // Companion-only setting changed (e.g. icon color, hotkey, startup, sleep override) — keep OBS buffering!
                UpdateUi(_buffering ? FormatBufferingStatus() : (_connected ? "Buffer Stopped" : "Waiting for OBS..."), _connected, _buffering);
                AppLog.Info("Applied companion-only settings without restarting OBS.");
                return;
            }

            UpdateUi("Applying new settings...", false, false);
            Task.Run(async () =>
            {
                try
                {
                    await StopObsGracefullyAsync().ConfigureAwait(false);
                    if (pendingCanvas != null && detectedGpu != null)
                    {
                        int ramCapMb;
                        ObsConfigWriter.ApplySettings(_settings, detectedGpu, pendingCanvas, out ramCapMb);
                    }
                    EnsureObsRunning();
                }
                catch (Exception ex)
                {
                    AppLog.Error("Failed applying settings and restarting OBS", ex);
                    ShowBalloon("Apply Failed", ex.Message, ToolTipIcon.Error);
                    UpdateUi("Failed to restart OBS (see log)", false, false);
                }
            });
            ShowBalloon("Settings Applied", "OBS Clips restarted with your new settings.", ToolTipIcon.Info);
        }

        private async void SwitchToPreviousProfile()
        {
            if (string.IsNullOrEmpty(_settings.PreviousProfile)) return;

            _exiting = true;
            UpdateUi("Switching to " + _settings.PreviousProfile + "...", false, false);
            await StopObsGracefullyAsync().ConfigureAwait(false);

            string obsExe = HardwareDetector.FindObsExePath(_settings.ObsExePath);
            if (obsExe != null)
            {
                string args = string.Format("--profile \"{0}\"", _settings.PreviousProfile);
                if (!string.IsNullOrEmpty(_settings.PreviousCollection))
                    args += string.Format(" --collection \"{0}\"", _settings.PreviousCollection);

                var psi = new ProcessStartInfo
                {
                    FileName = obsExe,
                    WorkingDirectory = Path.GetDirectoryName(obsExe),
                    Arguments = args,
                    UseShellExecute = false
                };
                try
                {
                    Process.Start(psi);
                    AppLog.Info("Switched back to OBS profile: " + _settings.PreviousProfile);
                }
                catch (Exception ex) { AppLog.Error("Failed launching previous OBS profile", ex); }
            }

            RunOnUi(CleanupAndExit);
        }

        private bool LoadWsConfig(out int port, out string password, out bool enabled)
        {
            port = 4455;
            password = "";
            enabled = true;
            string cfgPath = Path.Combine(ObsConfigWriter.ObsAppData, @"plugin_config\obs-websocket\config.json");

            if (!File.Exists(cfgPath)) return false;

            try
            {
                var dict = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath));
                if (dict == null) return false;
                if (dict.ContainsKey("server_enabled"))
                    enabled = Convert.ToBoolean(dict["server_enabled"]);
                if (dict.ContainsKey("server_port"))
                    port = Convert.ToInt32(dict["server_port"]);
                if (dict.ContainsKey("server_password") && dict["server_password"] != null)
                    password = dict["server_password"].ToString();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed reading obs-websocket config.json", ex);
                return false;
            }
        }

        private async Task ConnectionLoop(CancellationToken ct)
        {
            int failCount = 0;
            while (!ct.IsCancellationRequested && !_exiting)
            {
                int port;
                string password;
                bool wsEnabled;
                LoadWsConfig(out port, out password, out wsEnabled);

                if (!wsEnabled)
                {
                    UpdateUi("obs-websocket disabled (check OBS Tools)", false, false);
                    if (failCount++ == 0) AppLog.Warn("obs-websocket server_enabled is false in config.json.");
                    try { await Task.Delay(4000, ct); } catch (OperationCanceledException) { break; }
                    continue;
                }

                if (failCount == 0)
                    UpdateUi("Connecting to OBS...", false, false);

                try
                {
                    using (var ws = new ClientWebSocket())
                    {
                        _ws = ws;
                        var uri = new Uri("ws://127.0.0.1:" + port);
                        await ws.ConnectAsync(uri, ct);
                        failCount = 0;
                        _lastWsError = null;

                        var buffer = new byte[65536];
                        var sb = new StringBuilder();

                        bool shouldStayOpen = true;
                        while (shouldStayOpen && ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            sb.Clear();
                            WebSocketReceiveResult result;
                            do
                            {
                                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                                if (result.MessageType == WebSocketMessageType.Close)
                                {
                                    string desc = result.CloseStatusDescription ?? result.CloseStatus.ToString();
                                    _lastWsError = "WS closed: " + desc;
                                    AppLog.Warn("WebSocket closed by OBS: " + desc);
                                    shouldStayOpen = false;
                                    break;
                                }
                                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                            } while (!result.EndOfMessage);

                            if (shouldStayOpen)
                                await HandleMessage(sb.ToString(), password, ct);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    failCount++;
                    _lastWsError = ex.Message;
                    if (failCount == 1 || failCount % 12 == 0)
                        AppLog.Warn(string.Format("WebSocket connect attempt #{0} failed (port {1}): {2}", failCount, port, ex.Message));
                }

                _connected = false;
                _buffering = false;
                _bufferStartedUtc = null;
                _ws = null;

                string status = failCount >= 3 && !string.IsNullOrEmpty(_lastWsError)
                    ? "Waiting for OBS (see companion.log)"
                    : "Waiting for OBS...";
                UpdateUi(status, false, false);

                try { await Task.Delay(2500, ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        private DateTime? GetRunningClipsObsStartUtc()
        {
            try
            {
                var pids = HardwareDetector.FindClipsObsPids(_launchedObsPid);
                if (pids.Count > 0)
                {
                    using (var p = Process.GetProcessById(pids[0]))
                        return p.StartTime.ToUniversalTime();
                }
            }
            catch (Exception ex) { AppLog.Warn("Could not read OBS start time: " + ex.Message); }
            return null;
        }

        private void ResetPerfCounters()
        {
            _perfWarning = false;
            _perfSkipPct = 0;
            _cleanPollCount = 0;
            _prevOutputTotal = -1;
            _prevOutputSkipped = -1;
            _prevRenderTotal = -1;
            _prevRenderSkipped = -1;
            _obsMemoryMb = -1;
        }

        private static string FormatMemoryMb(double mb)
        {
            if (mb >= 1024.0) return string.Format("{0:0.0} GB", mb / 1024.0);
            return string.Format("{0:0} MB", mb);
        }

        private string FormatBufferingStatus()
        {
            if (_saving) return "Saving replay...";

            int targetSec = Math.Max(1, _settings.BufferMinutes) * 60;
            string lagTag = _perfWarning ? string.Format(" [LAG: {0}% dropped]", _perfSkipPct) : "";
            string memTag = _obsMemoryMb > 0 ? (", " + FormatMemoryMb(_obsMemoryMb)) : "";
            if (!_bufferStartedUtc.HasValue)
                return string.Format("Buffering ({0} min{1}){2}", _settings.BufferMinutes, memTag, lagTag);

            int elapsedSec = Math.Max(0, (int)(DateTime.UtcNow - _bufferStartedUtc.Value).TotalSeconds);
            if (elapsedSec >= targetSec)
                return string.Format("Buffering ({0} full{1}){2}", FormatDuration(targetSec), memTag, lagTag);

            return string.Format("Buffering ({0} / {1}{2}){3}", FormatDuration(elapsedSec), FormatDuration(targetSec), memTag, lagTag);
        }

        private static string FormatDuration(int totalSeconds)
        {
            int m = totalSeconds / 60;
            int s = totalSeconds % 60;
            if (m <= 0) return s + "s";
            if (s == 0) return m + "m";
            return string.Format("{0}m {1:D2}s", m, s);
        }

        private void RefreshBufferingStatusText()
        {
            if (!_connected || !_buffering) return;
            UpdateUi(FormatBufferingStatus(), true, true);
        }

        private async Task HandleMessage(string raw, string password, CancellationToken ct)
        {
            Dictionary<string, object> msg;
            try { msg = _json.Deserialize<Dictionary<string, object>>(raw); }
            catch (Exception ex)
            {
                AppLog.Warn("Ignoring invalid WebSocket JSON: " + ex.Message);
                return;
            }

            if (msg == null || !msg.ContainsKey("op")) return;
            int op = Convert.ToInt32(msg["op"]);
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null;

            if (op == 0 && d != null)
            {
                var identify = new Dictionary<string, object>
                {
                    { "rpcVersion", 1 },
                    { "eventSubscriptions", 64 }
                };

                if (d.ContainsKey("authentication"))
                {
                    var auth = d["authentication"] as Dictionary<string, object>;
                    if (auth != null && auth.ContainsKey("challenge") && auth.ContainsKey("salt"))
                    {
                        string challenge = auth["challenge"].ToString();
                        string salt = auth["salt"].ToString();
                        string secret = Base64Sha256(password + salt);
                        identify["authentication"] = Base64Sha256(secret + challenge);
                    }
                }

                await SendRaw(new Dictionary<string, object> { { "op", 1 }, { "d", identify } }, ct);
            }
            else if (op == 2)
            {
                _connected = true;
                AppLog.Info("Connected and authenticated to obs-websocket.");
                await SendRequest("GetReplayBufferStatus", null, ct);
            }
            else if (op == 7 && d != null)
            {
                string reqType = d.ContainsKey("requestType") ? d["requestType"].ToString() : "";
                if (d.ContainsKey("requestStatus"))
                {
                    var st = d["requestStatus"] as Dictionary<string, object>;
                    if (st != null && st.ContainsKey("result") && !Convert.ToBoolean(st["result"]))
                    {
                        string comment = st.ContainsKey("comment") && st["comment"] != null ? st["comment"].ToString() : "unknown error";
                        AppLog.Warn(string.Format("OBS request '{0}' failed: {1}", reqType, comment));
                        if (reqType == "SaveReplayBuffer")
                        {
                            _saving = false;
                            _savingStartedUtc = null;
                            UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", _connected, _buffering);
                            ShowBalloon("Save Failed", comment, ToolTipIcon.Error);
                        }
                    }
                }
                if (reqType == "GetReplayBufferStatus" && d.ContainsKey("responseData"))
                {
                    var rd = d["responseData"] as Dictionary<string, object>;
                    if (rd != null && rd.ContainsKey("outputActive"))
                    {
                        bool active = Convert.ToBoolean(rd["outputActive"]);
                        if (active && !_bufferStartedUtc.HasValue)
                            _bufferStartedUtc = GetRunningClipsObsStartUtc() ?? DateTime.UtcNow;
                        else if (!active)
                        {
                            _bufferStartedUtc = null;
                            ResetPerfCounters();
                        }
                        _buffering = active;
                        UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", true, _buffering);
                    }
                }
                else if (reqType == "GetStats" && d.ContainsKey("responseData"))
                {
                    HandleStatsResponse(d["responseData"] as Dictionary<string, object>);
                }
            }
            else if (op == 5 && d != null)
            {
                string eventType = d.ContainsKey("eventType") ? d["eventType"].ToString() : "";
                var ed = d.ContainsKey("eventData") ? d["eventData"] as Dictionary<string, object> : null;

                if (eventType == "ReplayBufferStateChanged" && ed != null && ed.ContainsKey("outputActive"))
                {
                    bool active = Convert.ToBoolean(ed["outputActive"]);
                    if (active && !_bufferStartedUtc.HasValue) _bufferStartedUtc = DateTime.UtcNow;
                    else if (!active)
                    {
                        _bufferStartedUtc = null;
                        _saving = false;
                        _savingStartedUtc = null;
                        ResetPerfCounters();
                    }
                    _buffering = active;
                    UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", true, _buffering);
                }
                else if (eventType == "ReplayBufferSaved" && ed != null && ed.ContainsKey("savedReplayPath"))
                {
                    _saving = false;
                    _savingStartedUtc = null;
                    string path = ed["savedReplayPath"].ToString();
                    SaveLastClip(path);
                    UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", true, _buffering);
                    ShowBalloon("Clip Saved", Path.GetFileName(path), ToolTipIcon.Info);
                }
            }
        }

        private void HandleStatsResponse(Dictionary<string, object> rd)
        {
            if (rd == null || !_buffering) return;
            try
            {
                long outTotal = rd.ContainsKey("outputTotalFrames") ? Convert.ToInt64(rd["outputTotalFrames"]) : 0;
                long outSkip = rd.ContainsKey("outputSkippedFrames") ? Convert.ToInt64(rd["outputSkippedFrames"]) : 0;
                long renTotal = rd.ContainsKey("renderTotalFrames") ? Convert.ToInt64(rd["renderTotalFrames"]) : 0;
                long renSkip = rd.ContainsKey("renderSkippedFrames") ? Convert.ToInt64(rd["renderSkippedFrames"]) : 0;
                if (rd.ContainsKey("memoryUsage"))
                    _obsMemoryMb = Convert.ToDouble(rd["memoryUsage"]);

                if (_prevOutputTotal >= 0 && outTotal >= _prevOutputTotal && renTotal >= _prevRenderTotal)
                {
                    long dOutT = outTotal - _prevOutputTotal;
                    long dOutS = outSkip - _prevOutputSkipped;
                    long dRenT = renTotal - _prevRenderTotal;
                    long dRenS = renSkip - _prevRenderSkipped;

                    double outPct = dOutT > 10 ? (100.0 * dOutS / dOutT) : 0.0;
                    double renPct = dRenT > 10 ? (100.0 * dRenS / dRenT) : 0.0;
                    double worst = Math.Max(outPct, renPct);

                    if (worst >= 5.0)
                    {
                        bool wasWarn = _perfWarning;
                        _perfWarning = true;
                        _perfSkipPct = (int)Math.Round(worst);
                        _cleanPollCount = 0;
                        if (!wasWarn)
                        {
                            string kind = outPct >= renPct ? "encoding (NVENC/AMF)" : "rendering (GPU)";
                            AppLog.Warn(string.Format("Performance drop detected: {0}% skipped frames ({1}).", _perfSkipPct, kind));
                        }
                        UpdateUi(FormatBufferingStatus(), true, true);
                    }
                    else if (_perfWarning)
                    {
                        if (worst < 2.0) _cleanPollCount++;
                        else _cleanPollCount = 0;

                        if (_cleanPollCount >= 2)
                        {
                            _perfWarning = false;
                            _perfSkipPct = 0;
                            _cleanPollCount = 0;
                            UpdateUi(FormatBufferingStatus(), true, true);
                        }
                    }
                }

                _prevOutputTotal = outTotal;
                _prevOutputSkipped = outSkip;
                _prevRenderTotal = renTotal;
                _prevRenderSkipped = renSkip;
            }
            catch (Exception ex)
            {
                AppLog.Warn("Failed parsing GetStats response: " + ex.Message);
            }
        }

        private async Task SendRequest(string requestType, Dictionary<string, object> requestData, CancellationToken ct)
        {
            var payload = new Dictionary<string, object>
            {
                { "requestType", requestType },
                { "requestId", "req-" + Interlocked.Increment(ref _reqCounter) }
            };
            if (requestData != null) payload["requestData"] = requestData;
            await SendRaw(new Dictionary<string, object> { { "op", 6 }, { "d", payload } }, ct);
        }

        private async Task SendRaw(Dictionary<string, object> obj, CancellationToken ct)
        {
            var ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open) return;

            byte[] bytes = Encoding.UTF8.GetBytes(_json.Serialize(obj));
            await _sendLock.WaitAsync(ct);
            try
            {
                if (ws.State == WebSocketState.Open)
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
            finally { _sendLock.Release(); }
        }

        private async void SaveReplayAsync()
        {
            if (!_connected)
            {
                ShowBalloon("Not Connected", "Waiting for OBS Clips to connect...", ToolTipIcon.Warning);
                return;
            }
            if (!_buffering)
            {
                ShowBalloon("Replay Buffer Off", "Start the replay buffer first from the tray menu.", ToolTipIcon.Warning);
                return;
            }
            _saving = true;
            _savingStartedUtc = DateTime.UtcNow;
            UpdateUi("Saving replay...", true, true);
            try { await SendRequest("SaveReplayBuffer", null, _cts.Token); }
            catch (Exception ex)
            {
                _saving = false;
                _savingStartedUtc = null;
                UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", _connected, _buffering);
                AppLog.Error("SaveReplayBuffer failed", ex);
            }
        }

        private async void ToggleReplayBufferAsync()
        {
            if (!_connected) return;
            try { await SendRequest(_buffering ? "StopReplayBuffer" : "StartReplayBuffer", null, _cts.Token); }
            catch (Exception ex) { AppLog.Error("ToggleReplayBuffer failed", ex); }
        }

        private void OpenClipsFolder()
        {
            try
            {
                Directory.CreateDirectory(_settings.ClipsFolder);
                Process.Start("explorer.exe", "\"" + _settings.ClipsFolder + "\"");
            }
            catch (Exception ex) { AppLog.Error("Failed opening clips folder", ex); }
        }

        private void LoadLastClip()
        {
            string candidate = null;
            try
            {
                if (File.Exists(LastClipStateFile))
                {
                    string saved = File.ReadAllText(LastClipStateFile).Trim();
                    if (!string.IsNullOrEmpty(saved) && File.Exists(saved))
                        candidate = saved;
                }
            }
            catch (Exception ex) { AppLog.Warn("Failed reading last_clip.txt: " + ex.Message); }

            if (candidate == null)
            {
                try
                {
                    if (Directory.Exists(_settings.ClipsFolder))
                    {
                        var dir = new DirectoryInfo(_settings.ClipsFolder);
                        var newest = dir.GetFiles()
                            .Where(f => VideoExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                            .OrderByDescending(f => f.LastWriteTimeUtc)
                            .FirstOrDefault();
                        if (newest != null) candidate = newest.FullName;
                    }
                }
                catch (Exception ex) { AppLog.Warn("Failed scanning clips folder for latest video: " + ex.Message); }
            }

            if (candidate != null)
            {
                _lastClipPath = candidate;
                _openLastItem.Enabled = true;
                RebuildViewLastSubmenu();
            }
        }

        private void SaveLastClip(string path)
        {
            _lastClipPath = path;
            ClipLayoutStore.RecordClip(path, _settings);
            try
            {
                Directory.CreateDirectory(CompanionSettings.DataDir);
                File.WriteAllText(LastClipStateFile, path);
            }
            catch (Exception ex) { AppLog.Warn("Failed saving last_clip.txt: " + ex.Message); }
            RunOnUi(() =>
            {
                _openLastItem.Enabled = true;
                RebuildViewLastSubmenu();
            });
        }

        private void OpenClipsBrowser()
        {
            if (_dialogOpen) return;
            _dialogOpen = true;
            try
            {
                using (var browser = new ClipsBrowserForm(_settings))
                {
                    browser.ShowDialog();
                }
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        private void RebuildViewLastSubmenu()
        {
            _openLastItem.DropDownItems.Clear();
            if (string.IsNullOrEmpty(_lastClipPath) || !File.Exists(_lastClipPath)) return;

            var layout = ClipLayoutStore.GetForClip(_lastClipPath, _settings);
            if (layout.Monitors.Count <= 1) return;

            string bestPlayer = PlayerHelper.FindMpvPath() != null ? "mpv"
                              : (PlayerHelper.FindVlcPath() != null ? "vlc" : "default");

            string allLabel = layout.CanvasWidth > 0
                ? string.Format("All Monitors ({0}×{1})", layout.CanvasWidth, layout.CanvasHeight)
                : "All Monitors";
            _openLastItem.DropDownItems.Add(allLabel, null, (s, e) =>
                PlayerHelper.PlayClip(_lastClipPath, null, layout.CanvasWidth, layout.CanvasHeight, bestPlayer));

            _openLastItem.DropDownItems.Add(new ToolStripSeparator());
            foreach (var mon in layout.Monitors)
            {
                var captured = mon;
                string label = string.Format("{0} ({1}×{2})", mon.Name, mon.Width, mon.Height);
                _openLastItem.DropDownItems.Add(label, null, (s, e) =>
                    PlayerHelper.PlayClip(_lastClipPath, captured, layout.CanvasWidth, layout.CanvasHeight, bestPlayer));
            }
        }

        private void OpenLastClip()
        {
            if (!string.IsNullOrEmpty(_lastClipPath) && File.Exists(_lastClipPath))
            {
                try { Process.Start(new ProcessStartInfo(_lastClipPath) { UseShellExecute = true }); }
                catch (Exception ex) { AppLog.Error("Failed opening last clip", ex); }
            }
        }

        private async void ExitApp(bool stopObs)
        {
            _exiting = true;
            if (stopObs)
            {
                UpdateUi("Stopping OBS Clips...", false, false);
                await StopObsGracefullyAsync().ConfigureAwait(false);
            }
            RunOnUi(CleanupAndExit);
        }

        private void CleanupAndExit()
        {
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            try { UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID); } catch { }
            _cts.Cancel();
            _tooltipTimer.Stop();
            _tooltipTimer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _iconBufferingGreen.Dispose();
            _iconBufferingRed.Dispose();
            _iconSaving.Dispose();
            _iconPerfWarning.Dispose();
            _iconConnecting.Dispose();
            _iconStopped.Dispose();
            _hotkeyWindow.Dispose();
            Application.Exit();
        }

        private void UpdateUi(string status, bool connected, bool buffering)
        {
            RunOnUi(() =>
            {
                _statusItem.Text = "Status: " + status;
                _saveItem.Enabled = connected && buffering;
                _toggleItem.Enabled = connected;
                _toggleItem.Text = buffering ? "Stop Replay Buffer" : "Start Replay Buffer";
                _trayIcon.Icon = !connected
                    ? _iconConnecting
                    : (_saving
                        ? _iconSaving
                        : (buffering
                            ? (_perfWarning
                                ? _iconPerfWarning
                                : (_settings.TrayIconColor == "Red" ? _iconBufferingRed : _iconBufferingGreen))
                            : _iconStopped));

                string tip = "OBS Clips: " + status;
                _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            });
        }

        private void ShowBalloon(string title, string message, ToolTipIcon icon)
        {
            RunOnUi(() =>
            {
                _trayIcon.BalloonTipTitle = title;
                _trayIcon.BalloonTipText = message;
                _trayIcon.BalloonTipIcon = icon;
                _trayIcon.ShowBalloonTip(2500);
            });
        }

        private void RunOnUi(Action action)
        {
            if (_hotkeyWindow.IsHandleCreated && !_hotkeyWindow.IsDisposed)
            {
                try { _hotkeyWindow.BeginInvoke(action); } catch { }
            }
        }

        private static string Base64Sha256(string input)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(input)));
        }

        private static Icon CreateStatusIcon(Color color)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(30, 30, 36)))
                    g.FillEllipse(bg, 2, 2, 28, 28);
                using (var fg = new SolidBrush(color))
                    g.FillEllipse(fg, 7, 7, 18, 18);

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                        return (Icon)temp.Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private class HotkeyWindow : Form
        {
            private readonly Action _onHotkey;
            public HotkeyWindow(Action onHotkey)
            {
                _onHotkey = onHotkey;
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                Size = new Size(0, 0);
                Opacity = 0;
                CreateHandle();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
                {
                    if (_onHotkey != null) _onHotkey();
                }
                base.WndProc(ref m);
            }
        }
    }
}
