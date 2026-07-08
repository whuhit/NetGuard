using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;
using NetGuard.Models;
using NetGuard.Services;

namespace NetGuard.ViewModels;

/// <summary>
/// 筛选标签
/// </summary>
public enum FilterTab
{
    All,
    Installed,
    Running,
    Blocked
}

/// <summary>
/// 主视图模型
/// </summary>
public class MainViewModel : INotifyPropertyChanged
{
    private readonly FirewallService _firewall;
    private readonly AppScannerService _scanner;

    private ObservableCollection<AppItem> _allApps = new();
    private ObservableCollection<AppItem> _filteredApps = new();
    private string _searchText = string.Empty;
    private FilterTab _currentTab = FilterTab.All;
    private bool _isLoading;
    private string _statusMessage = "就绪";
    private int _blockedCount;
    private bool _firewallEnabled = true;

    private int _totalCount;
    private int _installedCount;
    private int _runningCount;

    public MainViewModel()
    {
        _firewall = new FirewallService();
        _scanner = new AppScannerService();
    }

    public ObservableCollection<AppItem> AllApps
    {
        get => _allApps;
        set { _allApps = value; OnPropertyChanged(); }
    }

    public ObservableCollection<AppItem> FilteredApps
    {
        get => _filteredApps;
        set { _filteredApps = value; OnPropertyChanged(); }
    }

    public string SearchText
    {
        get => _searchText;
        set { _searchText = value; OnPropertyChanged(); ApplyFilter(); }
    }

    public FilterTab CurrentTab
    {
        get => _currentTab;
        set { _currentTab = value; OnPropertyChanged(); ApplyFilter(); }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public int BlockedCount
    {
        get => _blockedCount;
        set { _blockedCount = value; OnPropertyChanged(); }
    }

    public bool FirewallEnabled
    {
        get => _firewallEnabled;
        set { _firewallEnabled = value; OnPropertyChanged(); }
    }

    public int TotalCount
    {
        get => _totalCount;
        set { _totalCount = value; OnPropertyChanged(); }
    }

    public int InstalledCount
    {
        get => _installedCount;
        set { _installedCount = value; OnPropertyChanged(); }
    }

    public int RunningCount
    {
        get => _runningCount;
        set { _runningCount = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// 异步加载应用列表
    /// 优化: 分三阶段,列表先快速展示,重计算后台进行
    /// 阶段1: 扫描已安装+运行中进程 -> 立即展示列表(无阻断状态,无进程数)
    /// 阶段2: 批量查找关联进程 -> 更新进程数标签
    /// 阶段3: 查询防火墙规则 -> 更新阻断状态
    /// </summary>
    public async Task LoadAppsAsync()
    {
        IsLoading = true;
        StatusMessage = "正在扫描应用...";

        try
        {
            FirewallEnabled = _firewall.IsFirewallEnabled();

            // ===== 阶段1: 快速扫描并立即展示列表 =====
            var installed = await Task.Run(() => _scanner.ScanInstalledApps());
            var running = await Task.Run(() => _scanner.ScanRunningProcesses());
            var merged = _scanner.MergeApps(installed, running, new List<AppItem>());

            // 先给每个应用初始化 AllExePaths(至少包含自身路径)
            foreach (var app in merged)
                app.AllExePaths = new List<string> { app.ExePath };

            // 排序并立即展示(此时没有阻断状态,但用户已经能看到列表了)
            merged = merged
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            AllApps = new ObservableCollection<AppItem>(merged);
            foreach (var app in AllApps)
                app.PropertyChanged += OnAppPropertyChanged;

            TotalCount = AllApps.Count;
            InstalledCount = AllApps.Count(a => a.Source == AppSource.Installed);
            RunningCount = AllApps.Count(a => a.Source == AppSource.Running);

            ApplyFilter();
            StatusMessage = $"已加载 {AllApps.Count} 个应用,正在分析进程...";

            // 阶段1完成,关闭加载状态,让用户可以先操作列表
            IsLoading = false;

            // ===== 阶段2: 后台批量查找关联进程(进程列表只遍历一次) =====
            var allPaths = merged.Select(a => a.ExePath).ToList();
            var relatedMap = await Task.Run(() => _scanner.FindRelatedExePathsBatch(allPaths));

            foreach (var app in AllApps)
            {
                if (relatedMap.TryGetValue(app.ExePath, out var paths))
                {
                    app.AllExePaths = paths;
                    // 触发 ProcessCountText 更新
                    app.OnPropertyChanged(nameof(AppItem.ProcessCountText));
                }
            }

            StatusMessage = $"已加载 {AllApps.Count} 个应用,正在检查断网状态...";

            // ===== 阶段3: 后台查询阻断状态 =====
            var blockedRules = await Task.Run(() => _firewall.GetBlockedRules());
            var blockedAppNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ruleName in blockedRules.Keys)
            {
                var appName = _firewall.ExtractAppNameFromRule(ruleName);
                blockedAppNames.Add(appName);
            }

            foreach (var app in AllApps)
            {
                if (blockedAppNames.Contains(app.Name))
                    app.IsBlocked = true;
            }

            // 重新排序: 已断网的排前面
            var sorted = AllApps
                .OrderByDescending(a => a.IsBlocked)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            AllApps = new ObservableCollection<AppItem>(sorted);
            foreach (var app in AllApps)
                app.PropertyChanged += OnAppPropertyChanged;

            BlockedCount = AllApps.Count(a => a.IsBlocked);
            ApplyFilter();
            StatusMessage = $"已加载 {AllApps.Count} 个应用";
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载失败: {ex.Message}";
            IsLoading = false;
        }
    }

    /// <summary>
    /// 禁止/恢复应用联网
    /// </summary>
    public async Task ToggleBlockAsync(AppItem app)
    {
        if (app.IsProcessing) return;

        app.IsProcessing = true;

        try
        {
            if (app.IsBlocked)
            {
                // ===== 恢复联网 =====
                StatusMessage = $"正在恢复 {app.Name} 联网...";
                var success = await Task.Run(() => _firewall.UnblockApp(app.Name));
                if (success)
                {
                    app.IsBlocked = false;
                    BlockedCount = AllApps.Count(a => a.IsBlocked);
                    StatusMessage = $"{app.Name} 已恢复联网";
                }
                else
                {
                    StatusMessage = $"恢复失败: {app.Name}";
                }
            }
            else
            {
                // ===== 禁止联网 =====

                // 1. 检查并启用防火墙
                if (!FirewallEnabled)
                {
                    StatusMessage = "正在启用 Windows 防火墙...";
                    var fwOk = await Task.Run(() => _firewall.EnableFirewall());
                    if (fwOk)
                    {
                        FirewallEnabled = true;
                    }
                    else
                    {
                        StatusMessage = "无法启用防火墙,禁止联网失败";
                        return;
                    }
                }

                // 2. 获取所有关联 exe 路径
                var allPaths = app.AllExePaths;
                if (allPaths.Count == 0)
                    allPaths = new List<string> { app.ExePath };

                // 3. 添加防火墙规则
                StatusMessage = $"正在禁止 {app.Name} 联网 ({allPaths.Count} 个进程)...";
                bool success;
                if (allPaths.Count == 1)
                {
                    success = await Task.Run(() => _firewall.BlockApp(app.Name, allPaths[0]));
                }
                else
                {
                    success = await Task.Run(() => _firewall.BlockAppMulti(app.Name, allPaths));
                }

                if (success)
                {
                    app.IsBlocked = true;
                    BlockedCount = AllApps.Count(a => a.IsBlocked);
                    StatusMessage = allPaths.Count > 1
                        ? $"{app.Name} 已禁止联网 ({allPaths.Count} 个进程)"
                        : $"{app.Name} 已禁止联网";
                }
                else
                {
                    StatusMessage = $"禁止失败: {app.Name}";
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"操作失败: {ex.Message}";
        }
        finally
        {
            app.IsProcessing = false;
        }
    }

    /// <summary>
    /// 手动添加 exe
    /// </summary>
    public void AddManualApp(string exePath)
    {
        try
        {
            var app = _scanner.CreateManualApp(exePath);

            if (AllApps.Any(a => string.Equals(a.ExePath, app.ExePath, StringComparison.OrdinalIgnoreCase)))
            {
                StatusMessage = "该应用已在列表中";
                return;
            }

            // 查找关联进程
            app.AllExePaths = _scanner.FindRelatedExePaths(app.ExePath);

            // 检查是否已被阻断
            var blockedRules = _firewall.GetBlockedRules();
            var blockedAppNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ruleName in blockedRules.Keys)
            {
                blockedAppNames.Add(_firewall.ExtractAppNameFromRule(ruleName));
            }
            if (blockedAppNames.Contains(app.Name))
                app.IsBlocked = true;

            app.PropertyChanged += OnAppPropertyChanged;
            AllApps.Insert(0, app);
            TotalCount = AllApps.Count;
            ApplyFilter();
            StatusMessage = $"已添加: {app.Name}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"添加失败: {ex.Message}";
        }
    }

    /// <summary>
    /// 应用筛选条件
    /// </summary>
    private void ApplyFilter()
    {
        IEnumerable<AppItem> result = AllApps;

        result = CurrentTab switch
        {
            FilterTab.All => result,
            FilterTab.Installed => result.Where(a => a.Source == AppSource.Installed),
            FilterTab.Running => result.Where(a => a.Source == AppSource.Running),
            FilterTab.Blocked => result.Where(a => a.IsBlocked),
            _ => result
        };

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.ToLower();
            result = result.Where(a => a.SearchKey.Contains(search));
        }

        FilteredApps = new ObservableCollection<AppItem>(result);
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppItem.IsBlocked))
        {
            BlockedCount = AllApps.Count(a => a.IsBlocked);
            if (CurrentTab == FilterTab.Blocked)
                ApplyFilter();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
