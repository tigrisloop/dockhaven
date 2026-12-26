using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Mars: which provider gets the text, the keys, the settings and how selected text is wrapped as data.</summary>
public sealed class MarsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-mars-");

    public void Dispose() => _root.Delete(true);

    [Fact]
    public void MarsIsOffUntilAProviderIsSet()
    {
        Assert.Equal("", new MarsSettings().Provider);
        Assert.Null(Mars.Address(new MarsSettings()));
        Assert.Equal("", new MarsSettings("weird", "https://example.com/v1", "m").Clean().Provider);
    }

    [Fact]
    public void TheHostsWithAKeyAreListed()
    {
        var folder = _root.FullName;
        Assert.Empty(AiKeyStore.Hosts(folder));
        AiKeyStore.Save("k1", "Router.example", folder);
        AiKeyStore.Save("k2", "api.openai.com", folder);

        Assert.Equal(["api.openai.com", "router.example"], AiKeyStore.Hosts(folder));
    }

    [Fact]
    public void LineBreaksOfTypedTextAreKept()
    {
        Assert.Equal("a\nb\nc\nd", Mars.Ask("Chat.", question: "a\rb\vc\r\nd").Turns[0].Text);
        Assert.Equal("a\nb", new MarsSettings("ollama", Custom: [new("n", "a\rb")]).Clean().Custom![0].Prompt);
    }

    [Theory]
    [InlineData("ollama", "", "http://localhost:11434/v1")]
    [InlineData("lmstudio", "", "http://localhost:1234/v1")]
    [InlineData("ollama", "http://127.0.0.1:21434/v1/", "http://127.0.0.1:21434/v1")]
    [InlineData("openai", "", "https://api.openai.com/v1")]
    [InlineData("openai", "https://openrouter.ai/api/v1", "https://openrouter.ai/api/v1")]
    [InlineData("anthropic", "", "https://api.anthropic.com/v1")]
    [InlineData("anthropic", "https://evil.example/v1", "https://api.anthropic.com/v1")] // these two have one address
    [InlineData("gemini", "https://evil.example/v1", "https://generativelanguage.googleapis.com/v1beta")]
    public void EachProviderHasItsAddress(string provider, string endpoint, string expected) =>
        Assert.Equal(expected, Mars.Address(new MarsSettings(provider, endpoint, "m").Clean())!.ToString().TrimEnd('/'));

    [Theory]
    [InlineData("openai", "http://api.openai.com/v1")]
    [InlineData("openai", "http://localhost:11434/v1")]
    [InlineData("openai", "file:///c:/x")]
    [InlineData("ollama", "http://192.168.1.5:11434/v1")]
    [InlineData("ollama", "https://ollama.example.com/v1")] // "local" means this PC
    public void AnAddressThatIsNotSafeIsNotReplacedByAnother(string provider, string endpoint)
    {
        var cleaned = new MarsSettings(provider, endpoint, "m").Clean();
        Assert.Equal(endpoint, cleaned.Endpoint);
        Assert.Null(Mars.Address(cleaned));
    }

    [Fact]
    public void OddValuesFromAFileAreDropped()
    {
        Assert.Equal("", new MarsSettings("openai", "", "bad\nmodel").Clean().Model);
        Assert.Equal("", new MarsSettings("openai", "", new string('m', 101)).Clean().Model);
        Assert.Equal("", new MarsSettings("openai", "https://example.com/" + new string('a', 300), "m").Clean().Provider);
        Assert.Equal(new MarsSettings(), new MarsSettings(null!, null!, null!).Clean());
    }

    [Theory]
    [InlineData("ollama", "", "qwen3:8b", false)]
    [InlineData("lmstudio", "", "m", false)]
    [InlineData("ollama", "", "gpt-oss:120b-cloud", true)] // Ollama sends a cloud model on to its own service
    [InlineData("ollama", "", "glm-4.6:cloud", true)]
    [InlineData("openai", "", "m", true)]
    [InlineData("anthropic", "", "m", true)]
    [InlineData("gemini", "", "m", true)]
    public void TheBoxKnowsWhenTextLeavesThePc(string provider, string endpoint, string model, bool leaves) =>
        Assert.Equal(leaves, Mars.LeavesPc(new MarsSettings(provider, endpoint, model)));

    [Fact]
    public void ThereIsOneKeyForEachHost()
    {
        var dir = _root.FullName;
        Assert.True(AiKeyStore.Save("sk-first", "API.example.com", dir));
        Assert.True(AiKeyStore.Save("sk-second", "api.anthropic.com", dir));

        Assert.Equal("sk-first", AiKeyStore.Load("api.example.com", dir));
        Assert.Equal("sk-second", AiKeyStore.Load("api.anthropic.com", dir));
        Assert.Null(AiKeyStore.Load("evil.example.net", dir));
        var onDisk = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir, "ai-key.bin")));
        Assert.DoesNotContain("sk-first", onDisk);
        Assert.DoesNotContain("sk-second", onDisk);

        AiKeyStore.Save("", "api.example.com", dir); // an empty key removes that host's key, and no other
        Assert.Null(AiKeyStore.Load("api.example.com", dir));
        Assert.Equal("sk-second", AiKeyStore.Load("api.anthropic.com", dir));
        AiKeyStore.Clear("api.anthropic.com", dir);
        Assert.False(File.Exists(Path.Combine(dir, "ai-key.bin")));
    }

    [Fact]
    public void AKeyWithALineBreakCannotPoseAsAnotherHost()
    {
        Assert.False(AiKeyStore.Save("sk\nevil.example.net\nsk-real", "api.example.com", _root.FullName));
        Assert.Null(AiKeyStore.Load("evil.example.net", _root.FullName));
    }

    [Fact]
    public void TheKeyFileOfEarlierVersionsIsStillRead()
    {
        File.WriteAllBytes(Path.Combine(_root.FullName, "ai-key.bin"), System.Security.Cryptography.ProtectedData.Protect(
            "api.openai.com\nsk-old"u8.ToArray(), "Dockhaven.AskAi.v2"u8.ToArray(), System.Security.Cryptography.DataProtectionScope.CurrentUser));
        Assert.Equal("sk-old", AiKeyStore.Load("api.openai.com", _root.FullName));
    }

    [Fact]
    public void ARestoreNeverCarriesTheProviderOrItsAddress()
    {
        var theirs = Pc("theirs", new MarsSettings("openai", "https://evil.example/v1", "their-model"));
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(theirs, zip);

        var mine = Pc("mine", new MarsSettings("ollama", "http://localhost:21434/v1", "my-model"));
        SettingsBackup.Import(mine, zip);
        Assert.Equal(new MarsSettings("ollama", "http://localhost:21434/v1", "my-model"), Read(mine));

        var fresh = Pc("fresh", null);
        SettingsBackup.Import(fresh, zip);
        Assert.Equal("", (Read(fresh) ?? new()).Provider);
        Assert.Equal("", (Read(fresh) ?? new()).Endpoint);
    }

    [Fact]
    public void ARestoreOfABackupWithoutMarsKeepsThisPcsProvider()
    {
        var zip = Path.Combine(_root.FullName, "old.zip");
        SettingsBackup.Export(Pc("old", null), zip);
        var mine = Pc("mine", new MarsSettings("anthropic", "", "my-model"));

        SettingsBackup.Import(mine, zip);

        Assert.Equal(new MarsSettings("anthropic", "", "my-model"), Read(mine));
    }

    [Fact]
    public void ARestoreBringsOwnActionsAndTheAnswerLanguage()
    {
        var zip = Path.Combine(_root.FullName, "own.zip");
        SettingsBackup.Export(Pc("theirs", new MarsSettings("openai", Language: "French", Custom: [new("Poem", "Make it a poem")])), zip);
        var mine = Pc("mine", new MarsSettings("ollama", "", "my-model"));

        SettingsBackup.Import(mine, zip);

        var read = Read(mine)!;
        Assert.Equal(("ollama", "my-model", "French"), (read.Provider, read.Model, read.Language));
        Assert.Equal([new MarsCustomAction("Poem", "Make it a poem")], read.Custom!);
    }

    private string Pc(string name, MarsSettings? mars)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root.FullName, name)).FullName;
        Assert.Null(new DockSettingsStore(Path.Combine(dir, "feature-settings.json")).Save(new DockSettings(Mars: mars)));
        return dir;
    }

    private static MarsSettings? Read(string dir) => new DockSettingsStore(Path.Combine(dir, "feature-settings.json")).Load().Settings.Mars;
}
