using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NetGuard.Models;

namespace NetGuard.Services;

/// <summary>
/// 应用扫描服务: 从注册表、运行中进程获取应用列表
/// 核心原则: 一个应用只显示一条,辅助进程(helper)不单独展示
/// </summary>
public class AppScannerService
{
    // 关键系统进程,不允许断网(防呆)
    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "svchost", "csrss", "winlogon", "lsass", "services",
        "smss", "wininit", "dwm", "taskhostw", "RuntimeBroker",
        "System", "Idle", "Registry", "spoolsv", "SearchIndexer",
        "fontdrvhost", "sihost", "ctfmon", "conhost", "dllhost",
        "SecurityHealthSystray", "SecurityHealthService", "SearchHost",
        "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost",
        "WidgetService", "PhoneExperienceHost", "ApplicationFrameHost",
        "UserOOBEBroker", "Taskmgr", "netsh", "MpCmdRun",
        "MsMpEng", "NisSrv", "SecurityHealthSystray"
    };

    /// <summary>
    /// 辅助/子进程关键词,这些进程不作为独立应用展示
    /// 它们会被归入同目录的主程序
    /// </summary>
    private static readonly HashSet<string> HelperProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad_handler", "crashpad", "crashreporter",
        "update", "updater", "setup", "uninstall", "unins000",
        "helper", "helpers", "elevation", "launcher",
        "wechatappex", "wechatbrowser", "wechatappexhost",
        "ceflib", "cefsimple", "ceftest",
        "reporter", "sender", "agent", "daemon",
        "tray", "notify", "notification",
        "svc", "service", "servicehost",
        "ffmpeg", "mpv", "player",
        "minidump", "dumpsystray",
        "autoupdate", "autoupdater",
        "bugreport", "feedback",
        "renderer", "gpu", "utility",
        "xwechatapplat", "xwechat",
        "radiumwmpf"
    };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIcon(IntPtr hInst, string lpszExeFileName, int nIconIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>
    /// 判断一个进程是否是辅助进程(不应作为独立应用展示)
    /// </summary>
    private bool IsHelperProcess(string processName, string exePath)
    {
        // 1. 精确匹配辅助进程名列表
        if (HelperProcessNames.Contains(processName))
            return true;

        var lowerName = processName.ToLower();

        // 2. 包含 helper/crashpad/update 等关键词
        if (lowerName.Contains("crashpad") ||
            lowerName.Contains("crashreport") ||
            lowerName.Contains("helper") ||
            lowerName.Contains("updater") ||
            lowerName.Contains("_update") ||
            lowerName.Contains("bugreport") ||
            lowerName.Contains("reporter"))
            return true;

        // 3. 路径在子目录中,且名称不像是主程序
        // 例如 ...\AppData\Roaming\Tencent\xwechat\...\WeChatAppEx.exe
        var lowerPath = exePath.ToLower();
        if (lowerPath.Contains(@"\appdata\roaming\tencent\xwechat") ||
            lowerPath.Contains(@"\appdata\local\"))
        {
            // 在 AppData 下的通常是子进程
            if (lowerName.Contains("appex") ||
                lowerName.Contains("browser") ||
                lowerName.Contains("runtime"))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 扫描已安装的程序(从注册表读取)
    /// </summary>
    public List<AppItem> ScanInstalledApps()
    {
        var items = new List<AppItem>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var registryKeys = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        foreach (var regPath in registryKeys)
        {
            using var key = Registry.LocalMachine.OpenSubKey(regPath);
            if (key == null) continue;

            foreach (var subKeyName in key.GetSubKeyNames())
            {
                using var subKey = key.OpenSubKey(subKeyName);
                if (subKey == null) continue;

                var name = subKey.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;

                var exePath = FindExePath(subKey);
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                    continue;

                if (seenPaths.Contains(exePath))
                    continue;
                seenPaths.Add(exePath);

                // 过滤系统更新补丁
                if (name.StartsWith("KB") || name.Contains("Update for"))
                    continue;

                items.Add(new AppItem
                {
                    Name = name,
                    ExePath = exePath,
                    Source = AppSource.Installed,
                    Icon = ExtractIconFromExe(exePath)
                });
            }
        }

        // 也扫描当前用户的卸载记录
        using var userKey = Registry.CurrentUser.OpenSubKey(registryKeys[0]);
        if (userKey != null)
        {
            foreach (var subKeyName in userKey.GetSubKeyNames())
            {
                using var subKey = userKey.OpenSubKey(subKeyName);
                if (subKey == null) continue;

                var name = subKey.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;

                var exePath = FindExePath(subKey);
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                    continue;

                if (seenPaths.Contains(exePath))
                    continue;
                seenPaths.Add(exePath);

                items.Add(new AppItem
                {
                    Name = name,
                    ExePath = exePath,
                    Source = AppSource.Installed,
                    Icon = ExtractIconFromExe(exePath)
                });
            }
        }

        return items;
    }

    /// <summary>
    /// 扫描正在运行的进程
    /// 改进: 过滤辅助进程,只展示主程序
    /// </summary>
    public List<AppItem> ScanRunningProcesses()
    {
        var items = new List<AppItem>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (ProtectedProcesses.Contains(process.ProcessName))
                    continue;

                var exePath = GetProcessMainModulePath(process);
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                    continue;

                if (seenPaths.Contains(exePath))
                    continue;
                seenPaths.Add(exePath);

                // 跳过系统目录
                var lower = exePath.ToLower();
                if (lower.StartsWith(@"c:\windows\system32\") ||
                    lower.StartsWith(@"c:\windows\syswow64\") ||
                    lower.StartsWith(@"c:\windows\systemapps\"))
                    continue;

                // 跳过辅助进程(不作为独立应用展示)
                if (IsHelperProcess(process.ProcessName, exePath))
                    continue;

                items.Add(new AppItem
                {
                    Name = process.ProcessName,
                    ExePath = exePath,
                    Source = AppSource.Running,
                    Icon = ExtractIconFromExe(exePath)
                });
            }
            catch
            {
            }
        }

        return items;
    }

    /// <summary>
    /// 手动添加一个 exe
    /// </summary>
    public AppItem CreateManualApp(string exePath)
    {
        if (!File.Exists(exePath))
            throw new FileNotFoundException("文件不存在", exePath);

        var name = Path.GetFileNameWithoutExtension(exePath);
        return new AppItem
        {
            Name = name,
            ExePath = exePath,
            Source = AppSource.Manual,
            Icon = ExtractIconFromExe(exePath)
        };
    }

    /// <summary>
    /// 合并多个来源的应用列表,去重
    /// </summary>
    public List<AppItem> MergeApps(List<AppItem> installed, List<AppItem> running, List<AppItem> manual)
    {
        var merged = new List<AppItem>();
        var byPath = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in manual)
        {
            if (!byPath.ContainsKey(item.ExePath))
            {
                byPath[item.ExePath] = item;
                merged.Add(item);
            }
        }

        foreach (var item in installed)
        {
            if (!byPath.ContainsKey(item.ExePath))
            {
                byPath[item.ExePath] = item;
                merged.Add(item);
            }
            else
            {
                var existing = byPath[item.ExePath];
                if (existing.Source == AppSource.Running)
                {
                    existing.Name = item.Name;
                    existing.Source = AppSource.Installed;
                    if (item.Icon != null)
                        existing.Icon = item.Icon;
                }
            }
        }

        foreach (var item in running)
        {
            if (!byPath.ContainsKey(item.ExePath))
            {
                byPath[item.ExePath] = item;
                merged.Add(item);
            }
        }

        return merged;
    }

    /// <summary>
    /// 查找某个应用的所有相关 exe 路径(用于多进程应用断网)
    ///
    /// 策略(按优先级):
    /// 1. 主 exe 本身
    /// 2. 同目录或子目录下正在运行的进程(排除系统进程)
    /// 3. 路径包含同一厂商关键词的运行中进程(如 Tencent\xwechat 下的 WeChatAppEx)
    /// </summary>
    public List<string> FindRelatedExePaths(string mainExePath)
    {
        return FindRelatedExePathsBatch(new List<string> { mainExePath })[mainExePath];
    }

    /// <summary>
    /// 批量查找多个应用的所有相关 exe 路径
    /// 进程列表只遍历一次,所有应用共享,避免 O(N×M) 重复遍历
    /// </summary>
    public Dictionary<string, List<string>> FindRelatedExePathsBatch(List<string> mainExePaths)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        // 1. 进程列表只取一次
        var runningExes = new List<(string path, string name)>();
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var exePath = process.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                        runningExes.Add((exePath, process.ProcessName));
                }
                catch { }
            }
        }
        catch { }

        // 2. 为每个应用查找关联进程
        foreach (var mainExePath in mainExePaths)
        {
            var paths = new List<string> { mainExePath };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mainExePath };

            var mainDir = Path.GetDirectoryName(mainExePath) ?? "";
            var mainName = Path.GetFileNameWithoutExtension(mainExePath);

            // 策略1: 同安装目录(含子目录)下正在运行的进程
            if (!string.IsNullOrEmpty(mainDir))
            {
                foreach (var (exePath, name) in runningExes)
                {
                    if (seen.Contains(exePath))
                        continue;

                    if (exePath.StartsWith(mainDir, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!ProtectedProcesses.Contains(name))
                        {
                            paths.Add(exePath);
                            seen.Add(exePath);
                        }
                    }
                }
            }

            // 策略2: 厂商关键词关联(微信的 WeChatAppEx 在 AppData 下)
            var vendorKeywords = GetVendorKeywords(mainExePath, mainName);
            if (vendorKeywords.Count > 0)
            {
                foreach (var (exePath, name) in runningExes)
                {
                    if (seen.Contains(exePath))
                        continue;
                    if (ProtectedProcesses.Contains(name))
                        continue;

                    var lowerPath = exePath.ToLower();
                    bool allMatch = true;
                    foreach (var kw in vendorKeywords)
                    {
                        if (!lowerPath.Contains(kw))
                        {
                            allMatch = false;
                            break;
                        }
                    }

                    if (allMatch)
                    {
                        paths.Add(exePath);
                        seen.Add(exePath);
                    }
                }
            }

            result[mainExePath] = paths;
        }

        return result;
    }

    /// <summary>
    /// 根据主 exe 路径和名称,推断厂商+产品关键词
    /// 用于查找散落在 AppData 等非安装目录下的关联进程
    /// </summary>
    private List<string> GetVendorKeywords(string exePath, string exeName)
    {
        var lowerPath = exePath.ToLower();
        var lowerName = exeName.ToLower();

        // 微信/WeChat/Weixin
        if (lowerPath.Contains("weixin") || lowerPath.Contains("wechat") ||
            lowerName.Contains("weixin") || lowerName.Contains("wechat"))
        {
            return new List<string> { "tencent", "wechat" };
        }

        // QQ
        if (lowerName == "qq" || lowerPath.Contains(@"\tencent\qq"))
        {
            return new List<string> { "tencent", "qq" };
        }

        // 钉钉
        if (lowerName.Contains("dingtalk") || lowerPath.Contains("dingtalk"))
        {
            return new List<string> { "dingtalk" };
        }

        // 默认: 不做厂商关联,只靠同目录
        return new List<string>();
    }

    /// <summary>
    /// 从注册表子键中查找 exe 路径
    /// </summary>
    private string FindExePath(RegistryKey subKey)
    {
        var installLocation = subKey.GetValue("InstallLocation") as string;
        var displayIcon = subKey.GetValue("DisplayIcon") as string;
        var uninstallString = subKey.GetValue("UninstallString") as string;

        // 尝试从 DisplayIcon 提取
        if (!string.IsNullOrEmpty(displayIcon))
        {
            var path = ExtractPathFromIconString(displayIcon);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return Path.GetFullPath(path);
        }

        // 尝试从 InstallLocation 查找主要 exe
        if (!string.IsNullOrEmpty(installLocation) && Directory.Exists(installLocation))
        {
            var exes = Directory.GetFiles(installLocation, "*.exe", SearchOption.TopDirectoryOnly);
            if (exes.Length > 0)
            {
                // 选最大的 exe 作为主程序(通常是主程序体积最大)
                return exes
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .First();
            }
        }

        // 尝试从 UninstallString 提取 exe
        if (!string.IsNullOrEmpty(uninstallString))
        {
            var path = ExtractPathFromUninstallString(uninstallString);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return path;
        }

        return string.Empty;
    }

    /// <summary>
    /// 从 DisplayIcon 值中提取 exe 路径
    /// </summary>
    private string ExtractPathFromIconString(string iconString)
    {
        var commaIdx = iconString.IndexOf(',');
        if (commaIdx >= 0)
            iconString = iconString[..commaIdx];

        iconString = iconString.Trim().Trim('"');

        if (iconString.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            iconString = iconString[7..];

        return iconString;
    }

    /// <summary>
    /// 从 UninstallString 中提取 exe 路径
    /// </summary>
    private string ExtractPathFromUninstallString(string uninstallString)
    {
        var trimmed = uninstallString.Trim();

        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 0)
                return trimmed[1..endQuote];
        }

        var spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx > 0)
            return trimmed[..spaceIdx];

        return trimmed;
    }

    /// <summary>
    /// 获取进程主模块路径
    /// </summary>
    private string GetProcessMainModulePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// 从 exe 文件提取图标
    /// </summary>
    public ImageSource? ExtractIconFromExe(string exePath)
    {
        try
        {
            var hIcon = ExtractIcon(IntPtr.Zero, exePath, 0);
            if (hIcon == IntPtr.Zero || hIcon == (IntPtr)1)
                return null;

            try
            {
                var icon = System.Drawing.Icon.FromHandle(hIcon);
                var bitmap = icon.ToBitmap();
                var hBitmap = bitmap.GetHbitmap();

                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());

                source.Freeze();
                bitmap.Dispose();
                icon.Dispose();
                DestroyIcon(hIcon);

                return source;
            }
            catch
            {
                DestroyIcon(hIcon);
                return null;
            }
        }
        catch
        {
            return null;
        }
    }
}
