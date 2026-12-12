using PredatorSense.Core.Curves;
using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;
using PredatorSense.Core.Safety;

namespace PredatorSense.Core;

public sealed record FanStatus(
    SensorReading? Reading,
    string ActiveProfile,
    ProfileMode ActiveMode,
    string ActiveReason,
    int CpuDuty,
    int GpuDuty,
    bool FailSafeEngaged,
    string? FailSafeReason,
    string? LastError);

/// <summary>
/// The control loop: reads sensors, picks the active profile (manual or game),
/// drives the fans, and hands control to the fail-safe when needed.
/// Thread-safe; all public members may be called from the UI thread.
/// </summary>
public sealed class FanService : IDisposable
{
    public const int GameCheckEveryTicks = 3;
    public const int ModeVerifyEveryTicks = 10;

    private readonly IFanController _hw;
    private readonly Func<ISet<string>> _processes;
    private readonly object _lock = new();
    private readonly FailSafe _failSafe = new();
    private readonly FanChannel _cpu = new();
    private readonly FanChannel _gpu = new();

    private AppSettings _settings;
    private string? _manualProfile;
    private (Profile Profile, string Exe)? _gameMatch;
    private Profile _active;
    private string _reason = "Default";
    private bool _needApply = true;
    private bool _failSafeApplied;
    private int _sentCpu = -1, _sentGpu = -1;
    private long _tick;
    private bool _stopped;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public event Action<FanStatus>? StatusUpdated;
    public FanStatus? LastStatus { get; private set; }

    public FanService(IFanController hw, AppSettings settings, Func<ISet<string>>? processSource = null)
    {
        _hw = hw;
        _processes = processSource ?? GameWatcher.RunningProcessNames;
        _settings = settings.Clone();
        _manualProfile = _settings.Find(_settings.LastProfile)?.Name; // restore last manual choice
        _settings.LastProfile = _manualProfile;
        _active = _settings.Find(_settings.DefaultProfile) ?? _settings.Profiles[0];
        Resolve();
    }

    /// <summary>Raised (on the caller's thread) after a manual profile choice; persist <see cref="Settings"/>.</summary>
    public event Action<string>? ProfileSelected;

    public AppSettings Settings { get { lock (_lock) return _settings.Clone(); } }

    /// <summary>The manually chosen profile (what's used when no game is running).</summary>
    public string BaseProfileName { get { lock (_lock) return BaseProfile().Name; } }

    public void UpdateSettings(AppSettings settings)
    {
        lock (_lock)
        {
            _settings = settings.Clone();
            // If the manual profile vanished (renamed/deleted), follow the incoming LastProfile (a rename), else fall back to default.
            if (_manualProfile != null && _settings.Find(_manualProfile) is null)
                _manualProfile = _settings.Find(settings.LastProfile)?.Name;
            _settings.LastProfile = _manualProfile;
            _gameMatch = null;
            _tick = 0; // re-run game detection on next tick
            Resolve(force: true);
        }
    }

    public void SelectProfile(string name)
    {
        lock (_lock)
        {
            if (_settings.Find(name) is not { } p) return;
            _manualProfile = p.Name;
            _settings.LastProfile = p.Name;
            Resolve();
        }
        ProfileSelected?.Invoke(name);
    }

    /// <summary>Re-send mode/duty on the next tick (e.g. after resume from sleep).</summary>
    public void ForceReapply()
    {
        lock (_lock) _needApply = true;
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_loop != null) return;
            _stopped = false;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _loop = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    Tick();
                    int delay;
                    lock (_lock) delay = _settings.PollIntervalMs;
                    try { await Task.Delay(delay, ct); } catch (OperationCanceledException) { }
                }
            }, ct);
        }
    }

    /// <summary>Stops the loop and returns both fans to EC (Auto) control.</summary>
    public void Stop()
    {
        Task? loop;
        lock (_lock)
        {
            _stopped = true;
            _cts?.Cancel();
            loop = _loop;
            _loop = null;
        }
        try { loop?.Wait(TimeSpan.FromSeconds(3)); } catch { /* loop faults are already reported */ }
        RestoreAuto();
    }

    /// <summary>Best-effort: put both fans back to Auto. Safe to call from crash handlers.</summary>
    public void RestoreAuto()
    {
        lock (_lock)
        {
            _stopped = true;
            try { _hw.SetMode(Fan.Cpu, FanMode.Auto); } catch { }
            try { _hw.SetMode(Fan.Gpu, FanMode.Auto); } catch { }
        }
    }

    /// <summary>One control iteration. Public for tests; normally driven by <see cref="Start"/>.</summary>
    public void Tick()
    {
        FanStatus status;
        lock (_lock)
        {
            // After Stop()/RestoreAuto() (incl. crash handlers) never touch the fans again.
            if (_stopped) return;
            _tick++;

            if (!_settings.GameSwitchingEnabled) _gameMatch = null;
            else if (_tick % GameCheckEveryTicks == 1)
            {
                try { _gameMatch = GameWatcher.FindMatch(_settings.Profiles, _processes()); }
                catch { /* keep previous match */ }
            }
            Resolve();

            SensorReading? reading = null;
            string? error = null;
            try { reading = _hw.ReadSensors(); }
            catch (Exception ex) { error = ex.Message; }

            var failSafe = _failSafe.Evaluate(reading);
            try
            {
                if (failSafe)
                {
                    if (!_failSafeApplied)
                    {
                        _hw.SetMode(Fan.Cpu, FanMode.Max);
                        _hw.SetMode(Fan.Gpu, FanMode.Max);
                        _failSafeApplied = true;
                    }
                }
                else
                {
                    if (_failSafeApplied)
                    {
                        _failSafeApplied = false;
                        _needApply = true;
                    }
                    if (!_needApply && _tick % ModeVerifyEveryTicks == 0)
                    {
                        var expected = HardwareMode(_active.Mode);
                        var (cpu, gpu) = _hw.GetModes();
                        if (cpu != expected || gpu != expected) _needApply = true;
                    }
                    if (_needApply) Apply();
                    if (_active.Mode == ProfileMode.Curve && reading is { } r)
                    {
                        var c = _cpu.Update(r.CpuTemp, _active.CpuCurve);
                        var g = _gpu.Update(r.GpuTemp, _active.GpuCurve);
                        if (c != _sentCpu) { _hw.SetDuty(Fan.Cpu, c); _sentCpu = c; }
                        if (g != _sentGpu) { _hw.SetDuty(Fan.Gpu, g); _sentGpu = g; }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                _needApply = true; // retry next tick
            }

            status = new FanStatus(reading, _active.Name, _active.Mode, _reason,
                _active.Mode == ProfileMode.Curve ? _sentCpu : -1,
                _active.Mode == ProfileMode.Curve ? _sentGpu : -1,
                _failSafe.Engaged, _failSafe.Reason, error);
            LastStatus = status;
        }
        StatusUpdated?.Invoke(status);
    }

    private static FanMode HardwareMode(ProfileMode mode) => mode switch
    {
        ProfileMode.Max => FanMode.Max,
        ProfileMode.Curve => FanMode.Custom,
        _ => FanMode.Auto,
    };

    private void Apply()
    {
        var mode = HardwareMode(_active.Mode);
        _hw.SetMode(Fan.Cpu, mode);
        _hw.SetMode(Fan.Gpu, mode);
        _cpu.Reset();
        _gpu.Reset();
        _sentCpu = _sentGpu = -1;
        _needApply = false;
    }

    private Profile BaseProfile() =>
        _settings.Find(_manualProfile) ?? _settings.Find(_settings.DefaultProfile) ?? _settings.Profiles[0];

    private void Resolve(bool force = false)
    {
        Profile next;
        string reason;
        if (_gameMatch is { } m && _settings.Find(m.Profile.Name) is { } gp)
        {
            next = gp;
            reason = $"Game: {m.Exe}";
        }
        else
        {
            next = BaseProfile();
            reason = _manualProfile != null ? "Manual" : "Default";
        }

        if (force || !ReferenceEquals(next, _active)) _needApply = true;
        _active = next;
        _reason = reason;
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
    }
}
