using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Settings, Mars. No key file is written and no provider is asked: stand-ins take both.</summary>
[Collection("UiText")]
public sealed class MarsSettingsViewTests
{
    private sealed class Page
    {
        internal DockSettings Settings = new();
        internal int Saves;
        internal readonly Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<MarsSettings> Listed = [];
        internal (IReadOnlyList<string>, string?) Models = (["small", "big"], null);
        internal MarsSettings Mars => Settings.Mars ?? new();

        internal MarsSettingsView View()
        {
            TestApplication.Ensure();
            return new MarsSettingsView(() => Settings, change => { Saves++; Settings = change(Settings); }, () => null,
                (settings, _) => { Listed.Add(settings); return Task.FromResult(Models); },
                host => Keys.GetValueOrDefault(host),
                (key, host) => { if (key.Length == 0) Keys.Remove(host); else Keys[host] = key; return true; }, () => Keys.Keys.Order().ToList());
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Choose(MarsSettingsView view, string provider) => view.Provider.SelectedIndex = provider == "" ? 0 : Array.IndexOf(Mars.Providers, provider) + 1;

    [Fact]
    public void ItStartsOffAndOfflineProvidersComeFirst() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();

        Assert.Equal(0, view.Provider.SelectedIndex);
        Assert.Equal(["Ollama", "LM Studio", "OpenAI", "Anthropic", "Gemini"], view.Provider.Items.Cast<string>().Skip(1));
        Assert.Equal(Visibility.Collapsed, view.ProviderPanel.Visibility);
        Assert.Equal(0, page.Saves);
        Assert.Empty(page.Listed);
        Assert.Equal("", view.Model.Text);
    });

    [Fact]
    public void ChangingTheProviderStartsItsAddressAndModelAfresh() => Sta.Run(() =>
    {
        var page = new Page { Settings = new() { Mars = new MarsSettings("openai", "https://example.com/v1", "m", "French", [new("A", "b")]) } };
        var view = page.View();

        Choose(view, "ollama");

        Assert.Equal(("ollama", "", "", "French"), (page.Mars.Provider, page.Mars.Endpoint, page.Mars.Model, page.Mars.Language));
        Assert.Single(page.Mars.Custom!);
        Assert.Equal(MarsBoxView.DestinationOf(page.Mars), view.Destination.Text);

        Choose(view, "");
        Assert.Equal("", page.Mars.Provider);
        Assert.Equal(Visibility.Collapsed, view.ProviderPanel.Visibility);
    });

    [Theory]
    [InlineData("ollama", true, false)]
    [InlineData("openai", true, true)]
    [InlineData("anthropic", false, true)] // one fixed address
    [InlineData("gemini", false, true)]
    public void OnlyWhatTheProviderNeedsIsShown(string provider, bool address, bool key) => Sta.Run(() =>
    {
        var view = new Page().View();

        Choose(view, provider);

        Assert.Equal(address ? Visibility.Visible : Visibility.Collapsed, view.AddressRow.Visibility);
        Assert.Equal(key ? Visibility.Visible : Visibility.Collapsed, view.KeyRow.Visibility);
    });

    [Fact]
    public void AnUnsafeAddressIsSaidAndNotSaved() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Choose(view, "openai");

        view.Address.Text = "http://example.com/v1";
        view.SaveAddress();
        Assert.Equal("", page.Mars.Endpoint);
        Assert.Equal(Services.UiText.Get("AiBadAddress"), view.Message.Text);

        view.Address.Text = "https://example.com/v1";
        view.SaveAddress();
        Assert.Equal("https://example.com/v1", page.Mars.Endpoint);
        Assert.Equal("", view.Message.Text);
    });

    [Fact]
    public void TheKeyIsSavedForTheHostOfTheAddressAndNeverShownAgain() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Choose(view, "anthropic");
        Assert.Equal(Services.UiText.Get("AiKeyNone"), view.KeyStatus.Text);

        view.KeyBox.Password = "secret";
        Click(view.SaveKey);

        Assert.Equal("secret", page.Keys["api.anthropic.com"]);
        Assert.Equal("", view.KeyBox.Password);
        Assert.Equal(Services.UiText.Get("AiKeySaved"), view.KeyStatus.Text);
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(page.Settings));

        Choose(view, "gemini");
        Assert.Equal(Services.UiText.Get("AiKeyNone"), view.KeyStatus.Text); // the other key is not this host's
    });

    [Fact]
    public void SaveKeyWithAnEmptyFieldKeepsTheSavedKey() => Sta.Run(() =>
    {
        var page = new Page();
        page.Keys["api.anthropic.com"] = "secret";
        var view = page.View();
        Choose(view, "anthropic");

        Click(view.SaveKey);

        Assert.Equal("secret", page.Keys["api.anthropic.com"]);
        Assert.Equal(Services.UiText.Get("AiKeySaved"), view.KeyStatus.Text);
    });

    [Fact]
    public void EverySavedKeyHasAButtonThatRemovesIt() => Sta.Run(() =>
    {
        var page = new Page();
        page.Keys["api.openai.com"] = "left from 1.2.0";
        page.Keys["router.example"] = "other";
        var view = page.View(); // Mars is off: the keys are still there

        Assert.Equal(["api.openai.com", "router.example"], Hosts(view));

        Click(Remove(view, "api.openai.com"));

        Assert.Equal("router.example", Assert.Single(page.Keys).Key);
        Assert.Equal(["router.example"], Hosts(view));
        Click(Remove(view, "router.example"));
        Assert.Equal((0, Visibility.Collapsed), (page.Keys.Count, view.SavedKeys.Visibility));
    });

    private static IEnumerable<Button> Removes(MarsSettingsView view) => view.SavedKeys.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Button>());
    private static string[] Hosts(MarsSettingsView view) =>
        view.SavedKeys.Children.OfType<StackPanel>().Select(row => row.Children.OfType<TextBlock>().Single().Text).ToArray();
    private static Button Remove(MarsSettingsView view, string host) =>
        Removes(view).Single(button => System.Windows.Automation.AutomationProperties.GetName(button).Contains(host));

    /// <summary>Otherwise a key meant for the typed service would be kept for, and later sent to, the one saved before.</summary>
    [Fact]
    public void NoKeyIsSavedWhileTheTypedAddressIsNotTheSavedOne() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Choose(view, "openai");
        view.Address.Text = "http://router.example/v1"; // refused: not https
        view.SaveAddress();

        view.KeyBox.Password = "for-the-router";
        Click(view.SaveKey);

        Assert.Empty(page.Keys);
        Assert.Equal(Services.UiText.Get("AiBadAddress"), view.Message.Text);
        Assert.Equal("for-the-router", view.KeyBox.Password);

        view.Address.Text = "https://router.example/v1";
        Click(view.SaveKey);
        Assert.Equal("router.example", Assert.Single(page.Keys).Key);
    });

    [Fact]
    public void TheModelsAreReadFromTheProviderOnlyWhenAsked() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Choose(view, "ollama");
        Assert.Empty(page.Listed);
        Assert.Equal(Visibility.Collapsed, view.Models.Visibility);

        Click(view.LoadModels);
        Assert.Equal("ollama", Assert.Single(page.Listed).Provider);
        Assert.Equal(["small", "big"], view.Models.Items.Cast<string>());
        Assert.Equal("", page.Mars.Model); // none is preset

        view.Models.SelectedIndex = 1;
        Assert.Equal(("big", "big"), (page.Mars.Model, view.Model.Text));

        page.Models = ([], "AiNoConnection");
        Click(view.LoadModels);
        Assert.Equal(Services.UiText.Get("AiNoConnection"), view.Message.Text);
        Assert.Equal(Visibility.Collapsed, view.Models.Visibility);
    });

    [Fact]
    public void OwnActionsAreSavedCleanedAndOnlyWhenTheyChange() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Assert.Equal(4, view.Custom.Count);

        view.SaveCustom();
        Assert.Equal(0, page.Saves);

        view.Custom[1].Name.Text = "Poem";
        view.Custom[1].Prompt.Text = "Make it a poem";
        view.SaveCustom();
        view.SaveCustom();

        Assert.Equal(1, page.Saves);
        Assert.Equal([new MarsCustomAction(), new("Poem", "Make it a poem")], page.Mars.Custom!);
        Assert.Equal("", page.Mars.Provider); // writing an action switches nothing on
    });

    [Fact]
    public void TheLanguageOfAnswersIsSaved() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        Assert.Equal(0, view.LanguageBox.SelectedIndex);

        view.LanguageBox.SelectedIndex = 1;

        Assert.Equal(Enum.GetNames<AppLanguage>()[0], page.Mars.Language);
    });

    [Fact]
    public void EveryMarsShortcutCanBeRecorded() => Sta.Run(() => Assert.Equal(6, new Page().View().Shortcuts.Count));

    [Fact]
    public void SettingsChangedElsewhereShowWithoutASave() => Sta.Run(() =>
    {
        var page = new Page();
        var view = page.View();
        page.Settings = new() { Mars = new MarsSettings("openai", "https://example.com/v1", "m", "French", [new("A", "b")]) };

        view.Refresh();

        Assert.Equal(("OpenAI", "https://example.com/v1", "m", "A"),
            ((string)view.Provider.SelectedItem, view.Address.Text, view.Model.Text, view.Custom[0].Name.Text));
        Assert.Equal(0, page.Saves);
    });
}
