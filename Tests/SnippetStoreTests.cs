using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class SnippetStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-snippets-");

    public void Dispose() => _folder.Delete(true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    private string Write(string name, string content)
    {
        File.WriteAllText(At(name), content);
        return At(name);
    }

    [Fact]
    public void WhatIsSavedIsReadAgainAndTheChangeIsTold()
    {
        var store = new SnippetStore(At("snippets.json"));
        Assert.Empty(store.All);
        var told = 0;
        store.Changed += () => told++;
        Assert.True(store.Save([new(";addr", "1 Main St\nTown"), new(";مرحبا", "أهلا {date}")]));
        Assert.Equal(1, told);
        Assert.Equal([new(";addr", "1 Main St\nTown"), new(";مرحبا", "أهلا {date}")], new SnippetStore(At("snippets.json")).All);
    }

    // The longest texts the rules allow, in characters that take the most room in the file.
    [Fact]
    public void WhateverCanBeSavedIsReadAgainAndImportsFromItsExport()
    {
        var text = string.Concat(Enumerable.Repeat("😀", SnippetRules.MaxText / 2));
        var all = Enumerable.Range(0, SnippetRules.MaxCount).Select(i => new Snippet($";{i:000};", text)).ToArray();
        var store = new SnippetStore(At("snippets.json"));
        Assert.True(store.Save(all));
        Assert.Equal(all, new SnippetStore(At("snippets.json")).All);
        Assert.True(store.Export(At("out.json")));
        Assert.Equal((SnippetRules.MaxCount, 0), new SnippetStore(At("other.json")).Import(At("out.json")));
    }

    // A box that cuts at its longest length can leave half of an emoji behind.
    [Fact]
    public void HalfAnEmojiInASavedTextDoesNotLoseTheFile()
    {
        Assert.True(new SnippetStore(At("snippets.json")).Save([new(";a", "x\uD83D"), new(";b", "y")]));
        Assert.Equal(2, new SnippetStore(At("snippets.json")).All.Count);
    }

    [Fact]
    public void ADamagedFileIsKeptAsACopyBeforeAnythingIsSavedOverIt()
    {
        var path = Write("snippets.json", "not json");
        var store = new SnippetStore(path);
        Assert.Empty(store.All);
        Assert.True(store.Save([new(";a", "b")]));
        Assert.Equal("not json", File.ReadAllText(path + ".bad"));
    }

    [Fact]
    public void EntriesThatDoNotFitAreLeftOutAndTheFileIsKept()
    {
        var path = Write("snippets.json", """[{"keyword":";ok","text":"yes"},{"keyword":"x","text":"short"},{"keyword":5,"text":"a"},null,"text"]""");
        Assert.Equal([new(";ok", "yes")], new SnippetStore(path).All);
        Assert.True(File.Exists(path + ".bad"));
    }

    // Half of a surrogate pair is valid JSON but no string: reading it throws.
    [Theory]
    [InlineData("""{"keyword":";bad","text":"\uD800"}""")]
    [InlineData("""{"keyword":";\uDC00","text":"a"}""")]
    [InlineData("""{"\uD800":1,"keyword":";bad"}""")]
    public void AnEntryWithBrokenTextIsSkipped(string entry)
    {
        var file = Write("snippets.json", $$"""[{{entry}},{"keyword":";ok","text":"yes"}]""");
        Assert.Equal([new(";ok", "yes")], new SnippetStore(file).All);
        Assert.Equal((1, 1), new SnippetStore(At("other.json")).Import(file));
    }

    [Fact]
    public void ImportAddsWhatIsNewAndCountsTheRest()
    {
        var store = new SnippetStore(At("snippets.json"));
        store.Save([new(";sig", "mine")]);
        var file = Write("in.json", """[{"keyword":";sig","text":"theirs"},{"keyword":";new","text":"hello"},{"keyword":";newer","text":"overlaps"},{"text":"no keyword"}]""");
        Assert.Equal((1, 3), store.Import(file));
        Assert.Equal([new(";sig", "mine"), new(";new", "hello")], store.All);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("nope")]
    public void AFileThatIsNoListImportsNothing(string content) =>
        Assert.Null(new SnippetStore(At("snippets.json")).Import(Write("in.json", content)));

    [Fact]
    public void AnImportIsLimitedInSize()
    {
        var store = new SnippetStore(At("snippets.json"));
        var file = Write("big.json", "[" + new string(' ', SnippetStore.MaxFileBytes) + "]");
        Assert.Null(store.Import(file));
        Assert.Null(store.Import(At("missing.json")));
    }

    [Fact]
    public void AnExportImportsOnAnotherPc()
    {
        var store = new SnippetStore(At("snippets.json"));
        store.Save([new(";a1", "one"), new(";b2", "two {cursor}")]);
        Assert.True(store.Export(At("out.json")));
        var other = new SnippetStore(At("other.json"));
        Assert.Equal((2, 0), other.Import(At("out.json")));
        Assert.Equal(store.All, other.All);
    }

    [Fact]
    public void TheSharedStoreLivesInTheDataFolder() =>
        Assert.Equal(Path.Combine(DataFolder.Root, "snippets.json"), new SnippetStore().FilePath);
}
