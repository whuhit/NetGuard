using System.Diagnostics;
using System.Text.RegularExpressions;

namespace NetGuard.Services;

/// <summary>
/// 防火墙规则操作服务
/// 通过 netsh 命令管理出站阻止规则
///
/// 规则命名方案:
/// - 单个 exe: NetGuard_{应用名}
/// - 多个 exe: NetGuard_{应用名}_{序号}
/// 应用名中已清理特殊字符,保证规则名唯一
/// </summary>
public class FirewallService
{
    /// <summary>所有 NetGuard 创建的规则统一前缀</summary>
    private const string RulePrefix = "NetGuard_";

    /// <summary>
    /// 禁止应用联网(添加出站阻止规则) - 单个 exe
    /// </summary>
    public bool BlockApp(string appName, string exePath)
    {
        var ruleName = GetRuleName(appName);
        var args = $"advfirewall firewall add rule name=\"{ruleName}\" " +
                   $"dir=out action=block program=\"{exePath}\" enable=yes";
        var (success, _) = RunNetsh(args);
        return success;
    }

    /// <summary>
    /// 禁止应用联网 - 多个 exe(每个 exe 一条规则)
    /// 规则名: NetGuard_{appName}_1, NetGuard_{appName}_2, ...
    /// </summary>
    public bool BlockAppMulti(string appName, List<string> exePaths)
    {
        if (exePaths.Count == 0) return false;
        if (exePaths.Count == 1) return BlockApp(appName, exePaths[0]);

        var allSuccess = true;
        for (int i = 0; i < exePaths.Count; i++)
        {
            var ruleName = $"{GetRuleName(appName)}_{i + 1}";
            var args = $"advfirewall firewall add rule name=\"{ruleName}\" " +
                       $"dir=out action=block program=\"{exePaths[i]}\" enable=yes";
            var (success, _) = RunNetsh(args);
            if (!success) allSuccess = false;
        }
        return allSuccess;
    }

    /// <summary>
    /// 恢复应用联网(删除出站阻止规则)
    /// 删除所有匹配 NetGuard_{appName}* 的规则
    /// 注意: 删除不存在的规则时 netsh 返回退出码1,但这不算失败
    /// </summary>
    public bool UnblockApp(string appName)
    {
        var baseName = GetRuleName(appName);

        // 删除单条规则 (NetGuard_{appName})
        RunNetsh($"advfirewall firewall delete rule name=\"{baseName}\"");

        // 删除多条规则 (NetGuard_{appName}_1, _2, ...)
        for (int i = 1; i <= 50; i++)
        {
            var ruleName = $"{baseName}_{i}";
            RunNetsh($"advfirewall firewall delete rule name=\"{ruleName}\"");
        }

        return true;
    }

    /// <summary>
    /// 获取当前所有被 NetGuard 阻断的应用信息
    /// 返回: 规则名 -> exe 路径 的映射
    /// </summary>
    public Dictionary<string, string> GetBlockedRules()
    {
        var blocked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var (success, output) = RunNetsh("advfirewall firewall show rule name=all dir=out verbose");
        if (!success) return blocked;

        var lines = output.Split('\n');
        string? currentRuleName = null;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            // 匹配规则名称 (中文/英文)
            var nameMatch = Regex.Match(trimmed, @"^规则名称:\s*(.+)$", RegexOptions.Compiled);
            if (!nameMatch.Success)
                nameMatch = Regex.Match(trimmed, @"^Rule Name:\s+(.+)$", RegexOptions.Compiled);
            if (nameMatch.Success)
            {
                currentRuleName = nameMatch.Groups[1].Value.Trim();
                continue;
            }

            // 匹配程序路径
            if (currentRuleName != null && currentRuleName.StartsWith(RulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var progMatch = Regex.Match(trimmed, @"^(?:程序|Program):\s+(.+)$", RegexOptions.Compiled);
                if (progMatch.Success)
                {
                    var path = progMatch.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(path) && path != "任何" && path != "Any")
                    {
                        blocked[currentRuleName] = path;
                    }
                    currentRuleName = null;
                }
            }
        }

        return blocked;
    }

    /// <summary>
    /// 获取被阻断的 exe 路径集合(向后兼容)
    /// </summary>
    public HashSet<string> GetBlockedExePaths()
    {
        return new HashSet<string>(GetBlockedRules().Values, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 根据规则名提取应用名(去掉前缀和序号后缀)
    /// NetGuard_微信_1 -> 微信
    /// NetGuard_微信 -> 微信
    /// </summary>
    public string ExtractAppNameFromRule(string ruleName)
    {
        if (!ruleName.StartsWith(RulePrefix, StringComparison.OrdinalIgnoreCase))
            return ruleName;

        var name = ruleName[RulePrefix.Length..];

        // 去掉末尾的 _数字 后缀
        var match = Regex.Match(name, @"^(.+)_\d+$$", RegexOptions.Compiled);
        if (match.Success)
            return match.Groups[1].Value;

        return name;
    }

    /// <summary>
    /// 检查 Windows 防火墙是否已启用(任一配置文件启用即算)
    /// </summary>
    public bool IsFirewallEnabled()
    {
        var (success, output) = RunNetsh("advfirewall show allprofiles state");
        if (!success) return false;

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if ((trimmed.Contains("状态") || trimmed.Contains("State")) &&
                (trimmed.Contains("启用") || trimmed.Contains("开") || trimmed.Contains("ON")))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 启用防火墙(所有配置文件)
    /// </summary>
    public bool EnableFirewall()
    {
        var (success, _) = RunNetsh("advfirewall set allprofiles state on");
        return success;
    }

    /// <summary>规则前缀,供外部使用</summary>
    public string GetRulePrefix() => RulePrefix;

    /// <summary>
    /// 生成规则名称,清理特殊字符
    /// </summary>
    private static string GetRuleName(string appName)
    {
        var cleanName = appName.Replace("\"", "").Replace("\\", "").Replace("/", "");
        return $"{RulePrefix}{cleanName}";
    }

    /// <summary>
    /// 执行 netsh 命令
    /// 中文 Windows 下 netsh 输出编码是 GBK(CP936),不是 Unicode
    /// </summary>
    private (bool success, string output) RunNetsh(string arguments)
    {
        try
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.GetEncoding(936),
                StandardErrorEncoding = System.Text.Encoding.GetEncoding(936)
            };

            using var process = Process.Start(psi);
            if (process == null) return (false, "");

            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(10000);

            var combined = output + "\n" + error;
            return (process.ExitCode == 0, combined);
        }
        catch
        {
            return (false, "");
        }
    }
}
