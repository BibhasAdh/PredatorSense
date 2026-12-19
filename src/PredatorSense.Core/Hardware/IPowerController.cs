using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PredatorSense.Core.Hardware;

/// <summary>CPU power-limit mode (45 W normal / 56 W turbo). Methods throw on failure.</summary>
public interface IPowerController
{
    /// <summary>True if the EC is in 56 W mode.</summary>
    bool GetTurbo();
    void SetTurbo(bool on);
}

/// <summary>Drives EC register 0x83 through NBFC's ec-probe.exe (needs administrator rights).</summary>
public sealed partial class EcProbePowerController : IPowerController
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly Func<string[], (int ExitCode, string Output)> _run;
    private readonly object _lock = new();

    public string ExePath { get; }

    public EcProbePowerController(string exePath, Func<string[], (int ExitCode, string Output)>? runner = null)
    {
        ExePath = exePath;
        _run = runner ?? RunProcess;
    }

    public static IEnumerable<string> DefaultPaths()
    {
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var x64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Path.Combine(x86, "NoteBook FanControl", "ec-probe.exe");
        yield return Path.Combine(x64, "NoteBook FanControl", "ec-probe.exe");
        yield return Path.Combine(x64, "NBFC", "ec-probe.exe");
        yield return Path.Combine(x86, "NBFC", "ec-probe.exe");
    }

    /// <summary>The configured path if it exists, else the first default install location that exists.</summary>
    public static string? Locate(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        return DefaultPaths().FirstOrDefault(File.Exists);
    }

    /// <summary>Parses ec-probe read output such as "21 (0x15)".</summary>
    public static byte ParseReadOutput(string output)
    {
        var m = HexValue().Matches(output);
        if (m.Count == 0) throw new FormatException($"Unexpected ec-probe output: {output.Trim()}");
        return Convert.ToByte(m[^1].Groups[1].Value, 16);
    }

    public byte ReadRegister(byte register)
    {
        lock (_lock)
        {
            var (code, output) = _run(new[] { "read", $"0x{register:X2}" });
            if (code != 0) throw new InvalidOperationException($"ec-probe read failed ({code}): {output.Trim()}");
            return ParseReadOutput(output);
        }
    }

    public bool GetTurbo()
    {
        var v = ReadRegister(EcRegisters.PowerModeRegister);
        if (!EcRegisters.IsKnownPowerModeValue(v))
            throw new InvalidOperationException($"EC 0x83 has unexpected value 0x{v:X2}; turbo disabled for safety");
        return (v & EcRegisters.TurboBit) != 0;
    }

    public void SetTurbo(bool on)
    {
        lock (_lock)
        {
            var current = ReadRegister(EcRegisters.PowerModeRegister);
            if (!EcRegisters.IsKnownPowerModeValue(current))
                throw new InvalidOperationException($"EC 0x83 has unexpected value 0x{current:X2}; refusing to write");

            var target = (byte)(on ? current | EcRegisters.TurboBit : current & ~EcRegisters.TurboBit);
            if (target == current) return;

            var (code, output) = _run(new[] { "write", $"0x{EcRegisters.PowerModeRegister:X2}", $"0x{target:X2}" });
            if (code != 0) throw new InvalidOperationException($"ec-probe write failed ({code}): {output.Trim()}");

            var after = ReadRegister(EcRegisters.PowerModeRegister);
            if (after != target)
                throw new InvalidOperationException($"EC 0x83 write did not stick (wanted 0x{target:X2}, read 0x{after:X2})");
        }
    }

    private (int, string) RunProcess(string[] args)
    {
        var psi = new ProcessStartInfo(ExePath)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ec-probe");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(Timeout))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException("ec-probe timed out");
        }
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    [GeneratedRegex(@"0x([0-9A-Fa-f]{1,2})\b")]
    private static partial Regex HexValue();
}

/// <summary>Simulated EC register for tests and --fake mode.</summary>
public sealed class FakePowerController : IPowerController
{
    public byte Register { get; set; } = EcRegisters.NormalValue;
    public bool Fail { get; set; }
    public int Writes { get; private set; }

    public bool GetTurbo()
    {
        if (Fail) throw new InvalidOperationException("simulated ec-probe failure");
        return (Register & EcRegisters.TurboBit) != 0;
    }

    public void SetTurbo(bool on)
    {
        if (Fail) throw new InvalidOperationException("simulated ec-probe failure");
        var target = (byte)(on ? Register | EcRegisters.TurboBit : Register & ~EcRegisters.TurboBit);
        if (target == Register) return;
        Register = target;
        Writes++;
    }
}
