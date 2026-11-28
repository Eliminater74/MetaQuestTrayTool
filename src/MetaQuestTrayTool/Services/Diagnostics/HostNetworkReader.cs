using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace MetaQuestTrayTool.Services.Diagnostics;

/// <summary>
/// Read-only host network observations: System.Net.NetworkInformation for interfaces and negotiated link speed,
/// iphlpapi GetBestInterface for the route toward the headset, and the Native Wifi API (wlanapi) for the PC's Wi-Fi
/// link. No packet is sent, no scan is requested, and no setting is changed.
/// </summary>
public static class HostNetworkReader
{
    public static (IReadOnlyList<HostInterfaceInfo> Interfaces, string? Error) ReadInterfaces()
    {
        try
        {
            var result = new List<HostInterfaceInfo>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var properties = nic.GetIPProperties();
                int index;
                try
                {
                    index = properties.GetIPv4Properties()?.Index ?? -1;
                }
                catch (NetworkInformationException)
                {
                    index = -1;
                }

                var unicast = properties.UnicastAddresses.Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork).ToList();
                var type = nic.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Wireless80211 => HostLinkType.WiFi,
                    NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => HostLinkType.Ethernet,
                    _ => HostLinkType.Other
                };
                var description = nic.Description;
                result.Add(new HostInterfaceInfo(
                    index,
                    nic.Name,
                    description,
                    type,
                    nic.Speed > 0 ? nic.Speed : null,
                    unicast.Select(address => address.Address).ToList(),
                    unicast.Select(address => address.PrefixLength).ToList(),
                    properties.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)),
                    LooksVirtual(description)));
            }

            return (result, null);
        }
        catch (NetworkInformationException ex)
        {
            return ([], ex.Message);
        }
    }

    /// <summary>Hyper-V, VPN, VirtualBox, VMware and similar adapters are listed but not chosen as the default.</summary>
    internal static bool LooksVirtual(string? description)
    {
        var text = description ?? string.Empty;
        return new[] { "Hyper-V", "Virtual", "VPN", "VirtualBox", "VMware", "TAP-", "WireGuard", "Tailscale", "ZeroTier", "Loopback", "Wi-Fi Direct" }
            .Any(token => text.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Interface index Windows would use to send to <paramref name="destination"/>; null when unknown.</summary>
    public static int? BestInterfaceFor(IPAddress? destination)
    {
        if (destination is null || destination.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        var bytes = destination.GetAddressBytes();
        var address = BitConverter.ToUInt32(bytes, 0);
        return GetBestInterface(address, out var index) == 0 ? (int)index : null;
    }

    public static HostWifiInfo? ReadWifi()
    {
        IntPtr client = IntPtr.Zero;
        IntPtr list = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0)
            {
                return new HostWifiInfo(null, null, null, null, null, null, false, "the WLAN service is not available");
            }

            if (WlanEnumInterfaces(client, IntPtr.Zero, out list) != 0)
            {
                return new HostWifiInfo(null, null, null, null, null, null, false, "no Wi-Fi interface");
            }

            // WLAN_INTERFACE_INFO_LIST: dwNumberOfItems, dwIndex, then WLAN_INTERFACE_INFO entries of 532 bytes
            // (GUID, WCHAR[256] description, WLAN_INTERFACE_STATE).
            var count = Marshal.ReadInt32(list, 0);
            for (var i = 0; i < count && i < 16; i++)
            {
                var entry = list + 8 + i * 532;
                var guid = Marshal.PtrToStructure<Guid>(entry);
                var state = Marshal.ReadInt32(entry, 16 + 512);
                if (state != 1)
                {
                    // wlan_interface_state_connected = 1
                    continue;
                }

                return QueryConnection(client, guid);
            }

            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return new HostWifiInfo(null, null, null, null, null, null, false, "the Native Wifi API is not installed");
        }
        finally
        {
            if (list != IntPtr.Zero)
            {
                WlanFreeMemory(list);
            }

            if (client != IntPtr.Zero)
            {
                WlanCloseHandle(client, IntPtr.Zero);
            }
        }
    }

    private static HostWifiInfo QueryConnection(IntPtr client, Guid guid)
    {
        IntPtr data = IntPtr.Zero;
        try
        {
            // wlan_intf_opcode_current_connection = 7 → WLAN_CONNECTION_ATTRIBUTES. WLAN_ASSOCIATION_ATTRIBUTES starts at
            // 520 (after state, mode, WCHAR[256] profile): DOT11_SSID (36), BSS type (4), BSSID (6, padded to 8), then
            // dot11PhyType @568, uDot11PhyIndex @572, wlanSignalQuality @576, ulRxRate @580, ulTxRate @584 (kbps).
            var status = WlanQueryInterface(client, ref guid, 7, IntPtr.Zero, out var size, out data, out _);
            if (status != 0 || size < 588)
            {
                return new HostWifiInfo(null, null, null, null, null, null, false,
                    status == 5 ? "access denied (Windows location permission may be required for Wi-Fi details)" : "connection attributes not available (error " + status + ")");
            }

            var phy = (uint)Marshal.ReadInt32(data, 568);
            var quality = Marshal.ReadInt32(data, 576);
            var rx = (uint)Marshal.ReadInt32(data, 580);
            var tx = (uint)Marshal.ReadInt32(data, 584);
            WlanFreeMemory(data);
            data = IntPtr.Zero;

            int? channel = null;
            if (WlanQueryInterface(client, ref guid, 8, IntPtr.Zero, out var channelSize, out data, out _) == 0 && channelSize >= 4)
            {
                var value = Marshal.ReadInt32(data);
                channel = value is > 0 and < 256 ? value : null;
            }

            var standard = NetworkDiagnostics.PhyName(phy);
            var (band, inferred) = NetworkDiagnostics.HostBand(channel, standard);
            return new HostWifiInfo(
                standard,
                quality is >= 0 and <= 100 ? quality : null,
                rx > 0 ? rx : null,
                tx > 0 ? tx : null,
                channel,
                band,
                inferred,
                null);
        }
        finally
        {
            if (data != IntPtr.Zero)
            {
                WlanFreeMemory(data);
            }
        }
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destinationAddress, out uint bestIfIndex);

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out int dataSize, out IntPtr data, out int valueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memory);
}
