using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class DockAppNameTests
{
    [Fact]
    public void AScreenReaderHearsThatAnAppAsksForAttention()
    {
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        try
        {
            var app = new DockApp("Editor", @"C:\a\editor.exe");
            var changed = new List<string?>();
            app.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            app.HasNotification = true;
            Assert.Equal("Editor, Needs your attention", app.AccessibleName);
            Assert.Contains(nameof(DockApp.AccessibleName), changed);
            app.HasNotification = false;
            Assert.Equal("Editor", app.AccessibleName);
        }
        finally { UiText.Current.SetLanguage(language); }
    }
}
