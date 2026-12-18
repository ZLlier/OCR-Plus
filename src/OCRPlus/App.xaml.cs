using System.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus;

public partial class App : Application
{
    private AppController? _controller;
    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 崩溃日志：任何未处理异常写入 exe 旁 crash.log，便于远程定位
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => CrashLog(ev.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, ev) => CrashLog(ev.Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) => CrashLog(ev.Exception);

        // 单实例：全局热键只能有一个进程持有
        _mutex = new Mutex(true, @"Global\OCRPlus.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show(
                $"OCR+ 已在运行（v{AppInfo.Version}）。\n" +
                "若想启动新版本，请先退出系统托盘中的 OCR+（右键图标 → 退出）再重新打开。",
                "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _controller = new AppController();
        _controller.Start();
    }

    private static void CrashLog(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            File.AppendAllText(Path.Combine(Services.AppPaths.ConfigDir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // 日志写入失败不阻塞
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
