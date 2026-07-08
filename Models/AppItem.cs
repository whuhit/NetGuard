using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace NetGuard.Models;

/// <summary>
/// 应用来源类型
/// </summary>
public enum AppSource
{
    Installed,   // 已安装程序
    Running,     // 正在运行的进程
    Manual       // 手动添加
}

/// <summary>
/// 应用数据模型,代表一个可被断网的应用
/// 一个应用可能关联多个 exe(如微信的 Weixin.exe + WeChatAppEx.exe),
/// 但在界面上只显示一条
/// </summary>
public class AppItem : INotifyPropertyChanged
{
    private bool _isBlocked;
    private bool _isProcessing;

    /// <summary>应用显示名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>主 exe 文件完整路径(用于显示和图标提取)</summary>
    public string ExePath { get; set; } = string.Empty;

    /// <summary>
    /// 该应用关联的所有 exe 路径(主程序 + 辅助进程)
    /// 断网时为所有路径添加防火墙规则
    /// </summary>
    public List<string> AllExePaths { get; set; } = new();

    /// <summary>exe 文件名(如 Weixin.exe)</summary>
    public string ExeName => Path.GetFileName(ExePath);

    /// <summary>显示用的目录路径(截断)</summary>
    public string DirectoryPath
    {
        get
        {
            var dir = Path.GetDirectoryName(ExePath) ?? "";
            if (dir.Length > 55)
                dir = "..." + dir[^52..];
            return dir;
        }
    }

    /// <summary>应用来源</summary>
    public AppSource Source { get; set; }

    /// <summary>来源显示文本</summary>
    public string SourceText => Source switch
    {
        AppSource.Installed => "已安装",
        AppSource.Running => "运行中",
        AppSource.Manual => "手动添加",
        _ => ""
    };

    /// <summary>关联进程数显示(只有>1时才显示)</summary>
    public string ProcessCountText => AllExePaths.Count > 1
        ? $"{AllExePaths.Count} 个进程"
        : "";

    /// <summary>应用图标</summary>
    public ImageSource? Icon { get; set; }

    /// <summary>是否已断网</summary>
    public bool IsBlocked
    {
        get => _isBlocked;
        set
        {
            if (_isBlocked != value)
            {
                _isBlocked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusColor));
                OnPropertyChanged(nameof(ActionButtonText));
            }
        }
    }

    /// <summary>是否正在处理中</summary>
    public bool IsProcessing
    {
        get => _isProcessing;
        set
        {
            if (_isProcessing != value)
            {
                _isProcessing = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>状态显示文字</summary>
    public string StatusText => IsBlocked ? "已断网" : "网络正常";

    /// <summary>状态颜色</summary>
    public string StatusColor => IsBlocked ? "#FF6B6B" : "#4ADE80";

    /// <summary>按钮文字</summary>
    public string ActionButtonText => IsBlocked ? "恢复联网" : "禁止联网";

    /// <summary>搜索匹配关键词</summary>
    public string SearchKey => $"{Name} {ExeName} {ExePath}".ToLower();

    public event PropertyChangedEventHandler? PropertyChanged;

    public void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
