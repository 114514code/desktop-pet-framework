// DSH 桌宠控制台
// 一个 exe 收拢所有散落的脚本：启动/停止桌宠、观察者、AI 设置、让她说话、开机自启。
// 用 .NET Framework 4.8 的 csc 编译（C# 5 语法，不要用 $"" / ?. / => 成员）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DshPetCenter
{
    static class Paths
    {
        // 全部文件都在 exe 所在目录（E:\DSH桌宠）下，不再依赖 harness 或 AppData
        public static string Base
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
        }

        public static string PetLog
        {
            get { return Path.Combine(PetHome, @"dsh-pet\logs.txt"); }
        }

        public static string AiSettings
        {
            get { return Path.Combine(PetHome, @"dsh-pet\standalone-ai.json"); }
        }

        public static string PetHome
        {
            get { return Path.Combine(Base, "dsh-pet-standalone-home"); }
        }

        // Electron/Chromium 的运行数据也留在 E:\DSH桌宠 下，不再写到 %APPDATA% / %LOCALAPPDATA%
        public static string RoamingDir
        {
            get { return Path.Combine(Base, @"winenv\Roaming"); }
        }

        public static string LocalDir
        {
            get { return Path.Combine(Base, @"winenv\Local"); }
        }

        public static string NodeExe()
        {
            string b = Path.Combine(Base, @"node\node.exe");
            if (File.Exists(b)) return b;
            return null;
        }

        public static string Electron
        {
            get { return Path.Combine(Base, @"electron\electron.exe"); }
        }

        public static string WatchScript
        {
            get { return Path.Combine(Base, @"pet-watch\pet-watch.mjs"); }
        }

        public static string SettingsMainJs
        {
            get { return Path.Combine(Base, @"pet-settings\main.js"); }
        }

        public static string LogDir
        {
            get { return Path.Combine(Base, "pet-center"); }
        }

        // 插件目录：任意位置（比如 E:\DSH桌宠）下的 plugin\dsh-pet
        public static string Plugin()
        {
            try
            {
                string p = Path.Combine(Base, @"plugin\dsh-pet");
                if (File.Exists(Path.Combine(p, @"lib\standalone.js"))) return p;
            }
            catch { }
            return null;
        }

        // 运行时文件：独立版启动后才有
        public static string RuntimeJson()
        {
            string path = Path.Combine(PetHome, @"dsh-pet\standalone-runtime.json");
            if (File.Exists(path)) return path;
            return null;
        }
    }

    static class Util
    {
        public static string Pick(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]*)\"");
            if (m.Success) return m.Groups[1].Value;
            m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?[0-9]+|true|false)");
            if (m.Success) return m.Groups[1].Value;
            return null;
        }

        public static int PickInt(string json, string key)
        {
            string s = Pick(json, key);
            int v;
            if (s != null && int.TryParse(s, out v)) return v;
            return 0;
        }

// 排障用：写一行追踪日志
        // ── 图标：优先用 pet-center\dsh-pet.ico，取不到再退回系统图标
        public static Icon AppIcon()
        {
            try
            {
                string ico = Path.Combine(Paths.Base, "pet-center", "dsh-pet.ico");
                if (File.Exists(ico)) return new Icon(ico, new Size(32, 32));
            }
            catch { }
            return SystemIcons.Application;
        }

        // 所有子进程的 Windows 用户目录都改到 exe 所在的 E:\DSH桌宠\winenv，避免在 AppData 里留数据
        public static void PrepareEnv(ProcessStartInfo psi)
        {
            try
            {
                Directory.CreateDirectory(Paths.RoamingDir);
                Directory.CreateDirectory(Paths.LocalDir);
                psi.EnvironmentVariables["APPDATA"] = Paths.RoamingDir;
                psi.EnvironmentVariables["LOCALAPPDATA"] = Paths.LocalDir;
            }
            catch { }
            psi.EnvironmentVariables["DSH_HOME"] = Paths.PetHome;
        }

        // ── 开机自启：计划任务（Task Scheduler 直接 CreateProcess，不经过资源管理器的区域检查）
        public const string TaskName = "DSH桌宠桌面中心";

        public static string TaskResultPath
        {
            get { return Path.Combine(Paths.Base, "pet-center", "task-result.txt"); }
        }

        // 跑一个进程并把输出抓回来；沙箱里管道被禁时返回 -1，不抛
        public static int RunCapture(string file, string arguments, out string text)
        {
            text = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, arguments);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    p.WaitForExit(20000);
                    text = (so + " " + se).Replace("\r", " ").Replace("\n", " ").Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { text = ex.Message; return -1; }
        }

        // 返回 null 表示成功，否则返回错误说明
        public static string RunElevatedTask(bool on)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string result = TaskResultPath;
            try { if (File.Exists(result)) File.Delete(result); } catch { }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = (on ? "--task on" : "--task off") + " --elevated-result \"" + result + "\"";
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(30000);
                }
            }
            catch (Exception ex)
            {
                if (ex is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)ex).NativeErrorCode == 1223)
                    return "用户取消了提权";
                return "提权启动失败：" + ex.Message;
            }
            try
            {
                if (!File.Exists(result)) return "提权进程没有留下结果文件";
                string[] lines = File.ReadAllLines(result, Encoding.UTF8);
                if (lines.Length == 0) return "结果文件是空的";
                if (lines[0].Trim() != "OK") return lines.Length > 1 ? lines[1].Trim() : lines[0].Trim();
                return null;
            }
            catch (Exception ex) { return "读结果文件失败：" + ex.Message; }
        }

        // ── 开机自启：普通权限写不动时，用一个提权进程代写一次
        public static string AutostartResultPath
        {
            get { return Path.Combine(Paths.Base, "pet-center", "autostart-result.txt"); }
        }

        // 返回 null 表示成功，否则返回错误说明
        public static string RunElevatedAutostart(bool on)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string result = AutostartResultPath;
            try { if (File.Exists(result)) File.Delete(result); } catch { }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = (on ? "--autostart on" : "--autostart off") +
                            " --elevated-result \"" + result + "\"";
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(25000);
                }
            }
            catch (Exception ex)
            {
                if (ex is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)ex).NativeErrorCode == 1223)
                    return "用户取消了提权";
                return "提权启动失败：" + ex.Message;
            }
            try
            {
                if (!File.Exists(result)) return "提权进程没有留下结果文件";
                string[] lines = File.ReadAllLines(result, Encoding.UTF8);
                if (lines.Length == 0) return "结果文件是空的";
                string first = lines[0].Trim();
                string rest = lines.Length > 1 ? string.Join(" ", lines, 1, lines.Length - 1) : "";
                if (first == "OK") return null;
                return string.IsNullOrEmpty(rest) ? "提权后仍然失败" : rest;
            }
            catch (Exception ex) { return "读结果失败：" + ex.Message; }
        }

        public static void Tr(string s)
        {
            try
            {
                string dir = Path.Combine(Paths.Base, "pet-center");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "trace.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        // 把文件权限收紧成「只有我自己」——插件的 AI 设置检查会拒绝带 Authenticated Users 的文件
        public static void PrivateAcl(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string who = Environment.UserDomainName + "\\" + Environment.UserName;
                ProcessStartInfo psi = new ProcessStartInfo("icacls.exe");
                psi.Arguments = "\"" + path + "\" /inheritance:r /remove:g *S-1-5-11 *S-1-5-32-545 *S-1-1-0 /grant:r \"" + who + ":F\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process p = Process.Start(psi);
                if (p != null) p.WaitForExit(6000);
            }
            catch { }
        }

        // 从插件日志尾部捞最后一条错误，用来解释「点了没反应」
        public static string TailError(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int from = lines.Length - 200;
                if (from < 0) from = 0;
                for (int i = lines.Length - 1; i >= from; i--)
                {
                    string s = lines[i].Trim();
                    if (s.IndexOf("[error]", StringComparison.Ordinal) >= 0 || s.StartsWith("dsh-pet-standalone: Error"))
                    {
                        s = s.Replace("[error] ", "");
                        return s.Length > 150 ? s.Substring(0, 150) : s;
                    }
                }
            }
            catch { }
            return "";
        }

        public static bool Alive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                Process p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch { return false; }
        }

        // 简单 GET，失败返回 null（用于扫端口判活）
        public static string HttpGet(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch { return null; }
        }

        // 扫 3080–3085，找出所有正在跑的桌宠实例：返回 [port, pid]
        public static List<int[]> ScanPets()
        {
            List<int[]> list = new List<int[]>();
            for (int port = 3080; port <= 3085; port++)
            {
                string body = HttpGet("http://127.0.0.1:" + port + "/health", 200);
                if (body == null || body.IndexOf("dsh-pet-standalone", StringComparison.Ordinal) < 0) continue;
                int pid = 0;
                int i = body.IndexOf("\"pid\"", StringComparison.Ordinal);
                if (i >= 0)
                {
                    int c = body.IndexOf((char)58, i);
                    if (c >= 0)
                    {
                        int j = c + 1;
                        while (j < body.Length && (body[j] == (char)32 || body[j] == (char)9)) j++;
                        int start = j;
                        while (j < body.Length && body[j] >= (char)48 && body[j] <= (char)57) j++;
                        int.TryParse(body.Substring(start, j - start), out pid);
                    }
                }
                list.Add(new int[] { port, pid });
            }
            return list;
        }

        public static void ActivateExistingWindow()
        {
            try
            {
                IntPtr h = Win32.FindWindow(null, "DSH 桌宠控制台");
                if (h == IntPtr.Zero) return;
                Win32.ShowWindow(h, 9);
                Win32.SetForegroundWindow(h);
            }
            catch { }
        }

        public static void KillTree(int pid)
        {
            if (pid <= 0) return;
            try
            {
                ProcessStartInfo psi = Hidden("taskkill", "/PID " + pid + " /T /F");
                using (Process p = Process.Start(psi)) { p.WaitForExit(4000); }
            }
            catch { }
        }

        public static ProcessStartInfo Hidden(string file, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            return psi;
        }
    }

    class PetEngine
    {
        public string LastError = "";

        public string Runtime
        {
            get
            {
                string p = Paths.RuntimeJson();
                if (p == null) return null;
                try { return File.ReadAllText(p, Encoding.UTF8); }
                catch { return null; }
            }
        }

        int livePort = 0;
        DateTime lastStartUtc = DateTime.MinValue;

        public int Port
        {
            get
            {
                if (livePort > 0) return livePort;
                int p = Util.PickInt(Runtime, "port");
                return p > 0 ? p : 3080;
            }
        }

        public int Pid
        {
            get { return Util.PickInt(Runtime, "pid"); }
        }

        // 用 HTTP /health 判活：低权限下拿不到别人的进程句柄，HTTP 最可靠
        bool HealthOn(int port)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/health");
                req.Timeout = 250;
                req.ReadWriteTimeout = 250;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd().IndexOf("dsh-pet-standalone", StringComparison.Ordinal) >= 0;
                }
            }
            catch { return false; }
        }

        // 找正在跑的实例（可能不是 3080，插件端口被占时会顺延）
        public int FindLivePort()
        {
            int pref = Port;
            if (HealthOn(pref)) { livePort = pref; return pref; }
            for (int p = 3080; p <= 3085; p++)
            {
                if (p == pref) continue;
                if (HealthOn(p)) { livePort = p; return p; }
            }
            livePort = 0;
            return 0;
        }

        // 每 2 秒都会调，别做全端口扫描：只探运行时记录的端口，再退回进程判活
        public bool Alive()
        {
            int pref = Port;
            if (HealthOn(pref)) { livePort = pref; return true; }
            List<int[]> found = Util.ScanPets();
            if (found.Count > 0) { livePort = found[0][0]; return true; }
            return Util.Alive(Pid);
        }

        public bool Start()
        {
            string plugin = Paths.Plugin();
            string node = Paths.NodeExe();
            if (plugin == null) { LastError = "找不到插件目录 dsh-pet"; return false; }
            if (node == null) { LastError = "找不到 node.exe"; return false; }

            // 已经有桌宠在跑：认领第一只，顺手把多出来的杀掉，避免桌面上叠好几只
            List<int[]> running = Util.ScanPets();
            if (running.Count > 0)
            {
                for (int i = 1; i < running.Count; i++) Util.KillTree(running[i][1]);
                livePort = running[0][0];
                LastError = "";
                return true;
            }

            // 节流：15 秒内只尝试一次，避免保活每隔 2 秒狂拉进程
            if ((DateTime.UtcNow - lastStartUtc).TotalSeconds < 15)
            {
                LastError = "正在启动中，请等几秒…";
                return false;
            }
            lastStartUtc = DateTime.UtcNow;

            ProcessStartInfo psi = Util.Hidden(node, "\"" + Path.Combine(plugin, "lib\\standalone.js") + "\" --port 3080");
            psi.WorkingDirectory = plugin;
            Util.PrepareEnv(psi);
            if (File.Exists(Paths.Electron)) psi.EnvironmentVariables["DSH_PET_ELECTRON_PATH"] = Paths.Electron;
            psi.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
            string launcher = Path.Combine(Paths.Base, "pet-settings.cmd");
            if (File.Exists(launcher)) psi.EnvironmentVariables["DSH_PET_SETTINGS_LAUNCHER"] = launcher;
            // 让渲染端 console 输出进日志，排查音效/媒体问题用
            psi.EnvironmentVariables["ELECTRON_ENABLE_LOGGING"] = "1";
            // AI 设置文件的权限经常被继承成「Authenticated Users 可写」，插件会直接拒绝启动
            Util.PrivateAcl(Paths.AiSettings);

            try
            {
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                LastError = "启动失败：" + ex.Message;
                return false;
            }

            // 最多等 3 秒确认真的起来了；起不来就把日志里的原因带出去
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(200);
                if (Alive()) { LastError = ""; return true; }
            }
            string tail = Util.TailError(Paths.PetLog);
            LastError = tail.Length > 0 ? ("桌宠启动失败：" + tail) : "桌宠启动失败：3 秒内没起来，看 logs.txt";
            return false;
        }

        public void Stop()
        {
            List<int[]> found = Util.ScanPets();
            for (int i = 0; i < found.Count; i++) Util.KillTree(found[i][1]);
            livePort = 0;
            int pid = Pid;
            if (Util.Alive(pid)) Util.KillTree(pid);
        }

        public bool Restart()
        {
            Stop();
            for (int i = 0; i < 40; i++)
            {
                if (!Alive()) break;
                Thread.Sleep(100);
            }
            return Start();
        }

        public bool OpenSettings()
        {
            if (!File.Exists(Paths.SettingsMainJs)) { LastError = "找不到 pet-settings\\main.js"; return false; }
            if (!File.Exists(Paths.Electron)) { LastError = "找不到 electron.exe"; return false; }

            // 设置页是桌宠独立进程的 HTTP 页面，桌宠没在跑就一定打不开（连 3080 被拒）
            if (!Alive())
            {
                Start();
                for (int i = 0; i < 50 && !Alive(); i++) Thread.Sleep(200);
                if (!Alive())
                {
                    string tail = Util.TailError(Paths.PetLog);
                    LastError = "桌宠还没起来，AI 设置打不开。请先点「启动桌宠」" + (tail.Length > 0 ? "：" + tail : "。");
                    return false;
                }
            }
            string ud = Path.Combine(Paths.LogDir, "ud");
            string args = "--no-sandbox --user-data-dir=\"" + ud + "\" \"" + Paths.SettingsMainJs + "\" --dsh-home=\"" + Paths.PetHome + "\"";
            try
            {
                Directory.CreateDirectory(ud);
                Directory.CreateDirectory(Paths.RoamingDir);
                Directory.CreateDirectory(Paths.LocalDir);
                Util.Tr("设置窗：启动 electron，" + args);
                ProcessStartInfo psi = new ProcessStartInfo(Paths.Electron, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Paths.LogDir;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["DSH_HOME"] = Paths.PetHome;
                psi.EnvironmentVariables["APPDATA"] = Paths.RoamingDir;
                psi.EnvironmentVariables["LOCALAPPDATA"] = Paths.LocalDir;
                Process p = Process.Start(psi);
                Util.Tr("设置窗：已启动 pid=" + p.Id);
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) Util.Tr("设置窗 stderr: " + e.Data);
                };
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) Util.Tr("设置窗 stdout: " + e.Data);
                };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = "打开设置失败：" + ex.Message;
                return false;
            }
        }

        // 让桌宠地说一句：走插件自带的 broadcast 接口
        public string Say(string text)
        {
            string rt = Runtime;
            string token = Util.Pick(rt, "token");
            if (token == null) return "桌宠没在运行（找不到运行凭据）";
            int port = Port;
            string url = "http://127.0.0.1:" + port + "/dsh-pet-7340/broadcast?pet=main&surface=any";
            byte[] body = Encoding.UTF8.GetBytes("{\"text\":" + Quote(text) + ",\"duration\":9000}");
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Headers.Add("X-DSH-Pet-Token", token);
                req.Timeout = 8000;
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) { s.Write(body, 0, body.Length); }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string r = sr.ReadToEnd();
                    if (r.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) >= 0) return null;
                    return "接口返回：" + r;
                }
            }
            catch (Exception ex)
            {
                return "投递失败：" + ex.Message;
            }
        }

        // 切换显示哪只宠物：调插件 pet-display 接口（写配置并自动重启桌面 helper）
        public string SetPetDisplay(string petId, string display)
        {
            string rt = Runtime;
            string token = Util.Pick(rt, "token");
            if (token == null) return "桌宠没在运行（找不到运行凭据）";
            int port = Port;
            string url = "http://127.0.0.1:" + port + "/dsh-pet-7340/pet-display";
            byte[] body = Encoding.UTF8.GetBytes("{\"id\":" + Quote(petId) + ",\"display\":" + Quote(display) + "}");
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Headers.Add("X-DSH-Pet-Token", token);
                req.Timeout = 8000;
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) { s.Write(body, 0, body.Length); }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string r = sr.ReadToEnd();
                    if (r.IndexOf("\"ok\":false", StringComparison.OrdinalIgnoreCase) >= 0) return "接口返回：" + r;
                    return null;
                }
            }
            catch (Exception ex)
            {
                return "切换失败：" + ex.Message;
            }
        }

        // 只让 petId 这一只在桌面显示：别人都设 none，它设 both
        public string SwitchTo(string petId)
        {
            if (!Alive())
            {
                Start();
                for (int i = 0; i < 50 && !Alive(); i++) Thread.Sleep(200);
                if (!Alive()) return "桌宠还没启动，无法切换形象：" + LastError;
            }
            List<PetInfo> pets = PackInstaller.ListPets();
            bool found = false;
            for (int i = 0; i < pets.Count; i++) if (pets[i].Id == petId) { found = true; break; }
            if (!found) return "找不到形象：" + petId;
            for (int i = 0; i < pets.Count; i++)
            {
                if (pets[i].Id == petId) continue;
                if (pets[i].Display == "none") continue;
                string e = SetPetDisplay(pets[i].Id, "none");
                if (e != null) return "隐藏「" + pets[i].Name + "」失败：" + e;
                pets[i].Display = "none";
            }
            string err = SetPetDisplay(petId, "both");
            if (err != null) return "显示新形象失败：" + err;
            return null;
        }

        static string Quote(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }

    class WatchEngine
    {
        public string LastError = "";

        string PidFile
        {
            get { return Path.Combine(Paths.Base, @"pet-watch\watch.pid"); }
        }

        public int Pid
        {
            get
            {
                try
                {
                    if (!File.Exists(PidFile)) return 0;
                    string s = File.ReadAllText(PidFile, Encoding.UTF8).Trim();
                    int v;
                    return int.TryParse(s, out v) ? v : 0;
                }
                catch { return 0; }
            }
        }

        public bool Alive()
        {
            return Util.Alive(Pid);
        }

        public bool Start()
        {
            string node = Paths.NodeExe();
            if (node == null) { LastError = "找不到 node.exe"; return false; }
            if (!File.Exists(Paths.WatchScript)) { LastError = "找不到 pet-watch.mjs"; return false; }
            ProcessStartInfo psi = Util.Hidden(node, "\"" + Paths.WatchScript + "\"");
            Util.PrepareEnv(psi);
            // AI 设置文件的权限经常被继承成「Authenticated Users 可写」，插件会直接拒绝启动
            Util.PrivateAcl(Paths.AiSettings);

            try
            {
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                LastError = "启动观察者失败：" + ex.Message;
                return false;
            }
            return true;
        }

        public void Stop()
        {
            int pid = Pid;
            if (Util.Alive(pid)) Util.KillTree(pid);
        }
    }

    class MainForm : Form
    {
        readonly PetEngine pet = new PetEngine();
        readonly WatchEngine watch = new WatchEngine();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        int heartbeat;
        DateTime lastPetTry = DateTime.MinValue;
        DateTime lastWatchTry = DateTime.MinValue;

        Label lblPet = new Label();
        Label lblWatch = new Label();
        Label lblMsg = new Label();
        TextBox txtSay = new TextBox();
        CheckBox chkAutostart = new CheckBox();
        bool suspendAutostart = false;
        volatile bool refreshBusy;
        volatile bool manualStop;
        void RevertChk()
        {
            suspendAutostart = true;
            try { chkAutostart.Checked = AutostartOn(); }
            finally { suspendAutostart = false; }
        }
        CheckBox chkHideOnClose = new CheckBox();
        CheckBox chkKeepAlive = new CheckBox();
        CheckBox chkAutoWatch = new CheckBox();
        ComboBox cboPet = new ComboBox();
        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        volatile bool quitting;

        bool startAllOnShown;

        public MainForm(bool startMinimized)
        {
            Text = "DSH 桌宠控制台";
            ClientSize = new Size(660, 580);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Util.AppIcon(); } catch { }
            try { BackColor = Color.FromArgb(250, 250, 252); } catch { }

            // 形象包：把 zip 拖进窗口任意位置就能装
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e)
            {
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object sender, DragEventArgs e)
            {
                try
                {
                    string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null || files.Length == 0) return;
                    string zip = null;
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (files[i].EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { zip = files[i]; break; }
                    }
                    if (zip == null) { Warn("请拖入 .zip 形象包"); return; }
                    ImportPack(zip);
                }
                catch (Exception ex) { Warn("导入失败：" + ex.Message); }
            };

            // ── 标题
            Label title = new Label();
            title.Text = "DSH 桌宠";
            title.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            title.Location = new Point(22, 16);
            title.AutoSize = true;
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "独立桌面版：一个窗口管住桌宠、观察者和 AI 设置";
            sub.ForeColor = Color.Gray;
            sub.Location = new Point(24, 52);
            sub.AutoSize = true;
            Controls.Add(sub);

            // ── 状态
            GroupBox gbState = new GroupBox();
            gbState.Text = "状态";
            gbState.Location = new Point(20, 82);
            gbState.Size = new Size(620, 92);
            Controls.Add(gbState);

            lblPet.Location = new Point(16, 28);
            lblPet.AutoSize = true;
            lblPet.Font = new Font("Microsoft YaHei UI", 10F);
            gbState.Controls.Add(lblPet);

            lblWatch.Location = new Point(16, 58);
            lblWatch.AutoSize = true;
            lblWatch.Font = new Font("Microsoft YaHei UI", 10F);
            gbState.Controls.Add(lblWatch);

            // ── 让她说话
            GroupBox gbSay = new GroupBox();
            gbSay.Text = "让她说一句";
            gbSay.Location = new Point(20, 186);
            gbSay.Size = new Size(620, 84);
            Controls.Add(gbSay);

            txtSay.Location = new Point(16, 34);
            txtSay.Size = new Size(420, 26);
            txtSay.Text = "";
            gbSay.Controls.Add(txtSay);

            Button btnSay = new Button();
            btnSay.Text = "发送";
            btnSay.Location = new Point(446, 32);
            btnSay.Size = new Size(74, 28);
            btnSay.Click += delegate { DoSay(); };
            gbSay.Controls.Add(btnSay);

            Button btnSet = new Button();
            btnSet.Text = "AI 设置";
            btnSet.Location = new Point(528, 32);
            btnSet.Size = new Size(74, 28);
            btnSet.Click += delegate
            {
                Util.Tr("AI 设置按钮被点击");
                Info("正在打开 AI 设置…");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok = pet.OpenSettings();
                    string err = pet.LastError;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            if (ok) Info("已打开 AI 设置窗口（第一次启动要等几秒）");
                            else Warn(err);
                        });
                    }
                    catch { }
                });
            };
            gbSay.Controls.Add(btnSet);

            // ── 控制
            GroupBox gbCtl = new GroupBox();
            gbCtl.Text = "控制";
            gbCtl.Location = new Point(20, 282);
            gbCtl.Size = new Size(620, 180);
            Controls.Add(gbCtl);

            Button btnStart = Btn("启动桌宠", 16, 30, 118, delegate
            {
                if (pet.Alive()) { Info("桌宠已经在运行了"); return; }
                if (pet.Start()) Info("桌宠启动中，约 10 秒后出现"); else Warn(pet.LastError);
            });
            Button btnStop = Btn("停止桌宠", 140, 30, 118, delegate
            {
                pet.Stop();
                Info("已停止桌宠");
            });
            Button btnRestart = Btn("重启桌宠", 264, 30, 118, delegate
            {
                if (pet.Restart()) Info("已重启，约 10 秒后出现"); else Warn(pet.LastError);
            });
            Button btnWatch = Btn("观察者：开/关", 388, 30, 130, delegate
            {
                if (watch.Alive()) { watch.Stop(); Info("已停止观察者"); }
                else if (watch.Start()) Info("观察者已启动（看你在用哪个软件）");
                else Warn(watch.LastError);
            });
            Button btnLog = Btn("日志", 524, 30, 64, delegate { OpenLogs(); });
            Button btnImport = Btn("导入形象包…", 16, 98, 130, delegate
            {
                try
                {
                    using (OpenFileDialog ofd = new OpenFileDialog())
                    {
                        ofd.Filter = "形象包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                        ofd.Title = "选择桌宠形象包";
                        if (ofd.ShowDialog(this) == DialogResult.OK) ImportPack(ofd.FileName);
                    }
                }
                catch (Exception ex) { Warn("导入失败：" + ex.Message); }
            });
            gbCtl.Controls.Add(btnImport);
            Label lblDrop = new Label();
            lblDrop.Text = "也可以把 zip 直接拖进这个窗口";
            lblDrop.ForeColor = Color.Gray;
            lblDrop.AutoSize = true;
            lblDrop.Location = new Point(160, 104);
            gbCtl.Controls.Add(lblDrop);
            gbCtl.Controls.Add(btnStart);
            gbCtl.Controls.Add(btnStop);
            gbCtl.Controls.Add(btnRestart);
            gbCtl.Controls.Add(btnWatch);
            gbCtl.Controls.Add(btnLog);

            chkKeepAlive.Text = "自动保活（崩溃自动拉起）";
            chkKeepAlive.Location = new Point(16, 66);
            chkKeepAlive.AutoSize = true;
            chkKeepAlive.Checked = true;
            gbCtl.Controls.Add(chkKeepAlive);

            chkAutoWatch.Text = "随桌宠启动观察者";
            chkAutoWatch.Location = new Point(250, 66);
            chkAutoWatch.AutoSize = true;
            chkAutoWatch.Checked = true;
            gbCtl.Controls.Add(chkAutoWatch);

            // ── 切换形象（只让选中的那只在桌面显示）
            Label lblPick = new Label();
            lblPick.Text = "切换形象：";
            lblPick.AutoSize = true;
            lblPick.Location = new Point(16, 142);
            gbCtl.Controls.Add(lblPick);

            cboPet.DropDownStyle = ComboBoxStyle.DropDownList;
            cboPet.Location = new Point(96, 137);
            cboPet.Size = new Size(200, 26);
            gbCtl.Controls.Add(cboPet);

            Button btnSwitch = Btn("切换", 306, 134, 90, delegate { SwitchSelectedPet(); });
            gbCtl.Controls.Add(btnSwitch);

            Label lblPickHint = new Label();
            lblPickHint.Text = "选中的显示在桌面，其余隐藏";
            lblPickHint.ForeColor = Color.Gray;
            lblPickHint.AutoSize = true;
            lblPickHint.Location = new Point(406, 142);
            gbCtl.Controls.Add(lblPickHint);

            // ── 选项
            chkAutostart.Text = "开机自启";
            chkAutostart.Location = new Point(24, 478);
            chkAutostart.AutoSize = true;
            chkAutostart.Checked = AutostartOn();
            chkAutostart.CheckedChanged += delegate
            {
                if (suspendAutostart) return;
                bool on = chkAutostart.Checked;
                string how;
                bool ok = SetTask(on, out how);
                if (!ok)
                {
                    Warn("计划任务没设成功：" + how);
                    DialogResult dr = MessageBox.Show(
                        "写计划任务需要管理员权限。\r\n要不要用管理员权限试一次？（会弹 UAC 确认框）",
                        on ? "开启开机自启" : "关闭开机自启", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (dr != DialogResult.Yes) { RevertChk(); return; }
                    string err = Util.RunElevatedTask(on);
                    if (err != null) { Warn("管理员方式也失败：" + err); RevertChk(); return; }
                    how = "计划任务（管理员权限写入）";
                }
                RemoveOldAutostart();
                Info(on ? "已设为开机自启（" + how + "）" : "已取消开机自启");
            };
            Controls.Add(chkAutostart);

            // 默认「关窗口=真退出」，避免关掉之后满世界找托盘图标
            chkHideOnClose.Text = "关闭时收到托盘";
            chkHideOnClose.Location = new Point(150, 478);
            chkHideOnClose.AutoSize = true;
            chkHideOnClose.Checked = false;
            Controls.Add(chkHideOnClose);

            lblMsg.Location = new Point(24, 516);
            lblMsg.AutoSize = false;
            lblMsg.Size = new Size(616, 24);
            lblMsg.ForeColor = Color.DimGray;
            Controls.Add(lblMsg);

            tick.Interval = 2000;
            tick.Tick += delegate
            {
                if (IsDisposed || !IsHandleCreated) return;
                try { RefreshState(); } catch (Exception ex) { Util.Tr("刷新状态失败：" + ex.Message); }
                try
                {
                    heartbeat += 1;
                    if (heartbeat % 15 == 0)
                    {
                        Util.Tr("心跳 visible=" + Visible + " state=" + WindowState + " rect=" + Bounds + " handle=" + Handle.ToInt64());
                    }
                }
                catch { }
            };
            tick.Start();

            BuildTray();

            if (startMinimized) Shown += delegate { HideToTray(false); };
            Shown += delegate
            {
                try { Util.Tr("窗口已显示 visible=" + Visible + " state=" + WindowState + " rect=" + Bounds + " topmost=" + TopMost); } catch { }
                try { Activate(); BringToFront(); } catch { }
                RefreshPetList();
                RefreshState();
                if (startAllOnShown) StartAllPublic();
            };
            Util.Tr("MainForm 构造完成 startMinimized=" + startMinimized + " base=" + Paths.Base + " home=" + Paths.PetHome);
        }



        public bool StartAllOnShown
        {
            get { return startAllOnShown; }
            set { startAllOnShown = value; }
        }

        Button Btn(string text, int x, int y, int w, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 30);
            b.Click += onClick;
            return b;
        }

        void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            trayMenu.Opening += delegate { RebuildTrayMenu(); };
            tray = new NotifyIcon();
            tray.Icon = Util.AppIcon();
            tray.Text = "DSH 桌宠控制台";
            tray.ContextMenuStrip = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowFromTray(); };
            RebuildTrayMenu();
        }

        void RebuildTrayMenu()
        {
            if (trayMenu == null) return;
            trayMenu.Items.Clear();
            trayMenu.Items.Add("显示主界面", null, delegate { ShowFromTray(); });
            ToolStripMenuItem switchItem = new ToolStripMenuItem("切换形象");
            List<PetInfo> pets = null;
            try { pets = PackInstaller.ListPets(); } catch { }
            if (pets != null && pets.Count > 0)
            {
                for (int i = 0; i < pets.Count; i++)
                {
                    PetInfo pi = pets[i];
                    ToolStripMenuItem item = new ToolStripMenuItem(pi.Name);
                    item.Checked = pi.Display == "both" || pi.Display == "desktop";
                    item.Click += delegate { SwitchToFromTray(pi); };
                    switchItem.DropDownItems.Add(item);
                }
            }
            else
            {
                switchItem.Enabled = false;
            }
            trayMenu.Items.Add(switchItem);
            trayMenu.Items.Add("打开 AI 设置", null, delegate { OpenSettingsFromTray(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("让她说一句", null, delegate { DoSay(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("启动全部", null, delegate { StartAll(); });
            trayMenu.Items.Add("停止全部", null, delegate { StopAll(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出", null, delegate { Quit(); });
        }

        void SwitchToFromTray(PetInfo pi)
        {
            if (pi == null) return;
            Info("正在切换到「" + pi.Name + "」…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = pet.SwitchTo(pi.Id);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (err != null) Warn(err);
                        else Info("已切换到「" + pi.Name + "」");
                        RefreshPetList();
                    });
                }
                catch { }
            });
        }

        void OpenSettingsFromTray()
        {
            Util.Tr("托盘 AI 设置被点击");
            Info("正在打开 AI 设置…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = pet.OpenSettings();
                string err = pet.LastError;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (ok) Info("已打开 AI 设置窗口（第一次启动要等几秒）");
                        else Warn(err);
                    });
                }
                catch { }
            });
        }

        bool visibleMain = true;

        public void StartAllPublic() { StartAll(); }

        void StartAll()
        {
            manualStop = false;
            Info("正在启动桌宠…");
            bool autoWatch = chkAutoWatch.Checked;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = pet.Alive() || pet.Start();
                string err = pet.LastError;
                if (ok && autoWatch) { try { if (!watch.Alive()) watch.Start(); } catch { } }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (ok) Info("桌宠已启动");
                        else Warn(err);
                        RefreshState();
                    });
                }
                catch { }
            });
        }

        void StopAll()
        {
            manualStop = true;
            watch.Stop();
            pet.Stop();
            Info("已停止（保活暂停，点「启动桌宠」恢复）");
            RefreshState();
        }

        void OpenLogs()
        {
            try
            {
                string dir = Paths.LogDir;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
                Info("日志目录：" + dir);
            }
            catch (Exception ex) { Warn("打开失败：" + ex.Message); }
        }

        void RefreshState()
        {
            bool keepAlive = chkKeepAlive.Checked;
            bool autoWatch = chkAutoWatch.Checked;
            if (refreshBusy) return;
            refreshBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool pa = pet.Alive();
                    int pid = pet.Pid;
                    int port = pet.Port;
                    bool wa = watch.Alive();
                    int wpid = watch.Pid;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            if (pa) lblPet.Text = "● 桌宠：运行中（pid " + pid + "，端口 " + port + "）";
                            else lblPet.Text = "○ 桌宠：未运行";
                            lblPet.ForeColor = pa ? Color.MediumSeaGreen : Color.DimGray;
                            if (wa) lblWatch.Text = "● 观察者：运行中（pid " + wpid + "）—— 她知道你在用哪个软件";
                            else lblWatch.Text = "○ 观察者：未运行";
                            lblWatch.ForeColor = wa ? Color.MediumSeaGreen : Color.DimGray;
                        });
                    }
                    catch { }
                    if (keepAlive && !pa && !quitting && !manualStop) pet.Start();
                    if (autoWatch && keepAlive && pa && !wa && !quitting) watch.Start();
                }
                catch (Exception ex) { Util.Tr("刷新状态失败：" + ex.Message); }
                finally { refreshBusy = false; }
            });
        }

        // 刷新「切换形象」下拉框：列出所有宠物，默认选中当前显示在桌面的那只
        void RefreshPetList()
        {
            try
            {
                List<PetInfo> list = PackInstaller.ListPets();
                cboPet.Items.Clear();
                int sel = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    cboPet.Items.Add(list[i]);
                    if (list[i].Display == "both" || list[i].Display == "desktop") sel = i;
                }
                if (cboPet.Items.Count > 0) cboPet.SelectedIndex = sel;
            }
            catch (Exception ex) { Util.Tr("刷新形象列表失败：" + ex.Message); }
        }

        void SwitchSelectedPet()
        {
            PetInfo pi = cboPet.SelectedItem as PetInfo;
            if (pi == null) { Warn("还没有可切换的形象"); return; }
            Info("正在切换到「" + pi.Name + "」…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = pet.SwitchTo(pi.Id);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (err != null) Warn(err);
                        else Info("已切换到「" + pi.Name + "」");
                        RefreshPetList();
                    });
                }
                catch { }
            });
        }

        // 形象包导入：后台解压，界面不卡
        void ImportPack(string zip)
        {
            Info("正在导入形象包…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg = null;
                string err = null;
                string swErr = null;
                string switched = null;
                try
                {
                    msg = PackInstaller.Install(zip);
                    if (PackInstaller.LastInstalled.Count > 0)
                    {
                        switched = PackInstaller.LastInstalled[0];
                        swErr = pet.SwitchTo(switched);
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (err != null) Warn("导入失败：" + err);
                        else if (swErr != null) Info(msg + " 但切换失败：" + swErr);
                        else if (switched != null) Info(msg + " 已切换到新形象");
                        else Info(msg);
                        RefreshPetList();
                    });
                }
                catch { }
            });
        }

        void DoSay()
        {
            string t = txtSay.Text.Trim();
            if (t.Length == 0) t = "主人，我在呢。";
            string err = pet.Say(t);
            if (err == null) { Info("已让她说：" + t); if (t == "主人，我在呢。") txtSay.Text = ""; }
            else Warn(err);
        }

        void Info(string s)
        {
            lblMsg.ForeColor = Color.DimGray;
            lblMsg.Text = s;
        }

        void Warn(string s)
        {
            lblMsg.ForeColor = Color.Firebrick;
            lblMsg.Text = string.IsNullOrEmpty(s) ? "出错了" : s;
        }

        void ShowFromTray()
        {
            visibleMain = true;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void HideToTray(bool notify)
        {
            visibleMain = false;
            Hide();
            if (notify && tray != null)
                tray.ShowBalloonTip(2000, "DSH 桌宠", "还在后台跑着，双击托盘图标回来。", ToolTipIcon.Info);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                // 只有明确勾了「关闭时收到托盘」才藏起来，否则就是真退出
                if (chkHideOnClose.Checked)
                {
                    e.Cancel = true;
                    HideToTray(true);
                    return;
                }
                Quit();
                return;
            }
            base.OnFormClosing(e);
        }

        void Quit()
        {
            quitting = true;
            tick.Stop();
            // 关窗口就一起停掉，免得留下没人管的桌宠进程（此前关掉控制台后桌宠还在，再次启动就多一只）
            try { watch.Stop(); } catch { }
            try { pet.Stop(); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Application.Exit();
        }

        static Icon MakeIcon()
        {
            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.FillEllipse(new SolidBrush(Color.FromArgb(51, 102, 204)), 2, 2, 28, 28);
                g.FillEllipse(Brushes.White, 11, 11, 5, 5);
                g.FillEllipse(Brushes.White, 18, 11, 5, 5);
            }
            IntPtr h = bmp.GetHicon();
            return Icon.FromHandle(h);
        }

        // ── 开机自启（HKCU\...\Run）
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DshPetCenter";

        static string ExePath
        {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }

        internal static bool AutostartOn()
        {
            try { if (TaskExists()) return true; }
            catch { }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k != null && k.GetValue(RunName) != null) return true;
                }
            }
            catch { }
            try { return File.Exists(ShortcutPath); }
            catch { return false; }
        }

        internal static bool SetAutostartPublic(bool on, out string how) { return SetAutostart(on, out how); }

        internal static bool SetTaskPublic(bool on, out string how) { return SetTask(on, out how); }

        internal static void RemoveOldAutostartPublic() { RemoveOldAutostart(); }

        static bool TaskExists()
        {
            string text;
            int code = Util.RunCapture("schtasks.exe", "/query /tn \"" + Util.TaskName + "\"", out text);
            return code == 0;
        }

        // 用计划任务做自启：走 /xml，彻底避开 /tr 的引号地狱（需要管理员权限）
        static bool SetTask(bool on, out string how)
        {
            how = "";
            if (!on)
            {
                string delText;
                int delCode = Util.RunCapture("schtasks.exe", "/delete /tn \"" + Util.TaskName + "\" /f", out delText);
                if (delCode == 0) { how = "已删除计划任务"; return true; }
                if (delText.IndexOf("找不到", StringComparison.Ordinal) >= 0 ||
                    delText.IndexOf("cannot find", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    how = "计划任务本来就不存在";
                    return true;
                }
                how = "schtasks /delete 失败（exit " + delCode + "）：" + delText;
                return false;
            }

            string xmlPath = Path.Combine(Paths.Base, "pet-center", "task.xml");
            try
            {
                File.WriteAllText(xmlPath, BuildTaskXml(), new UnicodeEncoding(false, true));
            }
            catch (Exception ex)
            {
                how = "写任务 XML 失败：" + ex.Message;
                return false;
            }

            string text;
            int code = Util.RunCapture("schtasks.exe",
                "/create /tn \"" + Util.TaskName + "\" /xml \"" + xmlPath + "\" /f", out text);
            if (code == 0)
            {
                how = "计划任务「" + Util.TaskName + "」";
                return true;
            }
            how = "schtasks /create /xml 失败（exit " + code + "）：" + text;
            return false;
        }

        static string XmlEsc(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static string BuildTaskXml()
        {
            string user = Environment.UserDomainName + "\\" + Environment.UserName;
            string exe = XmlEsc(ExePath);
            string sb = "";
            sb += "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n";
            sb += "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n";
            sb += "  <RegistrationInfo><Description>DSH 桌宠桌面中心</Description></RegistrationInfo>\n";
            sb += "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + XmlEsc(user) + "</UserId></LogonTrigger></Triggers>\n";
            sb += "  <Principals><Principal id=\"Author\"><UserId>" + XmlEsc(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n";
            sb += "  <Settings>\n";
            sb += "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n";
            sb += "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n";
            sb += "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n";
            sb += "    <AllowHardTerminate>true</AllowHardTerminate>\n";
            sb += "    <StartWhenAvailable>false</StartWhenAvailable>\n";
            sb += "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n";
            sb += "    <AllowStartOnDemand>true</AllowStartOnDemand>\n";
            sb += "    <Enabled>true</Enabled>\n";
            sb += "    <Hidden>false</Hidden>\n";
            sb += "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\n";
            sb += "    <WakeToRun>false</WakeToRun>\n";
            sb += "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\n";
            sb += "    <Priority>7</Priority>\n";
            sb += "  </Settings>\n";
            sb += "  <Actions Context=\"Author\"><Exec><Command>" + exe + "</Command><Arguments>--start --tray</Arguments></Exec></Actions>\n";
            sb += "</Task>\n";
            return sb;
        }

        // 计划任务生效后，把旧的 Run 值和启动文件夹快捷方式清掉，避免启动两次
        static void RemoveOldAutostart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k != null && k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
            }
            catch { }
            try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { }
        }

        internal static string ShortcutPathPublic
        {
            get { return ShortcutPath; }
        }

        internal static string ShortcutPath
        {
            get
            {
                string overrideLnk = Environment.GetEnvironmentVariable("DSH_PET_AUTOSTART_LNK");
                if (!string.IsNullOrEmpty(overrideLnk)) return overrideLnk;
                string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                return Path.Combine(startup, "DSH 桌宠.lnk");
            }
        }

        // 返回 true 表示设置成功；how 说明实际用了哪种方式
        static bool SetAutostart(bool on, out string how)
        {
            how = "";
            if (on)
            {
                string cmd = "cmd.exe /c \"\"" + ExePath + "\" --start --tray\"";
                string regErr = "";
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        k.SetValue(RunName, cmd);
                    }
                    how = "注册表 Run 项";
                    return true;
                }
                catch (Exception ex) { regErr = ex.Message; }

                // 注册表被策略/完整性级别挡住时，退回到「启动」文件夹的快捷方式
                try
                {
                    CreateShortcut(ShortcutPath, "cmd.exe", "/c \"\"" + ExePath + "\" --start --tray\"", Path.GetDirectoryName(ExePath));
                    how = "启动文件夹快捷方式（注册表被拒：" + regErr + "）";
                    return true;
                }
                catch (Exception ex2)
                {
                    how = "注册表失败（" + regErr + "），启动文件夹也失败（" + ex2.GetBaseException().Message + "）";
                    return false;
                }
            }

            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k != null && k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
            }
            catch { }
            try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { }
            how = "已清除";
            return true;
        }

        static void CreateShortcut(string lnk, string target, string args, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("WScript.Shell 不可用");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod,
                null, shell, new object[] { lnk });
            Type scType = sc.GetType();
            scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
            scType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { args });
            scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { workDir });
            scType.InvokeMember("WindowStyle", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { 7 });
            scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
            scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "DSH 桌宠控制台" });
            scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
        }
    }

    static class Win32
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string cls, string title);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr h, int cmd);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr h);
    }

    static class Program
    {
        static Mutex singleInstance;

        [STAThread]
        static int Main(string[] args)
        {
            Util.Tr("enter args=" + string.Join(" ", args));
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            bool startFlag = Has(args, "--start");
            bool trayFlag = Has(args, "--tray");
            string statusFile = ArgOf(args, "--status");
            string sayText = ArgOf(args, "--say");
            string packPath = ArgOf(args, "--install-pack");
            if (packPath != null)
            {
                try
                {
                    Console.WriteLine(PackInstaller.Install(packPath));
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("导入失败：" + ex.Message);
                    return 1;
                }
            }

            if (Has(args, "--list-pets"))
            {
                List<PetInfo> pets = PackInstaller.ListPets();
                for (int i = 0; i < pets.Count; i++)
                    Console.WriteLine(pets[i].Id + "\t" + pets[i].Display + "\t" + pets[i].Name + "\t" + pets[i].Source);
                return 0;
            }
            string switchId = ArgOf(args, "--switch-pet");
            if (switchId != null)
            {
                PetEngine pet = new PetEngine();
                string err = pet.SwitchTo(switchId);
                Console.WriteLine(err == null ? "已切换到：" + switchId : err);
                return err == null ? 0 : 1;
            }

            // 自检模式：写一份状态 JSON 就退出，方便无界面验证
            if (statusFile != null)
            {
                PetEngine pet = new PetEngine();
                WatchEngine watch = new WatchEngine();
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"plugin\": ").Append(J(Paths.Plugin())).Append(",\n");
                sb.Append("  \"node\": ").Append(J(Paths.NodeExe())).Append(",\n");
                sb.Append("  \"electron\": ").Append(File.Exists(Paths.Electron).ToString().ToLower()).Append(",\n");
                sb.Append("  \"settingsMainJs\": ").Append(File.Exists(Paths.SettingsMainJs).ToString().ToLower()).Append(",\n");
                sb.Append("  \"watchScript\": ").Append(File.Exists(Paths.WatchScript).ToString().ToLower()).Append(",\n");
                sb.Append("  \"runtime\": ").Append(J(Paths.RuntimeJson())).Append(",\n");
                sb.Append("  \"petAlive\": ").Append(pet.Alive().ToString().ToLower()).Append(",\n");
                sb.Append("  \"petPid\": ").Append(pet.Pid).Append(",\n");
                sb.Append("  \"port\": ").Append(pet.Port).Append(",\n");
                sb.Append("  \"watchAlive\": ").Append(watch.Alive().ToString().ToLower()).Append(",\n");
                sb.Append("  \"watchPid\": ").Append(watch.Pid).Append(",\n");
                sb.Append("  \"autostart\": ").Append(MainFormAutostart().ToString().ToLower()).Append("\n");
                sb.Append("}\n");
                File.WriteAllText(statusFile, sb.ToString(), new UTF8Encoding(false));
                return 0;
            }

            if (sayText != null)
            {
                PetEngine pet = new PetEngine();
                string err = pet.Say(sayText);
                Console.WriteLine(err == null ? "已投递" : err);
                return err == null ? 0 : 1;
            }

            if (Has(args, "--stop"))
            {
                PetEngine pet = new PetEngine();
                WatchEngine watch = new WatchEngine();
                watch.Stop();
                pet.Stop();
                return 0;
            }

            if (Has(args, "--open-settings"))
            {
                PetEngine pet = new PetEngine();
                bool ok = pet.OpenSettings();
                if (!ok) Console.Error.WriteLine(pet.LastError);
                return ok ? 0 : 1;
            }

            string taskArg = ArgOf(args, "--task");
            if (taskArg != null)
            {
                bool taskOn = taskArg == "on";
                string taskHow;
                bool taskOk = MainForm.SetTaskPublic(taskOn, out taskHow);
                if (taskOk && taskOn) MainForm.RemoveOldAutostartPublic();
                Console.WriteLine("task=" + taskArg + " ok=" + taskOk + " how=" + taskHow);
                string taskRes = ArgOf(args, "--elevated-result");
                if (taskRes != null)
                {
                    try { File.WriteAllText(taskRes, (taskOk ? "OK" : "FAIL") + "\r\n" + taskHow + "\r\n", new UTF8Encoding(false)); }
                    catch { }
                }
                return taskOk ? 0 : 1;
            }

            string autostartArg = ArgOf(args, "--autostart");
            if (autostartArg != null)
            {
                bool on = string.Equals(autostartArg, "on", StringComparison.OrdinalIgnoreCase);
                string how;
                bool ok = MainForm.SetAutostartPublic(on, out how);
                Console.WriteLine((ok ? (on ? "已开启：" : "已关闭：") : "失败：") + how);
                Console.WriteLine("快捷方式=" + MainForm.ShortcutPathPublic);
                Console.WriteLine("快捷方式存在=" + File.Exists(MainForm.ShortcutPathPublic));
                string resFile = ArgOf(args, "--elevated-result");
                if (resFile != null)
                {
                    try
                    {
                        File.WriteAllText(resFile, (ok ? "OK" : "FAIL") + "\r\n" + how + "\r\n", new UTF8Encoding(false));
                    }
                    catch { }
                }
                return ok ? 0 : 1;
            }

            // 单实例：重复双击只把已有窗口叫到前面，不再多开一个（多开会各拉一只桌宠）
            bool createdNew;
            singleInstance = new Mutex(true, "Local\\DshPetCenterConsole", out createdNew);
            if (!createdNew)
            {
                Util.Tr("已有实例在跑，激活它的窗口");
                Util.ActivateExistingWindow();
                return 0;
            }
            KillOtherCenters();

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Util.Tr("UI 线程异常：" + e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Util.Tr("未处理异常：" + e.ExceptionObject); };
            Util.Tr("gui branch");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 不再做「单实例」限制：多开几次一定有一个窗口，不会把人赶去托盘找图标
            MainForm f = new MainForm(trayFlag);
            if (startFlag)
            {
                f.StartAllOnShown = true;
            }
            try
            {
                Application.Run(f);
            }
            catch (Exception ex)
            {
                Util.Tr("Application.Run 崩了：" + ex);
                MessageBox.Show("控制台出错：" + ex.Message + "\r\n详情见 pet-center\\trace.log", "DSH 桌宠",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Util.Tr("Application.Run 正常返回，程序退出");
            return 0;
        }

        // 杀掉别的控制台进程（比如占着 C 盘旧副本的那个）——一份程序只该有一个控制台
        static void KillOtherCenters()
        {
            int self = Process.GetCurrentProcess().Id;
            try
            {
                Process[] all = Process.GetProcessesByName("dsh-pet");
                for (int i = 0; i < all.Length; i++)
                {
                    try
                    {
                        if (all[i].Id == self) continue;
                        string path = "";
                        try { path = all[i].MainModule.FileName; } catch { }
                        all[i].Kill();
                        all[i].WaitForExit(2000);
                        Util.Tr("已结束另一个控制台 pid=" + all[i].Id + " " + path);
                    }
                    catch (Exception ex) { Util.Tr("结束其他控制台失败：" + ex.Message); }
                }
            }
            catch { }
        }

        static bool MainFormAutostart()
        {
            return MainForm.AutostartOn();
        }

        static bool Has(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string ArgOf(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        static string J(string s)
        {
            if (s == null) return "null";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
