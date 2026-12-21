namespace EarPC.Bluetooth;

/// <summary>
/// Shared constants for Nothing/CMF RFCOMM services and virtual web origin.
/// </summary>
public static class BluetoothProtocolConstants
{
    public static readonly Guid FastPairServiceUuid = new("df21fe2c-2515-4fdb-8886-f12c4d67927c");
    public static readonly Guid NothingSppServiceUuid = new("aeac4a03-dff5-498f-843a-34487cf133eb");

    public const string VirtualHost = "ear.local";
    public const string VirtualOrigin = "https://ear.local";
}
