using System.Threading;
using System.Windows;
using BeeXFlow.Services;
using BeeXFlow.Views;

namespace BeeXFlow;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Global\\BeeXFlow_SingleInstance_Mutex";
    private const string WakeEventName = "Global\\BeeXFlow_WakeWindow_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Signal existing instance to show its window
            try
            {
                using var evt = EventWaitHandle.OpenExisting(WakeEventName);
                evt.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        _wakeCts = new CancellationTokenSource();

        bool isAutoStart = e.Args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));
        var mainWindow = new MainWindow(isAutoStart);
        MainWindow = mainWindow;

        // Background listener to bring window to front when user launches a second instance
        _ = Task.Run(() =>
        {
            var handles = new WaitHandle[] { _wakeEvent, _wakeCts.Token.WaitHandle };
            while (!_wakeCts.Token.IsCancellationRequested)
            {
                int idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    Dispatcher.Invoke(() => mainWindow.ShowAndActivate());
                }
            }
        });

        DispatcherUnhandledException += (_, ex) =>
        {
            System.Windows.MessageBox.Show($"发生未处理的异常：\n{ex.Exception.Message}", "BeeX Flow 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        SessionEnding += (_, _) =>
        {
            mainWindow.ShutdownCleanly();
        };

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            mainWindow.ShutdownCleanly();
        };

        if (isAutoStart && mainWindow.ShouldStartMinimized)
        {
            // Keep hidden in tray on boot autostart
            mainWindow.InitializeInBackground();
        }
        else
        {
            mainWindow.Show();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wakeCts?.Cancel();
        _wakeEvent?.Dispose();
        if (MainWindow is MainWindow mw)
            mw.ShutdownCleanly();
        SingBoxManager.KillOrphanedSingBox();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
