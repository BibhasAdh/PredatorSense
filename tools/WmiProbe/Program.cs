using PredatorSense.Core.Hardware;

// WmiProbe — Phase 0 verification of AcerGamingFunction encodings on the PH317-53.
//   WmiProbe.exe              read-only: dump sensor / fan readings (safe)
//   WmiProbe.exe --write-test guarded fan writes (Max, Custom 40/80 %), always restores Auto
//   WmiProbe.exe --oc read    read Acer "Turbo/OC" profile state (GetGamingProfile 0x05/0x07)
//   WmiProbe.exe --oc turbo   Acer Turbo-key sequence from Linux acer-wmi: fans Max + SetGamingProfile 0x205, 0x207
//   WmiProbe.exe --oc normal  undo: SetGamingProfile 0x5, 0x7 + fans Auto
// Output is also written to probe-log.txt (oc-log.txt for --oc, appended) next to the exe.

var ocIndex = Array.IndexOf(args, "--oc");
if (ocIndex >= 0) return RunOc(ocIndex + 1 < args.Length ? args[ocIndex + 1] : "read");

var logPath = Path.Combine(AppContext.BaseDirectory, "probe-log.txt");
using var log = new StreamWriter(logPath, append: false) { AutoFlush = true };
void Out(string s) { Console.WriteLine(s); log.WriteLine(s); }

if (!AcerWmi.IsAvailable())
{
    Out("AcerGamingFunction WMI class not available.");
    Pause();
    return 1;
}

using var wmi = new AcerWmi();
bool writeTest = args.Contains("--write-test");

string Try(string method, ulong input)
{
    try { return $"0x{wmi.Invoke(method, input):X16}"; }
    catch (Exception ex) { return $"ERR {ex.GetType().Name}: {ex.Message}"; }
}

void DumpSensors(string label)
{
    Out($"--- {label} @ {DateTime.Now:HH:mm:ss} ---");
    foreach (byte cmd in new byte[] { 0x01, 0x02 })
    {
        WmiCommands.SensorReadCommand = cmd;
        foreach (Sensor s in Enum.GetValues<Sensor>())
        {
            var input = WmiCommands.SensorInput(s);
            string decoded = "";
            try
            {
                var raw = wmi.Invoke(WmiCommands.GetSysInfo, input);
                decoded = WmiCommands.TryDecodeSensor(raw, out var v) ? $"value={v}" : "status!=0";
                Out($"  cmd=0x{cmd:X2} {s,-11} in=0x{input:X4} out=0x{raw:X16} {decoded}");
            }
            catch (Exception ex) { Out($"  cmd=0x{cmd:X2} {s,-11} in=0x{input:X4} ERR {ex.Message}"); }
        }
    }
    WmiCommands.SensorReadCommand = 0x01;
}

Out($"WmiProbe  {DateTime.Now:yyyy-MM-dd HH:mm:ss}  mode={(writeTest ? "WRITE-TEST" : "read-only")}");

// ---- Read-only section ----
for (int i = 0; i < 3; i++)
{
    DumpSensors($"sample {i + 1}");
    Thread.Sleep(1000);
}

Out("--- fan behaviour / speed getters ---");
foreach (ulong inp in new ulong[] { 0x01, 0x04, 0x08, 0x09 })
{
    Out($"  GetGamingFanBehavior({inp:X}) = {Try(WmiCommands.GetFanBehavior, inp)}");
    Out($"  GetGamingFanSpeed({inp:X})    = {Try(WmiCommands.GetFanSpeed, inp)}");
}
Out("--- misc getters (informational) ---");
foreach (ulong inp in new ulong[] { 0x00, 0x01, 0x02 })
    Out($"  GetGamingFanTable({inp:X})    = {Try("GetGamingFanTable", inp)}");
foreach (ulong inp in new ulong[] { 0x00, 0x01, 0x0B })
{
    Out($"  GetGamingProfile({inp:X})     = {Try("GetGamingProfile", inp)}");
    Out($"  GetGamingMiscSetting({inp:X}) = {Try("GetGamingMiscSetting", inp)}");
}

if (!writeTest)
{
    Out("");
    Out("Read-only probe done. Re-run with --write-test to test fan control.");
    Out($"Log: {logPath}");
    Pause();
    return 0;
}

// ---- Write test (guarded) ----
void SetMode(Fan f, FanMode m)
{
    var input = WmiCommands.FanBehaviorInput(f, m);
    Out($"  SetGamingFanBehavior {f} {m} in=0x{input:X} -> {Try(WmiCommands.SetFanBehavior, input)}");
}
void SetDuty(Fan f, int pct)
{
    var input = WmiCommands.FanSpeedInput(f, pct);
    Out($"  SetGamingFanSpeed {f} {pct}% in=0x{input:X} -> {Try(WmiCommands.SetFanSpeed, input)}");
}
void RestoreAuto()
{
    Out("Restoring both fans to AUTO...");
    SetMode(Fan.Cpu, FanMode.Auto);
    SetMode(Fan.Gpu, FanMode.Auto);
}
void Watch(string label, int seconds)
{
    for (int i = 0; i < seconds; i += 2)
    {
        string Read(Sensor s)
        {
            try { return WmiCommands.TryDecodeSensor(wmi.Invoke(WmiCommands.GetSysInfo, WmiCommands.SensorInput(s)), out var v) ? v.ToString() : "?"; }
            catch { return "ERR"; }
        }
        string modes;
        try
        {
            var raw = wmi.Invoke(WmiCommands.GetFanBehavior, WmiCommands.FanBehaviorQueryAll);
            modes = WmiCommands.TryDecodeFanBehavior(raw, out var cm, out var gm) ? $"modes cpu={cm} gpu={gm} (0x{raw:X})" : $"modes ? (0x{raw:X})";
        }
        catch { modes = "modes ERR"; }
        Out($"  [{label}] CPU {Read(Sensor.CpuTemp)}°C {Read(Sensor.CpuFanRpm)} rpm | GPU {Read(Sensor.GpuTemp)}°C {Read(Sensor.GpuFanRpm)} rpm | {modes}");
        Thread.Sleep(2000);
    }
}

Console.CancelKeyPress += (_, e) => { RestoreAuto(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreAuto();

try
{
    Out("");
    Out("WRITE TEST: fans will change speed. Ctrl+C at any time restores AUTO.");
    Console.Write("Press Enter to start (or close window to abort)...");
    Console.ReadLine();

    Out("Step 1: CPU+GPU -> MAX for 10 s (fans should get loud)");
    SetMode(Fan.Cpu, FanMode.Max);
    SetMode(Fan.Gpu, FanMode.Max);
    Watch("max", 10);
    RestoreAuto();
    Watch("auto", 6);

    foreach (var pct in new[] { 40, 80 })
    {
        Out($"Step: CUSTOM {pct}% for 10 s");
        SetMode(Fan.Cpu, FanMode.Custom);
        SetMode(Fan.Gpu, FanMode.Custom);
        SetDuty(Fan.Cpu, pct);
        SetDuty(Fan.Gpu, pct);
        Watch($"custom {pct}%", 10);
    }
}
finally
{
    RestoreAuto();
    Watch("auto", 4);
}

Out($"Write test done. Log: {logPath}");
Pause();
return 0;

static int RunOc(string action)
{
    var path = Path.Combine(AppContext.BaseDirectory, "oc-log.txt");
    using var log = new StreamWriter(path, append: true) { AutoFlush = true };
    void Out(string s) { Console.WriteLine(s); log.WriteLine(s); }

    if (!AcerWmi.IsAvailable()) { Out("AcerGamingFunction WMI class not available."); Pause(); return 1; }
    using var wmi = new AcerWmi();
    string Call(string method, ulong input)
    {
        try { return $"0x{wmi.Invoke(method, input):X16}"; }
        catch (Exception ex) { return $"ERR {ex.Message}"; }
    }
    void Dump()
    {
        foreach (ulong i in new ulong[] { 0x01, 0x05, 0x07, 0x0B })
            Out($"  GetGamingProfile(0x{i:X}) = {Call("GetGamingProfile", i)}");
        Out($"  GetGamingFanBehavior(0x9) = {Call(WmiCommands.GetFanBehavior, WmiCommands.FanBehaviorQueryAll)}");
    }

    Out($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  --oc {action}");
    Out("Before:");
    Dump();

    switch (action)
    {
        case "read":
            break;
        case "turbo":
            // Fans first, so cooling is at full speed before any power increase.
            Out($"  SetGamingFanBehavior CPU Max -> {Call(WmiCommands.SetFanBehavior, WmiCommands.FanBehaviorInput(Fan.Cpu, FanMode.Max))}");
            Out($"  SetGamingFanBehavior GPU Max -> {Call(WmiCommands.SetFanBehavior, WmiCommands.FanBehaviorInput(Fan.Gpu, FanMode.Max))}");
            Out($"  SetGamingProfile(0x205) -> {Call("SetGamingProfile", 0x205)}");
            Out($"  SetGamingProfile(0x207) -> {Call("SetGamingProfile", 0x207)}");
            break;
        case "normal":
            Out($"  SetGamingProfile(0x5) -> {Call("SetGamingProfile", 0x5)}");
            Out($"  SetGamingProfile(0x7) -> {Call("SetGamingProfile", 0x7)}");
            Out($"  SetGamingFanBehavior CPU Auto -> {Call(WmiCommands.SetFanBehavior, WmiCommands.FanBehaviorInput(Fan.Cpu, FanMode.Auto))}");
            Out($"  SetGamingFanBehavior GPU Auto -> {Call(WmiCommands.SetFanBehavior, WmiCommands.FanBehaviorInput(Fan.Gpu, FanMode.Auto))}");
            break;
        default:
            Out("Unknown --oc action (use read | turbo | normal).");
            Pause();
            return 1;
    }

    if (action != "read")
    {
        Thread.Sleep(500);
        Out("After:");
        Dump();
    }
    Out($"Log: {path}");
    Pause();
    return 0;
}

static void Pause()
{
    Console.Write("Press Enter to exit...");
    Console.ReadLine();
}
