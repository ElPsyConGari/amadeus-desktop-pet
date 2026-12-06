using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Amadeus · 红莉栖桌宠")]
[assembly: AssemblyVersion("0.1.1.0")]

internal class Launcher : Form
{
    readonly Install install;
    readonly Label status = new Label();
    readonly ProgressBar progress = new ProgressBar();
    readonly Button launch = new Button(), chat = new Button();
    bool busy;

    Launcher(Install install) {
        this.install = install;
        Text = "Amadeus · 红莉栖桌宠";
        Font = new Font("Microsoft YaHei UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 165);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        status.SetBounds(20, 16, 460, 53);
        progress.SetBounds(20, 75, 460, 14);
        launch.SetBounds(20, 106, 164, 36);
        chat.SetBounds(195, 106, 285, 36);
        launch.Text = "启动红莉栖";
        chat.Text = "启用本地 AI 聊天（约 4.68 GB）";
        Controls.AddRange(new Control[] {status, progress, launch, chat});
        launch.Click += async delegate { await Run(false); };
        chat.Click += async delegate { await Run(true); };
        Shown += async delegate { await Run(false); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (busy && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
            }
        };
    }

    void Report(string message, int percent) {
        BeginInvoke((Action)delegate {
            status.Text = message;
            progress.Style = percent < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
            if (percent >= 0) progress.Value = Math.Min(100, percent);
        });
    }

    async Task Run(bool enableChat) {
        if (busy) return;
        busy = true; launch.Enabled = chat.Enabled = false;
        try {
            await Task.Run(delegate {
                if (enableChat) install.EnableChat(Report);
                else { install.Prepare(Report); install.StartPet(); }
            });
            status.Text = enableChat
                ? "本地聊天已准备好。退出桌宠并重新启动后，双击角色打开聊天。"
                : "红莉栖已在桌面上。右键打开菜单。关闭这个窗口，她也会继续陪你。";
            progress.Style = ProgressBarStyle.Continuous; progress.Value = 100;
            if (!enableChat) WindowState = FormWindowState.Minimized;
        } catch(Exception ex) {
            status.Text = "准备失败。检查网络和剩余磁盘空间后可以重试。";
            MessageBox.Show(this, ex.GetBaseException().Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        } finally {
            busy = false; launch.Enabled = true; chat.Enabled = install.Ready;
            if (install.ChatReady) {chat.Text = "已启用本地 AI 聊天"; chat.Enabled = false;}
        }
    }

    [STAThread]
    static int Main(string[] args) {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        bool check = args.Length == 3 && args[0] == "--check-install";
        var install = new Install(check ? Path.GetFullPath(args[1]) : Path.Combine(baseDir, "AmadeusDesktopPet"),
            check ? Path.GetFullPath(args[2]) : AppDomain.CurrentDomain.BaseDirectory);
        using(var mutex = new Mutex(false, @"Local\AmadeusDesktopPetLauncher" + (check ? "Test" : ""))) {
            bool owns;
            try { owns = mutex.WaitOne(0); } catch(AbandonedMutexException) { owns = true; }
            if (!owns) {
                if (!check) {
                    foreach(var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)) {
                        if(p.Id != Process.GetCurrentProcess().Id && p.MainWindowHandle != IntPtr.Zero) {
                            ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); break;
                        }
                    }
                }
                return 0;
            }
            try {
                if(check) { install.Prepare((s, n)=>{}); return 0; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Launcher(install)); return 0;
            } catch(Exception ex) {
                if(check) File.WriteAllText(Path.Combine(install.Root, "check-error.txt"), ex.ToString());
                else MessageBox.Show(ex.Message, "Amadeus");
                return 1;
            } finally { mutex.ReleaseMutex(); }
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w, int n);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
}
