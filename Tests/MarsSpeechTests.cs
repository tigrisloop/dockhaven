using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Reading aloud: what is said and with which voice. Nothing here makes a sound or changes anything on the PC.</summary>
public sealed class MarsSpeechTests
{
    private static readonly string[] Voices = ["en-US", "en-GB", "ar-SA", "tr-TR"];
    private const int Standard = 1; // Windows' own default voice

    [Theory]
    [InlineData("**Bold**, __also__ and `code`.", "Bold, also and code.")]
    [InlineData("## Title\n- one\n* two\n> three", "Title\none\ntwo\nthree")]
    [InlineData("See [the page](https://example.com/a) or https://example.com/b", "See the page or")]
    [InlineData("An *important* word", "An important word")]
    [InlineData("2 * 3 * 4 = 24 and a_b_c", "2 * 3 * 4 = 24 and a_b_c")]
    public void MarksOfTheTextAreNotReadOut(string answer, string said) => Assert.Equal(said, MarsSpeech.Plain(answer));

    [Theory]
    [InlineData("ar", "en-US", 2)]
    [InlineData("tr", "en-US", 3)]
    [InlineData("en", "tr-TR", Standard)] // English text in a Turkish interface is not read by the Turkish voice
    [InlineData("de en", "en-US", Standard)] // unsure, and the language asked for is among the guesses
    [InlineData("de", "en-US", -1)] // no voice for it: better said than read wrong
    [InlineData("", "tr-TR", 3)]
    [InlineData("", "fr-FR", Standard)]
    public void TheVoiceFollowsTheLanguageOfTheText(string detected, string preferred, int voice) =>
        Assert.Equal(voice, MarsSpeech.PickVoice(Voices, detected.Split(' ', StringSplitOptions.RemoveEmptyEntries), preferred, Standard));

    [Fact]
    public void WithNoVoiceAtAllThereIsNone() => Assert.Equal(-1, MarsSpeech.PickVoice([], ["en"], "en-US", -1));

    [Theory]
    [InlineData("The weather is very nice today, so we are going to walk to the market together.", "en")]
    [InlineData("Bugün hava çok güzel, bu yüzden birlikte pazara yürüyerek gideceğiz.", "tr")]
    [InlineData("الطقس جميل جدا اليوم، لذلك سنذهب معا إلى السوق سيرا على الأقدام.", "ar")]
    [InlineData("Das Wetter ist heute sehr schön, deshalb gehen wir zusammen zu Fuß zum Markt.", "de")]
    public void WindowsNamesTheLanguageOfAText(string text, string language) =>
        Assert.Equal(language, MarsSpeech.Detect(text).FirstOrDefault()?.Split('-')[0]);

    [Fact]
    public async Task NothingIsSaidOnceItIsStoppedOrWhenThereIsNothingToSay()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();

        Assert.Null(await MarsSpeech.SpeakAsync("words", "en-US", stopped.Token));
        Assert.Null(await MarsSpeech.SpeakAsync("**\n", "en-US", CancellationToken.None));
    }
}
