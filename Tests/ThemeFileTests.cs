using System.IO;
using System.Text.Json;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class ThemeFileTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    public ThemeFileTests() => UiText.Current.SetLanguage(AppLanguage.English);
    public void Dispose() { UiText.Current.SetLanguage(_before); ThemeStyles.SetCustom(null); ThemeStyles.SetPreview(null); }

    private const string Good = """
        {
          "format": "dockhaven-theme", "version": 1, "name": "Night Garden", "base": "dark",
          "dockTop": "#FF1B2A22", "dockBottom": "#FF101A15", "tile": "#FF24382D", "tileStroke": "#33FFFFFF",
          "text": "#FFF2FFF6", "textSecondary": "#FFA9C7B5", "accent": "#FF7BE0A1", "popup": "#FF15221B", "edge": "#44FFFFFF"
        }
        """;

    private static string Edited(string field, string value) =>
        System.Text.RegularExpressions.Regex.Replace(Good, $"\"{field}\": \"[^\"]*\"", $"\"{field}\": \"{value}\"");

    [Fact]
    public void AGoodFileIsAccepted()
    {
        var (theme, problem) = ThemeFile.Parse(Good);
        Assert.Null(problem);
        Assert.Equal("Night Garden", theme!.Name);
        Assert.Equal(AppTheme.Dark, theme.ToStyle().Base);
        Assert.StartsWith(ThemeFile.IdPrefix, theme.Id);
    }

    [Fact]
    public void TheSameThemeAlwaysGetsTheSameIdAndAnotherNameAnotherId()
    {
        var one = ThemeFile.Parse(Good).Theme!;
        var again = ThemeFile.Parse(Good).Theme!;
        var other = ThemeFile.Parse(Good.Replace("Night Garden", "Day Garden")).Theme!;
        Assert.Equal(one.Id, again.Id);
        Assert.NotEqual(one.Id, other.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    public void NonThemesAreRefused(string json) => Assert.NotNull(ThemeFile.Parse(json).Problem);

    [Fact]
    public void ANewerVersionSaysSoInsteadOfGuessing()
    {
        var (theme, problem) = ThemeFile.Parse(Good.Replace("\"version\": 1", "\"version\": 2"));
        Assert.Null(theme);
        Assert.Equal("ThemeProblemNewer", problem!.Key);
    }

    [Fact]
    public void UnknownSettingsAreIgnoredAndRepeatedOnesRefused()
    {
        var (theme, problem) = ThemeFile.Parse(Good.Replace("\"edge\"", "\"run\": \"calc.exe\", \"edge\""));
        Assert.Null(problem);
        Assert.Equal("Night Garden", theme!.Name);
        Assert.NotNull(ThemeFile.Parse(Good.Replace("\"edge\"", "\"text\": \"#FFFFFFFF\", \"edge\"")).Problem);
    }

    [Theory]
    [InlineData("accent", "red")]
    [InlineData("accent", "#12345")]
    [InlineData("accent", "#GGGGGG")]
    [InlineData("accent", "url(http://x)")]
    [InlineData("base", "blue")]
    [InlineData("name", "")]
    [InlineData("name", "   ")]
    public void BadValuesAreRefusedAndNameTheField(string field, string value)
    {
        var problem = ThemeFile.Parse(Edited(field, value)).Problem;
        Assert.Equal("ThemeProblemField", problem!.Key);
        Assert.Equal(field, problem.Values[0]);
    }

    [Fact]
    public void ColoursWithoutAlphaGetFullOpacity()
    {
        var theme = ThemeFile.Parse(Edited("accent", "#7be0a1")).Theme!;
        Assert.Equal("#FF7BE0A1", theme.Accent);
    }

    [Fact]
    public void TextThatCannotBeReadIsRefused()
    {
        // Dark grey text on the dark surfaces.
        var problem = ThemeFile.Parse(Edited("text", "#FF303030")).Problem;
        Assert.Equal("ThemeProblemContrast", problem!.Key);
        Assert.Contains("text", problem.Message);
    }

    [Fact]
    public void SeeThroughSurfacesAreRefused()
    {
        Assert.Equal("ThemeProblemTranslucent", ThemeFile.Parse(Edited("popup", "#4015221B")).Problem!.Key);
        Assert.Equal("ThemeProblemTranslucent", ThemeFile.Parse(Edited("text", "#80F2FFF6")).Problem!.Key);
    }

    [Fact]
    public void AFileOverTheLimitIsRefusedBeforeItIsRead()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-theme-" + Guid.NewGuid().ToString("N") + ThemeFile.FileExtension);
        try
        {
            File.WriteAllText(path, Good + new string(' ', ThemeFile.MaxBytes));
            Assert.Equal("ThemeProblemTooBig", ThemeFile.Read(path).Problem!.Key);
            File.WriteAllText(path, Good);
            Assert.Null(ThemeFile.Read(path).Problem);
            Assert.Equal("ThemeProblemUnreadable", ThemeFile.Read(path + ".missing").Problem!.Key);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void NamesLoseControlAndDirectionCharactersAndAreShortened()
    {
        Assert.Equal("Evil name", ThemeFile.CleanName("Evil\u202E \u0007name\n"));
        Assert.Equal(ThemeFile.MaxNameLength, ThemeFile.CleanName(new string('x', 200))!.Length);
        Assert.Null(ThemeFile.CleanName("\u202E\u200B"));
    }

    [Fact]
    public void EveryBuiltInLookCanBeExportedAndImportedBack()
    {
        foreach (var look in ThemeStyles.All.Where(style => style.Id != ThemeStyles.Glass))
        {
            var file = ThemeFile.From(look)!;
            var (back, problem) = ThemeFile.Parse(file.ToJson());
            Assert.True(problem is null, $"{look.Id}: {problem?.Message}");
            Assert.Equal(file.Id, back!.Id);
            Assert.Equal(look.Base, back.ToStyle().Base);
        }
        Assert.Null(ThemeFile.From(ThemeStyles.Find(ThemeStyles.Glass)));
    }

    [Fact]
    public void SettingsKeepOnlyGoodThemesAndAtMostTwelve()
    {
        var good = ThemeFile.Parse(Good).Theme!;
        var broken = good with { Name = "Broken", Text = "#FF202020" };
        var many = Enumerable.Range(0, 30).Select(i => good with { Name = "Theme " + i }).ToArray();
        Assert.Single(ThemeFile.CleanList([good, broken, good])!);
        Assert.Equal(ThemeFile.MaxCustomThemes, ThemeFile.CleanList(many)!.Count);
        Assert.Null(ThemeFile.CleanList(null));
    }

    [Fact]
    public void ImportedThemesSurviveASettingsSaveAndOldFilesStillLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-themes-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new DockSettingsStore(path);
            var theme = ThemeFile.Parse(Good).Theme!;
            Assert.Null(store.Save(new DockSettings { CustomThemes = [theme], Style = theme.Id }));
            var (loaded, error) = store.Load();
            Assert.Null(error);
            Assert.Equal(theme.Id, loaded.CustomThemes!.Single().Id);
            // A hand-edited file with a broken theme drops it and loads the rest.
            File.WriteAllText(path, JsonSerializer.Serialize(new { GlassQuality = 1, CustomThemes = new[] { new { Format = "dockhaven-theme", Version = 1, Name = "x", Base = "dark" } } }));
            var (edited, editedError) = store.Load();
            Assert.Null(editedError);
            Assert.Empty(edited.CustomThemes!);
            Assert.Equal(1, edited.GlassQuality);
            File.WriteAllText(path, """{ "GlassQuality": 2 }""");
            Assert.Null(store.Load().Settings.CustomThemes);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AKeptThemeIsFoundByIdAndAnUnknownIdFallsBackToGlass()
    {
        var theme = ThemeFile.Parse(Good).Theme!;
        Assert.Equal(ThemeStyles.Glass, ThemeStyles.Find(theme.Id).Id);
        ThemeStyles.SetCustom([theme]);
        Assert.Equal(theme.Id, ThemeStyles.Find(theme.Id).Id);
        Assert.Contains(ThemeStyles.Available, style => style.Id == theme.Id);
        Assert.DoesNotContain(ThemeStyles.All, style => style.Id == theme.Id);
    }

    [Fact]
    public void AnImportedThemePaintsTheDockWithItsColours()
    {
        var theme = ThemeFile.Parse(Good).Theme!;
        var overlay = ThemeStyles.Overlay(theme.ToStyle())!;
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xF2, 0xFF, 0xF6), ((System.Windows.Media.SolidColorBrush)overlay["TextPrimary"]).Color);
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x7B, 0xE0, 0xA1), ((System.Windows.Media.SolidColorBrush)overlay["WidgetAccent"]).Color);
        Assert.True(overlay.Contains("DockMaterial"));
    }
}
