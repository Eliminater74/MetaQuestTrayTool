namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Tests that create WPF objects on their own STA threads. WPF's first-time theme and resource
/// initialization is not safe to run on several threads at once, and parallel runs of these classes
/// deadlocked intermittently. They share one collection that does not run in parallel with any other.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfTestCollection
{
    public const string Name = "WPF STA tests";
}
