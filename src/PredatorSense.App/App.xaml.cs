using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PredatorSense.App.Services;
using PredatorSense.Core;
using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;

namespace PredatorSense.App;

public partial class App : Application
{
    /// <summary>--fake (simulated hardware) runs as a separate instance with its own settings, for safe UI testing.</summary>
    private static readonly bool Fake = Environment.GetCommandLineArgs().Contains("--fake", StringComparer.OrdinalIgnoreCase);
    private static readonly string InstanceName = Fake ? @"Global\PredatorSenseFanControl.Fake" : @"Global\PredatorSenseFanControl";
    private static readonly string MutexName = InstanceName;
    private static readonly string ShowEventName = InstanceName + ".Show";
    private static readonly string ExitEventName = InstanceName + ".Exit";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _exitEvent;

    /// <summary>
    /// --exit                 ask a running instance to quit gracefully (fans → Auto) and wait for it
    /// --register-startup     create the logon scheduled task
    /// --unregister-startup   remove it
    /// Returns an exit code, or null if the argument is not a command.
    /// </summary>
    private static int? RunCommand(string command)
    {
        try
        {
            switch (command)
            {
                case "--exit":
                    if (EventWaitHandle.TryOpenExisting(ExitEventName, out var ev))
                    {
                        using (ev) ev.Set();
                        // The running instance releases its mutex once it has restored Auto and quit.
                        var deadline = DateTime.UtcNow.AddSeconds(15);
                        while (DateTime.UtcNow < deadline && Mutex.TryOpenExisting(MutexName, out var m))
                        {
                            m.Dispose();
                            Thread.Sleep(250);
                        }
                    }
                    return 0;
                case "--register-startup":
                    StartupTask.Enable();
                    return 0;
                case "--unregister-startup":
                    StartupTask.Disable();
                    return 0;
                default:
                    return null;
            }
        }
        catch (Exception ex)
        {
            Log($"Command {command} failed: {ex}");
            return 1;
        }
    }
    private IFanController? _hw;
    private FanService? _service;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private bool _exiting;

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PredatorSense");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Installer / maintenance commands: do the job and exit without UI.
        if (e.Args.Length > 0 && RunCommand(e.Args[0].ToLowerInvariant()) is { } exitCode)
        {
            Shutdown(exitCode);
            return;
        }

        _mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Already running: ask the existing instance to show its window.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }

        var fake = e.Args.Contains("--fake", StringComparer.OrdinalIgnoreCase);
        var minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

        if (!fake && !AcerWmi.IsAvailable())
        {
            MessageBox.Show("The Acer gaming WMI interface (AcerGamingFunction) was not found.\n\n" +
                            "Make sure the app runs as administrator on an Acer Predator laptop.",
                            "PredatorSense", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // Safety: whatever happens, try to hand the fans back to the EC.
        DispatcherUnhandledException += OnDispatcherCrash;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log("Unhandled: " + args.ExceptionObject);
            _service?.RestoreAuto();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log("Unobserved task: " + args.Exception);
            args.SetObserved();
        };
        SessionEnding += (_, _) => _service?.Stop();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _hw = fake ? new FakeFanController { Simulate = true, CpuTemp = 55, GpuTemp = 45 } : new AcerFanController();
        var store = fake ? new ProfileStore(Path.Combine(DataDir, "fake", "profiles.json")) : new ProfileStore();
        var settings = store.Load();
        // 56 W turbo goes through NBFC's ec-probe; without it turbo is simply unavailable.
        IPowerController? power = fake
            ? new FakePowerController()
            : EcProbePowerController.Locate(settings.EcProbePath) is { } probe ? new EcProbePowerController(probe) : null;
        _service = new FanService(_hw, settings, power: power);
        // Remember manual profile / turbo choices (dashboard/tray) so they survive restarts.
        void Persist()
        {
            try { store.Save(_service.Settings); }
            catch (Exception ex) { Log("Saving settings failed: " + ex.Message); }
        }
        _service.ProfileSelected += _ => Persist();
        _service.TurboToggled += _ => Persist();

        _window = new MainWindow(_service, store, fake);
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true; // close = hide to tray; fan control keeps running
            _window.Hide();
        };

        _tray = new TrayIcon(() => _service, ShowWindow, ExitApp);
        _service.StatusUpdated += s => Dispatcher.BeginInvoke(() =>
        {
            _tray?.Update(s);
            _window?.OnStatus(s);
        });
        _service.Start();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (_exiting) return;
                Dispatcher.BeginInvoke(ShowWindow);
            }
        }) { IsBackground = true, Name = "ShowSignal" }.Start();

        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        new Thread(() =>
        {
            if (_exitEvent.WaitOne() && !_exiting) Dispatcher.BeginInvoke(ExitApp);
        }) { IsBackground = true, Name = "ExitSignal" }.Start();

        if (!minimized) ShowWindow();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // The EC resets fan behaviour across sleep; re-send our mode/duty on resume.
        if (e.Mode == PowerModes.Resume) _service?.ForceReapply();
    }

    private void OnDispatcherCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("UI crash: " + e.Exception);
        _service?.Stop();
        MessageBox.Show($"PredatorSense hit an error and will close. Fans were returned to Auto.\n\n{e.Exception.Message}\n\nDetails: {Path.Combine(DataDir, "error.log")}",
            "PredatorSense", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        ExitApp();
    }

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _service?.Stop(); // restores Auto
        _tray?.Dispose();
        _tray = null;
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _exiting = true;
        _service?.Dispose();
        _tray?.Dispose();
        (_hw as IDisposable)?.Dispose();
        _showEvent?.Set();
        _showEvent?.Dispose();
        _exitEvent?.Set();
        _exitEvent?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(Path.Combine(DataDir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
