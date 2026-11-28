namespace MetaQuestTrayTool.Services.Diagnostics;

public enum LegacyHeadsetKind
{
    None,
    RiftDk1,
    RiftDk2,
    RiftCv1,
    RiftS
}

public sealed record LegacyHeadsetDetection(LegacyHeadsetKind Kind, string? Name)
{
    public bool Detected => Kind != LegacyHeadsetKind.None;

    /// <summary>
    /// Notice for the Quest-only pages. PC-side features (runtime, Debug Tool, profiles, audio, power, hotkeys,
    /// SteamVR, PC benchmarks) are not hidden; only what needs an Android headset is called out.
    /// </summary>
    public string Notice => Detected
        ? $"{Name} detected (PC-connected headset). It has no Android system and no ADB, so headset ADB settings, CPU/GPU levels, refresh, capture, and the Quest Link encode settings do not apply to it. PC-side features — Meta runtime, Oculus Debug Tool (supersampling, ASW), game profiles, OpenXR runtime, audio, power, hotkeys, SteamVR — still apply. Rift support is not yet confirmed on hardware."
        : string.Empty;
}

/// <summary>
/// LEG-001. Recognizes PC-connected Oculus Rift headsets from the Meta USB devices Windows lists (no ADB, no
/// network). Product IDs: DK1 0x0001, DK2 0x0021/0x2021 and CV1 0x0031 (+0x1031/0x2031/0x3031 interface
/// variants) are in the public usb.ids list; Rift S 0x0051 is community-reported (linux-hardware.org,
/// OpenHMD/Monado drivers) and still needs a tester's confirmation (HW-013). Sensors, audio, and hubs
/// (for example CV1 sensor 0x0211) are not headsets and are ignored.
/// </summary>
public static class LegacyHeadsetDetector
{
    private static readonly IReadOnlyDictionary<ushort, (LegacyHeadsetKind Kind, string Name)> Products = new Dictionary<ushort, (LegacyHeadsetKind, string)>
    {
        [0x0001] = (LegacyHeadsetKind.RiftDk1, "Rift DK1"),
        [0x0021] = (LegacyHeadsetKind.RiftDk2, "Rift DK2"),
        [0x2021] = (LegacyHeadsetKind.RiftDk2, "Rift DK2"),
        [0x0031] = (LegacyHeadsetKind.RiftCv1, "Rift"),
        [0x1031] = (LegacyHeadsetKind.RiftCv1, "Rift"),
        [0x2031] = (LegacyHeadsetKind.RiftCv1, "Rift"),
        [0x3031] = (LegacyHeadsetKind.RiftCv1, "Rift"),
        [0x0051] = (LegacyHeadsetKind.RiftS, "Rift S")
    };

    public static LegacyHeadsetKind Classify(ushort vendorId, ushort productId) =>
        vendorId == 0x2833 && Products.TryGetValue(productId, out var product) ? product.Kind : LegacyHeadsetKind.None;

    public static bool IsLegacy(UsbDeviceObservation device) => Classify(device.VendorId, device.ProductId) != LegacyHeadsetKind.None;

    public static LegacyHeadsetDetection Detect(IEnumerable<UsbDeviceObservation> devices)
    {
        foreach (var device in devices)
        {
            if (device.VendorId == 0x2833 && Products.TryGetValue(device.ProductId, out var product))
            {
                return new LegacyHeadsetDetection(product.Kind, product.Name);
            }
        }

        return new LegacyHeadsetDetection(LegacyHeadsetKind.None, null);
    }

    /// <summary>Local USB enumeration only; safe to call when a page becomes visible.</summary>
    public static LegacyHeadsetDetection DetectConnected()
    {
        var (devices, _) = UsbTopologyReader.ReadMetaDevices();
        return Detect(devices);
    }
}
