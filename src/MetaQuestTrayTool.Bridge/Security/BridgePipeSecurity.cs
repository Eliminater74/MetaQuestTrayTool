using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Bridge.Security;

/// <summary>How the backend endpoint is secured, chosen from the backend's own token.</summary>
public enum BridgeEndpointLayout
{
    /// <summary>
    /// Elevated backend: owner BUILTIN\Administrators (a medium-integrity process cannot create an object it does not
    /// own as Administrators, so clients can prove the endpoint is elevated); Administrators may create instances; the
    /// interactive user may only read and write data, read attributes and read the descriptor.
    /// </summary>
    ElevatedBackend,

    /// <summary>
    /// Unelevated backend (tray started with --no-elevate or declined UAC): the user owns the pipe and needs the
    /// instance-creation right to create the backend's own instances. Privileged operations are unavailable.
    /// </summary>
    UnelevatedBackend
}

/// <summary>Raised when the backend cannot own its endpoint (name taken, or instances created by someone else).</summary>
public sealed class BridgeEndpointException(string message, int win32Error) : Exception(message)
{
    public int Win32Error { get; } = win32Error;
}

/// <summary>
/// Security descriptors and native creation of the backend endpoint. Every ACE is explicit; nothing inherits the
/// default named-pipe DACL (which grants Everyone read access).
/// </summary>
public static class BridgePipeSecurity
{
    /// <summary>
    /// Medium mandatory label with no-write-up and no-read-up: Low-integrity and AppContainer processes (browser
    /// sandboxes, for example) cannot open the pipe, even running as the same user. A pipe created by an elevated
    /// process is otherwise labelled High and medium clients could not write to it.
    /// </summary>
    public const string MediumLabel = "S:(ML;;NWNR;;;ME)";

    /// <summary>Client rights as an SDDL hex mask (see <see cref="BridgeNative.ClientAccess"/>).</summary>
    public static string ClientAccessMask => "0x" + BridgeNative.ClientAccess.ToString("x", System.Globalization.CultureInfo.InvariantCulture);

    public static string BuildSddl(BridgeEndpointLayout layout, SecurityIdentifier user)
    {
        ArgumentNullException.ThrowIfNull(user);
        // NU = NETWORK: deny first, so a remote logon of the same account is refused by the DACL itself as well as by
        // PIPE_REJECT_REMOTE_CLIENTS and the backend's token check.
        return layout switch
        {
            BridgeEndpointLayout.ElevatedBackend =>
                $"O:BAD:P(D;;GA;;;NU)(A;;GA;;;BA)(A;;{ClientAccessMask};;;{user.Value}){MediumLabel}",
            _ =>
                $"D:P(D;;GA;;;NU)(A;;GA;;;{user.Value}){MediumLabel}"
        };
    }

    public static BridgeEndpointLayout LayoutFor(BridgeTokenIdentity backend) =>
        backend.Elevated ? BridgeEndpointLayout.ElevatedBackend : BridgeEndpointLayout.UnelevatedBackend;

    // GENERIC_WRITE would include FILE_CREATE_PIPE_INSTANCE and is refused by the elevated layout.
    // Identification lets the server read the client's token without granting impersonation rights.
    public static NamedPipeClientStream? OpenLocalClient(string pipeName, out int error)
    {
        var handle = BridgeNative.CreateFile(@"\\.\pipe\" + pipeName, BridgeNative.ClientAccess, 0, IntPtr.Zero,
            BridgeNative.OpenExisting,
            BridgeNative.FileFlagOverlapped | BridgeNative.SecuritySqosPresent | BridgeNative.SecurityIdentification, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            error = Marshal.GetLastWin32Error();
            handle.Dispose();
            return null;
        }
        try
        {
            error = 0;
            return new NamedPipeClientStream(PipeDirection.InOut, isAsync: true, isConnected: true, handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static bool ClientDisconnected(IOException exception) =>
        (exception.HResult & 0xffff) is 109 or 232 or 233; // ERROR_BROKEN_PIPE, ERROR_NO_DATA, ERROR_PIPE_NOT_CONNECTED

    /// <summary>
    /// Creates all <paramref name="count"/> instances of <paramref name="pipeName"/> now. The first uses
    /// FILE_FLAG_FIRST_PIPE_INSTANCE, so creation fails if any other process already holds the name; once all
    /// instances exist the pipe is at its maximum and nobody (this process included) can add an instance. Instances
    /// are reused with DisconnectNamedPipe, never closed and recreated while the backend runs.
    /// </summary>
    public static List<NamedPipeServerStream> CreateServerInstances(string pipeName, string sddl, int count)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        if (count is < 1 or > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var descriptor = new RawSecurityDescriptor(sddl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        var created = new List<NamedPipeServerStream>(count);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var attributes = new BridgeNative.SecurityAttributes
                {
                    Length = Marshal.SizeOf<BridgeNative.SecurityAttributes>(),
                    SecurityDescriptor = pinned.AddrOfPinnedObject(),
                    InheritHandle = 0
                };
                var openMode = BridgeNative.PipeAccessDuplex | BridgeNative.FileFlagOverlapped
                               | (i == 0 ? BridgeNative.FileFlagFirstPipeInstance : 0);
                var pipeMode = BridgeNative.PipeTypeByte | BridgeNative.PipeReadModeByte | BridgeNative.PipeWait
                               | BridgeNative.PipeRejectRemoteClients;
                var handle = BridgeNative.CreateNamedPipe(
                    @"\\.\pipe\" + pipeName,
                    openMode,
                    pipeMode,
                    (uint)count,
                    4096,
                    4096,
                    0,
                    ref attributes);
                if (handle.IsInvalid)
                {
                    var error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    throw new BridgeEndpointException(
                        i == 0
                            ? $"The bridge endpoint name is already held by another process (Win32 {error}). The bridge was not started."
                            : $"Instance {i + 1} of {count} of the bridge endpoint could not be created (Win32 {error}); another process may be creating instances. The bridge was not started.",
                        error);
                }

                if (i == 0)
                {
                    ApplyMediumLabel(handle);
                }

                created.Add(new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle));
            }

            return created;
        }
        catch
        {
            foreach (var instance in created)
            {
                instance.Dispose();
            }

            throw;
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>
    /// Sets the mandatory label on the new pipe explicitly as well (instances share one descriptor), as the overlay
    /// pipe does, so the endpoint's label never depends on how the creation descriptor's SACL was handled for an
    /// elevated or unelevated creator. Fails closed: an endpoint whose label cannot be set is not used.
    /// </summary>
    private static void ApplyMediumLabel(SafePipeHandle handle)
    {
        var label = new RawSecurityDescriptor(MediumLabel);
        var bytes = new byte[label.BinaryLength];
        label.GetBinaryForm(bytes, 0);
        if (!BridgeNative.SetKernelObjectSecurity(handle, BridgeNative.LabelSecurityInformation, bytes))
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new BridgeEndpointException($"The bridge endpoint could not be given its integrity label (Win32 {error}). The bridge was not started.", error);
        }
    }

    /// <summary>
    /// Returns a server instance to the listening state for its next client without closing it (closing and
    /// recreating would reopen a slot another process could take). .NET's Disconnect handles Connected and Broken;
    /// when a client came and went before the wait completed .NET still considers the instance waiting and refuses,
    /// so the instance is reset in Windows directly. False when the instance is unusable.
    /// </summary>
    public static bool TryResetServerInstance(NamedPipeServerStream instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        try
        {
            instance.Disconnect();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            try
            {
                return BridgeNative.DisconnectNamedPipe(instance.SafePipeHandle)
                       || Marshal.GetLastWin32Error() == BridgeNative.ErrorPipeNotConnected;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>Reads owner, DACL and label of a pipe handle as the operating system stores them.</summary>
    public static RawSecurityDescriptor ReadDescriptor(SafePipeHandle handle, bool includeLabel = true)
    {
        var info = BridgeNative.OwnerSecurityInformation | BridgeNative.DaclSecurityInformation
                   | (includeLabel ? BridgeNative.LabelSecurityInformation : 0);
        var error = BridgeNative.GetSecurityInfo(handle, BridgeNative.SeKernelObject, info, out _, out _, out _, out _, out var descriptor);
        if (error != 0)
        {
            throw new BridgeEndpointException($"The pipe security descriptor could not be read (Win32 {error}).", (int)error);
        }

        try
        {
            var length = BridgeNative.GetSecurityDescriptorLength(descriptor);
            var bytes = new byte[length];
            Marshal.Copy(descriptor, bytes, 0, length);
            return new RawSecurityDescriptor(bytes, 0);
        }
        finally
        {
            BridgeNative.LocalFree(descriptor);
        }
    }
}
