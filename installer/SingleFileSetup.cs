using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("H-ADB Setup")]
[assembly: AssemblyProduct("H-ADB v1.0.0 Installer")]
[assembly: AssemblyCompany("asydalwr (github.com/asydalwr)")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace H_ADB_Setup
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    internal sealed class SetupForm : Form
    {
        private bool _isArabic;
        private readonly Label _lblTitle;
        private readonly Label _lblSub;
        private readonly Label _lblDest;
        private readonly TextBox _txtDir;
        private readonly Button _btnBrowse;
        private readonly Button _btnLang;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkLaunch;
        private readonly ProgressBar _progress;
        private readonly Label _lblStatus;
        private readonly Button _btnInstall;
        private readonly Button _btnCancel;

        public SetupForm()
        {
            Text = "H-ADB v1.0.0 Setup";
            Size = new Size(540, 380);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.FromArgb(13, 15, 18);
            ForeColor = Color.FromArgb(240, 244, 248);
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _lblTitle = new Label
            {
                Text = "H-ADB v1.0.0 Installer",
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(240, 244, 248),
                Location = new Point(22, 18),
                Size = new Size(390, 28)
            };

            _lblSub = new Label
            {
                Text = "Android Servicing & Mirroring Utility (Offline-First)",
                ForeColor = Color.FromArgb(166, 176, 190),
                Location = new Point(22, 48),
                Size = new Size(390, 20)
            };

            _btnLang = new Button
            {
                Text = "عربي",
                Location = new Point(438, 20),
                Size = new Size(72, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(29, 78, 216),
                ForeColor = Color.White
            };
            _btnLang.FlatAppearance.BorderSize = 0;
            _btnLang.Click += (s, e) => ToggleLang();

            _lblDest = new Label
            {
                Text = "Install Location:",
                ForeColor = Color.FromArgb(166, 176, 190),
                Location = new Point(22, 86),
                Size = new Size(488, 20)
            };

            _txtDir = new TextBox
            {
                Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "H-ADB"),
                Location = new Point(22, 110),
                Size = new Size(396, 26),
                BackColor = Color.FromArgb(24, 26, 31),
                ForeColor = Color.FromArgb(240, 244, 248),
                BorderStyle = BorderStyle.FixedSingle
            };

            _btnBrowse = new Button
            {
                Text = "Browse...",
                Location = new Point(426, 109),
                Size = new Size(84, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 41, 50),
                ForeColor = Color.White
            };
            _btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(53, 59, 69);
            _btnBrowse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                        _txtDir.Text = Path.Combine(dlg.SelectedPath, "H-ADB");
                }
            };

            _chkDesktop = new CheckBox { Text = "Create Desktop Shortcut", Checked = true, Location = new Point(22, 150), Size = new Size(488, 24) };
            _chkStartMenu = new CheckBox { Text = "Create Start Menu Shortcut", Checked = true, Location = new Point(22, 176), Size = new Size(488, 24) };
            _chkLaunch = new CheckBox { Text = "Launch H-ADB after installation", Checked = true, Location = new Point(22, 202), Size = new Size(488, 24) };

            _progress = new ProgressBar { Location = new Point(22, 240), Size = new Size(488, 14), Minimum = 0, Maximum = 100 };

            _lblStatus = new Label
            {
                Text = "Ready to install H-ADB v1.0.0 (includes Platform-Tools 37.0.3 & scrcpy 5.1).",
                ForeColor = Color.FromArgb(166, 176, 190),
                Location = new Point(22, 262),
                Size = new Size(488, 32)
            };

            _btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(296, 302),
                Size = new Size(96, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 41, 50),
                ForeColor = Color.White
            };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(53, 59, 69);
            _btnCancel.Click += (s, e) => Close();

            _btnInstall = new Button
            {
                Text = "Install H-ADB",
                Location = new Point(400, 302),
                Size = new Size(110, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(29, 78, 216),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += async (s, e) => await InstallAsync();

            Controls.AddRange(new Control[]
            {
                _lblTitle, _lblSub, _btnLang, _lblDest, _txtDir, _btnBrowse,
                _chkDesktop, _chkStartMenu, _chkLaunch, _progress, _lblStatus, _btnCancel, _btnInstall
            });
        }

        private void ToggleLang()
        {
            _isArabic = !_isArabic;
            RightToLeft = _isArabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = _isArabic;
            _btnLang.Text = _isArabic ? "EN" : "عربي";
            _lblTitle.Text = _isArabic ? "مثبّت برنامج H-ADB v1.0.0" : "H-ADB v1.0.0 Installer";
            _lblSub.Text = _isArabic ? "أداة صيانة وعرض شاشة أندرويد (محلي بالكامل)" : "Android Servicing & Mirroring Utility (Offline-First)";
            _lblDest.Text = _isArabic ? "مسار التثبيت:" : "Install Location:";
            _btnBrowse.Text = _isArabic ? "استعراض..." : "Browse...";
            _chkDesktop.Text = _isArabic ? "إنشاء اختصار على سطح المكتب" : "Create Desktop Shortcut";
            _chkStartMenu.Text = _isArabic ? "إنشاء اختصار في قائمة ابدأ" : "Create Start Menu Shortcut";
            _chkLaunch.Text = _isArabic ? "تشغيل H-ADB بعد انتهاء التثبيت" : "Launch H-ADB after installation";
            _btnCancel.Text = _isArabic ? "إلغاء" : "Cancel";
            _btnInstall.Text = _isArabic ? "تثبيت H-ADB" : "Install H-ADB";
            _lblStatus.Text = _isArabic
                ? "جاهز لتثبيت H-ADB v1.0.0 (يتضمن Platform-Tools 37.0.3 وscrcpy 5.1)."
                : "Ready to install H-ADB v1.0.0 (includes Platform-Tools 37.0.3 & scrcpy 5.1).";
        }

        private async Task InstallAsync()
        {
            string targetDir = _txtDir.Text.Trim();
            if (string.IsNullOrEmpty(targetDir)) return;

            _btnInstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _lblStatus.Text = _isArabic ? "جاري فك ضغط الملفات وتثبيت البرنامج..." : "Extracting files and installing H-ADB...";

            try
            {
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(targetDir);
                    using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("H_ADB_Setup.Payload.zip"))
                    {
                        if (res == null) throw new InvalidOperationException("Embedded payload missing.");
                        using (var zip = new ZipArchive(res, ZipArchiveMode.Read))
                        {
                            int total = zip.Entries.Count;
                            int done = 0;
                            string fullTarget = Path.GetFullPath(targetDir);
                            foreach (var entry in zip.Entries)
                            {
                                string destPath = Path.GetFullPath(Path.Combine(fullTarget, entry.FullName));
                                if (!destPath.StartsWith(fullTarget, StringComparison.OrdinalIgnoreCase)) continue;
                                if (string.IsNullOrEmpty(entry.Name))
                                {
                                    Directory.CreateDirectory(destPath);
                                }
                                else
                                {
                                    Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                                    entry.ExtractToFile(destPath, true);
                                }
                                done++;
                                if (done % 4 == 0 || done == total)
                                {
                                    int pct = (int)(90.0 * done / Math.Max(1, total));
                                    BeginInvoke((Action)(() => _progress.Value = pct));
                                }
                            }
                        }
                    }

                    using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\H-ADB"))
                    {
                        key.SetValue("DisplayName", "H-ADB v1.0.0");
                        key.SetValue("DisplayVersion", "1.0.0");
                        key.SetValue("Publisher", "H-ADB");
                        key.SetValue("InstallLocation", targetDir);
                        key.SetValue("DisplayIcon", Path.Combine(targetDir, "H-ADB.exe"));
                        key.SetValue("UninstallString", "\"" + Path.Combine(targetDir, "H-ADB.exe") + "\" --uninstall");
                    }
                });

                string appExe = Path.Combine(targetDir, "H-ADB.exe");
                if (_chkStartMenu.Checked)
                {
                    string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "H-ADB");
                    Directory.CreateDirectory(smDir);
                    CreateShortcut(Path.Combine(smDir, "H-ADB.lnk"), appExe, targetDir);
                }
                if (_chkDesktop.Checked)
                {
                    string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "H-ADB.lnk");
                    CreateShortcut(desk, appExe, targetDir);
                }

                _progress.Value = 100;
                _lblStatus.Text = _isArabic ? "تم تثبيت H-ADB بنجاح!" : "H-ADB installed successfully!";

                if (_chkLaunch.Checked && File.Exists(appExe))
                    Process.Start(new ProcessStartInfo { FileName = appExe, WorkingDirectory = targetDir, UseShellExecute = true });

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Installation failed:\n" + ex.Message, "H-ADB Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _btnInstall.Enabled = true;
                _btnBrowse.Enabled = true;
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workDir;
            shortcut.IconLocation = targetPath + ",0";
            shortcut.Save();
        }
    }
}
