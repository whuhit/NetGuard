using System.Windows;
using Microsoft.Win32;
using NetGuard.Models;
using NetGuard.ViewModels;

namespace NetGuard;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAppsAsync();
    }

    /// <summary>筛选标签切换</summary>
    private void FilterTab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is FilterTab tab)
        {
            ViewModel.CurrentTab = tab;
        }
    }

    /// <summary>禁止/恢复联网按钮</summary>
    private async void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is AppItem app)
        {
            await ViewModel.ToggleBlockAsync(app);
        }
    }

    /// <summary>手动添加 exe</summary>
    private void AddAppButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择应用程序",
            Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            ViewModel.AddManualApp(dialog.FileName);
        }
    }

    /// <summary>重新扫描</summary>
    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAppsAsync();
    }

    // ===== 标题栏窗口控制 =====

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    // ===== 拖拽窗口(标题栏) =====

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 1)
            DragMove();
    }
}
