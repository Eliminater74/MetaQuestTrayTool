using System.Diagnostics;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// P0 INST-001: primary-instance ownership. In-process checks plus real Windows multi-process races with child
/// powershell.exe processes. Every test uses its own Local\ mutex name; the tray's real Global mutex is never touched.
/// Children are released by events, not sleeps.
/// </summary>
public class SingleInstanceGuardTests
{
    private static string NewName() => @"Local\MetaQuestTrayTool.Test." + Guid.NewGuid().ToString("N");

    [Fact]
    public void FirstAcquireWins_SecondFails_AfterReleaseItCanBeTakenAgain()
    {
        var name = NewName();
        Assert.True(SingleInstanceGuard.TryAcquire(name, out var first));

        var second = false;
        var thread = new Thread(() => second = SingleInstanceGuard.TryAcquire(name, out _));
        thread.Start();
        thread.Join();
        Assert.False(second);

        first!.ReleaseMutex();
        first.Dispose();
        Assert.True(SingleInstanceGuard.TryAcquire(name, out var third));
        third!.ReleaseMutex();
        third.Dispose();
    }

    [Fact]
    public void PrimaryName_IsGlobalSoInstalledAndDevelopmentBuildsExcludeEachOther()
    {
        Assert.StartsWith(@"Global\", SingleInstanceGuard.PrimaryMutexName, StringComparison.Ordinal);
    }

    /// <summary>The same check, run by several real processes at once: exactly one owner.</summary>
    [Fact]
    public async Task SimultaneousLaunches_InSeparateProcesses_HaveExactlyOneOwner()
    {
        var name = NewName();
        var go = @"Local\MetaQuestTrayTool.Test.Go." + Guid.NewGuid().ToString("N");
        var release = @"Local\MetaQuestTrayTool.Test.Release." + Guid.NewGuid().ToString("N");
        using var goEvent = new EventWaitHandle(false, EventResetMode.ManualReset, go);
        using var releaseEvent = new EventWaitHandle(false, EventResetMode.ManualReset, release);
        // The children run SingleInstanceGuard.TryAcquire's algorithm (create-owned; else WaitOne(0), abandoned counts).
        var script =
            "$go=[Threading.EventWaitHandle]::OpenExisting('" + go + "');" +
            "$rel=[Threading.EventWaitHandle]::OpenExisting('" + release + "');" +
            "$null=$go.WaitOne(15000);" +
            "$created=$false; $m=New-Object Threading.Mutex($true,'" + name + "',[ref]$created);" +
            "$own=$created; if(-not $own){ try { $own=$m.WaitOne(0) } catch [Threading.AbandonedMutexException] { $own=$true } }" +
            "if($own){'OWNER'}else{'SECOND'}; [Console]::Out.Flush();" +
            "$null=$rel.WaitOne(15000); if($own){$m.ReleaseMutex()}";

        var children = Enumerable.Range(0, 6).Select(_ => StartPowerShell(script)).ToList();
        try
        {
            goEvent.Set();
            var answers = await Task.WhenAll(children.Select(child => child.StandardOutput.ReadLineAsync()))
                .WaitAsync(TimeSpan.FromSeconds(60));

            Assert.Equal(1, answers.Count(answer => answer == "OWNER"));
            Assert.Equal(5, answers.Count(answer => answer == "SECOND"));
            // The tray's own check, from this process, also sees the live owner.
            Assert.False(SingleInstanceGuard.TryAcquire(name, out _));
        }
        finally
        {
            releaseEvent.Set();
            foreach (var child in children)
            {
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
                child.Dispose();
            }
        }
    }

    /// <summary>
    /// A tray that crashed while owning the mutex leaves it abandoned while any other handle is open. The old check
    /// ("created == false means another instance") then refused every start; the guard takes it over.
    /// </summary>
    [Fact]
    public async Task OwnerProcessThatDied_LeavesAnAbandonedMutexThatIsTakenOver()
    {
        var name = NewName();
        using var keepAlive = new Mutex(false, name);
        var script =
            "$m=[Threading.Mutex]::OpenExisting('" + name + "'); $null=$m.WaitOne(); 'HELD'; [Console]::Out.Flush(); [Environment]::Exit(0)";
        using var child = StartPowerShell(script);
        Assert.Equal("HELD", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)));
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

        var acquired = SingleInstanceGuard.TryAcquire(name, out var mutex);

        Assert.True(acquired);
        mutex!.ReleaseMutex();
        mutex.Dispose();
    }

    [Fact]
    public async Task ShutdownThenRelaunch_GetsOwnership()
    {
        var name = NewName();
        var script =
            "$created=$false; $m=New-Object Threading.Mutex($true,'" + name + "',[ref]$created); if($created){'OWNER'}else{'SECOND'}; [Console]::Out.Flush(); $m.ReleaseMutex(); $m.Dispose()";
        using (var first = StartPowerShell(script))
        {
            Assert.Equal("OWNER", await first.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)));
            await first.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.True(SingleInstanceGuard.TryAcquire(name, out var mutex));
        mutex!.ReleaseMutex();
        mutex.Dispose();
    }

    private static Process StartPowerShell(string script)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
        {
            start.ArgumentList.Add(arg);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("powershell.exe did not start");
    }
}
