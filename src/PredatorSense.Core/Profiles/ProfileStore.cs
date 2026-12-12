using System.Text.Json;
using System.Text.Json.Serialization;

namespace PredatorSense.Core.Profiles;

/// <summary>Loads/saves settings as JSON. Corrupt files are backed up and replaced by defaults.</summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Path { get; }

    public ProfileStore(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PredatorSense", "profiles.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(Path)) return Defaults.CreateSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path), Options)
                           ?? throw new JsonException("null settings");
            return Sanitize(settings);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            File.Copy(Path, Path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
            return Defaults.CreateSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, Path, overwrite: true);
    }

    public static AppSettings Sanitize(AppSettings s)
    {
        s.Profiles = s.Profiles.Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        foreach (var p in s.Profiles)
        {
            p.CpuCurve ??= Defaults.BalancedCpu();
            p.GpuCurve ??= Defaults.BalancedGpu();
            p.CpuCurve.Normalize();
            p.GpuCurve.Normalize();
            p.Executables = (p.Executables ?? new()).Where(e => !string.IsNullOrWhiteSpace(e))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        if (s.Profiles.Count == 0) s.Profiles = Defaults.CreateSettings().Profiles;
        if (s.Find(s.DefaultProfile) is null) s.DefaultProfile = s.Profiles[0].Name;
        s.LastProfile = s.Find(s.LastProfile)?.Name;
        s.PollIntervalMs = Math.Clamp(s.PollIntervalMs, 500, 5000);
        return s;
    }
}
