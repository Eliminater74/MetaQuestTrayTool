using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services.Diagnostics;

/// <summary>Link speed the port negotiated with the device, as reported by the hub driver.</summary>
public enum UsbNegotiatedSpeed
{
    Unknown,
    Low,
    Full,
    High,
    Super,
    SuperPlus
}

/// <summary>
/// One Meta USB device node with what Windows reports about its port. Read-only; filled by
/// <see cref="UsbTopologyReader"/> or by tests.
/// </summary>
public sealed record UsbDeviceObservation
{
    public required string InstanceId { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string? Description { get; init; }
    public string? Service { get; init; }
    public int? Port { get; init; }
    public string? HubInstanceId { get; init; }
    public int ExternalHubs { get; init; }
    public string? ControllerInstanceId { get; init; }
    public string? ControllerDescription { get; init; }

    /// <summary>bcdUSB from the device descriptor: the USB version the device supports, not the link it got.</summary>
    public ushort? DescriptorUsbVersion { get; init; }

    /// <summary>VID/PID in the descriptor the hub returned for <see cref="Port"/>; used to confirm the port mapping.</summary>
    public ushort? PortVendorId { get; init; }
    public ushort? PortProductId { get; init; }

    public UsbNegotiatedSpeed Speed { get; init; }
    public bool? PortSupportsUsb3 { get; init; }
    public bool? DeviceSuperSpeedCapable { get; init; }

    /// <summary>True when the hub port names a companion port (the other half of a USB 3 connector on xHCI).</summary>
    public bool? HasCompanionPort { get; init; }

    public bool? ConnectorIsTypeC { get; init; }
    public string? SpeedError { get; init; }
}

public enum UsbFindingLevel
{
    Info,
    Attention,
    Unavailable
}

public sealed record UsbFinding(UsbFindingLevel Level, string Text);

public sealed class UsbLinkReport
{
    public IReadOnlyList<UsbDeviceObservation> Devices { get; init; } = [];
    public IReadOnlyList<UsbFinding> Findings { get; init; } = [];
    public DateTimeOffset CheckedUtc { get; init; }

    public string ToDisplayText()
    {
        var text = new StringBuilder();
        text.AppendLine("USB Link check (read-only; nothing was changed) at " + CheckedUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + ":");
        foreach (var finding in Findings)
        {
            var marker = finding.Level switch
            {
                UsbFindingLevel.Attention => "! ",
                UsbFindingLevel.Unavailable => "? ",
                _ => "· "
            };
            text.AppendLine(marker + finding.Text);
        }

        foreach (var device in Devices)
        {
            text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  {device.Description ?? "Meta USB device"} — VID {device.VendorId:X4} PID {device.ProductId:X4}, port {(device.Port is int p ? p.ToString(CultureInfo.InvariantCulture) : "?")}, negotiated {UsbLinkDiagnostics.Describe(device.Speed)}, device supports USB {UsbLinkDiagnostics.FormatBcd(device.DescriptorUsbVersion)}, USB 3 socket {(device.PortSupportsUsb3 == true || device.HasCompanionPort == true ? "yes" : device.HasCompanionPort == false ? "no companion port" : "unknown")}{(device.ConnectorIsTypeC == true ? " (Type-C)" : string.Empty)}, external hubs {device.ExternalHubs}, controller {device.ControllerDescription ?? device.ControllerInstanceId ?? "unknown"}"));
        }

        text.Append("Negotiated link speed is the signalling rate the port and device agreed on. It is not a throughput measurement and does not prove a particular Link bitrate.");
        return text.ToString();
    }
}

/// <summary>
/// USB-001 / USB-002 interpretation. Pure: takes observations and the app's own headset context and produces
/// findings. It never claims cable quality, throughput, or a Link session from USB data alone.
/// </summary>
public static class UsbLinkDiagnostics
{
    /// <summary>Oculus VR (0x2833) and Meta Platforms Technologies (0x2BEC) vendor IDs, as already used by the Link probe.</summary>
    public static readonly IReadOnlySet<ushort> MetaVendorIds = new HashSet<ushort> { 0x2833, 0x2BEC };

    private static readonly Regex VidPid = new(@"VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParseVidPid(string? instanceId, out ushort vendorId, out ushort productId)
    {
        vendorId = 0;
        productId = 0;
        var match = VidPid.Match(instanceId ?? string.Empty);
        return match.Success
            && ushort.TryParse(match.Groups["vid"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vendorId)
            && ushort.TryParse(match.Groups["pid"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out productId);
    }

    /// <summary>The last segment of a USB instance ID is the device's USB serial when it has one (no '&amp;').</summary>
    public static string? SerialFromInstanceId(string? instanceId)
    {
        var parts = (instanceId ?? string.Empty).Split('\\');
        if (parts.Length < 3)
        {
            return null;
        }

        var last = parts[^1];
        return last.Length is > 0 and <= 64 && !last.Contains('&', StringComparison.Ordinal) ? last : null;
    }

    public static UsbNegotiatedSpeed Classify(byte? exSpeed, bool? operatingAtSuperSpeed, bool? operatingAtSuperSpeedPlus)
    {
        if (operatingAtSuperSpeedPlus == true)
        {
            return UsbNegotiatedSpeed.SuperPlus;
        }

        if (operatingAtSuperSpeed == true)
        {
            return UsbNegotiatedSpeed.Super;
        }

        return exSpeed switch
        {
            0 => UsbNegotiatedSpeed.Low,
            1 => UsbNegotiatedSpeed.Full,
            2 => UsbNegotiatedSpeed.High,
            3 => UsbNegotiatedSpeed.Super,
            _ => UsbNegotiatedSpeed.Unknown
        };
    }

    public static string Describe(UsbNegotiatedSpeed speed) => speed switch
    {
        UsbNegotiatedSpeed.SuperPlus => "USB 3.x SuperSpeedPlus (10 Gbps or more signalling)",
        UsbNegotiatedSpeed.Super => "USB 3.x SuperSpeed (5 Gbps signalling)",
        UsbNegotiatedSpeed.High => "USB 2.0 High Speed (480 Mbps signalling)",
        UsbNegotiatedSpeed.Full => "USB 1.1 Full Speed (12 Mbps)",
        UsbNegotiatedSpeed.Low => "USB 1.0 Low Speed (1.5 Mbps)",
        _ => "unknown"
    };

    public static string FormatBcd(ushort? bcd) => bcd is ushort value
        ? ((value >> 8) & 0xFF).ToString("X", CultureInfo.InvariantCulture) + "." + ((value >> 4) & 0x0F).ToString("X", CultureInfo.InvariantCulture)
        : "?";

    /// <summary>Host controller vendor from a PCI instance ID (PCI\VEN_xxxx&amp;DEV_xxxx…), for display only.</summary>
    public static string? ControllerVendor(string? controllerInstanceId)
    {
        var match = Regex.Match(controllerInstanceId ?? string.Empty, @"VEN_(?<v>[0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups["v"].Value.ToUpperInvariant() switch
        {
            "8086" => "Intel",
            "1022" => "AMD",
            "1B21" => "ASMedia",
            "1912" => "Renesas",
            "1106" => "VIA",
            "104C" => "Texas Instruments",
            "1B73" => "Fresco Logic",
            "10DE" => "NVIDIA",
            var other => "PCI vendor " + other
        };
    }

    public static UsbLinkReport Diagnose(
        IReadOnlyList<UsbDeviceObservation> devices,
        string? trustedSerial,
        bool? linkSessionActive,
        string? enumerationError,
        DateTimeOffset checkedUtc)
    {
        var findings = new List<UsbFinding>();
        if (enumerationError is not null)
        {
            findings.Add(new(UsbFindingLevel.Unavailable, "USB devices could not be listed: " + enumerationError));
            return new UsbLinkReport { Devices = devices, Findings = findings, CheckedUtc = checkedUtc };
        }

        var meta = devices.Where(device => MetaVendorIds.Contains(device.VendorId)).ToList();
        if (meta.Count == 0)
        {
            findings.Add(new(UsbFindingLevel.Info, "No Meta USB device is connected. A wireless session (Air Link, Virtual Desktop, Steam Link) does not use USB."));
            return new UsbLinkReport { Devices = devices, Findings = findings, CheckedUtc = checkedUtc };
        }

        if (meta.Count > 1)
        {
            findings.Add(new(UsbFindingLevel.Attention, $"{meta.Count} Meta USB devices are connected. Each is listed below; only one is the headset you use for Link."));
        }

        foreach (var device in meta)
        {
            var legacy = LegacyHeadsetDetector.Classify(device.VendorId, device.ProductId);
            var name = legacy == LegacyHeadsetKind.None
                ? device.Description ?? "Meta USB device"
                : LegacyHeadsetDetector.Detect([device]).Name + " (PC-connected headset)";
            if (legacy != LegacyHeadsetKind.None)
            {
                findings.Add(new(UsbFindingLevel.Info, name + " is connected. It renders on the PC over DisplayPort/HDMI; Link and ADB do not apply to it."));
            }

            var serial = SerialFromInstanceId(device.InstanceId);
            if (legacy == LegacyHeadsetKind.None && !string.IsNullOrWhiteSpace(trustedSerial))
            {
                findings.Add(string.Equals(serial, trustedSerial, StringComparison.OrdinalIgnoreCase)
                    ? new(UsbFindingLevel.Info, name + " is your trusted headset (USB serial matches).")
                    : new(UsbFindingLevel.Info, name + " could not be associated with your trusted headset" + (serial is null ? " (no USB serial in its device ID)." : " (different USB serial).")));
            }

            if (device.PortVendorId is ushort portVid && device.PortProductId is ushort portPid
                && (portVid != device.VendorId || portPid != device.ProductId))
            {
                findings.Add(new(UsbFindingLevel.Unavailable, name + ": the hub port reported a different device, so its speed is not shown."));
                continue;
            }

            switch (device.Speed)
            {
                case UsbNegotiatedSpeed.Super:
                case UsbNegotiatedSpeed.SuperPlus:
                    findings.Add(new(UsbFindingLevel.Info, name + ": " + Describe(device.Speed) + " negotiated."));
                    break;
                case UsbNegotiatedSpeed.High:
                    // On xHCI a USB 2-speed device sits on the connector's USB 2 half, which never reports USB 3 itself;
                    // only a companion port shows the socket is USB 3. Without one, nothing is claimed about the socket.
                    var usb3Socket = device.PortSupportsUsb3 == true || device.HasCompanionPort == true;
                    var hint = usb3Socket
                        ? " The socket has a USB 3 (SuperSpeed) side, so something in the path may be USB 2 only: commonly the cable, an adapter, a hub, or a front-panel header."
                        : device.DeviceSuperSpeedCapable == true || device.DescriptorUsbVersion >= 0x0300
                            ? " The headset reports USB 3 support. Try a USB 3 port directly on the PC and a USB 3 cable."
                            : string.Empty;
                    findings.Add(new(UsbFindingLevel.Attention, name + ": USB 2.0 connection detected; available bandwidth may limit Link quality or bitrate." + hint));
                    break;
                case UsbNegotiatedSpeed.Low:
                case UsbNegotiatedSpeed.Full:
                    findings.Add(new(UsbFindingLevel.Attention, name + ": " + Describe(device.Speed) + " negotiated, which is far below what Link needs."));
                    break;
                default:
                    findings.Add(new(UsbFindingLevel.Unavailable, name + ": connection speed unavailable" + (device.SpeedError is null ? "." : " (" + device.SpeedError + ").")));
                    break;
            }

            if (device.ExternalHubs > 0)
            {
                findings.Add(new(UsbFindingLevel.Info, $"{name} is connected through {device.ExternalHubs} external hub(s); other devices on that hub share its bandwidth."));
            }
        }

        var quests = meta.Count(device => !LegacyHeadsetDetector.IsLegacy(device));
        if (quests == 0)
        {
            // Only Rift-family devices: a Link session is not expected.
        }
        else if (linkSessionActive == false)
        {
            findings.Add(new(UsbFindingLevel.Info, "A headset is connected over USB, but no active Link session was detected. A USB connection alone (charging, ADB, file transfer) is not a Link stream."));
        }
        else if (linkSessionActive is null)
        {
            findings.Add(new(UsbFindingLevel.Unavailable, "Link session state could not be read."));
        }

        return new UsbLinkReport { Devices = devices, Findings = findings, CheckedUtc = checkedUtc };
    }
}
