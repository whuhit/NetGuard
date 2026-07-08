using System.IO;
using System.Windows;

namespace NetGuard;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // 全局异常处理: 写入日志文件方便调试
        DispatcherUnhandledException += (s, args) =>
        {
            var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
            File.WriteAllText(logPath,
                $"[{DateTime.Now}]\n{args.Exception}\n\n");
            MessageBox.Show(args.Exception.ToString(), "NetGuard 异常",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
            File.WriteAllText(logPath,
                $"[{DateTime.Now}] UnhandledException\n{ex}\n\n");
        };

        base.OnStartup(e);
    }
}
