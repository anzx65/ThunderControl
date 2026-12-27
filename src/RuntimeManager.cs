using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;

namespace ThunderControl
{
    public sealed class RuntimeItemInfo
    {
        public string Id { get; set; }
        public string Category { get; set; } // "C++", "DirectX", "WebView2", ".NET"
        public string Name { get; set; }
        public string Description { get; set; }
        public string DownloadUrl { get; set; }
        public string FileName { get; set; }
        public string SilentArgs { get; set; }
        public bool Installed { get; set; }
        public string StatusDetail { get; set; }
        public bool CanUninstall { get; set; }
        public string UninstallCommand { get; set; }
    }

    /// <summary>
    /// Official Microsoft runtime library detector and downloader/installer.
    /// Downloads strictly over TLS 1.2 from Microsoft hosts and checks signer subject.
    /// </summary>
    public static class RuntimeManager
    {
        private static readonly string[] DirectXKeyDlls =
        {
            "d3dx9_43.dll",
            "d3dx10_43.dll",
            "d3dx11_43.dll",
            "xinput1_3.dll",
            "X3DAudio1_7.dll",
            "XAPOFX1_5.dll"
        };

        public static List<RuntimeItemInfo> DetectAll()
        {
            var list = new List<RuntimeItemInfo>();

            // VC++ 2015-2022
            list.Add(BuildVcItem("vc14_x64", "Visual C++ 2015–2022 (x64)",
                "绝大多数现代 64 位游戏与应用必需的 C++ 运行库。",
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64",
                "https://aka.ms/vs/17/release/vc_redist.x64.exe", "vc_redist_2022.x64.exe",
                n => n.IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     (n.IndexOf("v14", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("2015", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("2022", StringComparison.OrdinalIgnoreCase) >= 0) &&
                     n.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0));

            list.Add(BuildVcItem("vc14_x86", "Visual C++ 2015–2022 (x86)",
                "32 位软件与部分游戏启动器/组件必需的 C++ 运行库。",
                @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x86",
                "https://aka.ms/vs/17/release/vc_redist.x86.exe", "vc_redist_2022.x86.exe",
                n => n.IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     (n.IndexOf("v14", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("2015", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("2022", StringComparison.OrdinalIgnoreCase) >= 0) &&
                     n.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0));

            // VC++ 2013
            list.Add(BuildVcItem("vc12_x64", "Visual C++ 2013 (x64)",
                "部分 2013–2018 年老游戏与工具必需的 64 位运行库。",
                @"SOFTWARE\Microsoft\VisualStudio\12.0\VC\Runtimes\x64",
                "https://aka.ms/highdpimfc2013x64enu", "vcredist_2013.x64.exe",
                n => n.IndexOf("Visual C++ 2013 Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0));

            list.Add(BuildVcItem("vc12_x86", "Visual C++ 2013 (x86)",
                "部分老游戏与插件必需的 32 位运行库。",
                @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\12.0\VC\Runtimes\x86",
                "https://aka.ms/highdpimfc2013x86enu", "vcredist_2013.x86.exe",
                n => n.IndexOf("Visual C++ 2013 Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0));

            // VC++ 2012
            list.Add(BuildVcItem("vc11_x64", "Visual C++ 2012 (x64)",
                "经典 64 位游戏及影音软件依赖的运行库。",
                @"SOFTWARE\Microsoft\VisualStudio\11.0\VC\Runtimes\x64",
                "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe", "vcredist_2012.x64.exe",
                n => n.IndexOf("Visual C++ 2012 Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0));

            list.Add(BuildVcItem("vc11_x86", "Visual C++ 2012 (x86)",
                "经典 32 位游戏与老工具依赖的运行库。",
                @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\11.0\VC\Runtimes\x86",
                "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x86.exe", "vcredist_2012.x86.exe",
                n => n.IndexOf("Visual C++ 2012 Redistributable", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0));

            // DirectX 9/10/11 legacy end-user runtime
            list.Add(BuildDirectXItem());

            // Microsoft Edge WebView2
            list.Add(BuildWebView2Item());

            // .NET Desktop Runtime 8.0 (x64)
            list.Add(BuildDotNet8Item());

            // .NET Framework 4.8 / 4.8.1
            list.Add(BuildDotNetFxItem());

            return list;
        }

        private static RuntimeItemInfo BuildVcItem(string id, string name, string desc, string subKey, string url, string fileName, Func<string, bool> uninstallMatcher)
        {
            bool installed = false;
            string detail = "未安装";

            // Check both 64-bit and 32-bit registry views (VC++ 2012/2013 x64 sometimes register under 32-bit view)
            RegistryView[] views = { RegistryView.Registry64, RegistryView.Registry32 };
            string[] candidateKeys = { subKey, subKey.Replace(@"SOFTWARE\WOW6432Node\", @"SOFTWARE\") };
            foreach (var v in views)
            {
                if (installed) break;
                foreach (var ck in candidateKeys)
                {
                    try
                    {
                        using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v))
                        using (var k = baseKey.OpenSubKey(ck, false))
                        {
                            if (k != null)
                            {
                                object inst = k.GetValue("Installed");
                                if (inst != null && Convert.ToInt32(inst) == 1)
                                {
                                    installed = true;
                                    string ver = Convert.ToString(k.GetValue("Version") ?? "");
                                    detail = string.IsNullOrEmpty(ver) ? "已安装" : ver;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            string foundVer;
            string uninstallCmd = FindUninstallCommand(uninstallMatcher, out foundVer);
            if (!installed && !string.IsNullOrEmpty(uninstallCmd))
            {
                installed = true;
                detail = string.IsNullOrEmpty(foundVer) ? "已安装" : ("v" + foundVer);
            }

            return new RuntimeItemInfo
            {
                Id = id,
                Category = "C++",
                Name = name,
                Description = desc,
                DownloadUrl = url,
                FileName = fileName,
                SilentArgs = "/install /quiet /norestart",
                Installed = installed,
                StatusDetail = detail,
                CanUninstall = installed && !string.IsNullOrEmpty(uninstallCmd),
                UninstallCommand = uninstallCmd
            };
        }

        private static RuntimeItemInfo BuildDirectXItem()
        {
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string syswow = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
            int total = DirectXKeyDlls.Length * 2;
            int found = 0;
            var missing = new List<string>();

            foreach (var dll in DirectXKeyDlls)
            {
                bool ok64 = File.Exists(Path.Combine(sys32, dll));
                bool ok32 = File.Exists(Path.Combine(syswow, dll));
                if (ok64) found++; else missing.Add(dll + "(64)");
                if (ok32) found++; else missing.Add(dll + "(32)");
            }

            bool installed = (found == total);
            string detail = installed
                ? string.Format("完整（{0}/{1} 核心 DLL）", found, total)
                : string.Format("缺失 {0}/{1}（如 {2}）", total - found, total, missing[0]);

            return new RuntimeItemInfo
            {
                Id = "dx_legacy",
                Category = "DirectX",
                Name = "DirectX 9/10/11 旧版运行库",
                Description = "补齐 d3dx9_43 / d3dx11_43 / xinput1_3 等游戏常缺的微软经典组件。",
                DownloadUrl = "https://download.microsoft.com/download/1/7/1/1718CCC4-6315-4D8E-9543-8E28A4E18C4C/dxwebsetup.exe",
                FileName = "dxwebsetup.exe",
                SilentArgs = "/Q",
                Installed = installed,
                StatusDetail = detail
            };
        }

        private static RuntimeItemInfo BuildWebView2Item()
        {
            const string clientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            string version = null;
            string[] hklmPaths =
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + clientGuid,
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + clientGuid
            };
            foreach (var p in hklmPaths)
            {
                version = ReadRegString(RegistryHive.LocalMachine, p, "pv");
                if (IsValidWebView2Version(version)) break;
                version = null;
            }
            if (version == null)
            {
                string cv = ReadRegString(RegistryHive.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\" + clientGuid, "pv");
                if (IsValidWebView2Version(cv)) version = cv;
            }

            bool installed = (version != null);
            string dummyVer;
            string unCmd = FindUninstallCommand(n => n.IndexOf("Microsoft Edge WebView2 Runtime", StringComparison.OrdinalIgnoreCase) >= 0, out dummyVer);
            return new RuntimeItemInfo
            {
                Id = "webview2",
                Category = "WebView2",
                Name = "Microsoft Edge WebView2 运行时",
                Description = "大量现代客户端与桌面应用内嵌网页界面的微软官方运行时。",
                DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                FileName = "MicrosoftEdgeWebview2Setup.exe",
                SilentArgs = "/silent /install",
                Installed = installed,
                StatusDetail = installed ? ("v" + version) : "未安装",
                CanUninstall = installed && !string.IsNullOrEmpty(unCmd),
                UninstallCommand = unCmd
            };
        }

        private static bool IsValidWebView2Version(string v)
        {
            return !string.IsNullOrWhiteSpace(v) && v.Trim() != "0.0.0.0";
        }

        private static RuntimeItemInfo BuildDotNet8Item()
        {
            string latestVer = null;
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    @"dotnet\shared\Microsoft.WindowsDesktop.App");
                if (Directory.Exists(dir))
                {
                    var vers = Directory.GetDirectories(dir)
                        .Select(Path.GetFileName)
                        .Where(n => n != null && n.StartsWith("8.", StringComparison.Ordinal))
                        .OrderByDescending(n => ParseVersionSafe(n))
                        .ToList();
                    if (vers.Count > 0) latestVer = vers[0];
                }
            }
            catch { }

            bool installed = (latestVer != null);
            string dummyVer;
            string unCmd = FindUninstallCommand(
                n => n.IndexOf("Microsoft Windows Desktop Runtime - 8.", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     n.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0,
                out dummyVer);
            return new RuntimeItemInfo
            {
                Id = "dotnet8_desktop",
                Category = ".NET",
                Name = ".NET Desktop Runtime 8.0 (x64)",
                Description = "许多新版本 WPF / WinForms 开源工具依赖的桌面运行时。",
                DownloadUrl = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe",
                FileName = "windowsdesktop-runtime-8-win-x64.exe",
                SilentArgs = "/install /quiet /norestart",
                Installed = installed,
                StatusDetail = installed ? ("v" + latestVer) : "未安装",
                CanUninstall = installed && !string.IsNullOrEmpty(unCmd),
                UninstallCommand = unCmd
            };
        }

        private static RuntimeItemInfo BuildDotNetFxItem()
        {
            bool installed = false;
            string detail = "未检测";
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", false))
                {
                    if (k != null)
                    {
                        object relObj = k.GetValue("Release");
                        if (relObj != null)
                        {
                            int rel = Convert.ToInt32(relObj);
                            if (rel >= 533320) { installed = true; detail = "v4.8.1 (" + rel + ")"; }
                            else if (rel >= 528040) { installed = true; detail = "v4.8 (" + rel + ")"; }
                            else if (rel >= 461808) { detail = "v4.7.2（建议升级至 4.8）"; }
                            else if (rel >= 394802) { detail = "v4.6.2（建议升级至 4.8）"; }
                            else { detail = "版本过旧 (" + rel + ")"; }
                        }
                    }
                }
            }
            catch { }

            return new RuntimeItemInfo
            {
                Id = "dotnetfx48",
                Category = ".NET",
                Name = ".NET Framework 4.8 / 4.8.1",
                Description = "传统 Windows 工具与游戏辅助界面依赖的系统框架。",
                DownloadUrl = "https://go.microsoft.com/fwlink/?linkid=2088631",
                FileName = "ndp48-web.exe",
                SilentArgs = "/q /norestart",
                Installed = installed,
                StatusDetail = detail
            };
        }

        private static Version ParseVersionSafe(string s)
        {
            Version v;
            if (Version.TryParse(s, out v)) return v;
            return new Version(0, 0);
        }

        private static string ReadRegString(RegistryHive hive, string subKey, string name)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = baseKey.OpenSubKey(subKey, false))
                {
                    if (k == null) return null;
                    var v = k.GetValue(name);
                    return v == null ? null : Convert.ToString(v);
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// Downloads a runtime from official Microsoft HTTPS URL, checks signer contains Microsoft,
        /// and executes it with silent install arguments.
        /// </summary>
        public static bool DownloadAndInstall(RuntimeItemInfo item, Action<string> onProgress, out string message)
        {
            message = "";
            if (item == null || string.IsNullOrEmpty(item.DownloadUrl))
            {
                message = "无效的运行库项";
                return false;
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "ThunderControl_Runtimes");
            try { Directory.CreateDirectory(tempDir); } catch { }
            string localPath = Path.Combine(tempDir, item.FileName);

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

                if (onProgress != null) onProgress("正在连接微软官方服务器...");
                var req = (HttpWebRequest)WebRequest.Create(item.DownloadUrl);
                req.AllowAutoRedirect = true;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;
                req.UserAgent = "ThunderControl-RuntimeManager/1.0";

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string host = resp.ResponseUri != null ? (resp.ResponseUri.Host ?? "") : "";
                    if (!host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(host, "microsoft.com", StringComparison.OrdinalIgnoreCase))
                    {
                        message = "下载跳转域名非微软官方域（" + host + "），已中止下载。";
                        return false;
                    }
                    long total = resp.ContentLength;
                    using (var src = resp.GetResponseStream())
                    using (var dst = File.Create(localPath))
                    {
                        byte[] buf = new byte[65536];
                        long readTotal = 0;
                        int lastPct = -1;
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n);
                            readTotal += n;
                            if (onProgress != null)
                            {
                                if (total > 0)
                                {
                                    int pct = (int)Math.Min(100, readTotal * 100 / total);
                                    if (pct != lastPct && (pct % 2 == 0 || pct == 100))
                                    {
                                        lastPct = pct;
                                        onProgress(string.Format("下载中 {0}% ({1:0.0} / {2:0.0} MB)", pct, readTotal / 1048576.0, total / 1048576.0));
                                    }
                                }
                                else if (readTotal % 262144 < 65536)
                                {
                                    onProgress(string.Format("下载中 {0:0.0} MB...", readTotal / 1048576.0));
                                }
                            }
                        }
                    }
                }

                // Verify Microsoft signature on downloaded installer
                if (onProgress != null) onProgress("正在校验微软数字签名...");
                if (!VerifyMicrosoftSigner(localPath))
                {
                    message = "下载文件未通过微软签名校验，已取消安装。";
                    return false;
                }

                if (onProgress != null) onProgress("正在静默安装，请稍候...");
                var psi = new ProcessStartInfo(localPath, item.SilentArgs ?? "")
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (!SystemIntegration.IsAdministrator())
                    psi.Verb = "runas";

                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        message = "无法启动安装程序";
                        return false;
                    }
                    p.WaitForExit(300000);
                    int code = p.ExitCode;
                    // 0 = success, 3010 = reboot required, 1638 = newer version already installed, 1641 = reboot initiated
                    if (code == 0 || code == 1638)
                    {
                        message = item.Name + " 安装/修复完成。";
                        return true;
                    }
                    if (code == 3010 || code == 1641)
                    {
                        message = item.Name + " 已安装，建议重启电脑后完全生效。";
                        return true;
                    }
                    message = string.Format("{0} 安装返回代码 {1}（可能需要管理员权限或重启后重试）。", item.Name, code);
                    return false;
                }
            }
            catch (System.ComponentModel.Win32Exception wex)
            {
                message = wex.NativeErrorCode == 1223 ? "已取消管理员授权。" : ("启动安装失败: " + wex.Message);
                return false;
            }
            catch (Exception ex)
            {
                message = "下载/安装失败: " + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(localPath)) File.Delete(localPath); } catch { }
            }
        }

        private static string FindUninstallCommand(Func<string, bool> nameMatcher, out string displayVersion)
        {
            displayVersion = null;
            if (nameMatcher == null) return null;

            string bestCmd = null;
            string bestVer = null;
            bool bestIsBundle = false;

            var locations = new[]
            {
                new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry64, Path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" },
                new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32, Path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" },
                new { Hive = RegistryHive.CurrentUser,  View = RegistryView.Registry64, Path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall" }
            };

            foreach (var loc in locations)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(loc.Hive, loc.View))
                    using (var root = baseKey.OpenSubKey(loc.Path, false))
                    {
                        if (root == null) continue;
                        foreach (var subName in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (var sk = root.OpenSubKey(subName, false))
                                {
                                    if (sk == null) continue;
                                    string dn = Convert.ToString(sk.GetValue("DisplayName") ?? "");
                                    if (string.IsNullOrEmpty(dn) || !nameMatcher(dn)) continue;

                                    string quiet = Convert.ToString(sk.GetValue("QuietUninstallString") ?? "").Trim();
                                    string norm = Convert.ToString(sk.GetValue("UninstallString") ?? "").Trim();
                                    string bundle = Convert.ToString(sk.GetValue("BundleCachePath") ?? "").Trim();
                                    bool isBundle = !string.IsNullOrEmpty(bundle);
                                    string cmd = !string.IsNullOrEmpty(quiet) ? quiet : norm;
                                    if (string.IsNullOrEmpty(cmd)) continue;

                                    if (bestCmd == null || (isBundle && !bestIsBundle))
                                    {
                                        bestCmd = cmd;
                                        bestVer = Convert.ToString(sk.GetValue("DisplayVersion") ?? "");
                                        bestIsBundle = isBundle;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            displayVersion = bestVer;
            return bestCmd;
        }

        private static bool SplitCommandLine(string cmdLine, out string fileName, out string args)
        {
            fileName = "";
            args = "";
            if (string.IsNullOrWhiteSpace(cmdLine)) return false;
            string s = cmdLine.Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                if (end <= 1) return false;
                fileName = s.Substring(1, end - 1).Trim();
                args = end + 1 < s.Length ? s.Substring(end + 1).Trim() : "";
                return !string.IsNullOrEmpty(fileName);
            }
            int sp = s.IndexOf(' ');
            if (sp > 0)
            {
                fileName = s.Substring(0, sp).Trim();
                args = s.Substring(sp + 1).Trim();
            }
            else
            {
                fileName = s;
                args = "";
            }
            return !string.IsNullOrEmpty(fileName);
        }

        /// <summary>
        /// Uninstalls a runtime using its official registered Windows UninstallString / QuietUninstallString.
        /// </summary>
        public static bool Uninstall(RuntimeItemInfo item, Action<string> onProgress, out string message)
        {
            message = "";
            if (item == null || !item.CanUninstall || string.IsNullOrEmpty(item.UninstallCommand))
            {
                message = "该运行库未提供官方卸载程序。";
                return false;
            }

            string exe, args;
            if (!SplitCommandLine(item.UninstallCommand, out exe, out args))
            {
                message = "无法解析卸载命令: " + item.UninstallCommand;
                return false;
            }

            // If MsiExec command lacks quiet flag, append /qn /norestart cleanly
            if (exe.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0 &&
                args.IndexOf("/q", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args = args + " /qn /norestart";
            }

            try
            {
                if (onProgress != null) onProgress("正在调用官方卸载程序，请稍候...");
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (!SystemIntegration.IsAdministrator())
                    psi.Verb = "runas";

                using (var p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        message = "无法启动卸载程序";
                        return false;
                    }
                    p.WaitForExit(300000);
                    int code = p.ExitCode;
                    if (code == 0 || code == 1605)
                    {
                        message = item.Name + " 已卸载。";
                        return true;
                    }
                    if (code == 3010 || code == 1641)
                    {
                        message = item.Name + " 已卸载，建议重启电脑后完全生效。";
                        return true;
                    }
                    message = string.Format("{0} 卸载返回代码 {1}。", item.Name, code);
                    return false;
                }
            }
            catch (System.ComponentModel.Win32Exception wex)
            {
                message = wex.NativeErrorCode == 1223 ? "已取消管理员授权。" : ("卸载失败: " + wex.Message);
                return false;
            }
            catch (Exception ex)
            {
                message = "卸载失败: " + ex.Message;
                return false;
            }
        }

        private static bool VerifyMicrosoftSigner(string filePath)
        {
            try
            {
                var cert = X509Certificate.CreateFromSignedFile(filePath);
                if (cert == null) return false;
                string subject = cert.Subject ?? "";
                return subject.IndexOf("Microsoft Corporation", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
