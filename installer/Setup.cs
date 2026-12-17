using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PotluckFS.Setup
{
    internal static class Program
    {
        internal const string AppName = "PotluckFS";
        internal const string AppVersion = "0.2.3";
        private const string PayloadMagic = "PFSETUP1";
        private static long _payloadOffset;
        private static long _payloadLength;

        [STAThread]
        private static int Main(string[] args)
        {
            if (!LocatePayload())
                return 2;

            if (args.Length >= 2 && args[0].Equals("/test", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(args[1]);
                CopyPayload(Path.Combine(args[1], AppName + ".exe"), null);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
            return 0;
        }

        private static bool LocatePayload()
        {
            try
            {
                using (var fs = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read))
                {
                    if (fs.Length < 64) return false;
                    fs.Seek(-16, SeekOrigin.End);
                    var footer = new byte[16];
                    if (fs.Read(footer, 0, 16) != 16) return false;
                    _payloadLength = BitConverter.ToInt64(footer, 0);
                    var magic = Encoding.ASCII.GetString(footer, 8, 8);
                    if (magic != PayloadMagic || _payloadLength <= 0 || _payloadLength > fs.Length - 16) return false;
                    _payloadOffset = fs.Length - 16 - _payloadLength;
                    return true;
                }
            }
            catch { return false; }
        }

        internal static void CopyPayload(string destination, ProgressBar progress)
        {
            using (var src = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read))
            using (var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.Seek(_payloadOffset, SeekOrigin.Begin);
                var buffer = new byte[1024 * 1024];
                long remaining = _payloadLength;
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int read = src.Read(buffer, 0, want);
                    if (read <= 0) throw new IOException("安装包数据不完整。");
                    dst.Write(buffer, 0, read);
                    remaining -= read;
                    if (progress != null)
                    {
                        progress.Value = (int)((_payloadLength - remaining) * 100 / _payloadLength);
                        Application.DoEvents();
                    }
                }
            }
        }

        internal static string GetInstallDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        }

        internal static string GetExePath()
        {
            return Path.Combine(GetInstallDir(), AppName + ".exe");
        }

        internal static void CreateShortcut(string linkPath, string targetPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath));
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { targetPath });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(targetPath) });
            linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "PotluckFS 局域网共享文件夹管理工具" });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        internal static void WriteUninstaller(string installDir)
        {
            string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
            string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName);
            string cmd = "@echo off\r\n" +
                         "taskkill /f /im PotluckFS.exe >nul 2>&1\r\n" +
                         "del \"" + desktop + "\" >nul 2>&1\r\n" +
                         "rmdir /s /q \"" + startMenu + "\" >nul 2>&1\r\n" +
                         "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PotluckFS\" /f >nul 2>&1\r\n" +
                         "start \"\" powershell.exe -NoProfile -WindowStyle Hidden -Command \"Start-Sleep -Seconds 2; Remove-Item -LiteralPath '" + installDir.Replace("'", "''") + "' -Recurse -Force\"\r\n";
            File.WriteAllText(Path.Combine(installDir, "uninstall.cmd"), cmd, Encoding.Default);
        }

        internal static void RegisterUninstall(string installDir, string exePath)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PotluckFS"))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", AppVersion);
                key.SetValue("Publisher", AppName);
                key.SetValue("InstallLocation", installDir);
                key.SetValue("DisplayIcon", exePath);
                key.SetValue("UninstallString", "cmd.exe /c \"" + Path.Combine(installDir, "uninstall.cmd") + "\"");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly Label _status;
        private readonly ProgressBar _progress;
        private readonly Button _install;
        private readonly Button _cancel;

        public SetupForm()
        {
            Text = "PotluckFS " + Program.AppVersion + " 安装程序";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 250);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F);

            var title = new Label
            {
                Text = "安装 PotluckFS " + Program.AppVersion,
                Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold),
                ForeColor = Color.FromArgb(20, 40, 80),
                AutoSize = true,
                Location = new Point(28, 24)
            };
            Controls.Add(title);

            var desc = new Label
            {
                Text = "局域网共享文件夹管理工具\n安装到当前用户目录，无需管理员权限。",
                ForeColor = Color.FromArgb(80, 95, 115),
                AutoSize = true,
                Location = new Point(30, 70)
            };
            Controls.Add(desc);

            var pathLabel = new Label
            {
                Text = "安装位置：" + Program.GetInstallDir(),
                ForeColor = Color.FromArgb(80, 95, 115),
                AutoEllipsis = true,
                Location = new Point(30, 124),
                Size = new Size(460, 20)
            };
            Controls.Add(pathLabel);

            _status = new Label
            {
                Text = "点击“开始安装”。",
                ForeColor = Color.FromArgb(50, 65, 85),
                AutoSize = true,
                Location = new Point(30, 152)
            };
            Controls.Add(_status);

            _progress = new ProgressBar
            {
                Location = new Point(30, 178),
                Size = new Size(460, 12),
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous
            };
            Controls.Add(_progress);

            _install = new Button
            {
                Text = "开始安装",
                Location = new Point(310, 205),
                Size = new Size(90, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White
            };
            _install.FlatAppearance.BorderSize = 0;
            _install.Click += OnInstall;
            Controls.Add(_install);

            _cancel = new Button
            {
                Text = "取消",
                Location = new Point(410, 205),
                Size = new Size(80, 32)
            };
            _cancel.Click += delegate { Close(); };
            Controls.Add(_cancel);
        }

        private void OnInstall(object sender, EventArgs e)
        {
            _install.Enabled = false;
            _cancel.Enabled = false;

            try
            {
                string installDir = Program.GetInstallDir();
                string exePath = Program.GetExePath();

                var running = Process.GetProcessesByName("PotluckFS");
                if (running.Length > 0)
                {
                    var answer = MessageBox.Show(this,
                        "检测到 PotluckFS 正在运行。安装前需要先关闭它，是否继续？",
                        "PotluckFS 安装", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (answer != DialogResult.Yes)
                    {
                        _install.Enabled = true;
                        _cancel.Enabled = true;
                        return;
                    }
                    foreach (var p in running) { try { p.Kill(); } catch { } }
                    System.Threading.Thread.Sleep(600);
                }

                _status.Text = "正在复制程序文件...";
                Directory.CreateDirectory(installDir);
                Program.CopyPayload(exePath, _progress);

                _status.Text = "正在创建快捷方式...";
                Program.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PotluckFS.lnk"), exePath);
                Program.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PotluckFS", "PotluckFS.lnk"), exePath);
                Program.WriteUninstaller(installDir);
                Program.RegisterUninstall(installDir, exePath);
                _progress.Value = 100;
                _status.Text = "安装完成。";

                var launch = MessageBox.Show(this,
                    "PotluckFS " + Program.AppVersion + " 安装完成。\n\n安装位置：" + installDir + "\n\n是否现在启动？",
                    "PotluckFS 安装", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (launch == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = installDir });
                Close();
            }
            catch (Exception ex)
            {
                _status.Text = "安装失败。";
                MessageBox.Show(this, "安装失败：" + ex.Message, "PotluckFS 安装", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _install.Enabled = true;
                _cancel.Enabled = true;
            }
        }
    }
}