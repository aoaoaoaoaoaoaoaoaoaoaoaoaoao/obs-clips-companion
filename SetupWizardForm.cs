using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ObsClipsCompanion
{
    public class SetupWizardForm : Form
    {
        private readonly GpuInfo _gpu;
        private readonly List<MonitorInfo> _monitors;
        private readonly List<AudioDeviceInfo> _mics;
        private readonly List<AudioDeviceInfo> _speakers;
        private readonly CompanionSettings _settings;

        private readonly ComboBox _codecBox;
        private readonly ComboBox _presetBox;
        private readonly ComboBox _fpsBox;
        private readonly NumericUpDown _bufferMinutesBox;
        private readonly CheckedListBox _monitorList;
        private readonly TextBox _folderBox;
        private readonly CheckBox _separateTracksChk;
        private readonly CheckBox _startupChk;
        private readonly CheckBox _allowSleepChk;
        private readonly ComboBox _trayColorBox;
        private readonly ComboBox _formatBox;
        private readonly ComboBox _micBox;
        private readonly ComboBox _speakerBox;
        private readonly HotkeyCaptureBox _hotkeyBox;
        private readonly Label _hotkeyStatusLabel;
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

        public PackedCanvas PendingCanvas { get; private set; }
        public GpuInfo DetectedGpu { get { return _gpu; } }
        public bool WantsSleepOverride { get { return _allowSleepChk.Checked; } }
        public bool WantsStartup { get { return _startupChk.Checked; } }
        public bool ObsRestartRequired { get; private set; }
        private readonly bool _deferWrite;

        public SetupWizardForm(CompanionSettings currentSettings, bool isFirstRun, bool deferWrite = false)
        {
            _settings = currentSettings ?? new CompanionSettings();
            _deferWrite = deferWrite;
            _gpu = HardwareDetector.DetectGpu();
            _monitors = HardwareDetector.DetectMonitors();
            _mics = HardwareDetector.DetectMicrophones();
            _speakers = HardwareDetector.DetectSpeakers();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            Text = isFirstRun ? "OBS Clips Companion - First-Time Setup" : "OBS Clips Companion - Settings";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(558, 756);
            BackColor = Color.FromArgb(248, 249, 251);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int y = 16;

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

            Controls.Add(new Label { Text = "Buffer Length (min):", Location = new Point(22, y + 3), AutoSize = true });
            _bufferMinutesBox = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 30,
                Value = Math.Max(1, Math.Min(30, _settings.BufferMinutes > 0 ? _settings.BufferMinutes : 2)),
                Location = new Point(155, y),
                Size = new Size(80, 26)
            };
            Controls.Add(_bufferMinutesBox);

            Controls.Add(new Label { Text = "Format:", Location = new Point(275, y + 3), AutoSize = true });
            _formatBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(335, y),
                Size = new Size(200, 26)
            };
            _formatBox.Items.AddRange(new object[]
            {
                "hybrid_mp4 (recommended)",
                "mkv (crash-safe)",
                "mp4 (standard)",
                "mov"
            });
            switch (_settings.RecordingFormat)
            {
                case "mkv": _formatBox.SelectedIndex = 1; break;
                case "mp4": _formatBox.SelectedIndex = 2; break;
                case "mov": _formatBox.SelectedIndex = 3; break;
                default: _formatBox.SelectedIndex = 0; break;
            }
            Controls.Add(_formatBox);
            y += 36;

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

            Controls.Add(new Label { Text = "Speakers:", Location = new Point(22, y + 3), AutoSize = true });
            _speakerBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(115, y),
                Size = new Size(420, 26)
            };
            int spkIdx = 0;
            for (int i = 0; i < _speakers.Count; i++)
            {
                _speakerBox.Items.Add(_speakers[i]);
                if (string.Equals(_speakers[i].Id, _settings.DesktopAudioDeviceId, StringComparison.OrdinalIgnoreCase))
                    spkIdx = i;
            }
            if (_speakerBox.Items.Count > 0) _speakerBox.SelectedIndex = spkIdx;
            Controls.Add(_speakerBox);
            y += 34;

            Controls.Add(new Label { Text = "Microphone:", Location = new Point(22, y + 3), AutoSize = true });
            _micBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(115, y),
                Size = new Size(420, 26)
            };
            int micIdx = 0;
            for (int i = 0; i < _mics.Count; i++)
            {
                _micBox.Items.Add(_mics[i]);
                if (string.Equals(_mics[i].Id, _settings.MicDeviceId, StringComparison.OrdinalIgnoreCase))
                    micIdx = i;
            }
            if (_micBox.Items.Count > 0) _micBox.SelectedIndex = micIdx;
            Controls.Add(_micBox);
            y += 34;

            _separateTracksChk = new CheckBox
            {
                Text = "Save 3 audio tracks (Track 1: Mixed, Track 2: Desktop, Track 3: Mic)",
                Checked = _settings.SeparateAudioTracks,
                Location = new Point(22, y),
                AutoSize = true
            };
            Controls.Add(_separateTracksChk);
            y += 28;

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
            y += 28;

            _allowSleepChk = new CheckBox
            {
                Text = "Allow PC to sleep while recording (global OBS override)",
                Checked = _settings.AllowPcSleep,
                Location = new Point(22, y),
                AutoSize = true
            };
            Controls.Add(_allowSleepChk);
            y += 22;

            var sleepHint = new Label
            {
                Text = "Changing this will open a Windows admin prompt (UAC). Applies to all OBS modes.",
                ForeColor = Color.FromArgb(105, 115, 130),
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(42, y),
                AutoSize = true
            };
            Controls.Add(sleepHint);
            y += 26;

            Controls.Add(new Label { Text = "Save Hotkey:", Location = new Point(22, y + 3), AutoSize = true });
            _hotkeyBox = new HotkeyCaptureBox
            {
                Text = string.IsNullOrEmpty(_settings.SaveHotkey) ? "Ctrl+Alt+S" : _settings.SaveHotkey,
                Location = new Point(115, y),
                Size = new Size(165, 26)
            };
            Controls.Add(_hotkeyBox);

            _hotkeyStatusLabel = new Label
            {
                Location = new Point(290, y + 3),
                Size = new Size(245, 22),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            Controls.Add(_hotkeyStatusLabel);
            _hotkeyBox.HotkeyChanged += UpdateHotkeyStatus;
            UpdateHotkeyStatus();
            y += 34;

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

        private void UpdateHotkeyStatus()
        {
            string hk = _hotkeyBox.Text;
            if (string.IsNullOrWhiteSpace(hk) || hk.Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                _hotkeyStatusLabel.ForeColor = Color.FromArgb(100, 110, 125);
                _hotkeyStatusLabel.Text = "Disabled (Esc to clear)";
                return;
            }
            bool ok = HotkeyHelper.IsAvailable(hk, _settings.SaveHotkey, Handle);
            if (ok)
            {
                _hotkeyStatusLabel.ForeColor = Color.FromArgb(39, 174, 96);
                _hotkeyStatusLabel.Text = "✓ Available";
            }
            else
            {
                _hotkeyStatusLabel.ForeColor = Color.FromArgb(192, 57, 43);
                _hotkeyStatusLabel.Text = "⚠ Conflicts with another app!";
            }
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

            double mp = (canvas.Width * (double)canvas.Height) / 1000000.0;
            int obsBaseMb = (int)Math.Round(500 + mp * 6.5);
            int totalLowMb = obsBaseMb + bufLowMb;
            int totalHighMb = obsBaseMb + bufHighMb;

            string rowNote = canvas.UsedTwoRows
                ? string.Format(" (stacked — row was {0}px wide)", sel.Sum(m => m.Width))
                : " (side-by-side)";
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
                _warningLabel.Text = "⚠ No NVIDIA/AMD/Intel hardware encoder detected — x264 uses higher CPU.";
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
            else if ((canvas.Width * (double)canvas.Height * fps) > 900000000.0)
            {
                _warningLabel.ForeColor = Color.FromArgb(180, 110, 0);
                _warningLabel.Text = "⚠ High pixel rate (~" + Math.Round((canvas.Width * (double)canvas.Height * fps) / 1000000000.0, 2) + " Gpx/s) — may drop frames in games; 30 fps recommended.";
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
            if (gpu.Vendor == "Intel") basePct *= 1.15;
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
            string newCodec = codec.Id;
            string newPreset = _presetBox.SelectedItem.ToString();
            int newFps = _fpsBox.SelectedItem.ToString() == "30" ? 30 : 60;
            int newBufMin = (int)_bufferMinutesBox.Value;
            string newFolder = _folderBox.Text.Trim();
            var newMonIds = sel.Select(m => m.HardwareId).ToList();
            bool newSepTracks = _separateTracksChk.Checked;
            var selectedMic = _micBox.SelectedItem as AudioDeviceInfo;
            string newMicId = selectedMic != null ? selectedMic.Id : "default";
            var selectedSpk = _speakerBox.SelectedItem as AudioDeviceInfo;
            string newSpkId = selectedSpk != null ? selectedSpk.Id : "default";
            string newFormat;
            switch (_formatBox.SelectedIndex)
            {
                case 1: newFormat = "mkv"; break;
                case 2: newFormat = "mp4"; break;
                case 3: newFormat = "mov"; break;
                default: newFormat = "hybrid_mp4"; break;
            }

            // Only restart OBS if a setting that touches OBS config/scene/encoder actually changed
            var oldMonSet = new HashSet<string>(_settings.SelectedMonitorIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var newMonSet = new HashSet<string>(newMonIds, StringComparer.OrdinalIgnoreCase);
            bool monitorsChanged = !oldMonSet.SetEquals(newMonSet);

            ObsRestartRequired =
                !string.Equals(_settings.Codec, newCodec, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_settings.QualityPreset, newPreset, StringComparison.OrdinalIgnoreCase) ||
                _settings.Fps != newFps ||
                _settings.BufferMinutes != newBufMin ||
                !string.Equals(_settings.ClipsFolder, newFolder, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_settings.RecordingFormat, newFormat, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_settings.MicDeviceId, newMicId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_settings.DesktopAudioDeviceId, newSpkId, StringComparison.OrdinalIgnoreCase) ||
                _settings.SeparateAudioTracks != newSepTracks ||
                monitorsChanged;

            _settings.Codec = newCodec;
            _settings.QualityPreset = newPreset;
            _settings.Fps = newFps;
            _settings.BufferMinutes = newBufMin;
            _settings.ClipsFolder = newFolder;
            _settings.SelectedMonitorIds = newMonIds;
            _settings.SaveHotkey = string.IsNullOrEmpty(_hotkeyBox.Text) ? "Ctrl+Alt+S" : _hotkeyBox.Text;
            _settings.SeparateAudioTracks = newSepTracks;
            _settings.TrayIconColor = _trayColorBox.SelectedItem.ToString();
            _settings.MicDeviceId = newMicId;
            _settings.DesktopAudioDeviceId = newSpkId;
            _settings.RecordingFormat = newFormat;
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

            PendingCanvas = canvas;
            if (!_deferWrite)
            {
                int ramCapMb;
                ObsConfigWriter.ApplySettings(_settings, _gpu, canvas, out ramCapMb);
                ApplyStartupToggle(_startupChk.Checked);

                bool wantSleep = _allowSleepChk.Checked;
                if (wantSleep != _settings.AllowPcSleep)
                {
                    if (ApplySleepOverride(wantSleep))
                    {
                        _settings.AllowPcSleep = wantSleep;
                        _settings.Save();
                    }
                }
            }
            else if (!ObsRestartRequired)
            {
                // Companion-only change (tray color, hotkey, startup, sleep override) — save without touching OBS!
                _settings.Save();
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        public static void ApplyDeferredExtras(CompanionSettings settings, bool wantStartup, bool wantSleep)
        {
            ApplyStartupToggle(wantStartup);
            if (wantSleep != settings.AllowPcSleep)
            {
                if (ApplySleepOverride(wantSleep))
                {
                    settings.AllowPcSleep = wantSleep;
                    settings.Save();
                }
            }
        }

        private static bool ApplySleepOverride(bool allow)
        {
            string args = allow
                ? "/requestsoverride PROCESS obs64.exe DISPLAY SYSTEM AWAYMODE"
                : "/requestsoverride PROCESS obs64.exe";

            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("powercfg.exe", args)
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                var proc = System.Diagnostics.Process.Start(psi);
                if (proc != null)
                {
                    proc.WaitForExit(10000);
                    if (proc.ExitCode == 0)
                    {
                        AppLog.Info("Updated Windows sleep override for obs64.exe: allow=" + allow);
                        return true;
                    }
                    AppLog.Warn("powercfg exited with code " + proc.ExitCode);
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                // User cancelled UAC prompt (error 1223) or elevation failed
                AppLog.Warn("Sleep override skipped/cancelled: " + ex.Message);
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed updating sleep override", ex);
            }
            return false;
        }

        private static void ApplyStartupToggle(bool enable)
        {
            string lnkPath = StartupShortcutPath;
            try
            {
                if (enable)
                {
                    string exePath = Application.ExecutablePath;
                    if (!File.Exists(exePath)) return;
                    ShortcutHelper.CreateShortcut(
                        lnkPath,
                        exePath,
                        Path.GetDirectoryName(exePath),
                        "Instant replay clipping companion for single or multiple monitors using OBS Studio");
                }
                else
                {
                    ShortcutHelper.DeleteIfExists(lnkPath);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed updating Windows Startup shortcut", ex);
            }
        }
    }
}
