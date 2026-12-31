using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using ObsClipsCompanion;

namespace ObsClipsInstaller
{
    static class Program
    {
        public const string AppName = "OBS Clips Companion";
        public const string AppVersion = "1.5.1";
        public const string ExeName = "ClipsCompanion.exe";
        public const string UninstExeName = "Uninstall.exe";
        public const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OBSClipsCompanion";

        public static string InstallDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\OBS Clips Companion");
            }
        }

        public static string StartMenuShortcut
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    "OBS Clips Companion.lnk");
            }
        }

        public static string DesktopShortcut
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "OBS Clips Companion.lnk");
            }
        }

        public static string StartupShortcut
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    "OBS Clips Companion.lnk");
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length > 0 && args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                RunUninstall();
                return;
            }

            Application.Run(new InstallerForm());
        }

        private static void RunUninstall()
        {
            var res = MessageBox.Show(
                "Uninstall OBS Clips Companion?\n\nYour saved clips and OBS streaming profiles will NOT be deleted.",
                AppName + " - Uninstall",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res != DialogResult.Yes) return;

            StopRunningCompanion();
            DeleteFileSafe(StartMenuShortcut);
            DeleteFileSafe(DesktopShortcut);
            DeleteFileSafe(StartupShortcut);

            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, false); } catch { }

            string targetDir = InstallDir;
            try
            {
                // Self-delete install directory shortly after this process exits
                var psi = new ProcessStartInfo("cmd.exe",
                    string.Format("/c ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{0}\"", targetDir))
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(psi);
            }
            catch { }

            MessageBox.Show("OBS Clips Companion has been uninstalled.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public static void StopRunningCompanion()
        {
            // Ask cleanly first, fall back to Kill only if still unresponsive
            try
            {
                var psi = new ProcessStartInfo("taskkill", "/IM ClipsCompanion.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                var tk = Process.Start(psi);
                if (tk != null) tk.WaitForExit(1500);
            }
            catch { }

            for (int i = 0; i < 6; i++)
            {
                if (Process.GetProcessesByName("ClipsCompanion").Length == 0) return;
                Thread.Sleep(200);
            }

            foreach (var p in Process.GetProcessesByName("ClipsCompanion"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(2000);
                }
                catch { }
            }
        }

        private static void DeleteFileSafe(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    public class InstallerForm : Form
    {
        private readonly CheckBox _startMenuChk;
        private readonly CheckBox _desktopChk;
        private readonly CheckBox _startupChk;
        private readonly CheckBox _launchChk;
        private readonly Button _installBtn;
        private readonly Label _statusLabel;

        public InstallerForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            Text = Program.AppName + " Setup (v" + Program.AppVersion + ")";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(470, 316);
            BackColor = Color.FromArgb(248, 249, 251);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var title = new Label
            {
                Text = "Install " + Program.AppName,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                Location = new Point(22, 18),
                AutoSize = true
            };
            Controls.Add(title);

            var sub = new Label
            {
                Text = "Installs cleanly per-user (no admin required).\nLocation: " + Program.InstallDir,
                ForeColor = Color.FromArgb(75, 85, 100),
                Location = new Point(24, 48),
                Size = new Size(422, 42)
            };
            Controls.Add(sub);

            _startMenuChk = new CheckBox
            {
                Text = "Create Start Menu shortcut",
                Checked = true,
                Location = new Point(26, 102),
                AutoSize = true
            };
            Controls.Add(_startMenuChk);

            _desktopChk = new CheckBox
            {
                Text = "Create Desktop shortcut",
                Checked = false,
                Location = new Point(26, 130),
                AutoSize = true
            };
            Controls.Add(_desktopChk);

            _startupChk = new CheckBox
            {
                Text = "Start automatically with Windows",
                Checked = false,
                Location = new Point(26, 158),
                AutoSize = true
            };
            Controls.Add(_startupChk);

            _launchChk = new CheckBox
            {
                Text = "Launch after installing",
                Checked = true,
                Location = new Point(26, 186),
                AutoSize = true
            };
            Controls.Add(_launchChk);

            _statusLabel = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(39, 174, 96),
                Location = new Point(26, 224),
                Size = new Size(418, 22)
            };
            Controls.Add(_statusLabel);

            var cancelBtn = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(246, 260),
                Size = new Size(92, 34)
            };
            Controls.Add(cancelBtn);

            _installBtn = new Button
            {
                Text = "Install",
                Location = new Point(348, 260),
                Size = new Size(100, 34),
                BackColor = Color.FromArgb(46, 204, 113),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += OnInstallClick;
            Controls.Add(_installBtn);

            AcceptButton = _installBtn;
            CancelButton = cancelBtn;
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            _installBtn.Enabled = false;
            _statusLabel.ForeColor = Color.FromArgb(60, 70, 85);
            _statusLabel.Text = "Installing...";

            bool makeStartMenu = _startMenuChk.Checked;
            bool makeDesktop = _desktopChk.Checked;
            bool makeStartup = _startupChk.Checked;
            bool launchAfter = _launchChk.Checked;

            Task.Run(() =>
            {
                try
                {
                    Program.StopRunningCompanion();

                    string dir = Program.InstallDir;
                    Directory.CreateDirectory(dir);

                    string exePath = Path.Combine(dir, Program.ExeName);
                    string icoPath = Path.Combine(dir, "app.ico");
                    string uninstPath = Path.Combine(dir, Program.UninstExeName);

                    ExtractResource("ClipsCompanion.exe", exePath);
                    ExtractResource("app.ico", icoPath);

                    string selfPath = Assembly.GetExecutingAssembly().Location;
                    if (!string.Equals(selfPath, uninstPath, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(selfPath, uninstPath, true);
                    }

                    string desc = "Instant replay clipping companion for single or multiple monitors using OBS Studio";
                    if (makeStartMenu)
                        ShortcutHelper.CreateShortcut(Program.StartMenuShortcut, exePath, dir, desc);
                    if (makeDesktop)
                        ShortcutHelper.CreateShortcut(Program.DesktopShortcut, exePath, dir, desc);
                    if (makeStartup)
                        ShortcutHelper.CreateShortcut(Program.StartupShortcut, exePath, dir, desc);

                    using (var key = Registry.CurrentUser.CreateSubKey(Program.UninstallRegKey))
                    {
                        if (key != null)
                        {
                            key.SetValue("DisplayName", Program.AppName);
                            key.SetValue("DisplayVersion", Program.AppVersion);
                            key.SetValue("Publisher", "OBS Clips Companion");
                            key.SetValue("DisplayIcon", exePath + ",0");
                            key.SetValue("InstallLocation", dir);
                            key.SetValue("UninstallString", "\"" + uninstPath + "\" --uninstall");
                            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        }
                    }

                    BeginInvoke((Action)(() =>
                    {
                        _statusLabel.ForeColor = Color.FromArgb(39, 174, 96);
                        _statusLabel.Text = "Installed successfully!";
                        if (launchAfter && File.Exists(exePath))
                        {
                            Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = dir, UseShellExecute = true });
                        }
                        Close();
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() =>
                    {
                        _statusLabel.ForeColor = Color.FromArgb(192, 57, 43);
                        _statusLabel.Text = "Install failed: " + ex.Message;
                        _installBtn.Enabled = true;
                    }));
                }
            });
        }

        private static void ExtractResource(string resourceName, string targetPath)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded resource: " + resourceName);

                using (var fs = File.Create(targetPath))
                {
                    stream.CopyTo(fs);
                }
            }
        }
    }
}
