// 研发工时统计系统 · 安装程序（C# 5 / .NET 运行时自带编译器可编译）
// 单文件安装包：内嵌 payload.zip（含便携 Python 运行时 + 程序），双击即装。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Entry
{
    /// <summary>把未处理异常写到 %TEMP%\whs_install_crash.log，方便排查"双击没反应"</summary>
    static void CrashLog(Exception ex)
    {
        try
        {
            string p = Path.Combine(Path.GetTempPath(), "whs_install_crash.log");
            File.AppendAllText(p,
                "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====" +
                Environment.NewLine + (ex == null ? "(null)" : ex.ToString()) +
                Environment.NewLine + Environment.NewLine, Encoding.UTF8);
        }
        catch { }
    }

    [STAThread]
    static void Main(string[] args)
    {
        // 任何未捕获异常都落盘，避免安装包"静默退出、什么都不留下"
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
        { CrashLog(e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        { CrashLog(e.ExceptionObject as Exception); };

        // 静默安装（给 IT 批量部署用）：
        //   研发工时统计系统_安装包_v1.5.4.exe /S [/D=D:\某目录] [/FIREWALL=0] [/DESKTOP=0] [/AUTOSTART=1]
        bool silent = false;
        string target = null;
        bool desktop = true, firewall = true, autostart = false;
        foreach (string a in args)
        {
            string s = a.Trim();
            if (s.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("--silent", StringComparison.OrdinalIgnoreCase)) silent = true;
            else if (s.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) target = s.Substring(3).Trim('"');
            else if (s.StartsWith("/FIREWALL=", StringComparison.OrdinalIgnoreCase))
                firewall = s.Substring(10) != "0";
            else if (s.StartsWith("/DESKTOP=", StringComparison.OrdinalIgnoreCase))
                desktop = s.Substring(9) != "0";
            else if (s.StartsWith("/AUTOSTART=", StringComparison.OrdinalIgnoreCase))
                autostart = s.Substring(11) != "0";
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (silent)
        {
            SetupForm f = new SetupForm();
            f.Hide();
            int rc = f.SilentInstall(target, desktop, firewall, autostart);
            Environment.Exit(rc);
            return;
        }
        Application.Run(new SetupForm());
    }
}

class SetupForm : Form
{
    const string APP_NAME = "研发工时统计系统";
    const string EXE_NAME = "WorkHours.exe";
    const string RUN_KEY = "WorkHoursServer";
    const string UNINST_KEY = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkHoursServer";
    const string RULE_NAME = "WorkHoursServer";

    TextBox txtPath;
    CheckBox cbDesktop, cbFirewall, cbAuto;
    Button btInstall, btBrowse, btClose, btRun;
    ProgressBar bar;
    Label lblStatus, lblTitle, lblHint;
    RichTextBox txtLog;
    bool done;
    bool silent;
    string installedDir;
    StringBuilder silentLog = new StringBuilder();

    public SetupForm()
    {
        Text = APP_NAME + " 安装程序";
        ClientSize = new Size(640, 470);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Font = new Font("Microsoft YaHei", 9F);
        BackColor = Color.FromArgb(246, 248, 251);
        try { Icon = Properties.Resources.AppIcon; } catch { }

        lblTitle = new Label();
        lblTitle.SetBounds(20, 16, 600, 34);
        lblTitle.Text = APP_NAME + "  v1.5.4";
        lblTitle.Font = new Font("Microsoft YaHei", 15F, FontStyle.Bold);
        lblTitle.ForeColor = Color.FromArgb(29, 78, 216);
        Controls.Add(lblTitle);

        lblHint = new Label();
        lblHint.SetBounds(22, 52, 600, 20);
        lblHint.Text = "研发人员工时填报 + 月度统计 + 研发费用归集报表　（自带运行环境，无需安装 Python）";
        lblHint.ForeColor = Color.DimGray;
        Controls.Add(lblHint);

        Label l1 = new Label();
        l1.SetBounds(20, 86, 70, 22);
        l1.Text = "安装到";
        Controls.Add(l1);

        txtPath = new TextBox();
        txtPath.SetBounds(92, 84, 420, 24);
        txtPath.Text = DefaultTarget();
        Controls.Add(txtPath);

        btBrowse = new Button();
        btBrowse.SetBounds(520, 83, 96, 26);
        btBrowse.Text = "浏览…";
        btBrowse.Click += delegate { Browse(); };
        Controls.Add(btBrowse);

        cbDesktop = MakeChk("在桌面创建快捷方式", 92, 120, true);
        cbFirewall = MakeChk("放行 Windows 防火墙（同事才能访问，需要一次管理员授权）", 92, 144, true);
        cbAuto = MakeChk("开机自动启动（登录后自动运行）", 92, 168, false);
        Controls.Add(cbDesktop); Controls.Add(cbFirewall); Controls.Add(cbAuto);

        btInstall = new Button();
        btInstall.SetBounds(20, 204, 180, 40);
        btInstall.Text = "开始安装";
        btInstall.Font = new Font("Microsoft YaHei", 11F, FontStyle.Bold);
        btInstall.Click += delegate { StartInstall(); };
        Controls.Add(btInstall);

        btRun = new Button();
        btRun.SetBounds(212, 204, 180, 40);
        btRun.Text = "启动程序";
        btRun.Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold);
        btRun.Enabled = false;
        btRun.Click += delegate { LaunchApp(); };
        Controls.Add(btRun);

        btClose = new Button();
        btClose.SetBounds(404, 204, 120, 40);
        btClose.Text = "关闭";
        btClose.Click += delegate { Close(); };
        Controls.Add(btClose);

        bar = new ProgressBar();
        bar.SetBounds(20, 254, 600, 16);
        bar.Minimum = 0; bar.Maximum = 100;
        Controls.Add(bar);

        lblStatus = new Label();
        lblStatus.SetBounds(22, 274, 600, 20);
        lblStatus.Text = "点「开始安装」即可。安装位置默认放在 D 盘，方便备份。";
        lblStatus.ForeColor = Color.DimGray;
        Controls.Add(lblStatus);

        txtLog = new RichTextBox();
        txtLog.SetBounds(20, 300, 600, 150);
        txtLog.ReadOnly = true;
        txtLog.BackColor = Color.White;
        txtLog.Font = new Font("Consolas", 8.5F);
        txtLog.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(txtLog);

        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (!done && bar.Value > 0 && bar.Value < 100)
            {
                if (MessageBox.Show("安装还没完成，确定要退出吗？", "确认",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    e.Cancel = true;
            }
        };
    }

    CheckBox MakeChk(string text, int x, int y, bool on)
    {
        CheckBox c = new CheckBox();
        c.SetBounds(x, y, 540, 22);
        c.Text = text;
        c.Checked = on;
        return c;
    }

    string DefaultTarget()
    {
        // 先看上次装在哪：升级时必须装回同一个目录，否则会变成两套（新的是空库）
        string prev = PrevInstallLocation();
        if (prev != null) return prev;
        try
        {
            string d = @"D:\";
            if (Directory.Exists(d))
            {
                // 试写一下，确认真的可写
                string probe = Path.Combine(d, ".whs_probe");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return Path.Combine(d, APP_NAME);
            }
        }
        catch { }
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), APP_NAME);
    }

    /// <summary>读注册表里上次的安装目录；不存在则返回 null</summary>
    static string PrevInstallLocation()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UNINST_KEY))
            {
                if (k == null) return null;
                string s = k.GetValue("InstallLocation") as string;
                if (s != null && s.Trim().Length > 0 && Directory.Exists(s.Trim()))
                    return s.Trim();
            }
        }
        catch { }
        return null;
    }

    static bool SamePath(string a, string b)
    {
        try
        {
            string x = Path.GetFullPath(a).TrimEnd('\\');
            string y = Path.GetFullPath(b).TrimEnd('\\');
            return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>旧库里有没有真实数据</summary>
    static bool HasOldData(string dir)
    {
        try
        {
            return dir != null && File.Exists(Path.Combine(dir, "data", "timesheet.db"));
        }
        catch { return false; }
    }

    void Browse()
    {
        FolderBrowserDialog d = new FolderBrowserDialog();
        d.Description = "选择安装位置（建议放在 D 盘或非系统盘）";
        if (Directory.Exists(txtPath.Text)) d.SelectedPath = txtPath.Text;
        if (d.ShowDialog() == DialogResult.OK) txtPath.Text = d.SelectedPath;
    }

    void Log(string s)
    {
        if (silent) { silentLog.AppendLine(s); return; }
        if (InvokeRequired) { try { BeginInvoke((MethodInvoker)delegate { Log(s); }); } catch { } return; }
        txtLog.AppendText(s + Environment.NewLine);
        txtLog.SelectionStart = txtLog.TextLength;
        txtLog.ScrollToCaret();
    }

    void Status(string s, int pct)
    {
        if (silent) { silentLog.AppendLine("[状态] " + s); return; }
        if (InvokeRequired) { try { BeginInvoke((MethodInvoker)delegate { Status(s, pct); }); } catch { } return; }
        lblStatus.Text = s;
        if (pct >= 0) bar.Value = Math.Max(0, Math.Min(100, pct));
    }

    /// <summary>静默安装（无界面）。返回 0 表示成功。</summary>
    public int SilentInstall(string target, bool desktop, bool firewall, bool autostart)
    {
        silent = true;
        if (target == null || target.Trim().Length == 0) target = DefaultTarget();
        try { target = Path.GetFullPath(target.Trim().Trim('"')); }
        catch { return 2; }
        if (target.Length <= 3) return 2;

        cbDesktop.Checked = desktop;
        cbFirewall.Checked = firewall;
        cbAuto.Checked = autostart;

        DoInstall(target);

        string logPath = Path.Combine(Path.GetTempPath(), "whs_install.log");
        try { File.WriteAllText(logPath, silentLog.ToString(), Encoding.UTF8); } catch { }
        bool ok = done && Directory.Exists(target)
                  && File.Exists(Path.Combine(target, EXE_NAME));
        return ok ? 0 : 1;
    }

    void StartInstall()
    {
        string target = txtPath.Text.Trim();
        if (target.Length == 0) { MessageBox.Show("请填写安装位置。", "提示"); return; }
        try
        {
            target = Path.GetFullPath(target);
        }
        catch { MessageBox.Show("安装位置不合法。", "提示"); return; }
        if (target.Length <= 3) { MessageBox.Show("请不要直接装到磁盘根目录，换一个文件夹。", "提示"); return; }

        btInstall.Enabled = false;
        btBrowse.Enabled = false;
        txtPath.Enabled = false;
        cbDesktop.Enabled = cbFirewall.Enabled = cbAuto.Enabled = false;

        Thread t = new Thread(delegate() { DoInstall(target); });
        t.IsBackground = true;
        t.Start();
    }

    void DoInstall(string target)
    {
        try
        {
            Log("安装位置：" + target);
            Status("准备中…", 2);

            // ---------- 1. 释放文件 ----------
            string temp = Path.Combine(Path.GetTempPath(),
                "whs_setup_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            string zip = Path.Combine(temp, "payload.zip");

            Status("正在释放安装文件…", 6);
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("payload.zip"))
            {
                if (s == null)
                {
                    Log("× 安装包损坏：找不到内部数据（payload.zip）。请重新下载安装包。");
                    Status("安装失败", 0);
                    ReEnable();
                    return;
                }
                using (FileStream fs = new FileStream(zip, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[81920];
                    int n;
                    long total = 0;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        total += n;
                    }
                    Log("  已解出安装数据 " + (total / 1024 / 1024) + " MB");
                }
            }

            Status("正在解压…", 20);
            string src = Path.Combine(temp, "x");
            Directory.CreateDirectory(src);
            if (!ExtractZip(zip, src))
            {
                Status("安装失败：解压出错", 0);
                ReEnable();
                return;
            }

            // ---------- 2. 复制到目标（保留已有数据）----------
            Status("正在复制程序文件…", 40);

            // 关键保护：如果以前装在别的目录，本次装到新目录会得到一套空系统
            //（旧数据不会丢，但打开后看到的是空的，会被误认为数据丢失）
            string prev = PrevInstallLocation();
            if (prev != null && !SamePath(prev, target) && HasOldData(prev))
            {
                Log("  ! 检测到你以前装在：" + prev);
                Log("  ! 本次却要装到：" + target);
                Log("  ! 旧数据在 " + Path.Combine(prev, "data", "timesheet.db")
                    + "（不会丢，但新目录里是空系统）");
                if (silent)
                {
                    // 静默模式由 IT 指定了目录，记录但继续
                    Log("  ! 静默模式：按 /D= 参数继续安装到新目录");
                }
                else
                {
                    string msg = "检测到这台电脑以前装在：\n\n    " + prev + "\n\n"
                        + "那里有历史工时数据。本次却要装到：\n\n    " + target + "\n\n"
                        + "装到新目录不会删除旧数据，但你会看到一套空系统。\n\n"
                        + "要改为装回原来的目录吗？\n"
                        + "（选「是」装回原目录，选「否」仍装到当前选择的新目录）";
                    DialogResult dr = DialogResult.No;
                    try
                    {
                        // 安装跑在后台线程，弹框要回到界面线程，否则可能被压在窗口后面
                        Invoke((MethodInvoker)delegate
                        {
                            dr = MessageBox.Show(this, msg, "请确认安装位置",
                                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                        });
                    }
                    catch { dr = DialogResult.No; }
                    if (dr == DialogResult.Cancel) { Log("  已取消本次安装"); return; }
                    if (dr == DialogResult.Yes)
                    {
                        target = prev;
                        try { txtPath.Text = prev; } catch { }
                        Log("  已改回原目录：" + prev);
                    }
                }
            }

            Directory.CreateDirectory(target);
            // 复制前先记下有没有旧库（复制后 payload 里的空 data/ 不影响它）
            bool hadData = HasOldData(target);
            string[] keep = new string[] { "data", "输出", "备份" };
            int copied = 0, kept = 0;
            copied = CopyTree(src, target, keep, ref kept);
            Log("  复制了 " + copied + " 个文件"
                + (kept > 0 ? "，保留了 " + kept + " 个已有数据文件（未覆盖）" : ""));
            if (hadData)
            {
                Log("  ※ 该目录已有历史数据库（data\\timesheet.db），安装包不覆盖它，"
                    + "升级后数据原样保留。");
            }
            else
            {
                Log("  ※ 该目录原先没有数据库，这是一次全新安装（空系统）。");
            }

            // ---------- 3. 快捷方式 ----------
            Status("正在创建快捷方式…", 62);
            string exe = Path.Combine(target, EXE_NAME);
            if (cbDesktop.Checked)
            {
                // 公共桌面（所有用户可见）需要管理员权限；没有权限就放到当前用户桌面。
                string desk = null;
                if (IsAdmin())
                    desk = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (string.IsNullOrEmpty(desk) || !Directory.Exists(desk))
                    desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (MakeShortcut(Path.Combine(desk, APP_NAME + ".lnk"), exe, target,
                        "研发工时填报与月度统计", exe))
                    Log("  桌面快捷方式已创建（" + desk + "）");
                else
                    Log("  ! 桌面快捷方式创建失败（不影响使用，可直接打开 " + exe + "）");
            }
            string prog = IsAdmin()
                ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
                : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (!string.IsNullOrEmpty(prog))
            {
                string g = Path.Combine(prog, APP_NAME);
                try
                {
                    Directory.CreateDirectory(g);
                    MakeShortcut(Path.Combine(g, APP_NAME + ".lnk"), exe, target,
                        "研发工时填报与月度统计", exe);
                    MakeShortcut(Path.Combine(g, "卸载 " + APP_NAME + ".lnk"),
                        Path.Combine(target, "卸载.bat"), target, "卸载", exe);
                    Log("  开始菜单已添加（" + g + "）");
                }
                catch { }
            }

            // ---------- 4. 防火墙 ----------
            Status("正在配置防火墙…", 74);
            if (cbFirewall.Checked)
            {
                bool ok = AllowFirewall(Path.Combine(target, "runtime"), target);
                if (ok) Log("  防火墙已放行，同事可以访问了");
                else Log("  ! 防火墙未放行。之后可在启动器里点「允许局域网访问」补上。");
            }
            else
            {
                Log("  已跳过防火墙（同事将无法访问，可在启动器里补）");
            }

            // ---------- 5. 开机自启 ----------
            if (cbAuto.Checked)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    {
                        k.SetValue(RUN_KEY, "\"" + exe + "\" --autostart");
                    }
                    Log("  已设置开机自动启动");
                }
                catch (Exception e) { Log("  ! 开机自启设置失败：" + e.Message); }
            }

            // ---------- 6. 卸载信息 ----------
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UNINST_KEY))
                {
                    k.SetValue("DisplayName", APP_NAME);
                    k.SetValue("DisplayVersion", "1.5.4");
                    k.SetValue("Publisher", "内部自建");
                    k.SetValue("InstallLocation", target);
                    k.SetValue("DisplayIcon", exe);
                    k.SetValue("UninstallString", "\"" + Path.Combine(target, "卸载.bat") + "\"");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
            catch { }

            // ---------- 7. 清理临时 ----------
            Status("收尾…", 92);
            try { Directory.Delete(temp, true); } catch { }

            installedDir = target;
            Status("安装完成", 100);
            Log("");
            Log("安装完成！程序位置：" + target);
            Log("下一步：点「启动程序」，然后按提示登录（初始密码见启动窗口）。");
            done = true;
            if (silent) return;
            if (InvokeRequired)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    btRun.Enabled = true;
                    btClose.Text = "完成";
                    MessageBox.Show(
                        "安装完成！\n\n程序位置：" + target +
                        "\n\n下一步：点「启动程序」启动服务，桌面也会多一个快捷方式。",
                        "安装成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            }
        }
        catch (Exception ex)
        {
            Log("");
            Log("× 安装失败：" + ex.Message);
            Status("安装失败", 0);
            ReEnable();
        }
    }

    void ReEnable()
    {
        if (InvokeRequired) { BeginInvoke((MethodInvoker)delegate { ReEnable(); }); return; }
        btInstall.Enabled = true;
        btBrowse.Enabled = true;
        txtPath.Enabled = true;
        cbDesktop.Enabled = cbFirewall.Enabled = cbAuto.Enabled = true;
    }

    int CopyTree(string src, string dst, string[] keepTop, ref int kept)
    {
        int copied = 0;
        kept = 0;
        foreach (string dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(dir.Replace(src, dst));
        }
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string rel = f.Substring(src.Length).TrimStart('\\');
            string to = Path.Combine(dst, rel);
            string top = rel.Split('\\')[0];
            bool isData = Array.IndexOf(keepTop, top) >= 0;
            if (isData && File.Exists(to)) { kept++; continue; }
            try
            {
                File.Copy(f, to, true);
                copied++;
            }
            catch (Exception e)
            {
                Log("  ! 无法写入 " + rel + "：" + e.Message);
            }
        }
        return copied;
    }

    bool ExtractZip(string zip, string dir)
    {
        try
        {
            ZipFile.ExtractToDirectory(zip, dir);
            return true;
        }
        catch (Exception e)
        {
            Log("  ! 内置解压失败：" + e.Message + "，改用系统解压…");
        }
        return ExtractZipFallback(zip, dir);
    }

    // 备用：用 Shell.Application 调系统解压（老系统没有 ZipFile 时兜底）
    bool ExtractZipFallback(string zip, string dir)
    {
        try
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return false;
            dynamic shell = Activator.CreateInstance(t);
            dynamic src = shell.NameSpace(zip);
            dynamic dst = shell.NameSpace(dir);
            if (src == null || dst == null) return false;
            dst.CopyHere(src.Items(), 0x14);
            // CopyHere 是异步的，等文件数稳定
            int last = -1, stable = 0;
            for (int i = 0; i < 600; i++)
            {
                Thread.Sleep(150);
                int n = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length;
                if (n == last) { stable++; if (stable >= 6) break; }
                else { stable = 0; last = n; }
            }
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length > 100;
        }
        catch (Exception e)
        {
            Log("  ! 备用解压也失败：" + e.Message);
            return false;
        }
    }

    static bool IsAdmin()
    {
        try
        {
            System.Security.Principal.WindowsIdentity id =
                System.Security.Principal.WindowsIdentity.GetCurrent();
            System.Security.Principal.WindowsPrincipal p =
                new System.Security.Principal.WindowsPrincipal(id);
            return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    bool MakeShortcut(string linkPath, string targetPath, string workDir, string desc, string iconPath)
    {
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic sh = Activator.CreateInstance(t);
            dynamic lnk = sh.CreateShortcut(linkPath);
            lnk.TargetPath = targetPath;
            lnk.WorkingDirectory = workDir;
            lnk.Description = desc;
            lnk.IconLocation = iconPath;
            lnk.Save();
            return File.Exists(linkPath);
        }
        catch (Exception e)
        {
            Exception inner = e.InnerException != null ? e.InnerException : e;
            Log("  ! 创建快捷方式失败：" + inner.Message);
            return false;
        }
    }

    bool AllowFirewall(string runtimeDir, string target)
    {
        string py = Path.Combine(runtimeDir, "python.exe");
        int port = 8000;
        try
        {
            string cfg = Path.Combine(target, @"app\config.py");
            if (File.Exists(cfg))
            {
                foreach (string ln in File.ReadAllLines(cfg, Encoding.UTF8))
                {
                    string s = ln.Trim();
                    if (s.StartsWith("PORT"))
                    {
                        int eq = s.IndexOf('=');
                        if (eq > 0)
                        {
                            string v = s.Substring(eq + 1).Trim();
                            int i = 0;
                            while (i < v.Length && char.IsDigit(v[i])) i++;
                            int p;
                            if (i > 0 && int.TryParse(v.Substring(0, i), out p) && p > 0) port = p;
                        }
                        break;
                    }
                }
            }
        }
        catch { }

        // 一次 UAC 授权里同时加「程序放行」和「端口放行」
        string args =
            "/c netsh advfirewall firewall delete rule name=\"" + RULE_NAME + "\" >nul 2>nul" +
            " & netsh advfirewall firewall add rule name=\"" + RULE_NAME + "\" dir=in action=allow" +
            " program=\"" + py + "\" enable=yes profile=any" +
            " & netsh advfirewall firewall add rule name=\"" + RULE_NAME + " (port)\" dir=in action=allow" +
            " protocol=TCP localport=" + port + " enable=yes profile=any";
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", args);
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process p = Process.Start(psi);
            p.WaitForExit(60000);
            return p.ExitCode == 0;
        }
        catch (Exception e)
        {
            Log("  防火墙：用户取消了授权，或没有管理员权限（" + e.Message + "）");
            return false;
        }
    }

    void LaunchApp()
    {
        try
        {
            string exe = Path.Combine(installedDir, EXE_NAME);
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = installedDir;
            psi.UseShellExecute = true;
            Process.Start(psi);
            Status("程序已启动，本安装窗口可以关闭了。", 100);
        }
        catch (Exception e)
        {
            MessageBox.Show("启动失败：" + e.Message, "提示");
        }
    }
}
