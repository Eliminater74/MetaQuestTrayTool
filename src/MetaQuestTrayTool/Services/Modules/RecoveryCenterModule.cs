using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using MetaQuestTrayTool.Bridge.Recovery;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Services.Modules;

internal sealed class RecoveryCenterModule : IOnDemandModule
{
    private readonly Action<string?> _closed;
    private SemaphoreSlim? _focus;

    internal RecoveryCenterModule(Action<string?> closed) => _closed = closed;

    public string Name => "Update Recovery Center";

    private static string Executable => Path.Combine(AppContext.BaseDirectory, RecoveryLaunchWire.DirectoryName, RecoveryLaunchWire.ExeName);

    public string? CheckAvailability() => CheckCompanion(Executable, RecoveryLaunchWire.BuildOf(typeof(App).Assembly));

    internal static string? CheckCompanion(string executable, string hostBuild)
    {
        if (!File.Exists(executable))
            return "The integrated Recovery Center executable is missing.";
        try
        {
            return string.Equals(FileVersionInfo.GetVersionInfo(executable).ProductVersion, hostBuild, StringComparison.Ordinal)
                ? null : "The Recovery Center executable is from a different or unrecognized build. Reinstall the matching tray and companion package.";
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return "The Recovery Center build could not be verified.";
        }
    }

    internal void Focus()
    {
        var focus = _focus;
        if (focus is null)
            return;
        try { focus.Release(); }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    public void Activate(CancellationToken lifetime)
    {
        var focus = new SemaphoreSlim(0, 1);
        _focus = focus;
        _ = Task.Run(() => RunAsync(focus, lifetime));
    }

    public void Deactivate() => _focus = null;

    private async Task RunAsync(SemaphoreSlim focus, CancellationToken lifetime)
    {
        string? failure = null;
        try
        {
            using (focus)
                await LaunchAndServeAsync(focus, lifetime).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException
            or UnauthorizedAccessException or ArgumentException or OperationCanceledException)
        {
            failure = "The Recovery Center could not establish a session (" + ex.GetType().Name + ").";
        }
        finally { _closed(failure); }
    }

    private static async Task LaunchAndServeAsync(SemaphoreSlim focus, CancellationToken lifetime)
    {
        lifetime.ThrowIfCancellationRequested();
        var identity = BridgeTokenInspector.CurrentProcess();
        var ticket = RecoveryLaunchTicket.Issue(RecoveryLaunchWire.BuildOf(typeof(App).Assembly),
            Environment.ProcessId, identity.SessionId, DateTimeOffset.UtcNow);
        var sddl = BridgePipeSecurity.BuildSddl(BridgePipeSecurity.LayoutFor(identity), identity.User);
        using var server = BridgePipeSecurity.CreateServerInstances(ticket.PipeName, sddl, 1).Single();
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        startup.CancelAfter(RecoveryLaunchWire.Timeout);
        var executable = Executable;
        using var child = await StartChildAsync(identity.Elevated, executable, ticket, startup.Token).ConfigureAwait(false);
        var authorization = new RecoveryLaunchAuthorization(ticket, child.Id, executable, identity);

        try
        {
            while (!child.HasExited)
            {
                try
                {
                    await server.WaitForConnectionAsync(startup.Token).ConfigureAwait(false);
                    var attempted = await RecoveryLaunchWire.ReadAsync(server, TimeSpan.FromSeconds(1), startup.Token).ConfigureAwait(false);
                    if (authorization.TryAccept(BridgeClientAuthorization.CaptureClient(server.SafePipeHandle), attempted, DateTimeOffset.UtcNow))
                    {
                        await server.WriteAsync(RecoveryLaunchWire.ServerProof(ticket.Secret), startup.Token).ConfigureAwait(false);
                        await RunSessionAsync(server, focus, lifetime).ConfigureAwait(false);
                        return;
                    }
                }
                catch (IOException ex) when (BridgePipeSecurity.ClientDisconnected(ex)) { }

                if (!BridgePipeSecurity.TryResetServerInstance(server))
                    throw new IOException("Recovery endpoint disconnected.");
            }
            throw new InvalidOperationException("Recovery Center exited during authentication.");
        }
        finally
        {
            server.Dispose();
            // Keep ownership until the child actually exits. Closing the pipe requests cancellation but
            // never kills the process, including during verification after an atomic restoration.
            await child.WaitForExitAsync(lifetime).ConfigureAwait(false);
        }
    }

    private static async Task<Process> StartChildAsync(bool elevated, string executable, RecoveryLaunchTicket ticket,
        CancellationToken token)
    {
        var directory = Path.GetDirectoryName(executable)!;
        if (elevated)
        {
            using var pipe = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            if (!UnelevatedProcessLauncher.TryStartHiddenWithStandardInput(executable, directory,
                    pipe.ClientSafePipeHandle, out var id, out _, hideWindow: false))
                throw new InvalidOperationException("An unelevated Recovery Center process could not be started.");
            pipe.DisposeLocalCopyOfClientHandle();
            var process = Process.GetProcessById(id);
            try
            {
                await RecoveryLaunchWire.WriteAsync(pipe, ticket, token).ConfigureAwait(false);
                return process;
            }
            catch { process.Dispose(); throw; }
        }

        var child = Process.Start(new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Recovery Center process could not be started.");
        try
        {
            await RecoveryLaunchWire.WriteAsync(child.StandardInput.BaseStream, ticket, token).ConfigureAwait(false);
            // Close the underlying pipe. A StreamWriter can emit a BOM when disposed despite not writing text.
            child.StandardInput.BaseStream.Dispose();
            return child;
        }
        catch { child.Dispose(); throw; }
    }

    internal static async Task RunSessionAsync(NamedPipeServerStream server, SemaphoreSlim focus, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var read = server.ReadAsync(new byte[1], lifetime.Token).AsTask();
        var focusLoop = ForwardFocusAsync();
        try { await await Task.WhenAny(read, focusLoop).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException ex) when (BridgePipeSecurity.ClientDisconnected(ex)) { }
        finally
        {
            lifetime.Cancel();
            try { await Task.WhenAll(read, focusLoop).ConfigureAwait(false); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (IOException ex) when (BridgePipeSecurity.ClientDisconnected(ex)) { }
        }

        async Task ForwardFocusAsync()
        {
            while (true)
            {
                await focus.WaitAsync(lifetime.Token).ConfigureAwait(false);
                await server.WriteAsync(new byte[] { RecoveryLaunchWire.Focus }, lifetime.Token).ConfigureAwait(false);
            }
        }
    }
}

internal sealed class RecoveryCenterLauncher
{
    private readonly App _app;
    private readonly RecoveryCenterModule _module;
    private readonly OnDemandModuleHost _host;
    private ModuleLease? _lease;

    internal RecoveryCenterLauncher(App app)
    {
        _app = app;
        _module = new(failure =>
        {
            if (_app.Dispatcher.HasShutdownStarted)
                return;
            _ = _app.Dispatcher.BeginInvoke(() =>
            {
                _lease?.Dispose();
                _lease = null;
                if (failure is not null && !_app.IsShuttingDown)
                    System.Windows.MessageBox.Show(failure, "Update Recovery Center", MessageBoxButton.OK, MessageBoxImage.Warning);
            });
        });
        _host = app.Modules.Register(new OnDemandModuleHost(_module, message => app.Log.Info(message)));
    }

    internal void Open(Window owner)
    {
        if (_app.IsShuttingDown || InstallerActivity.UpgradeInProgress)
            return;

        if (_lease is not null)
        {
            _module.Focus();
            return;
        }

        _lease = _host.Acquire("Desktop");
        if (_host.State == ModuleState.Active)
            return;

        _lease.Dispose();
        _lease = null;
        System.Windows.MessageBox.Show(owner, _host.LastError ?? "The Recovery Center is unavailable.",
            "Update Recovery Center", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
