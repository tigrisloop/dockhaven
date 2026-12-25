namespace Dockhaven.Tests;

/// <summary>Tests that hold real calls to a time limit. They run alone, after the others, so that a busy test run does not fail them.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class Timed
{
    public const string Name = "Timed";
}
