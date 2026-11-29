namespace MetaQuestTrayTool.Services;

/// <summary>
/// Primary-instance ownership (P0, INST-001). One tray per machine: the mutex lives in the Global namespace, so the
/// installed build and any development build exclude each other, and an unelevated launch cannot open the mutex of an
/// elevated instance (UnauthorizedAccessException) and therefore exits instead of running beside it.
/// <para>
/// A mutex whose owner crashed is "abandoned": the kernel object survives while any other handle is open, and the old
/// check (<c>created == false</c> means "another instance") refused every later start. Such a mutex is now taken over.
/// </para>
/// </summary>
public static class SingleInstanceGuard
{
    public const string PrimaryMutexName = @"Global\MetaQuestTrayTool.SingleInstance";

    /// <summary>Owns <paramref name="name"/> for the calling thread, or returns false when another live owner holds it.</summary>
    public static bool TryAcquire(string name, out Mutex? mutex)
    {
        mutex = null;
        Mutex candidate;
        bool created;
        try
        {
            candidate = new Mutex(initiallyOwned: true, name, out created);
        }
        catch (UnauthorizedAccessException)
        {
            // Created by an elevated instance (or another account): that instance is the primary one.
            return false;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }

        if (created)
        {
            mutex = candidate;
            return true;
        }

        try
        {
            if (candidate.WaitOne(0))
            {
                // Existed but nobody owned it any more (released, handle still open somewhere).
                mutex = candidate;
                return true;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous owner ended without releasing it (crash, kill): this thread owns it now.
            mutex = candidate;
            return true;
        }

        candidate.Dispose();
        return false;
    }
}
