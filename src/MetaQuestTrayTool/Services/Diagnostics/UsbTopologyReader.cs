using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Services.Diagnostics;

/// <summary>
/// Reads Meta USB device nodes and their port speed with documented Windows interfaces only:
/// SetupAPI (GUID_DEVINTERFACE_USB_DEVICE), CfgMgr32 (parent walk, hub interface list), and the hub IOCTLs
/// IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX / _EX_V2 (usbioctl.h), the same calls Microsoft's USBView uses.
/// No device is reset, re-enumerated, powered, or written to; nothing needs administrator rights. Any failure
/// leaves the affected value unknown with the reason.
/// </summary>
public static class UsbTopologyReader
{
    private static readonly Guid UsbDeviceInterface = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    private static readonly Guid UsbHubInterface = new("F18A0E88-C30C-11D0-8815-00A0C906BED8");
    private const int DigcfPresent = 0x2;
    private const int DigcfDeviceInterface = 0x10;
    private const uint SpdrpDeviceDesc = 0x00;
    private const uint SpdrpService = 0x04;
    private const uint SpdrpAddress = 0x1C;
    private const uint CmDrpDeviceDesc = 0x01;
    private const uint CmDrpFriendlyName = 0x0D;
    private const int CrSuccess = 0;
    private const uint IoctlNodeConnectionInformationEx = 0x220448;
    private const uint IoctlNodeConnectionInformationExV2 = 0x22045C;
    private const uint IoctlPortConnectorProperties = 0x220458;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;

    public static (IReadOnlyList<UsbDeviceObservation> Devices, string? Error) ReadMetaDevices() =>
        ReadDevices(vid => UsbLinkDiagnostics.MetaVendorIds.Contains(vid));

    /// <summary>Same read for any vendor filter; used by host smoke checks against non-Meta devices.</summary>
    internal static (IReadOnlyList<UsbDeviceObservation> Devices, string? Error) ReadDevices(Func<ushort, bool> includeVendor)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ([], "USB topology is read only on Windows.");
        }

        var guid = UsbDeviceInterface;
        var set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == new IntPtr(-1))
        {
            return ([], "SetupDiGetClassDevs failed (Win32 " + Marshal.GetLastWin32Error() + ").");
        }

        var devices = new List<UsbDeviceObservation>();
        try
        {
            var data = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf<SpDevinfoData>() };
            for (uint index = 0; index < 512 && SetupDiEnumDeviceInfo(set, index, ref data); index++)
            {
                var instanceId = InstanceId(set, ref data);
                if (!UsbLinkDiagnostics.TryParseVidPid(instanceId, out var vid, out var pid) || !includeVendor(vid))
                {
                    continue;
                }

                devices.Add(Observe(set, ref data, instanceId!, vid, pid));
            }
        }
        catch (Exception ex) when (ex is Win32Exception or EntryPointNotFoundException or DllNotFoundException)
        {
            return (devices, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return (devices, null);
    }

    private static UsbDeviceObservation Observe(IntPtr set, ref SpDevinfoData data, string instanceId, ushort vid, ushort pid)
    {
        var description = RegistryString(set, ref data, SpdrpDeviceDesc);
        var service = RegistryString(set, ref data, SpdrpService);
        var port = RegistryDword(set, ref data, SpdrpAddress);
        string? hubId = null;
        string? controllerId = null;
        string? controllerDescription = null;
        var externalHubs = 0;
        if (CM_Get_Parent(out var parent, data.DevInst, 0) == CrSuccess)
        {
            hubId = DeviceId(parent);
            var node = parent;
            for (var depth = 0; depth < 16; depth++)
            {
                var id = DeviceId(node);
                if (id is null)
                {
                    break;
                }

                if (id.StartsWith("USB\\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
                {
                    // Root hub belongs to the controller; not an external hub.
                }
                else if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
                {
                    externalHubs++;
                }
                else
                {
                    controllerId = id;
                    controllerDescription = NodeString(node, CmDrpFriendlyName) ?? NodeString(node, CmDrpDeviceDesc);
                    break;
                }

                if (CM_Get_Parent(out var next, node, 0) != CrSuccess)
                {
                    break;
                }

                node = next;
            }
        }

        var observation = new UsbDeviceObservation
        {
            InstanceId = instanceId,
            VendorId = vid,
            ProductId = pid,
            Description = description,
            Service = service,
            Port = port is int value && value > 0 ? value : null,
            HubInstanceId = hubId,
            ExternalHubs = externalHubs,
            ControllerInstanceId = controllerId,
            ControllerDescription = controllerDescription is null ? UsbLinkDiagnostics.ControllerVendor(controllerId) : controllerDescription
        };

        if (hubId is null || observation.Port is null)
        {
            return observation with { SpeedError = hubId is null ? "parent hub not found" : "port number not reported" };
        }

        return QueryPort(observation, hubId, observation.Port.Value);
    }

    private static UsbDeviceObservation QueryPort(UsbDeviceObservation observation, string hubId, int port)
    {
        var hubPath = HubInterfacePath(hubId);
        if (hubPath is null)
        {
            return observation with { SpeedError = "hub interface not found" };
        }

        using var hub = CreateFile(hubPath, GenericWrite, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (hub.IsInvalid)
        {
            return observation with { SpeedError = "hub could not be opened (Win32 " + Marshal.GetLastWin32Error() + ")" };
        }

        // USB_NODE_CONNECTION_INFORMATION_EX is byte-packed (usbioctl.h). Fixed part: ConnectionIndex(4),
        // USB_DEVICE_DESCRIPTOR(18), CurrentConfigurationValue(1), Speed(1), DeviceIsHub(1), DeviceAddress(2),
        // NumberOfOpenPipes(4), ConnectionStatus(4); a pipe list follows.
        var ex = new byte[512];
        BitConverter.TryWriteBytes(ex.AsSpan(0, 4), (uint)port);
        byte? speed = null;
        ushort? bcd = null;
        ushort? portVid = null;
        ushort? portPid = null;
        string? error = null;
        if (DeviceIoControl(hub, IoctlNodeConnectionInformationEx, ex, ex.Length, ex, ex.Length, out var returned, IntPtr.Zero) && returned >= 35)
        {
            bcd = BitConverter.ToUInt16(ex, 4 + 2);
            portVid = BitConverter.ToUInt16(ex, 4 + 8);
            portPid = BitConverter.ToUInt16(ex, 4 + 10);
            speed = ex[23];
            var status = BitConverter.ToUInt32(ex, 31);
            if (status != 1)
            {
                // USB_CONNECTION_STATUS: 1 = DeviceConnected.
                error = "port status " + status;
            }
        }
        else
        {
            error = "IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX failed (Win32 " + Marshal.GetLastWin32Error() + ")";
        }

        // USB_NODE_CONNECTION_INFORMATION_EX_V2: ConnectionIndex, Length, SupportedUsbProtocols (in: what the caller
        // understands; out: what the port supports), Flags (bit0 operating at SuperSpeed or higher, bit1 SuperSpeed
        // capable, bit2 operating at SuperSpeedPlus or higher). Available on Windows 8 and later.
        var v2 = new byte[16];
        BitConverter.TryWriteBytes(v2.AsSpan(0, 4), (uint)port);
        BitConverter.TryWriteBytes(v2.AsSpan(4, 4), 16u);
        BitConverter.TryWriteBytes(v2.AsSpan(8, 4), 0x7u);
        bool? superSpeed = null;
        bool? superSpeedPlus = null;
        bool? portUsb3 = null;
        bool? capable = null;
        if (DeviceIoControl(hub, IoctlNodeConnectionInformationExV2, v2, v2.Length, v2, v2.Length, out var returnedV2, IntPtr.Zero) && returnedV2 >= 16)
        {
            var protocols = BitConverter.ToUInt32(v2, 8);
            var flags = BitConverter.ToUInt32(v2, 12);
            portUsb3 = (protocols & 0x4) != 0;
            superSpeed = (flags & 0x1) != 0;
            capable = (flags & 0x2) != 0;
            superSpeedPlus = (flags & 0x4) != 0;
        }

        // USB_PORT_CONNECTOR_PROPERTIES: ConnectionIndex(4), ActualLength(4), UsbPortProperties(4), CompanionIndex(2),
        // CompanionPortNumber(2), companion hub name. A USB 3 connector on xHCI is two hub ports (USB 2 and SuperSpeed)
        // that name each other as companions, so a USB 2-speed device on a port with a companion is in a USB 3 socket.
        bool? hasCompanion = null;
        bool? typeC = null;
        var connector = new byte[512];
        BitConverter.TryWriteBytes(connector.AsSpan(0, 4), (uint)port);
        if (DeviceIoControl(hub, IoctlPortConnectorProperties, connector, connector.Length, connector, connector.Length, out var returnedConnector, IntPtr.Zero) && returnedConnector >= 16)
        {
            var properties = BitConverter.ToUInt32(connector, 8);
            hasCompanion = BitConverter.ToUInt16(connector, 14) != 0;
            typeC = (properties & 0x8) != 0;
        }

        return observation with
        {
            Speed = error is null ? UsbLinkDiagnostics.Classify(speed, superSpeed, superSpeedPlus) : UsbNegotiatedSpeed.Unknown,
            HasCompanionPort = hasCompanion,
            ConnectorIsTypeC = typeC,
            DescriptorUsbVersion = bcd,
            PortVendorId = portVid,
            PortProductId = portPid,
            PortSupportsUsb3 = portUsb3,
            DeviceSuperSpeedCapable = capable,
            SpeedError = error
        };
    }

    private static string? HubInterfacePath(string hubId)
    {
        var guid = UsbHubInterface;
        if (CM_Get_Device_Interface_List_Size(out var length, ref guid, hubId, 0) != CrSuccess || length <= 1)
        {
            return null;
        }

        var buffer = new char[length];
        if (CM_Get_Device_Interface_List(ref guid, hubId, buffer, length, 0) != CrSuccess)
        {
            return null;
        }

        var text = new string(buffer);
        var end = text.IndexOf('\0');
        var first = end < 0 ? text : text[..end];
        return first.Length == 0 ? null : first;
    }

    private static string? InstanceId(IntPtr set, ref SpDevinfoData data)
    {
        var builder = new StringBuilder(512);
        return SetupDiGetDeviceInstanceId(set, ref data, builder, builder.Capacity, out _) ? builder.ToString() : null;
    }

    private static string? RegistryString(IntPtr set, ref SpDevinfoData data, uint property)
    {
        var buffer = new byte[1024];
        if (!SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, buffer, (uint)buffer.Length, out var required) || required < 2)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(required, (uint)buffer.Length)).TrimEnd('\0');
        return text.Length == 0 ? null : text;
    }

    private static int? RegistryDword(IntPtr set, ref SpDevinfoData data, uint property)
    {
        var buffer = new byte[4];
        return SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, buffer, 4, out var required) && required == 4
            ? BitConverter.ToInt32(buffer, 0)
            : null;
    }

    private static string? DeviceId(uint node)
    {
        var builder = new StringBuilder(512);
        return CM_Get_Device_ID(node, builder, builder.Capacity, 0) == CrSuccess ? builder.ToString() : null;
    }

    private static string? NodeString(uint node, uint property)
    {
        var buffer = new byte[1024];
        var length = (uint)buffer.Length;
        if (CM_Get_DevNode_Registry_Property(node, property, out _, buffer, ref length, 0) != CrSuccess || length < 2)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(length, (uint)buffer.Length)).TrimEnd('\0');
        return text.Length == 0 ? null : text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SpDevinfoData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstanceIdW")]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SpDevinfoData data, StringBuilder id, int size, out int required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceRegistryPropertyW")]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SpDevinfoData data, uint property, out uint type, byte[] buffer, uint size, out uint required);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")]
    private static extern int CM_Get_Device_ID(uint node, StringBuilder buffer, int length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_Registry_PropertyW")]
    private static extern int CM_Get_DevNode_Registry_Property(uint node, uint property, out uint type, byte[] buffer, ref uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid interfaceClass, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static extern int CM_Get_Device_Interface_List(ref Guid interfaceClass, string deviceId, char[] buffer, int length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
