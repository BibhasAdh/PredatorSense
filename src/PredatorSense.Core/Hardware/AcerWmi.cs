using System.Management;

namespace PredatorSense.Core.Hardware;

/// <summary>
/// Raw access to root\WMI:AcerGamingFunction. Requires administrator rights.
/// All calls are serialized; the EC does not tolerate concurrent requests well.
/// </summary>
public sealed class AcerWmi : IDisposable
{
    private const string Namespace = @"root\WMI";
    private const string ClassName = "AcerGamingFunction";

    private readonly object _lock = new();
    private ManagementObject? _instance;

    public static bool IsAvailable()
    {
        try
        {
            using var cls = new ManagementClass(Namespace, ClassName, null);
            cls.Get();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private ManagementObject Instance
    {
        get
        {
            if (_instance != null) return _instance;
            var scope = new ManagementScope(Namespace);
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT * FROM {ClassName}"));
            foreach (ManagementObject mo in searcher.Get())
            {
                _instance = mo;
                return mo;
            }
            throw new InvalidOperationException($"No {ClassName} instance found (run as administrator?).");
        }
    }

    /// <summary>Invoke a method whose gmInput is UInt32 or UInt64 and gmOutput is UInt32 or UInt64.</summary>
    public ulong Invoke(string method, ulong input)
    {
        lock (_lock)
        {
            var inst = Instance;
            using var inParams = inst.GetMethodParameters(method);
            var inProp = inParams.Properties["gmInput"];
            inParams["gmInput"] = inProp.Type == CimType.UInt32 ? (object)(uint)input : input;
            using var outParams = inst.InvokeMethod(method, inParams, null);
            var value = outParams?["gmOutput"];
            return value switch
            {
                null => throw new InvalidOperationException($"{method} returned no gmOutput"),
                ulong u64 => u64,
                uint u32 => u32,
                _ => Convert.ToUInt64(value),
            };
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _instance?.Dispose();
            _instance = null;
        }
    }
}
