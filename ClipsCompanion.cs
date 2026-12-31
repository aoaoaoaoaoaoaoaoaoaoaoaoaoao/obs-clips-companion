using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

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

                // First-time setup if Clips profile or scene collection doesn't exist yet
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
        private const string ObsExePath = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe";
        private const string ObsWorkDir = @"C:\Program Files\obs-studio\bin\64bit";
        private const string ObsProfile = "Clips";
        private const string ObsCollection = "Clips";
        private static readonly string LastClipStateFile = Path.Combine(CompanionSettings.DataDir, "last_clip.txt");

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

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
        private readonly Icon _iconConnecting;
        private readonly Icon _iconStopped;

        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

        private ClientWebSocket _ws;
        private volatile bool _connected = false;
        private volatile bool _buffering = false;
        private volatile bool _exiting = false;
        private string _lastClipPath = null;
        private int _reqCounter = 1;

        public CompanionContext(CompanionSettings settings)
        {
            _settings = settings ?? CompanionSettings.Load();

            _iconBufferingGreen = CreateStatusIcon(Color.FromArgb(46, 204, 113)); // Green
            _iconBufferingRed = CreateStatusIcon(Color.FromArgb(235, 87, 87));    // Red
            _iconConnecting = CreateStatusIcon(Color.FromArgb(241, 196, 15));     // Amber
            _iconStopped = CreateStatusIcon(Color.FromArgb(149, 165, 166));       // Gray

            _statusItem = new ToolStripMenuItem("Status: Starting...") { Enabled = false };
            _saveItem = new ToolStripMenuItem("Save Replay (Ctrl+Alt+S)", null, (s, e) => SaveReplayAsync());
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
            LoadLastClip();
            if (!RegisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.S))
            {
                ShowBalloon("Hotkey Warning", "Could not register Ctrl+Alt+S (already in use). You can still double-click the tray icon to save.", ToolTipIcon.Warning);
            }

            EnsureObsRunning();
            Task.Run(() => ConnectionLoop(_cts.Token));
        }

        private void OnHotkeyPressed()
        {
            SaveReplayAsync();
        }

        private void EnsureObsRunning()
        {
            var existing = Process.GetProcessesByName("obs64");
            if (existing.Length > 0) return;

            if (!File.Exists(ObsExePath))
            {
                ShowBalloon("OBS Not Found", "Could not find obs64.exe at " + ObsExePath, ToolTipIcon.Error);
                return;
            }

            var psi = new ProcessStartInfo
            {
                FileName = ObsExePath,
                WorkingDirectory = ObsWorkDir,
                Arguments = string.Format(
                    "--profile \"{0}\" --collection \"{1}\" --startreplaybuffer --minimize-to-tray --disable-shutdown-check",
                    ObsProfile, ObsCollection),
                UseShellExecute = false
            };

            try { Process.Start(psi); }
            catch (Exception ex)
            {
                ShowBalloon("Launch Failed", "Could not start OBS: " + ex.Message, ToolTipIcon.Error);
            }
        }

        private void StopObsGracefully()
        {
            if (_connected && _buffering)
            {
                try { SendRequest("StopReplayBuffer", null, CancellationToken.None).Wait(1000); }
                catch { }
            }

            try
            {
                var psi = new ProcessStartInfo("taskkill", "/IM obs64.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                var tk = Process.Start(psi);
                if (tk != null) tk.WaitForExit(3500);
            }
            catch { }

            // Give OBS a moment to release its single-instance lock & flush config
            for (int i = 0; i < 15; i++)
            {
                if (Process.GetProcessesByName("obs64").Length == 0) break;
                Thread.Sleep(200);
            }
        }

        private void OpenSettings()
        {
            using (var dlg = new SetupWizardForm(_settings, false))
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
            }

            UpdateUi("Applying new settings...", false, false);
            Task.Run(() =>
            {
                StopObsGracefully();
                EnsureObsRunning();
            });
            ShowBalloon("Settings Applied", "OBS Clips restarted with your new settings.", ToolTipIcon.Info);
        }

        private void SwitchToPreviousProfile()
        {
            if (string.IsNullOrEmpty(_settings.PreviousProfile)) return;

            _exiting = true;
            StopObsGracefully();

            if (File.Exists(ObsExePath))
            {
                string args = string.Format("--profile \"{0}\"", _settings.PreviousProfile);
                if (!string.IsNullOrEmpty(_settings.PreviousCollection))
                    args += string.Format(" --collection \"{0}\"", _settings.PreviousCollection);

                var psi = new ProcessStartInfo
                {
                    FileName = ObsExePath,
                    WorkingDirectory = ObsWorkDir,
                    Arguments = args,
                    UseShellExecute = false
                };
                try { Process.Start(psi); } catch { }
            }

            CleanupAndExit();
        }

        private void LoadWsConfig(out int port, out string password)
        {
            port = 4455;
            password = "";
            string cfgPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"obs-studio\plugin_config\obs-websocket\config.json");

            if (!File.Exists(cfgPath)) return;

            try
            {
                var dict = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath));
                if (dict.ContainsKey("server_port"))
                    port = Convert.ToInt32(dict["server_port"]);
                if (dict.ContainsKey("server_password") && dict["server_password"] != null)
                    password = dict["server_password"].ToString();
            }
            catch { }
        }

        private async Task ConnectionLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && !_exiting)
            {
                int port;
                string password;
                LoadWsConfig(out port, out password);

                UpdateUi("Connecting to OBS...", false, false);

                try
                {
                    using (var ws = new ClientWebSocket())
                    {
                        _ws = ws;
                        var uri = new Uri("ws://127.0.0.1:" + port);
                        await ws.ConnectAsync(uri, ct);

                        var buffer = new byte[65536];
                        var sb = new StringBuilder();

                        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            sb.Clear();
                            WebSocketReceiveResult result;
                            do
                            {
                                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                                if (result.MessageType == WebSocketMessageType.Close)
                                    goto Reconnect;
                                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                            } while (!result.EndOfMessage);

                            await HandleMessage(sb.ToString(), password, ct);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch { }

            Reconnect:
                _connected = false;
                _buffering = false;
                _ws = null;
                UpdateUi("Waiting for OBS...", false, false);

                try { await Task.Delay(2500, ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        private string FormatBufferingStatus()
        {
            return string.Format("Buffering ({0} min, {1} fps)", _settings.BufferMinutes, _settings.Fps);
        }

        private async Task HandleMessage(string raw, string password, CancellationToken ct)
        {
            Dictionary<string, object> msg;
            try { msg = _json.Deserialize<Dictionary<string, object>>(raw); }
            catch { return; }

            if (msg == null || !msg.ContainsKey("op")) return;
            int op = Convert.ToInt32(msg["op"]);
            var d = msg.ContainsKey("d") ? msg["d"] as Dictionary<string, object> : null;

            if (op == 0 && d != null) // Hello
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
            else if (op == 2) // Identified
            {
                _connected = true;
                await SendRequest("GetReplayBufferStatus", null, ct);
            }
            else if (op == 7 && d != null) // RequestResponse
            {
                string reqType = d.ContainsKey("requestType") ? d["requestType"].ToString() : "";
                if (reqType == "GetReplayBufferStatus" && d.ContainsKey("responseData"))
                {
                    var rd = d["responseData"] as Dictionary<string, object>;
                    if (rd != null && rd.ContainsKey("outputActive"))
                    {
                        _buffering = Convert.ToBoolean(rd["outputActive"]);
                        UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", true, _buffering);
                    }
                }
            }
            else if (op == 5 && d != null) // Event
            {
                string eventType = d.ContainsKey("eventType") ? d["eventType"].ToString() : "";
                var ed = d.ContainsKey("eventData") ? d["eventData"] as Dictionary<string, object> : null;

                if (eventType == "ReplayBufferStateChanged" && ed != null && ed.ContainsKey("outputActive"))
                {
                    _buffering = Convert.ToBoolean(ed["outputActive"]);
                    UpdateUi(_buffering ? FormatBufferingStatus() : "Buffer Stopped", true, _buffering);
                }
                else if (eventType == "ReplayBufferSaved" && ed != null && ed.ContainsKey("savedReplayPath"))
                {
                    string path = ed["savedReplayPath"].ToString();
                    SaveLastClip(path);
                    ShowBalloon("Clip Saved", Path.GetFileName(path), ToolTipIcon.Info);
                }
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
            try { await SendRequest("SaveReplayBuffer", null, _cts.Token); } catch { }
        }

        private async void ToggleReplayBufferAsync()
        {
            if (!_connected) return;
            try { await SendRequest(_buffering ? "StopReplayBuffer" : "StartReplayBuffer", null, _cts.Token); } catch { }
        }

        private void OpenClipsFolder()
        {
            try
            {
                Directory.CreateDirectory(_settings.ClipsFolder);
                Process.Start("explorer.exe", "\"" + _settings.ClipsFolder + "\"");
            }
            catch { }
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
            catch { }

            if (candidate == null)
            {
                try
                {
                    if (Directory.Exists(_settings.ClipsFolder))
                    {
                        var dir = new DirectoryInfo(_settings.ClipsFolder);
                        FileInfo newest = null;
                        foreach (var f in dir.GetFiles("*.mp4"))
                        {
                            if (newest == null || f.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                                newest = f;
                        }
                        if (newest != null) candidate = newest.FullName;
                    }
                }
                catch { }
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
            catch { }
            RunOnUi(() =>
            {
                _openLastItem.Enabled = true;
                RebuildViewLastSubmenu();
            });
        }

        private void OpenClipsBrowser()
        {
            using (var browser = new ClipsBrowserForm(_settings))
            {
                browser.ShowDialog();
            }
        }

        private void RebuildViewLastSubmenu()
        {
            _openLastItem.DropDownItems.Clear();
            if (string.IsNullOrEmpty(_lastClipPath) || !File.Exists(_lastClipPath)) return;

            var layout = ClipLayoutStore.GetForClip(_lastClipPath, _settings);
            // Single-monitor clip: clicking "Open Last Clip" directly is enough, no submenu needed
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
                catch { }
            }
        }

        private void ExitApp(bool stopObs)
        {
            _exiting = true;
            if (stopObs) StopObsGracefully();
            CleanupAndExit();
        }

        private void CleanupAndExit()
        {
            try { UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID); } catch { }
            _cts.Cancel();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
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
                    : (buffering
                        ? (_settings.TrayIconColor == "Red" ? _iconBufferingRed : _iconBufferingGreen)
                        : _iconStopped);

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
                return Icon.FromHandle(bmp.GetHicon());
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
