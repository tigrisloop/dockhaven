using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Mars: the actions of the ring, what each one asks, and the settings that hold the person's own.</summary>
[Collection("UiText")]
public sealed class MarsActionsTests
{
    private static MarsSettings With(params MarsCustomAction[] custom) => new("ollama", Model: "m", Custom: custom);

    [Fact]
    public void TheRingHasTheEightBuiltInActionsAndThenThePersonsOwn()
    {
        var actions = MarsActions.All(With(new("Poem", "Make it a poem"), new("Half", ""), new("", "No name"), new("Tweet", "Shorten it")), AppLanguage.English);

        Assert.Equal(["translate", "explain", "examples", "synonyms", "rewrite", "summarize", "fix", "simplify", "custom1", "custom4"],
            actions.Select(a => a.Id));
        Assert.Equal("Poem", actions[8].Title);
        Assert.All(actions, a => Assert.NotEqual("", a.Title));
        Assert.Equal(UiText.Get("MarsAction_translate"), actions[0].Title);
    }

    [Fact]
    public void EveryTaskCallsTheAssistantMarsAndAsksForTheResultOnly()
    {
        foreach (var action in MarsActions.All(With(new MarsCustomAction("Poem", "Make it a poem")), AppLanguage.English))
        {
            Assert.StartsWith("You are Mars,", action.Instruction);
            Assert.Contains("result only", action.Instruction);
            Assert.DoesNotContain("Orbit", action.Instruction);
            Assert.DoesNotContain("{language}", action.Instruction);
        }
        Assert.EndsWith("Make it a poem", MarsActions.All(With(new MarsCustomAction("Poem", "Make it a poem")), AppLanguage.English)[8].Instruction);
    }

    [Theory]
    [InlineData("", AppLanguage.Arabic, "Arabic")]                       // the language Dockhaven is shown in
    [InlineData("French", AppLanguage.Arabic, "French")]                 // the person's choice wins
    [InlineData("", AppLanguage.ChineseTraditional, "Chinese Traditional")]
    public void TranslateNamesTheTargetLanguage(string chosen, AppLanguage shown, string named)
    {
        var translate = MarsActions.All(new MarsSettings("ollama", Language: chosen), shown)[0].Instruction;

        Assert.Contains($"Translate the text into {named}.", translate);
        Assert.Contains($"If it is already in {named}, translate it into English.", translate);
    }

    [Fact]
    public void TranslatingIntoEnglishDoesNotSayTheSameTwice() =>
        Assert.EndsWith("Translate the text into English.", MarsActions.All(new MarsSettings("ollama"), AppLanguage.English)[0].Instruction);

    [Fact]
    public void OwnActionsAndTheLanguageSurviveSwitchingTheProviderOff()
    {
        var cleaned = new MarsSettings("", "https://example.com/v1", "m", "Arabic", [new("Poem", "Make it a poem")]).Clean();

        Assert.Equal(("", "", ""), (cleaned.Provider, cleaned.Endpoint, cleaned.Model));
        Assert.Equal("Arabic", cleaned.Language);
        Assert.Equal("Poem", Assert.Single(cleaned.Custom!).Name);
    }

    [Fact]
    public void OwnActionsFromAFileAreCutToSizeAndCounted()
    {
        var cleaned = new MarsSettings("ollama", Language: "Klingon", Custom:
        [
            null!, new(new string('n', 99), new string('p', 5000)), new("a\nb\0", "line one\nline two\0"), new("x", "y"), new("fifth", "dropped"),
        ]).Clean();

        Assert.Equal("", cleaned.Language);
        Assert.Equal(4, cleaned.Custom!.Count);
        Assert.Equal(new MarsCustomAction(), cleaned.Custom[0]);
        Assert.Equal((30, 1000), (cleaned.Custom[1].Name.Length, cleaned.Custom[1].Prompt.Length));
        Assert.Equal(new MarsCustomAction("ab", "line one\nline two"), cleaned.Custom[2]);
        Assert.Equal("", new MarsSettings("ollama", Language: "3").Clean().Language);
    }

    /// <summary>A list is compared by reference: cleaning a clean record must not make the settings look changed.</summary>
    [Fact]
    public void CleaningCleanSettingsChangesNothing()
    {
        var settings = With(new("Poem", "Make it a poem"), new());

        var once = settings.Clean();

        Assert.Equal(once, once.Clean());
        Assert.Null(With(new(), new()).Clean().Custom);
        Assert.Null(new MarsSettings("ollama").Clean().Custom);
    }
}
