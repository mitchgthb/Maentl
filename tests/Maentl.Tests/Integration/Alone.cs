namespace Maentl.Tests.Integration;

/// <summary>
/// For test classes that keep the computer busy (a browser, hundreds of connections): they run after the others,
/// one at a time, so that neither has to wait for the other until its time is up.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Alone
{
    public const string Name = "Alone";
}
