using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ThunderControl
{
    [DataContract]
    internal sealed class GhAsset
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "browser_download_url")] public string DownloadUrl { get; set; }
        [DataMember(Name = "size")] public long Size { get; set; }
        [DataMember(Name = "digest")] public string Digest { get; set; }
    }

    [DataContract]
    internal sealed class GhRelease
    {
        [DataMember(Name = "tag_name")] public string TagName { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "html_url")] public string HtmlUrl { get; set; }
        [DataMember(Name = "body")] public string Body { get; set; }
        [DataMember(Name = "draft")] public bool Draft { get; set; }
        [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
        [DataMember(Name = "assets")] public List<GhAsset> Assets { get; set; }
    }

    public sealed class UpdateInfo
    {
        public Version CurrentVersion { get; set; }
        public Version LatestVersion { get; set; }
        public string TagName { get; set; }
        public string HtmlUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string SetupUrl { get; set; }
        public string SetupDigest { get; set; }
        public string PortableUrl { get; set; }
        public string PortableDigest { get; set; }
        public bool HasUpdate { get { return LatestVersion != null && CurrentVersion != null && LatestVersion > CurrentVersion; } }
    }

    public static class UpdateChecker
    {
        private const string LatestReleaseApi = "https://api.github.com/repos/anzx65/ThunderControl/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/anzx65/ThunderControl/releases";

        public static Version GetCurrentVersion()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null) return new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        public static string GetCurrentVersionString()
        {
            var v = GetCurrentVersion();
            return "v" + v.Major + "." + v.Minor + "." + v.Build;
        }

        private static Version ParseTagVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            string s = tag.Trim().TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            Version v;
            if (Version.TryParse(s, out v))
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            return null;
        }

        public static UpdateInfo CheckLatest(out string error)
        {
            error = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApi);
                req.Method = "GET";
                req.UserAgent = "ThunderControl-Updater/" + GetCurrentVersion().ToString(3);
                req.Accept = "application/vnd.github+json";
                req.Timeout = 7000;
                req.ReadWriteTimeout = 7000;

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                {
                    if (stream == null)
                    {
                        error = "响应为空";
                        return null;
                    }
                    var ser = new DataContractJsonSerializer(typeof(GhRelease));
                    var rel = ser.ReadObject(stream) as GhRelease;
                    if (rel == null || string.IsNullOrWhiteSpace(rel.TagName))
                    {
                        error = "未获取到有效发布信息";
                        return null;
                    }
                    var latest = ParseTagVersion(rel.TagName);
                    if (latest == null)
                    {
                        error = "无法解析版本号: " + rel.TagName;
                        return null;
                    }

                    var info = new UpdateInfo
                    {
                        CurrentVersion = GetCurrentVersion(),
                        LatestVersion = latest,
                        TagName = rel.TagName,
                        HtmlUrl = string.IsNullOrWhiteSpace(rel.HtmlUrl) ? ReleasesPageUrl : rel.HtmlUrl,
                        ReleaseNotes = rel.Body ?? ""
                    };

                    if (rel.Assets != null)
                    {
                        foreach (var a in rel.Assets)
                        {
                            if (a == null || string.IsNullOrWhiteSpace(a.Name)) continue;
                            if (string.Equals(a.Name, "ThunderControl_Setup.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                info.SetupUrl = a.DownloadUrl;
                                info.SetupDigest = a.Digest;
                            }
                            else if (string.Equals(a.Name, "ThunderControl_Portable.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                info.PortableUrl = a.DownloadUrl;
                                info.PortableDigest = a.Digest;
                            }
                        }
                    }
                    return info;
                }
            }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound)
                    error = "仓库尚未发布任何 Release";
                else
                    error = "网络请求失败: " + wex.Message;
                return null;
            }
            catch (Exception ex)
            {
                error = "检查更新异常: " + ex.Message;
                return null;
            }
        }

        public static void CheckAsync(Action<UpdateInfo, string> callback)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                var info = CheckLatest(out err);
                if (callback != null) callback(info, err);
            });
        }

        public static bool DownloadAndLaunchUpdate(UpdateInfo info, out string error)
        {
            error = null;
            try
            {
                bool isInstalled = false;
                string curExe = Assembly.GetExecutingAssembly().Location;
                try
                {
                    using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ThunderControl", false))
                    {
                        isInstalled = (key != null);
                    }
                }
                catch { }

                bool useSetup = isInstalled || string.IsNullOrWhiteSpace(info.PortableUrl);
                string url = useSetup ? (info.SetupUrl ?? info.PortableUrl) : (info.PortableUrl ?? info.SetupUrl);
                string digest = useSetup ? (info.SetupUrl != null ? info.SetupDigest : info.PortableDigest) : (info.PortableUrl != null ? info.PortableDigest : info.SetupDigest);

                if (string.IsNullOrWhiteSpace(url))
                {
                    SystemIntegration.OpenProcessSafe(info.HtmlUrl ?? ReleasesPageUrl);
                    return true;
                }

                string fileName = useSetup && info.SetupUrl != null ? "ThunderControl_Setup_" + info.TagName + ".exe" : "ThunderControl_Portable_" + info.TagName + ".exe";
                string tempPath = Path.Combine(Path.GetTempPath(), fileName);

                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "ThunderControl-Updater/" + GetCurrentVersion().ToString(3));
                    wc.DownloadFile(url, tempPath);
                }

                // Verify GitHub-provided SHA-256 digest when available
                if (!string.IsNullOrWhiteSpace(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    string expected = digest.Substring(7).Trim().ToUpperInvariant();
                    string actual = ComputeSha256(tempPath);
                    if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(tempPath); } catch { }
                        error = "安装包 SHA-256 校验失败，已中止更新。";
                        return false;
                    }
                }

                if (useSetup && info.SetupUrl != null)
                {
                    var psi = new ProcessStartInfo(tempPath) { UseShellExecute = true };
                    Process.Start(psi);
                }
                else
                {
                    // Safe portable self-replace after current process exits
                    string cmdArgs = string.Format(
                        "/C ping 127.0.0.1 -n 3 >nul & copy /Y \"{0}\" \"{1}\" >nul & start \"\" \"{1}\"",
                        tempPath, curExe);
                    var psi = new ProcessStartInfo("cmd.exe", cmdArgs)
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    Process.Start(psi);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "下载更新失败: " + ex.Message;
                return false;
            }
        }

        private static string ComputeSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }
    }

    public sealed class UpdateDialog : Window
    {
        public bool ShouldExitForUpdate { get; private set; }

        public UpdateDialog(UpdateInfo info)
        {
            Title = "发现新版本";
            Width = 480;
            Height = 360;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.BgBase;
            FontFamily = Theme.UiFont;
            Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), UiFactory.CreateDarkScrollBarStyle());

            var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            header.Children.Add(new TextBlock
            {
                Text = "发现新版本 " + info.TagName,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            });
            header.Children.Add(new TextBlock
            {
                Text = string.Format("当前版本 v{0}  →  最新版本 v{1}（来自 GitHub Releases）",
                    info.CurrentVersion.ToString(3), info.LatestVersion.ToString(3)),
                FontSize = 12,
                Foreground = Theme.Cyan,
                Margin = new Thickness(0, 5, 0, 12)
            });
            root.Children.Add(header);

            var statusText = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            footer.Children.Add(statusText);
            footer.Children.Add(btnRow);
            root.Children.Add(footer);

            var notesBox = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(info.ReleaseNotes) ? "点击「立即更新」下载并验证最新版本，或前往 GitHub 查看更新详情。" : info.ReleaseNotes,
                FontSize = 12,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(new Border
            {
                Background = Theme.BgInput,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Child = new ScrollViewer { Content = notesBox, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });

            bool busy = false;
            var laterBtn = UiFactory.MakeButton("稍后再说", Theme.TextSecondaryColor, () => { if (!busy) Close(); });
            var pageBtn = UiFactory.MakeButton("打开发布页", Theme.BlueColor, () =>
            {
                SystemIntegration.OpenProcessSafe(info.HtmlUrl ?? UpdateChecker.ReleasesPageUrl);
            });
            pageBtn.Margin = new Thickness(8, 0, 0, 0);

            Border updateBtn = null;
            updateBtn = UiFactory.MakeButton("立即更新", Theme.CyanColor, () =>
            {
                if (busy) return;
                busy = true;
                ((TextBlock)updateBtn.Child).Text = "下载校验中...";
                statusText.Text = "正在从 GitHub 下载并校验 SHA-256，请稍候...";
                statusText.Foreground = Theme.Cyan;

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err;
                    bool ok = UpdateChecker.DownloadAndLaunchUpdate(info, out err);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (ok)
                        {
                            ShouldExitForUpdate = true;
                            Close();
                        }
                        else
                        {
                            busy = false;
                            ((TextBlock)updateBtn.Child).Text = "立即更新";
                            statusText.Text = err ?? "更新失败，可点击「打开发布页」手动下载。";
                            statusText.Foreground = Theme.Amber;
                        }
                    }));
                });
            }, true);
            updateBtn.Margin = new Thickness(8, 0, 0, 0);

            btnRow.Children.Add(laterBtn);
            btnRow.Children.Add(pageBtn);
            btnRow.Children.Add(updateBtn);

            Content = root;
        }
    }
}
