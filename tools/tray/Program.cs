// 星钻圣诞树 · 托盘程序
// 功能：启动本地静态服务 + 打开页面；系统托盘常驻（打开页面 / 重新扫描照片 / 退出）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DiamondStarlightTree
{
    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern bool DestroyIcon(IntPtr hIcon);

        [STAThread]
        static void Main(string[] args)
        {
            bool autoOpen = true;
            foreach (string arg in args)
            {
                if (arg == "--no-open") autoOpen = false;
            }
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "DiamondStarlightTreeTrayApp", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("星钻圣诞树已经在托盘中运行啦，右键托盘图标即可操作。", "星钻圣诞树",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls | (SecurityProtocolType)768 | (SecurityProtocolType)3072;
                    ServicePointManager.DefaultConnectionLimit = 300;
                    ServicePointManager.Expect100Continue = false;
                    ThreadPool.SetMinThreads(300, 300);
                }
                catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(autoOpen));
            }
        }

        public static void DestroyIconHandle(IntPtr hIcon)
        {
            try { DestroyIcon(hIcon); } catch { }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly string rootDir;
        readonly string greetingPath;
        NotifyIcon notifyIcon;
        ContextMenuStrip menu;
        Icon trayIcon;
        LocalHttpServer server;
        int port = 0;
        IPublicTunnel tunnel;
        System.Windows.Forms.Timer tunnelTimer;
        ToolStripMenuItem publicUrlItem;
        ToolStripMenuItem openPublicUrlItem;
        string announcedTunnelUrl = null;
        int tunnelStage = 0;
        QuickServiceRelay quickRelay;

        public TrayApp(bool autoOpen)
        {
            rootDir = FindRootDir();
            greetingPath = Path.Combine(rootDir, "greeting.json");

            BuildIcon();
            BuildMenu();

            notifyIcon = new NotifyIcon();
            notifyIcon.Icon = trayIcon;
            notifyIcon.Text = "星钻圣诞树 · 右键可操作";
            notifyIcon.ContextMenuStrip = menu;
            notifyIcon.Visible = true;
            notifyIcon.DoubleClick += delegate { OpenPage(); };

            RescanPhotos(false);
            bool ok = StartServer();
            if (autoOpen) OpenPage();
            if (ok)
            {
                InitPublicTunnel();
                notifyIcon.ShowBalloonTip(2200, "星钻圣诞树",
                    "已在系统托盘中运行，正在建立公网映射…右键图标可操作 ✦", ToolTipIcon.None);
            }
        }

        // ---------- 初始化 ----------

        static string FindRootDir()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "index.html"))) return dir;
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        }

        void BuildIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 10, 26, 60)))
                        g.FillEllipse(bg, 1f, 1f, 30f, 30f);
                    using (Pen rim = new Pen(Color.FromArgb(255, 155, 214, 255), 1.6f))
                        g.DrawEllipse(rim, 2f, 2f, 28f, 28f);
                    PointF[] star = new PointF[]
                    {
                        new PointF(16f, 3.5f), new PointF(18.8f, 13.2f), new PointF(28.5f, 16f),
                        new PointF(18.8f, 18.8f), new PointF(16f, 28.5f), new PointF(13.2f, 18.8f),
                        new PointF(3.5f, 16f), new PointF(13.2f, 13.2f)
                    };
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(255, 240, 250, 255)))
                        g.FillPolygon(sb, star);
                }
                IntPtr h = bmp.GetHicon();
                using (Icon tmp = Icon.FromHandle(h))
                {
                    trayIcon = (Icon)tmp.Clone();
                }
                Program.DestroyIconHandle(h);
            }
        }

        void BuildMenu()
        {
            menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("✦ 打开星钻圣诞树页面");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate { OpenPage(); };
            menu.Items.Add(openItem);

            ToolStripMenuItem greetingItem = new ToolStripMenuItem("✎ 配置右侧文字…");
            greetingItem.Click += delegate { EditGreeting(); };
            menu.Items.Add(greetingItem);

            ToolStripMenuItem personalLinkItem = new ToolStripMenuItem("🔗 专属链接（按人称呼）…");
            personalLinkItem.Click += delegate { EditPersonalLinks(); };
            menu.Items.Add(personalLinkItem);

            ToolStripMenuItem rescanItem = new ToolStripMenuItem("↻ 重新扫描照片文件夹");
            rescanItem.Click += delegate { RescanPhotos(true); };
            menu.Items.Add(rescanItem);

            menu.Items.Add(new ToolStripSeparator());

            publicUrlItem = new ToolStripMenuItem("☁ 复制公网访问地址（建立中…）");
            publicUrlItem.Enabled = false;
            publicUrlItem.Click += delegate { CopyPublicUrl(); };
            menu.Items.Add(publicUrlItem);

            openPublicUrlItem = new ToolStripMenuItem("☁ 在浏览器打开公网访问地址");
            openPublicUrlItem.Enabled = false;
            openPublicUrlItem.Click += delegate { OpenPublicUrl(); };
            menu.Items.Add(openPublicUrlItem);

            ToolStripMenuItem retryTunnelItem = new ToolStripMenuItem("↻ 重新建立公网映射");
            retryTunnelItem.Click += delegate { TryStartPublicTunnel(); };
            menu.Items.Add(retryTunnelItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出（关闭本地服务与公网映射）");
            exitItem.Click += delegate { ExitApp(); };
            menu.Items.Add(exitItem);
        }

        // ---------- 右侧文字配置（greeting.json） ----------

        void EditGreeting()
        {
            GreetingConfig current = LoadGreeting();
            using (GreetingForm form = new GreetingForm(current))
            {
                form.TopMost = true;
                if (form.ShowDialog() != DialogResult.OK) return;
                try
                {
                    SaveGreeting(form.Config);
                    notifyIcon.ShowBalloonTip(2200, "星钻圣诞树",
                        "右侧文字已保存，打开的网页会自动更新 ✦", ToolTipIcon.None);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("保存文字配置失败：" + ex.Message, "星钻圣诞树",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void EditPersonalLinks()
        {
            using (PersonalLinkForm form = new PersonalLinkForm(rootDir, GetPublicUrl()))
            {
                form.TopMost = true;
                form.ShowDialog();
            }
        }

        GreetingConfig LoadGreeting()
        {
            GreetingConfig cfg = GreetingConfig.Default();
            try
            {
                if (!File.Exists(greetingPath)) return cfg;
                string json = File.ReadAllText(greetingPath, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(json);
                if (d == null) return cfg;
                object v;
                if (d.TryGetValue("showCode", out v) && v is bool) cfg.showCode = (bool)v;
                if (d.TryGetValue("showText", out v) && v is bool) cfg.showText = (bool)v;
                if (d.TryGetValue("title", out v) && v is string) cfg.title = (string)v;
                if (d.TryGetValue("to", out v) && v is string) cfg.to = (string)v;
                if (d.TryGetValue("message", out v) && v is string) cfg.message = (string)v;
            }
            catch { }
            return cfg;
        }

        void SaveGreeting(GreetingConfig cfg)
        {
            string json =
                "{\n" +
                "  \"showCode\": " + (cfg.showCode ? "true" : "false") + ",\n" +
                "  \"showText\": " + (cfg.showText ? "true" : "false") + ",\n" +
                "  \"title\": \"" + EscapeJsonString(cfg.title) + "\",\n" +
                "  \"to\": \"" + EscapeJsonString(cfg.to) + "\",\n" +
                "  \"message\": \"" + EscapeJsonString(cfg.message) + "\"\n" +
                "}\n";
            string tmp = greetingPath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Copy(tmp, greetingPath, true);
            try { File.Delete(tmp); } catch { }
        }

        static string EscapeJsonString(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\r", "\\r")
                    .Replace("\n", "\\n")
                    .Replace("\t", "\\t");
        }

        // ---------- 照片扫描 ----------

        void RescanPhotos(bool showTip)
        {
            try
            {
                string photosDir = Path.Combine(rootDir, "photos");
                Directory.CreateDirectory(photosDir);
                string[] allowed = new string[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
                string[] all = Directory.GetFiles(photosDir);
                Array.Sort(all, StringComparer.OrdinalIgnoreCase);
                List<string> files = new List<string>();
                foreach (string f in all)
                {
                    string name = Path.GetFileName(f);
                    if (name.StartsWith(".")) continue;
                    string ext = Path.GetExtension(name).ToLowerInvariant();
                    if (Array.IndexOf(allowed, ext) >= 0) files.Add(name);
                }
                StringBuilder sb = new StringBuilder();
                sb.Append("[");
                for (int i = 0; i < files.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append("\n  \"" + EscapeJson(files[i]) + "\"");
                }
                if (files.Count > 0) sb.Append("\n");
                sb.Append("]");
                File.WriteAllText(Path.Combine(photosDir, "manifest.json"), sb.ToString(), new UTF8Encoding(false));
                if (showTip)
                {
                    notifyIcon.ShowBalloonTip(1800, "星钻圣诞树",
                        "已重新扫描 photos 文件夹：共 " + files.Count + " 张照片 ✦", ToolTipIcon.None);
                }
            }
            catch (Exception ex)
            {
                if (showTip)
                    notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "扫描照片失败：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        static string EscapeJson(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        // ---------- 本地服务与浏览器 ----------

        bool StartServer()
        {
            for (int p = 8932; p < 8960; p++)
            {
                try
                {
                    LocalHttpServer s = new LocalHttpServer(rootDir, p);
                    s.Start();
                    server = s;
                    port = p;
                    return true;
                }
                catch { }
            }
            notifyIcon.ShowBalloonTip(3000, "星钻圣诞树", "本地端口被占用，无法启动本地服务", ToolTipIcon.Warning);
            return false;
        }

        void OpenPage()
        {
            if (server == null && !StartServer()) return;
            try
            {
                // 带版本参数打开，避免 Chrome 复用早上打开过的旧标签页/旧缓存
                long ver = DateTime.Now.Ticks;
                try { ver = File.GetLastWriteTime(Path.Combine(rootDir, "index.html")).Ticks; } catch { }
                ProcessStartInfo psi = new ProcessStartInfo("http://127.0.0.1:" + port + "/?v=" + ver);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "打开浏览器失败：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        void ExitApp()
        {
            try
            {
                if (tunnelTimer != null)
                {
                    tunnelTimer.Stop();
                    tunnelTimer.Dispose();
                    tunnelTimer = null;
                }
                StopPublicTunnel();
                if (notifyIcon != null)
                {
                    notifyIcon.Visible = false;
                    notifyIcon.Dispose();
                }
                if (server != null) server.Stop();
            }
            catch { }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (notifyIcon != null) notifyIcon.Dispose();
                if (trayIcon != null) trayIcon.Dispose();
                if (server != null) server.Stop();
                if (tunnelTimer != null) tunnelTimer.Dispose();
                StopPublicTunnel();
            }
            base.Dispose(disposing);
        }

        // ---------- 公网映射（Cloudflare 快速隧道，程序启动时自动建立） ----------

        void InitPublicTunnel()
        {
            tunnelTimer = new System.Windows.Forms.Timer();
            tunnelTimer.Interval = 500;
            tunnelTimer.Tick += delegate { PollPublicTunnel(); };
            tunnelTimer.Start();
            if (TryAdoptExistingTunnel()) return;
            TryStartPublicTunnel();
        }

        // 参考 custom-game 的做法：若上次的隧道进程还活着且地址仍可访问，直接接管，重启托盘地址不变
        bool TryAdoptExistingTunnel()
        {
            string saved = null;
            try
            {
                string urlFile = Path.Combine(rootDir, "last-tunnel-url.txt");
                if (File.Exists(urlFile)) saved = File.ReadAllText(urlFile, Encoding.UTF8).Trim();
            }
            catch { }
            if (string.IsNullOrEmpty(saved) || !saved.StartsWith("https://")) return false;

            Process existing = FindExistingTunnelProcess(port);
            if (existing == null) return false;
            if (!UrlResponds(saved))
            {
                try { if (!existing.HasExited) existing.Kill(); } catch { }
                try { existing.WaitForExit(1000); } catch { }
                try { existing.Dispose(); } catch { }
                return false;
            }

            tunnel = new AdoptedTunnel(saved, existing);
            announcedTunnelUrl = saved;
            publicUrlItem.Text = "☁ 复制公网访问地址：" + saved;
            publicUrlItem.Enabled = true;
            openPublicUrlItem.Enabled = true;
            notifyIcon.Text = "星钻圣诞树 · 公网映射已开启";
            notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "已接管现有公网隧道，地址不变：\n" + saved, ToolTipIcon.None);
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "starlight-public-url.txt"), saved, new UTF8Encoding(false)); } catch { }
            return true;
        }

        Process FindExistingTunnelProcess(int tunnelPort)
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'cloudflared.exe' OR Name = 'tmole.exe' OR Name = 'ssh.exe'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        try
                        {
                            string cmd = mo["CommandLine"] as string;
                            if (string.IsNullOrEmpty(cmd)) continue;
                            string needle = tunnelPort.ToString();
                            if (cmd.IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            return Process.GetProcessById(pid);
                        }
                        catch { }
                        finally { try { mo.Dispose(); } catch { } }
                    }
                }
            }
            catch { }
            return null;
        }

        static bool UrlResponds(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.AllowAutoRedirect = true;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    return code >= 200 && code < 400;
                }
            }
            catch { return false; }
        }

        void TryStartPublicTunnel()
        {
            StopPublicTunnel();
            announcedTunnelUrl = null;
            tunnelStage = 0;

            string cloudflared = FindCloudflared();
            if (cloudflared != null)
            {
                StartTunnelInstance(new CloudflareTunnel(cloudflared, port));
                return;
            }
            TryStartCloudflareRelay();
        }

        // 本机 IP 被 Cloudflare 快速隧道接口限流（429）时，用公共代理代办一次 provisioning，
        // 再让 cloudflared 通过本地 --quick-service 中继拿回结果，仍然得到 *.trycloudflare.com 地址。
        void TryStartCloudflareRelay()
        {
            tunnelStage = 1;
            string cloudflared = FindCloudflared();
            string proxyList = FindProxyList();
            if (cloudflared == null || proxyList == null)
            {
                TryStartTunnelmole();
                return;
            }
            try
            {
                StopQuickRelay();
                quickRelay = new QuickServiceRelay(proxyList);
                quickRelay.Start();
                StartTunnelInstance(new CloudflareTunnel(cloudflared, port, quickRelay.ServiceUrl));
            }
            catch
            {
                StopQuickRelay();
                TryStartTunnelmole();
            }
        }

        void StartTunnelInstance(IPublicTunnel instance)
        {
            publicUrlItem.Text = "☁ 复制公网访问地址（建立中…）";
            publicUrlItem.Enabled = false;
            openPublicUrlItem.Enabled = false;

            tunnel = instance;
            try
            {
                tunnel.Start();
            }
            catch (Exception ex)
            {
                tunnel = null;
                publicUrlItem.Text = "☁ 公网映射启动失败";
                notifyIcon.ShowBalloonTip(3500, "星钻圣诞树", "公网映射启动失败：" + ex.Message, ToolTipIcon.Warning);
                AdvanceTunnelStage();
            }
        }

        void TryStartTunnelmole()
        {
            tunnelStage = 2;
            string tmole = FindTmole();
            if (tmole != null)
            {
                StartTunnelInstance(new TunnelmoleTunnel(tmole, port));
                return;
            }
            TryStartLocalhostRun();
        }

        void TryStartLocalhostRun()
        {
            tunnelStage = 3;
            string ssh = FindSsh();
            if (ssh == null)
            {
                publicUrlItem.Text = "☁ 公网映射不可用（未找到 cloudflared.exe / tmole.exe / ssh.exe）";
                publicUrlItem.Enabled = false;
                openPublicUrlItem.Enabled = false;
                notifyIcon.ShowBalloonTip(3500, "星钻圣诞树",
                    "未找到可用的内网穿透组件，公网映射未开启。安装 Cloudflare cloudflared 后点击「重新建立公网映射」即可。",
                    ToolTipIcon.Warning);
                return;
            }
            StartTunnelInstance(new LocalhostRunTunnel(ssh, port));
        }

        void PollPublicTunnel()
        {
            if (tunnel == null) return;

            string url = tunnel.PublicUrl;
            if (!string.IsNullOrEmpty(url) && url != announcedTunnelUrl)
            {
                announcedTunnelUrl = url;
                publicUrlItem.Text = "☁ 复制公网访问地址：" + url;
                publicUrlItem.Enabled = true;
                openPublicUrlItem.Enabled = true;
                notifyIcon.Text = "星钻圣诞树 · 公网映射已开启";
                notifyIcon.ShowBalloonTip(5000, "公网映射已就绪",
                    "公网访问地址：\n" + url + "\n\n右键托盘图标可复制或打开公网地址", ToolTipIcon.None);
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "starlight-public-url.txt"), url, new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(rootDir, "last-tunnel-url.txt"), url, new UTF8Encoding(false));
                }
                catch { }
                return;
            }

            if (!tunnel.HasExited) return;

            AdvanceTunnelStage();
        }

        void AdvanceTunnelStage()
        {
            bool hadUrl = !string.IsNullOrEmpty(announcedTunnelUrl);
            try { tunnel.Stop(); } catch { }
            StopQuickRelay();
            tunnel = null;
            announcedTunnelUrl = null;
            publicUrlItem.Enabled = false;
            openPublicUrlItem.Enabled = false;
            notifyIcon.Text = "星钻圣诞树 · 右键可操作";

            if (hadUrl)
            {
                // 已成功的隧道如果意外断开，自动从头重新建立一条新的公网映射
                publicUrlItem.Text = "☁ 公网映射已断开，正在重新建立…";
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "公网映射已断开，正在自动重新建立…", ToolTipIcon.Warning);
                TryStartPublicTunnel();
                return;
            }
            if (tunnelStage == 0)
            {
                // Cloudflare 快速隧道被限流 → 通过本地 quick-service 中继重试
                TryStartCloudflareRelay();
                return;
            }
            if (tunnelStage == 1)
            {
                // quick-service 中继失败 → 尝试 Tunnelmole
                TryStartTunnelmole();
                return;
            }
            if (tunnelStage == 2)
            {
                // Tunnelmole 失败 → 尝试 localhost.run 的 SSH 隧道
                TryStartLocalhostRun();
                return;
            }
            publicUrlItem.Text = "☁ 公网映射建立失败（可重新建立）";
            notifyIcon.ShowBalloonTip(4000, "星钻圣诞树",
                "公网映射建立失败，请检查网络后右键托盘图标选择「重新建立公网映射」。", ToolTipIcon.Warning);
        }

        string GetPublicUrl()
        {
            if (tunnel == null) return null;
            string url = tunnel.PublicUrl;
            return string.IsNullOrEmpty(url) ? null : url;
        }

        void CopyPublicUrl()
        {
            string url = GetPublicUrl();
            if (url == null)
            {
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "公网地址还在建立中，请稍等几秒再试。", ToolTipIcon.None);
                return;
            }
            try
            {
                Clipboard.SetText(url);
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "已复制公网访问地址：\n" + url, ToolTipIcon.None);
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制公网访问地址失败：" + ex.Message + "\n\n" + url, "星钻圣诞树",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void OpenPublicUrl()
        {
            string url = GetPublicUrl();
            if (url == null)
            {
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "公网地址还在建立中，请稍等几秒再试。", ToolTipIcon.None);
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                notifyIcon.ShowBalloonTip(2500, "星钻圣诞树", "打开公网地址失败：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        string FindCloudflared()
        {
            List<string> candidates = new List<string>();
            string env = Environment.GetEnvironmentVariable("STARLIGHT_CLOUDFLARED");
            if (!string.IsNullOrEmpty(env)) candidates.Add(env);
            candidates.Add(Path.Combine(rootDir, "cloudflared.exe"));
            candidates.Add(Path.Combine(rootDir, "tools", "tunnel", "cloudflared.exe"));
            candidates.Add(Path.Combine(rootDir, "tools", "cloudflared", "cloudflared.exe"));
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates.Add(Path.Combine(localApp, "Programs", "cloudflared", "cloudflared.exe"));
            candidates.Add(Path.Combine(localApp, "Microsoft", "WinGet", "Links", "cloudflared.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "cloudflared", "cloudflared.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "cloudflared", "cloudflared.exe"));
            foreach (string c in candidates)
            {
                try { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c; } catch { }
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                try
                {
                    string d = dir.Trim().Trim('"');
                    if (d.Length == 0) continue;
                    string p = Path.Combine(d, "cloudflared.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        string FindSsh()
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                try
                {
                    string d = dir.Trim().Trim('"');
                    if (d.Length == 0) continue;
                    string p = Path.Combine(d, "ssh.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            string systemSsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "OpenSSH", "ssh.exe");
            return File.Exists(systemSsh) ? systemSsh : null;
        }

        string FindTmole()
        {
            List<string> candidates = new List<string>();
            string env = Environment.GetEnvironmentVariable("STARLIGHT_TMOLE");
            if (!string.IsNullOrEmpty(env)) candidates.Add(env);
            candidates.Add(Path.Combine(rootDir, "tmole.exe"));
            candidates.Add(Path.Combine(rootDir, "tools", "tunnel", "tmole.exe"));
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates.Add(Path.Combine(localApp, "Programs", "tunnelmole", "tmole.exe"));
            foreach (string c in candidates)
            {
                try { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c; } catch { }
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                try
                {
                    string d = dir.Trim().Trim('"');
                    if (d.Length == 0) continue;
                    string p = Path.Combine(d, "tmole.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        string FindProxyList()
        {
            string env = Environment.GetEnvironmentVariable("STARLIGHT_PROXY_LIST");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            string bundled = Path.Combine(rootDir, "tools", "tunnel", "proxies.txt");
            if (File.Exists(bundled)) return bundled;
            string rootFile = Path.Combine(rootDir, "proxies.txt");
            if (File.Exists(rootFile)) return rootFile;
            return null;
        }

        void StopPublicTunnel()
        {
            if (tunnel != null)
            {
                try { tunnel.Stop(); } catch { }
                tunnel = null;
            }
            StopQuickRelay();
        }

        void StopQuickRelay()
        {
            if (quickRelay == null) return;
            try { quickRelay.Stop(); } catch { }
            quickRelay = null;
        }
    }

    // 右侧祝福文字配置（greeting.json，网页会定时读取并自动更新）
    class GreetingConfig
    {
        public bool showCode = true;
        public bool showText = true;
        public string title = "Merry Christmas";
        public string to = "TO: 亲爱的你";
        public string message = "圣诞快乐！\n但愿这个冬天，爱与好运同在，\n在无法预料的未来里，\n我们平安就好。\n祝眉目舒展，顺问冬安。";

        public static GreetingConfig Default()
        {
            return new GreetingConfig();
        }

        public GreetingConfig Clone()
        {
            GreetingConfig c = new GreetingConfig();
            c.showCode = showCode;
            c.showText = showText;
            c.title = title;
            c.to = to;
            c.message = message;
            return c;
        }
    }

    // 托盘右键「✎ 配置右侧文字…」弹出的编辑对话框
    class GreetingForm : Form
    {
        readonly TextBox txtTitle = new TextBox();
        readonly TextBox txtTo = new TextBox();
        readonly TextBox txtMessage = new TextBox();
        readonly CheckBox chkShowText = new CheckBox();
        readonly CheckBox chkShowCode = new CheckBox();

        public GreetingConfig Config;

        public GreetingForm(GreetingConfig current)
        {
            Config = current.Clone();

            Text = "星钻圣诞树 · 右侧文字配置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 540);
            BackColor = Color.FromArgb(7, 16, 34);
            ForeColor = Color.FromArgb(238, 245, 255);
            Font = new Font("Microsoft YaHei UI", 9.5f);

            Label lead = new Label();
            lead.AutoSize = true;
            lead.ForeColor = Color.FromArgb(154, 190, 224);
            lead.Location = new Point(24, 16);
            lead.Text = "修改后点「保存并应用」，已打开的网页会在 2 秒内自动更新。";
            Controls.Add(lead);

            AddFieldLabel("主标题（留空则隐藏）", 24, 46);
            StyleInput(txtTitle, 24, 66, 464, 27, 40);

            AddFieldLabel("称呼", 24, 102);
            StyleInput(txtTo, 24, 122, 464, 27, 36);

            AddFieldLabel("祝福正文（每行一句，网页中一行一行浮现）", 24, 158);
            StyleInput(txtMessage, 24, 178, 464, 148, 320);
            txtMessage.Multiline = true;
            txtMessage.AcceptsReturn = true;
            txtMessage.ScrollBars = ScrollBars.Vertical;

            Label hint = new Label();
            hint.AutoSize = true;
            hint.ForeColor = Color.FromArgb(120, 154, 190);
            hint.Location = new Point(24, 332);
            hint.Text = "最多 320 字；空行会自动忽略。也可以直接编辑项目根目录的 greeting.json。";
            Controls.Add(hint);

            chkShowText.AutoSize = true;
            chkShowText.Location = new Point(24, 360);
            chkShowText.Text = "显示右侧文字";
            chkShowText.BackColor = BackColor;
            chkShowText.ForeColor = ForeColor;
            Controls.Add(chkShowText);

            chkShowCode.AutoSize = true;
            chkShowCode.Location = new Point(150, 360);
            chkShowCode.Text = "显示左侧代码块";
            chkShowCode.BackColor = BackColor;
            chkShowCode.ForeColor = ForeColor;
            Controls.Add(chkShowCode);

            Button btnReset = BuildButton("恢复默认文字", false, 128);
            btnReset.Location = new Point(24, 480);
            btnReset.Click += delegate { LoadFields(GreetingConfig.Default()); };
            Controls.Add(btnReset);

            Button btnCancel = BuildButton("取消", false, 80);
            btnCancel.Location = new Point(304, 480);
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            Button btnSave = BuildButton("保存并应用", true, 100);
            btnSave.Location = new Point(396, 480);
            btnSave.Click += delegate
            {
                Config = ReadFields();
                DialogResult = DialogResult.OK;
            };
            Controls.Add(btnSave);

            AcceptButton = btnSave;
            CancelButton = btnCancel;
            LoadFields(Config);
        }

        void AddFieldLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.AutoSize = true;
            label.ForeColor = Color.FromArgb(170, 208, 240);
            label.Location = new Point(x, y);
            label.Text = text;
            Controls.Add(label);
        }

        void StyleInput(TextBox box, int x, int y, int w, int h, int maxLength)
        {
            box.Location = new Point(x, y);
            box.Size = new Size(w, h);
            box.MaxLength = maxLength;
            box.BackColor = Color.FromArgb(12, 28, 52);
            box.ForeColor = Color.FromArgb(238, 245, 255);
            box.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(box);
        }

        static Button BuildButton(string text, bool primary, int width)
        {
            Button button = new Button();
            button.Text = text;
            button.Size = new Size(width, 34);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = primary ? Color.FromArgb(180, 226, 255) : Color.FromArgb(96, 130, 164);
            button.BackColor = primary ? Color.FromArgb(183, 228, 255) : Color.FromArgb(16, 34, 60);
            button.ForeColor = primary ? Color.FromArgb(8, 22, 42) : Color.FromArgb(226, 240, 255);
            button.UseVisualStyleBackColor = false;
            return button;
        }

        void LoadFields(GreetingConfig c)
        {
            txtTitle.Text = c.title;
            txtTo.Text = c.to;
            txtMessage.Text = c.message;
            chkShowText.Checked = c.showText;
            chkShowCode.Checked = c.showCode;
        }

        GreetingConfig ReadFields()
        {
            GreetingConfig c = new GreetingConfig();
            c.showText = chkShowText.Checked;
            c.showCode = chkShowCode.Checked;

            c.title = (txtTitle.Text ?? "").Trim();
            if (c.title.Length > 40) c.title = c.title.Substring(0, 40);
            c.to = (txtTo.Text ?? "").Trim();
            if (c.to.Length > 36) c.to = c.to.Substring(0, 36);

            c.message = (txtMessage.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (c.message.Length > 320) c.message = c.message.Substring(0, 320);
            return c;
        }
    }

    // 托盘右键「🔗 专属链接（按人称呼）…」：随机短码 → 称呼/标题/正文 映射管理（greeting-links.json）
    class PersonalLinkForm : Form
    {
        readonly string mapPath;
        readonly string publicUrl;
        readonly TextBox txtName = new TextBox();
        readonly TextBox txtTitle = new TextBox();
        readonly TextBox txtMessage = new TextBox();
        readonly ListBox lstLinks = new ListBox();
        readonly Label lblStatus = new Label();
        Button btnUpdate;
        readonly Dictionary<string, LinkEntry> map = new Dictionary<string, LinkEntry>();

        public PersonalLinkForm(string rootDir, string publicUrl)
        {
            this.mapPath = Path.Combine(rootDir, "greeting-links.json");
            this.publicUrl = (publicUrl ?? "").TrimEnd('/');

            Text = "星钻圣诞树 · 专属链接";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 560);
            BackColor = Color.FromArgb(7, 16, 34);
            ForeColor = Color.FromArgb(238, 245, 255);
            Font = new Font("Microsoft YaHei UI", 9.5f);

            Label lead = new Label();
            lead.AutoSize = true;
            lead.ForeColor = Color.FromArgb(154, 190, 224);
            lead.Location = new Point(24, 14);
            lead.Text = "给每个人生成随机短码链接，可分别设置称呼、标题和祝福正文；留空的项用全局默认。";
            Controls.Add(lead);

            Label nameLabel = new Label();
            nameLabel.AutoSize = true;
            nameLabel.ForeColor = Color.FromArgb(170, 208, 240);
            nameLabel.Location = new Point(24, 44);
            nameLabel.Text = "对方称呼（网页显示为「TO：xxx」）";
            Controls.Add(nameLabel);

            StyleInput(txtName, 24, 64, 260, 27, 30);

            Label titleLabel = new Label();
            titleLabel.AutoSize = true;
            titleLabel.ForeColor = Color.FromArgb(170, 208, 240);
            titleLabel.Location = new Point(300, 44);
            titleLabel.Text = "标题（留空用默认）";
            Controls.Add(titleLabel);

            StyleInput(txtTitle, 300, 64, 316, 27, 40);

            Label messageLabel = new Label();
            messageLabel.AutoSize = true;
            messageLabel.ForeColor = Color.FromArgb(170, 208, 240);
            messageLabel.Location = new Point(24, 98);
            messageLabel.Text = "祝福正文（留空用默认；每行一句，最多 320 字）";
            Controls.Add(messageLabel);

            txtMessage.Location = new Point(24, 118);
            txtMessage.Size = new Size(592, 82);
            txtMessage.MaxLength = 320;
            txtMessage.Multiline = true;
            txtMessage.AcceptsReturn = true;
            txtMessage.ScrollBars = ScrollBars.Vertical;
            txtMessage.BackColor = Color.FromArgb(12, 28, 52);
            txtMessage.ForeColor = Color.FromArgb(238, 245, 255);
            txtMessage.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(txtMessage);

            Button btnGenerate = BuildButton("新建短码并复制链接", true, 190);
            btnGenerate.Location = new Point(24, 212);
            btnGenerate.Click += delegate { GenerateLink(); };
            Controls.Add(btnGenerate);

            btnUpdate = BuildButton("保存修改并复制链接", false, 190);
            btnUpdate.Location = new Point(222, 212);
            btnUpdate.Enabled = false;
            btnUpdate.Click += delegate { UpdateSelected(); };
            Controls.Add(btnUpdate);

            Button btnClear = BuildButton("清空输入", false, 90);
            btnClear.Location = new Point(420, 212);
            btnClear.Click += delegate { ClearInputs(); };
            Controls.Add(btnClear);

            Label listLabel = new Label();
            listLabel.AutoSize = true;
            listLabel.ForeColor = Color.FromArgb(170, 208, 240);
            listLabel.Location = new Point(24, 256);
            listLabel.Text = "已有专属链接（点选一条可修改内容、复制或删除）：";
            Controls.Add(listLabel);

            lstLinks.Location = new Point(24, 278);
            lstLinks.Size = new Size(592, 180);
            lstLinks.BackColor = Color.FromArgb(12, 28, 52);
            lstLinks.ForeColor = Color.FromArgb(238, 245, 255);
            lstLinks.BorderStyle = BorderStyle.FixedSingle;
            lstLinks.Font = new Font("Microsoft YaHei UI", 9f);
            lstLinks.HorizontalScrollbar = true;
            lstLinks.SelectedIndexChanged += delegate { LoadSelected(); };
            lstLinks.DoubleClick += delegate { CopySelected(); };
            Controls.Add(lstLinks);

            lblStatus.Location = new Point(24, 464);
            lblStatus.Size = new Size(592, 20);
            lblStatus.ForeColor = Color.FromArgb(154, 190, 224);
            lblStatus.Text = "";
            Controls.Add(lblStatus);

            Button btnCopy = BuildButton("复制所选链接", false, 130);
            btnCopy.Location = new Point(24, 500);
            btnCopy.Click += delegate { CopySelected(); };
            Controls.Add(btnCopy);

            Button btnDelete = BuildButton("删除所选", false, 100);
            btnDelete.Location = new Point(164, 500);
            btnDelete.Click += delegate { DeleteSelected(); };
            Controls.Add(btnDelete);

            Button btnClose = BuildButton("关闭", false, 80);
            btnClose.Location = new Point(536, 500);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            LoadMap();
            RefreshList();
        }

        void StyleInput(TextBox box, int x, int y, int w, int h, int maxLength)
        {
            box.Location = new Point(x, y);
            box.Size = new Size(w, h);
            box.MaxLength = maxLength;
            box.BackColor = Color.FromArgb(12, 28, 52);
            box.ForeColor = Color.FromArgb(238, 245, 255);
            box.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(box);
        }

        void LoadMap()
        {
            map.Clear();
            try
            {
                if (!File.Exists(mapPath)) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> raw = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(mapPath, Encoding.UTF8));
                if (raw == null) return;
                foreach (KeyValuePair<string, object> kv in raw)
                {
                    LinkEntry e = new LinkEntry();
                    if (kv.Value is string)
                    {
                        e.Name = (string)kv.Value;
                    }
                    else
                    {
                        Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                        if (d == null) continue;
                        object v;
                        if (d.TryGetValue("name", out v) && v is string) e.Name = (string)v;
                        if (d.TryGetValue("title", out v) && v is string) e.Title = (string)v;
                        if (d.TryGetValue("message", out v) && v is string) e.Message = (string)v;
                    }
                    map[kv.Key] = e;
                }
            }
            catch { }
        }

        void SaveMap()
        {
            List<string> keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            for (int i = 0; i < keys.Count; i++)
            {
                string code = keys[i];
                LinkEntry e = map[code];
                if (i > 0) sb.Append(",\n");
                sb.Append("  \"").Append(EscapeLinkJson(code)).Append("\": {\n");
                sb.Append("    \"name\": \"").Append(EscapeLinkJson(e.Name)).Append("\",\n");
                sb.Append("    \"title\": \"").Append(EscapeLinkJson(e.Title)).Append("\",\n");
                sb.Append("    \"message\": \"").Append(EscapeLinkJson(e.Message)).Append("\"\n");
                sb.Append("  }");
            }
            if (keys.Count > 0) sb.Append("\n");
            sb.Append("}\n");
            string tmp = mapPath + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            File.Copy(tmp, mapPath, true);
            try { File.Delete(tmp); } catch { }
        }

        static string EscapeLinkJson(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        string BuildUrl(string code)
        {
            return publicUrl + "/?k=" + code;
        }

        void RefreshList()
        {
            int oldIndex = lstLinks.SelectedIndex;
            lstLinks.Items.Clear();
            List<string> keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string code in keys)
            {
                LinkEntry e = map[code];
                bool custom = !string.IsNullOrEmpty(e.Title) || !string.IsNullOrEmpty(e.Message);
                lstLinks.Items.Add(new LinkRow(code, e.Name, BuildUrl(code), custom));
            }
            lblStatus.Text = map.Count == 0
                ? "还没有专属链接：填写称呼后点「新建短码并复制链接」。"
                : "共 " + map.Count + " 条专属链接（选中后可修改、复制或删除）。";
            if (oldIndex >= 0 && oldIndex < lstLinks.Items.Count) lstLinks.SelectedIndex = oldIndex;
        }

        LinkEntry ReadInputs()
        {
            string name = (txtName.Text ?? "").Trim();
            if (name.Length > 30) name = name.Substring(0, 30);
            LinkEntry e = new LinkEntry();
            e.Name = name;
            e.Title = (txtTitle.Text ?? "").Trim();
            if (e.Title.Length > 40) e.Title = e.Title.Substring(0, 40);
            e.Message = (txtMessage.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (e.Message.Length > 320) e.Message = e.Message.Substring(0, 320);
            return e;
        }

        void LoadSelected()
        {
            LinkRow row = lstLinks.SelectedItem as LinkRow;
            if (row == null) { btnUpdate.Enabled = false; return; }
            LinkEntry e;
            if (!map.TryGetValue(row.Code, out e)) { btnUpdate.Enabled = false; return; }
            txtName.Text = e.Name ?? "";
            txtTitle.Text = e.Title ?? "";
            txtMessage.Text = e.Message ?? "";
            btnUpdate.Enabled = true;
        }

        void ClearInputs()
        {
            lstLinks.ClearSelected();
            txtName.Text = "";
            txtTitle.Text = "";
            txtMessage.Text = "";
            btnUpdate.Enabled = false;
            txtName.Focus();
        }

        void GenerateLink()
        {
            LinkEntry e = ReadInputs();
            if (e.Name.Length == 0)
            {
                MessageBox.Show("请先填写对方称呼。", "星钻圣诞树", MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtName.Focus();
                return;
            }
            string code;
            do { code = Guid.NewGuid().ToString("N").Substring(0, 8); } while (map.ContainsKey(code));
            map[code] = e;
            SaveMap();
            RefreshList();
            SelectCode(code);
            CopyUrl(code);
        }

        void UpdateSelected()
        {
            LinkRow row = lstLinks.SelectedItem as LinkRow;
            if (row == null) return;
            LinkEntry e = ReadInputs();
            if (e.Name.Length == 0)
            {
                MessageBox.Show("请先填写对方称呼。", "星钻圣诞树", MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtName.Focus();
                return;
            }
            map[row.Code] = e;
            SaveMap();
            RefreshList();
            SelectCode(row.Code);
            CopyUrl(row.Code);
        }

        void SelectCode(string code)
        {
            for (int i = 0; i < lstLinks.Items.Count; i++)
            {
                LinkRow row = lstLinks.Items[i] as LinkRow;
                if (row != null && row.Code == code) { lstLinks.SelectedIndex = i; break; }
            }
        }

        void CopyUrl(string code)
        {
            string url = BuildUrl(code);
            try
            {
                Clipboard.SetText(url);
                lblStatus.Text = "已复制：" + url;
            }
            catch (Exception ex)
            {
                lblStatus.Text = "链接：" + url + "（复制失败：" + ex.Message + "）";
            }
        }

        void CopySelected()
        {
            LinkRow row = lstLinks.SelectedItem as LinkRow;
            if (row == null) return;
            try
            {
                Clipboard.SetText(row.Url);
                lblStatus.Text = "已复制：" + row.Url;
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制失败：" + ex.Message, "星钻圣诞树", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void DeleteSelected()
        {
            LinkRow row = lstLinks.SelectedItem as LinkRow;
            if (row == null) return;
            if (MessageBox.Show("删除「" + row.Name + "」的专属链接？", "星钻圣诞树",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            map.Remove(row.Code);
            SaveMap();
            RefreshList();
            ClearInputs();
        }

        static Button BuildButton(string text, bool primary, int width)
        {
            Button button = new Button();
            button.Text = text;
            button.Size = new Size(width, 34);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = primary ? Color.FromArgb(180, 226, 255) : Color.FromArgb(96, 130, 164);
            button.BackColor = primary ? Color.FromArgb(183, 228, 255) : Color.FromArgb(16, 34, 60);
            button.ForeColor = primary ? Color.FromArgb(8, 22, 42) : Color.FromArgb(226, 240, 255);
            button.UseVisualStyleBackColor = false;
            return button;
        }

        class LinkEntry
        {
            public string Name = "";
            public string Title = "";
            public string Message = "";
        }

        class LinkRow
        {
            public readonly string Code;
            public readonly string Name;
            public readonly string Url;
            public readonly bool HasContent;

            public LinkRow(string code, string name, string url, bool hasContent)
            {
                Code = code;
                Name = name;
                Url = url;
                HasContent = hasContent;
            }

            public override string ToString()
            {
                return Name + "    " + Url;
            }
        }
    }

    // 极简本地静态文件服务（仅监听 127.0.0.1，无需管理员权限，不依赖外部程序）
    class LocalHttpServer
    {
        readonly string rootFull;
        readonly int port;
        TcpListener listener;
        TcpListener listener6;
        volatile bool running;

        public LocalHttpServer(string root, int port)
        {
            this.rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            this.port = port;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            try
            {
                listener6 = new TcpListener(IPAddress.IPv6Loopback, port);
                listener6.Server.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, true);
                listener6.Start();
            }
            catch { listener6 = null; }
            running = true;
            Thread t = new Thread(delegate() { AcceptLoop(listener); });
            t.IsBackground = true;
            t.Start();
            if (listener6 != null)
            {
                Thread t6 = new Thread(delegate() { AcceptLoop(listener6); });
                t6.IsBackground = true;
                t6.Start();
            }
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            try { if (listener6 != null) listener6.Stop(); } catch { }
        }

        void AcceptLoop(TcpListener l)
        {
            while (running)
            {
                TcpClient client;
                try { client = l.AcceptTcpClient(); }
                catch { if (!running) break; continue; }
                ThreadPool.QueueUserWorkItem(delegate(object state) { Handle((TcpClient)state); }, client);
            }
        }

        void Handle(TcpClient client)
        {
            try
            {
                using (client)
                using (NetworkStream ns = client.GetStream())
                {
                    ns.ReadTimeout = 6000;
                    ns.WriteTimeout = 6000;
                    byte[] buf = new byte[8192];
                    MemoryStream ms = new MemoryStream();
                    int headerEnd = -1;
                    while (ms.Length < 131072)
                    {
                        int n = ns.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                        byte[] data = ms.GetBuffer();
                        headerEnd = FindHeaderEnd(data, (int)ms.Length);
                        if (headerEnd >= 0) break;
                    }
                    if (headerEnd < 0) return;

                    string header = Encoding.ASCII.GetString(ms.GetBuffer(), 0, headerEnd);
                    string firstLine = header.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
                    string[] parts = firstLine.Split(' ');
                    if (parts.Length < 2) return;
                    string method = parts[0].ToUpperInvariant();
                    string rawUrl = parts[1];
                    int q = rawUrl.IndexOf('?');
                    if (q >= 0) rawUrl = rawUrl.Substring(0, q);
                    string urlPath;
                    try { urlPath = Uri.UnescapeDataString(rawUrl); }
                    catch { urlPath = rawUrl; }
                    if (urlPath == "/" || urlPath.Length == 0) urlPath = "/index.html";

                    string rel = urlPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    string full;
                    try { full = Path.GetFullPath(Path.Combine(rootFull, rel)); }
                    catch { SendText(ns, "400 Bad Request", "Bad Request"); return; }

                    if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        SendText(ns, "403 Forbidden", "Forbidden");
                        return;
                    }
                    if (Directory.Exists(full)) full = Path.Combine(full, "index.html");
                    if (!File.Exists(full))
                    {
                        SendText(ns, "404 Not Found", "Not Found");
                        return;
                    }

                    string serveFull = full;
                    bool contentGzip = false;
                    if (Path.GetExtension(full).ToLowerInvariant() == ".task" && File.Exists(full + ".gz"))
                    {
                        serveFull = full + ".gz";
                        contentGzip = true;
                    }
                    byte[] body = File.ReadAllBytes(serveFull);
                    string ext = Path.GetExtension(full).ToLowerInvariant();
                    string mime = GetMime(ext);

                    // 支持 HTTP Range：手机 Safari / 微信 WebView 的 <audio> 需要 206 才能边下边播
                    string rangeHeader = null;
                    foreach (string line in header.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        {
                            rangeHeader = line.Substring(6).Trim();
                            break;
                        }
                    }
                    int rangeStart = 0, rangeEnd = body.Length - 1;
                    bool partial = false;
                    bool hasRange = !string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase);
                    if (hasRange)
                    {
                        partial = TryParseByteRange(rangeHeader, body.Length, out rangeStart, out rangeEnd);
                        if (!partial)
                        {
                            string r416 = "HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */" + body.Length + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                            byte[] r416b = Encoding.ASCII.GetBytes(r416);
                            ns.Write(r416b, 0, r416b.Length);
                            ns.Flush();
                            return;
                        }
                    }
                    int contentLength = partial ? (rangeEnd - rangeStart + 1) : body.Length;

                    StringBuilder h = new StringBuilder();
                    h.Append(partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
                    h.Append("Content-Type: " + mime + "\r\n");
                    if (contentGzip) h.Append("Content-Encoding: gzip\r\n");
                    h.Append("Accept-Ranges: bytes\r\n");
                    if (partial) h.Append("Content-Range: bytes " + rangeStart + "-" + rangeEnd + "/" + body.Length + "\r\n");
                    h.Append("Content-Length: " + contentLength + "\r\n");
                    if (ext == ".mp3" || ext == ".wav" || ext == ".mp4" || ext == ".ttf" || ext == ".woff" || ext == ".woff2"
                        || ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp" || ext == ".gif")
                    {
                        h.Append("Cache-Control: public, max-age=3600\r\n");
                    }
                    else if (ext == ".wasm" || ext == ".task" || ext == ".mjs")
                    {
                        h.Append("Cache-Control: public, max-age=86400\r\n");
                    }
                    else
                    {
                        h.Append("Cache-Control: no-store, no-cache, must-revalidate\r\n");
                        h.Append("Pragma: no-cache\r\n");
                        h.Append("Expires: 0\r\n");
                    }
                    h.Append("Access-Control-Allow-Origin: *\r\n");
                    h.Append("Connection: close\r\n\r\n");
                    byte[] head = Encoding.ASCII.GetBytes(h.ToString());
                    ns.Write(head, 0, head.Length);
                    if (method != "HEAD")
                    {
                        ns.Write(body, rangeStart, contentLength);
                    }
                    ns.Flush();
                }
            }
            catch { }
        }

        static int FindHeaderEnd(byte[] data, int length)
        {
            for (int i = 0; i + 3 < length; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        static bool TryParseByteRange(string rangeHeader, int total, out int start, out int end)
        {
            start = 0;
            end = total - 1;
            if (string.IsNullOrEmpty(rangeHeader) || total <= 0) return false;
            string spec = rangeHeader.Substring(6).Split(',')[0].Trim();
            int dash = spec.IndexOf('-');
            if (dash < 0) return false;
            string a = spec.Substring(0, dash).Trim();
            string b = spec.Substring(dash + 1).Trim();
            long sa, sb;
            if (a.Length == 0)
            {
                if (!long.TryParse(b, out sb) || sb <= 0) return false;
                start = (int)Math.Max(0L, (long)total - sb);
                end = total - 1;
                return start <= end;
            }
            if (!long.TryParse(a, out sa) || sa < 0 || sa >= total) return false;
            start = (int)sa;
            if (b.Length == 0)
            {
                end = total - 1;
            }
            else
            {
                if (!long.TryParse(b, out sb) || sb < sa) return false;
                end = (int)Math.Min((long)total - 1, sb);
            }
            return end >= start;
        }

        void SendText(NetworkStream ns, string status, string text)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            StringBuilder h = new StringBuilder();
            h.Append("HTTP/1.1 " + status + "\r\n");
            h.Append("Content-Type: text/plain; charset=utf-8\r\n");
            h.Append("Content-Length: " + body.Length + "\r\n");
            h.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(h.ToString());
            ns.Write(head, 0, head.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }

        static string GetMime(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".html": case ".htm": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": case ".mjs": return "application/javascript; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".gif": return "image/gif";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                case ".wasm": return "application/wasm";
                case ".task": return "application/octet-stream";
                case ".mp3": return "audio/mpeg";
                case ".wav": return "audio/wav";
                case ".mp4": return "video/mp4";
                case ".txt": return "text/plain; charset=utf-8";
                default: return "application/octet-stream";
            }
        }
    }

    interface IPublicTunnel
    {
        string PublicUrl { get; }
        bool HasExited { get; }
        void Start();
        void Stop();
    }

    // 已存在的隧道进程接管：重启托盘程序时沿用原公网地址
    class AdoptedTunnel : IPublicTunnel
    {
        readonly string url;
        Process process;

        public AdoptedTunnel(string url, Process process)
        {
            this.url = url;
            this.process = process;
        }

        public string PublicUrl { get { return url; } }

        public bool HasExited
        {
            get
            {
                Process p = process;
                if (p == null) return true;
                try { return p.HasExited; } catch { return true; }
            }
        }

        public void Start() { }

        public void Stop()
        {
            Process p = process;
            process = null;
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
            try { p.Dispose(); } catch { }
        }
    }

    // Cloudflare 快速隧道（cloudflared）：程序启动时把本地页面映射为公网 https 地址
    class CloudflareTunnel : IPublicTunnel
    {
        static readonly Regex UrlRegex = new Regex(@"https://[a-zA-Z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);
        readonly string cloudflaredPath;
        readonly int port;
        readonly string logFile;
        readonly string quickServiceUrl;
        readonly object sync = new object();
        readonly StringBuilder recentLog = new StringBuilder();
        Process process;
        volatile string publicUrl;

        public CloudflareTunnel(string cloudflaredPath, int port)
            : this(cloudflaredPath, port, null)
        {
        }

        public CloudflareTunnel(string cloudflaredPath, int port, string quickServiceUrl)
        {
            this.cloudflaredPath = cloudflaredPath;
            this.port = port;
            this.logFile = Path.Combine(Path.GetTempPath(), "starlight-tunnel-" + port + ".log");
            this.quickServiceUrl = quickServiceUrl;
        }

        public string PublicUrl
        {
            get
            {
                if (publicUrl == null) PollLogFile();
                return publicUrl;
            }
        }

        public bool HasExited
        {
            get
            {
                Process p = process;
                if (p == null) return true;
                try { return p.HasExited; } catch { return true; }
            }
        }

        public void Start()
        {
            try { if (File.Exists(logFile)) File.Delete(logFile); } catch { }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = cloudflaredPath;
            psi.Arguments = "tunnel --url http://127.0.0.1:" + port + " --no-autoupdate";
            if (!string.IsNullOrEmpty(quickServiceUrl)) psi.Arguments += " --quick-service \"" + quickServiceUrl + "\"";
            psi.Arguments += " --logfile \"" + logFile + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            if (!p.Start()) throw new InvalidOperationException("无法启动 cloudflared");
            process = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        void HandleLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (sync)
            {
                recentLog.AppendLine(line);
                if (recentLog.Length > 8192) recentLog.Remove(0, recentLog.Length - 8192);
            }
            if (publicUrl == null)
            {
                Match m = UrlRegex.Match(line);
                if (m.Success) publicUrl = m.Value;
            }
        }

        void PollLogFile()
        {
            try
            {
                if (!File.Exists(logFile)) return;
                using (FileStream fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string text = sr.ReadToEnd();
                    Match m = UrlRegex.Match(text);
                    if (m.Success) publicUrl = m.Value;
                }
            }
            catch { }
        }

        public void Stop()
        {
            Process p = process;
            process = null;
            publicUrl = null;
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
            try { p.Dispose(); } catch { }
        }
    }

    // 备用公网隧道：通过本机 OpenSSH 连接 localhost.run（cloudflared 无法使用时自动启用）
    class LocalhostRunTunnel : IPublicTunnel
    {
        static readonly Regex UrlRegex = new Regex(@"https://[A-Za-z0-9-]+\.app\.lhr\.life", RegexOptions.Compiled);
        readonly string sshPath;
        readonly int port;
        Process process;
        volatile string publicUrl;

        public LocalhostRunTunnel(string sshPath, int port)
        {
            this.sshPath = sshPath;
            this.port = port;
        }

        public string PublicUrl { get { return publicUrl; } }

        public bool HasExited
        {
            get
            {
                Process p = process;
                if (p == null) return true;
                try { return p.HasExited; } catch { return true; }
            }
        }

        public void Start()
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = sshPath;
            psi.Arguments = "-T -n -o StrictHostKeyChecking=no -o UserKnownHostsFile=NUL -o ConnectTimeout=15 " +
                            "-o ServerAliveInterval=20 -o ServerAliveCountMax=3 " +
                            "-R 80:127.0.0.1:" + port + " nokey@localhost.run";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            if (!p.Start()) throw new InvalidOperationException("无法启动 ssh");
            process = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        void HandleLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            Match m = UrlRegex.Match(line);
            if (m.Success) publicUrl = m.Value;
        }

        public void Stop()
        {
            Process p = process;
            process = null;
            publicUrl = null;
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
            try { p.Dispose(); } catch { }
        }
    }

    // Tunnelmole 公网隧道（tmole.exe）：Cloudflare 快速隧道不可用时的首选备用方案
    class TunnelmoleTunnel : IPublicTunnel
    {
        static readonly Regex UrlRegex = new Regex(@"https://[A-Za-z0-9-]+\.tunnelmole\.net", RegexOptions.Compiled);
        readonly string tmolePath;
        readonly int port;
        Process process;
        volatile string publicUrl;

        public TunnelmoleTunnel(string tmolePath, int port)
        {
            this.tmolePath = tmolePath;
            this.port = port;
        }

        public string PublicUrl { get { return publicUrl; } }

        public bool HasExited
        {
            get
            {
                Process p = process;
                if (p == null) return true;
                try { return p.HasExited; } catch { return true; }
            }
        }

        public void Start()
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = tmolePath;
            psi.Arguments = port.ToString();
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { HandleLine(e.Data); };
            if (!p.Start()) throw new InvalidOperationException("无法启动 tmole.exe");
            process = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        void HandleLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            Match m = UrlRegex.Match(line);
            if (m.Success) publicUrl = m.Value;
        }

        public void Stop()
        {
            Process p = process;
            process = null;
            publicUrl = null;
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
            try { p.Dispose(); } catch { }
        }
    }

    // 本地 quick-service 中继：本机 IP 被 Cloudflare 快速隧道 provisioning 接口限流（429）时，
    // 通过代理列表里任一可用公共代理发起同一次请求，并把响应原样交还给 cloudflared 的 --quick-service。
    class QuickServiceRelay
    {
        readonly string proxyFile;
        TcpListener listener;
        volatile bool running;
        int port;
        volatile string provisionedBody;

        public QuickServiceRelay(string proxyFile)
        {
            this.proxyFile = proxyFile;
        }

        public string ServiceUrl { get { return "http://127.0.0.1:" + port; } }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            running = true;
            Thread t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch { if (!running) break; continue; }
                ThreadPool.QueueUserWorkItem(delegate(object state) { Handle((TcpClient)state); }, client);
            }
        }

        void Handle(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                using (client)
                using (NetworkStream ns = client.GetStream())
                {
                    ns.ReadTimeout = 14000;
                    ns.WriteTimeout = 14000;
                    byte[] buf = new byte[4096];
                    MemoryStream ms = new MemoryStream();
                    int headerEnd = -1;
                    while (ms.Length < 16384)
                    {
                        int n = ns.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                        byte[] data = ms.GetBuffer();
                        for (int i = 0; i + 3 < ms.Length; i++)
                        {
                            if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                            {
                                headerEnd = i;
                                break;
                            }
                        }
                        if (headerEnd >= 0) break;
                    }
                    if (headerEnd < 0) return;

                    string body = Provision();
                    if (body == null)
                    {
                        byte[] err = Encoding.UTF8.GetBytes("{\"success\":false,\"errors\":[{\"code\":0,\"message\":\"quick-service relay failed\"}]}");
                        string eh = "HTTP/1.1 502 Bad Gateway\r\nContent-Type: application/json\r\nContent-Length: " + err.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] ehb = Encoding.ASCII.GetBytes(eh);
                        ns.Write(ehb, 0, ehb.Length);
                        ns.Write(err, 0, err.Length);
                    }
                    else
                    {
                        byte[] ok = Encoding.UTF8.GetBytes(body);
                        string oh = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + ok.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] ohb = Encoding.ASCII.GetBytes(oh);
                        ns.Write(ohb, 0, ohb.Length);
                        ns.Write(ok, 0, ok.Length);
                    }
                    ns.Flush();
                }
            }
            catch { }
        }

        string Provision()
        {
            string[] lines;
            try { lines = File.ReadAllLines(proxyFile); } catch { return null; }
            List<string> proxies = new List<string>();
            foreach (string line in lines)
            {
                string p = line.Trim();
                if (p.Length < 5 || p.IndexOf(':') < 0) continue;
                proxies.Add(p);
                if (proxies.Count >= 200) break;
            }

            provisionedBody = null;
            foreach (string p in proxies)
            {
                string proxy = p;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    if (provisionedBody != null) return;
                    string body = TryProxy(proxy);
                    if (body != null && provisionedBody == null) provisionedBody = body;
                });
            }
            DateTime end = DateTime.Now.AddSeconds(11);
            while (provisionedBody == null && DateTime.Now < end) Thread.Sleep(30);
            return provisionedBody;
        }

        static string TryProxy(string proxy)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://api.trycloudflare.com/tunnel");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = "cloudflared/2026.10.0";
                req.ContentLength = 0;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.Proxy = new WebProxy("http://" + proxy);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode != 200) return null;
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        if (body.IndexOf("\"success\":true", StringComparison.Ordinal) >= 0) return body;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
