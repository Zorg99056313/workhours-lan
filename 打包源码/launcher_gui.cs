// 研发工时统计系统 · 启动器（C# 5 / .NET Framework 自带编译器可编译）
// 一键启动：自动找 Python 运行时 → 校验环境 → 启动服务 → 打开浏览器
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Entry
{
    [STAThread]
    static void Main(string[] args)
    {
        bool autostart = false;
        foreach (string a in args) if (a == "--autostart") autostart = true;

        bool createdNew;
        using (Mutex mutex = new Mutex(true, "Local\\WorkHoursLauncher_v14", out createdNew))
        {
            if (!createdNew)
            {
                MessageBox.Show("工时统计系统已经在运行了。\n请看任务栏（或右下角托盘）。",
                    "研发工时统计系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(autostart));
        }
    }
}

class MainForm : Form
{
    readonly string appDir;
    Process proc;
    string localUrl = "";
    string lanUrl = "";
    bool openedOnce;
    readonly bool autostart;

    Label lblStatus;
    Label lblLocal;
    TextBox txtLan;
    RichTextBox txtLog;
    Button btStart, btOpen, btStop, btBackup, btFolder, btAuto, btFw;
    NotifyIcon tray;
    bool realExit;

    public MainForm(bool autostartMode)
    {
        autostart = autostartMode;
        appDir = Path.GetDirectoryName(Application.ExecutablePath);

        Text = "研发工时统计系统 · 启动器";
        ClientSize = new Size(620, 470);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Font = new Font("Microsoft YaHei", 9F);
        BackColor = Color.FromArgb(246, 248, 251);
        try { Icon = Properties.Resources.AppIcon; } catch { }

        // ---------- 托盘 ----------
        tray = new NotifyIcon();
        try { tray.Icon = Icon != null ? Icon : SystemIcons.Application; }
        catch { tray.Icon = SystemIcons.Application; }
        tray.Text = "研发工时统计系统";
        tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("显示窗口", null, delegate { ShowMe(); });
        menu.Items.Add("打开填报页面", null, delegate { OpenBrowser(); });
        menu.Items.Add("停止服务", null, delegate { StopServer(false); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, delegate { realExit = true; Close(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowMe(); };

        // ---------- 顶部状态 ----------
        lblStatus = new Label();
        lblStatus.SetBounds(18, 14, 584, 30);
        lblStatus.Text = "● 正在准备…";
        lblStatus.Font = new Font("Microsoft YaHei", 13F, FontStyle.Bold);
        lblStatus.ForeColor = Color.Gray;
        Controls.Add(lblStatus);

        lblLocal = new Label();
        lblLocal.SetBounds(20, 48, 584, 20);
        lblLocal.Text = "";
        lblLocal.ForeColor = Color.DimGray;
        Controls.Add(lblLocal);

        // ---------- 同事访问地址 ----------
        Label l = new Label();
        l.SetBounds(20, 80, 90, 20);
        l.Text = "同事访问地址";
        l.ForeColor = Color.DimGray;
        Controls.Add(l);

        txtLan = new TextBox();
        txtLan.SetBounds(112, 77, 400, 24);
        txtLan.ReadOnly = true;
        txtLan.BackColor = Color.White;
        txtLan.Text = "（启动后显示）";
        Controls.Add(txtLan);

        Button btCopy = MakeBtn("复制", 518, 76, 84);
        btCopy.Click += delegate
        {
            if (txtLan.Text.StartsWith("http"))
            {
                try { Clipboard.SetText(txtLan.Text); SetStatus("已复制地址，发给同事即可", Color.DarkGreen); }
                catch { }
            }
        };
        Controls.Add(btCopy);

        // ---------- 主按钮 ----------
        btStart = MakeBtn("▶  启动服务", 20, 118, 150, true);
        btStart.Click += delegate { StartServer(true); };
        Controls.Add(btStart);

        btOpen = MakeBtn("打开填报页面", 182, 118, 130);
        btOpen.Click += delegate { OpenBrowser(); };
        Controls.Add(btOpen);

        btStop = MakeBtn("■  停止服务", 324, 118, 130);
        btStop.Click += delegate { StopServer(true); };
        Controls.Add(btStop);

        btBackup = MakeBtn("备份数据", 466, 118, 136);
        btBackup.Click += delegate { RunTool("backup.py", "备份数据"); };
        Controls.Add(btBackup);

        // ---------- 次按钮 ----------
        btFolder = MakeBtn("打开数据文件夹", 20, 158, 150);
        btFolder.Click += delegate
        {
            string d = Path.Combine(appDir, "data");
            if (!Directory.Exists(d)) d = appDir;
            Process.Start("explorer.exe", "\"" + d + "\"");
        };
        Controls.Add(btFolder);

        btAuto = MakeBtn("", 182, 158, 150);
        btAuto.Click += delegate { ToggleAutostart(); };
        Controls.Add(btAuto);

        btFw = MakeBtn("允许局域网访问", 344, 158, 150);
        btFw.Click += delegate { AddFirewall(); };
        Controls.Add(btFw);

        Button btLog = MakeBtn("打开日志", 506, 158, 96);
        btLog.Click += delegate
        {
            string p = Path.Combine(appDir, "启动日志.txt");
            if (File.Exists(p)) Process.Start("notepad.exe", "\"" + p + "\"");
            else MessageBox.Show("还没有日志。先启动一次服务。", "提示");
        };
        Controls.Add(btLog);

        // ---------- 日志区 ----------
        txtLog = new RichTextBox();
        txtLog.SetBounds(20, 200, 582, 248);
        txtLog.ReadOnly = true;
        txtLog.BackColor = Color.White;
        txtLog.BorderStyle = BorderStyle.FixedSingle;
        txtLog.Font = new Font("Consolas", 9F);
        txtLog.WordWrap = true;
        Controls.Add(txtLog);

        UpdateAutoLabel();
        Load += delegate { OnLoaded(); };
        FormClosing += OnClosing;
    }

    Button MakeBtn(string text, int x, int y, int w)
    {
        return MakeBtn(text, x, y, w, false);
    }

    Button MakeBtn(string text, int x, int y, int w, bool primary)
    {
        Button b = new Button();
        b.SetBounds(x, y, w, 32);
        b.Text = text;
        b.FlatStyle = FlatStyle.System;
        b.Font = new Font("Microsoft YaHei", 9F, primary ? FontStyle.Bold : FontStyle.Regular);
        return b;
    }

    // ================================================================ 启动
    void OnLoaded()
    {
        Append("程序目录：" + appDir);
        string py = PythonExe();
        if (py == null)
        {
            SetStatus("✕ 找不到 Python 运行环境", Color.Firebrick);
            Append("");
            Append("没有找到 Python。");
            Append("如果是用安装包安装的，说明 runtime 目录缺失或被杀毒软件删掉了。");
            Append("请重新运行安装包，或把杀毒软件对该文件夹的拦截关掉。");
            return;
        }
        Append("运行环境：" + py);

        if (autostart)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = true;
            StartServer(false);
        }
        else
        {
            StartServer(true);
        }
    }

    string PythonExe()
    {
        string bundled = Path.Combine(appDir, Path.Combine("runtime", "python.exe"));
        if (File.Exists(bundled)) return bundled;
        string bundled2 = Path.Combine(appDir, "python.exe");
        if (File.Exists(bundled2)) return bundled2;
        // 退回系统 python
        if (CanRun("python")) return "python";
        if (CanRun("py")) return "py";
        return null;
    }

    bool CanRun(string exe)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe,
                exe == "py" ? "-3 -c \"import sys\"" : "-c \"import sys\"");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                return p.HasExited && p.ExitCode == 0;
            }
        }
        catch { return false; }
    }

    int ConfigPort()
    {
        try
        {
            string p = Path.Combine(appDir, Path.Combine("app", "config.py"));
            if (!File.Exists(p)) return 8000;
            string txt = File.ReadAllText(p, Encoding.UTF8);
            Match m = Regex.Match(txt, @"(?m)^\s*PORT\s*=\s*(\d+)");
            if (m.Success)
            {
                int v;
                if (int.TryParse(m.Groups[1].Value, out v) && v > 0) return v;
            }
        }
        catch { }
        return 8000;
    }

    bool PortOpen(int port)
    {
        try
        {
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult ar = c.BeginConnect("127.0.0.1", port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(600)) return false;
                c.EndConnect(ar);
                return c.Connected;
            }
        }
        catch { return false; }
    }

    void StartServer(bool openPage)
    {
        if (proc != null && !proc.HasExited)
        {
            Append("服务已经在运行了。");
            if (openPage) OpenBrowser();
            return;
        }
        int port = ConfigPort();
        if (PortOpen(port))
        {
            Append("端口 " + port + " 上已经有服务在运行，直接使用它。");
            localUrl = "http://127.0.0.1:" + port;
            SetStatus("● 服务运行中", Color.SeaGreen);
            lblLocal.Text = localUrl;
            if (openPage) OpenBrowser();
            return;
        }

        string py = PythonExe();
        if (py == null) return;

        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(py, "launcher.py");
            psi.WorkingDirectory = appDir;
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";

            proc = new Process();
            proc.StartInfo = psi;
            proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(e.Data); };
            proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { OnLine(e.Data); };
            proc.EnableRaisingEvents = true;
            proc.Exited += delegate { OnExited(); };

            Append("");
            Append("--------------------------------------------");
            Append("正在启动服务…");
            proc.Start();
            try { proc.StandardInput.Close(); } catch { }
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            SetStatus("◐ 启动中…", Color.DarkOrange);
            btStart.Enabled = false;

            if (openPage) WaitThenOpen();
        }
        catch (Exception ex)
        {
            Append("启动失败：" + ex.Message);
            SetStatus("✕ 启动失败", Color.Firebrick);
            btStart.Enabled = true;
        }
    }

    void WaitThenOpen()
    {
        Thread t = new Thread(delegate()
        {
            for (int i = 0; i < 60; i++)
            {
                Thread.Sleep(300);
                if (localUrl.Length > 0) break;
                string u = "http://127.0.0.1:" + ConfigPort();
                if (PortOpen(ConfigPort()))
                {
                    localUrl = u;
                    break;
                }
            }
            Thread.Sleep(250);
            Invoke((MethodInvoker)delegate
            {
                if (localUrl.Length > 0) SetStatus("● 服务运行中", Color.SeaGreen);
            });
            if (!openedOnce) OpenBrowser();
        });
        t.IsBackground = true;
        t.Start();
    }

    void OnLine(string s)
    {
        if (s == null) return;
        if (InvokeRequired) { try { BeginInvoke((MethodInvoker)delegate { OnLine(s); }); } catch { } return; }
        Append(s);

        Match m = Regex.Match(s, @"http://127\.0\.0\.1:(\d+)");
        if (m.Success)
        {
            localUrl = m.Value;
            lblLocal.Text = localUrl;
        }
        Match lm = Regex.Match(s, @"http://((?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}):(\d+)");
        if (lm.Success)
        {
            lanUrl = lm.Value;
            txtLan.Text = lanUrl;
        }
        if (s.IndexOf("已启动") >= 0)
        {
            SetStatus("● 服务运行中", Color.SeaGreen);
            btStart.Enabled = false;
        }
    }

    void OnExited()
    {
        if (InvokeRequired) { try { BeginInvoke((MethodInvoker)delegate { OnExited(); }); } catch { } return; }
        int code = -1;
        try { code = proc.ExitCode; } catch { }
        Append("");
        Append("服务已停止（退出码 " + code + "）。");
        SetStatus("○ 未启动", Color.Gray);
        btStart.Enabled = true;
        localUrl = "";
        lblLocal.Text = "";
    }

    // ================================================================ 操作
    void OpenBrowser()
    {
        string u = localUrl;
        if (u.Length == 0)
        {
            int port = ConfigPort();
            if (PortOpen(port)) u = "http://127.0.0.1:" + port;
        }
        if (u.Length == 0)
        {
            MessageBox.Show("服务还没启动。请先点「启动服务」。", "提示");
            return;
        }
        try { Process.Start(u); openedOnce = true; }
        catch (Exception ex) { Append("打开浏览器失败：" + ex.Message); }
    }

    void StopServer(bool ask)
    {
        if (proc == null || proc.HasExited)
        {
            // 可能是别的方式启动的（比如 .bat），用 stop.py 兜底
            Append("正在停止服务…");
            RunTool("stop.py", "停止服务", false);
            SetStatus("○ 未启动", Color.Gray);
            btStart.Enabled = true;
            return;
        }
        if (ask &&
            MessageBox.Show("确定要停止服务吗？停掉后同事就打不开填报页面了。",
                "停止服务", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            proc.Kill();
            Append("已发送停止命令。");
        }
        catch (Exception ex) { Append("停止失败：" + ex.Message); }
    }

    void RunTool(string script, string name)
    {
        RunTool(script, name, true);
    }

    void RunTool(string script, string name, bool verbose)
    {
        string py = PythonExe();
        if (py == null) return;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(py, script);
            psi.WorkingDirectory = appDir;
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) { try { BeginInvoke((MethodInvoker)delegate { Append(e.Data); }); } catch { } }
            };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) { try { BeginInvoke((MethodInvoker)delegate { Append(e.Data); }); } catch { } }
            };
            if (verbose) Append("");
            if (verbose) Append("---- " + name + " ----");
            p.Start();
            try { p.StandardInput.WriteLine(); p.StandardInput.Close(); } catch { }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex) { Append(name + " 失败：" + ex.Message); }
    }

    void ToggleAutostart()
    {
        try
        {
            RegistryKey k = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (k == null) { MessageBox.Show("无法写入注册表。", "提示"); return; }
            string exe = Application.ExecutablePath;
            object cur = k.GetValue("WorkHoursServer");
            if (cur == null)
            {
                k.SetValue("WorkHoursServer", "\"" + exe + "\" --autostart");
                Append("已设置：开机自动启动（登录后最小化运行）");
            }
            else
            {
                k.DeleteValue("WorkHoursServer", false);
                Append("已取消：开机自动启动");
            }
            k.Close();
            UpdateAutoLabel();
        }
        catch (Exception ex) { MessageBox.Show("设置失败：" + ex.Message, "提示"); }
    }

    void UpdateAutoLabel()
    {
        bool on = false;
        try
        {
            RegistryKey k = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", false);
            if (k != null) { on = k.GetValue("WorkHoursServer") != null; k.Close(); }
        }
        catch { }
        btAuto.Text = on ? "✓ 开机自启（已开）" : "开机自动启动";
    }

    void AddFirewall()
    {
        int port = ConfigPort();
        DialogResult r = MessageBox.Show(
            "这一步需要管理员权限（会弹出 Windows 的许可确认框）。\n\n" +
            "作用是放行 TCP 端口 " + port + "，让同一局域网里的同事能打开填报页面。\n" +
            "只需要做一次，以后不用再点。\n\n继续吗？",
            "允许局域网访问", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (r != DialogResult.OK) return;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh",
                "advfirewall firewall delete rule name=\"WorkHoursServer\"");
            psi.CreateNoWindow = true; psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            Process p0 = Process.Start(psi);
            p0.WaitForExit(4000);

            ProcessStartInfo psi2 = new ProcessStartInfo("netsh",
                "advfirewall firewall add rule name=\"WorkHoursServer\" dir=in action=allow protocol=TCP localport=" + port);
            psi2.Verb = "runas";
            psi2.UseShellExecute = true;
            psi2.WindowStyle = ProcessWindowStyle.Hidden;
            Process p = Process.Start(psi2);
            p.WaitForExit(20000);
            if (p.ExitCode == 0) Append("防火墙规则已添加（端口 " + port + "）。同事现在可以访问了。");
            else Append("防火墙规则添加失败（退出码 " + p.ExitCode + "）。请用管理员身份重新运行安装包。");
        }
        catch (Exception ex)
        {
            Append("防火墙设置未完成：" + ex.Message);
        }
    }

    // ================================================================ 杂项
    void SetStatus(string text, Color color)
    {
        lblStatus.Text = text;
        lblStatus.ForeColor = color;
        if (tray != null) tray.Text = "研发工时统计系统：" + text.Replace("●", "").Replace("○", "").Replace("◐", "").Trim();
    }

    void Append(string s)
    {
        txtLog.AppendText((s ?? "") + Environment.NewLine);
        if (txtLog.TextLength > 200000)
            txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 100000);
        txtLog.SelectionStart = txtLog.TextLength;
        txtLog.ScrollToCaret();

        try
        {
            string p = Path.Combine(appDir, "启动日志.txt");
            FileInfo fi = new FileInfo(p);
            if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
            File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + (s ?? "") + Environment.NewLine, Encoding.UTF8);
        }
        catch { }
    }

    void ShowMe()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (!realExit && proc != null && !proc.HasExited)
        {
            DialogResult r = MessageBox.Show(
                "关闭这个窗口，服务也会停止，同事就打不开填报页面了。\n\n" +
                "要让它在后台继续运行，请选「否」，然后最小化窗口。\n\n确定要关闭吗？",
                "确认关闭", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes)
            {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
                return;
            }
            try { proc.Kill(); } catch { }
        }
        try { tray.Visible = false; tray.Dispose(); } catch { }
    }
}
