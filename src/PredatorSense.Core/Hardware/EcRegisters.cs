namespace PredatorSense.Core.Hardware;

/// <summary>
/// Embedded-controller registers written through NBFC's ec-probe.
/// Register map from a PH315-53 config; verified on the PH317-53 (BIOS V1.12):
/// 0x83 reads 0x15 in the stock 45 W mode.
/// </summary>
public static class EcRegisters
{
    /// <summary>CPU power-mode register: 0x15 = 45 W (normal), 0x35 = 56 W (turbo).</summary>
    public const byte PowerModeRegister = 0x83;

    /// <summary>The only bit that differs between the 45 W and 56 W values.</summary>
    public const byte TurboBit = 0x20;

    public const byte NormalValue = 0x15;
    public const byte TurboValue = 0x35;

    /// <summary>Values we expect in 0x83. Anything else means unknown firmware state: never write.</summary>
    public static bool IsKnownPowerModeValue(byte value) => value is NormalValue or TurboValue;
}
