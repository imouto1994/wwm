using System.Windows;
using System.Windows.Threading;
using ScreenCapture.NET;

namespace TwoTone.App;

/// <summary>
/// Starts the app in the tray. There is no main window: the overlay, the tray icon and the settings window are the whole UI.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Two copies would read the same input and, in Mode 2, press every button twice.
        _singleInstance = new Mutex(initiallyOwned: true, @"Local\TwoTone.Overlay", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("TwoTone is already running. Look for its icon in the tray.", "TwoTone");
            Shutdown();
            return;
        }

        if (!WGCScreenCaptureService.IsSupported())
        {
            MessageBox.Show("TwoTone needs Windows 10 version 1903 or newer.", "TwoTone");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogFile.Append(AppPaths.AppLog, $"Crash: {args.ExceptionObject}");

        _controller = new AppController();
        _controller.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        if (_ownsMutex) _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    // Keep running after an unexpected UI error: the overlay is an aid, and dropping it mid-fight is worse than one missed frame.
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogFile.Append(AppPaths.AppLog, $"Unhandled error: {e.Exception}");
        e.Handled = true;
    }
}
