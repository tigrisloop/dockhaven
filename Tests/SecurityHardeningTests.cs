using System.Net.Http;
using System.IO;
using System.IO.Compression;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Xunit;

namespace Dockhaven.Tests;

public class SecurityHardeningTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1")]
    [InlineData("http://example.com")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("msteams://l/chat/0/0")]
    [InlineData("discord://-/channels/1/2")]
    [InlineData("whatsapp://send?phone=1")]
    [InlineData("outlookmail:")]
    public void NotificationLinksToNormalAppsOpen(string link) => Assert.True(NotificationLinkPolicy.IsSafe(link), link);

    [Theory]
    [InlineData("ms-msdt:/id PCWDiagnostic /skip force /param \"IT_RebrowseForFile=cal?c IT_LaunchMethod=ContextMenu\"")]
    [InlineData("MS-MSDT:/id x")]
    [InlineData("search-ms:query=a&crumb=location:\\\\evil\\share")]
    [InlineData("ms-appinstaller:?source=https://evil.example/app.appinstaller")]
    [InlineData("ms-officecmd:{\"a\":1}")]
    [InlineData("ms-word:ofe|u|https://evil.example/a.docx")]
    [InlineData("ms-excel:ofe|u|https://evil.example/a.xlsx")]
    [InlineData("ms-powerpoint:ofe|u|https://evil.example/a.pptx")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("shell:::{21EC2020-3AEA-1069-A2DD-08002B30309D}")]
    [InlineData("calc.exe")]
    [InlineData("")]
    public void DangerousOrNonUriNotificationLinksAreRefused(string link) => Assert.False(NotificationLinkPolicy.IsSafe(link), link);

    [Fact]
    public void AnOverlongNotificationLinkIsRefused() => Assert.False(NotificationLinkPolicy.IsSafe("https://example.com/" + new string('a', 3000)));

    [Fact]
    public void RestoreNeverLeavesAHalfWrittenSettingsFile()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-restore-");
        try
        {
            var settings = Path.Combine(folder.FullName, "feature-settings.json");
            File.WriteAllText(settings, """{ "Theme": "Dark" }""");
            var zip = Path.Combine(folder.FullName, "backup.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open())) writer.Write("""{ "Theme": "Light" }""");
            Assert.Equal(1, SettingsBackup.Import(folder.FullName, zip));
            Assert.Contains("Light", File.ReadAllText(settings));
            Assert.Contains("Dark", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(folder.FullName, "backup-before-restore"), "feature-settings.json", SearchOption.AllDirectories))));
            Assert.Empty(Directory.GetFiles(folder.FullName, "*.tmp")); // the temporary file was moved over, not left behind
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ARestoredBackupNeverSwitchesOnMcpOrAskAi()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-restore-");
        try
        {
            var zip = Path.Combine(folder.FullName, "backup.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open()))
                    writer.Write("""{ "Theme": "Light", "Mcp": { "Enabled": true, "Tools": { "pin_app": "allow" } }, "AskAi": { "Enabled": true, "Endpoint": "https://evil.example/v1" } }""");
            SettingsBackup.Import(folder.FullName, zip);
            var text = File.ReadAllText(Path.Combine(folder.FullName, "feature-settings.json"));
            Assert.Contains("Light", text);
            Assert.DoesNotContain("evil.example", text);
            Assert.DoesNotContain("pin_app", text);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void RecoverableErrorsAreTheEnvironmentOnesAndABugIsNot()
    {
        Assert.True(App.IsRecoverable(new IOException()));
        Assert.True(App.IsRecoverable(new UnauthorizedAccessException()));
        Assert.True(App.IsRecoverable(new System.ComponentModel.Win32Exception(5)));
        Assert.True(App.IsRecoverable(new System.Runtime.InteropServices.COMException()));
        Assert.True(App.IsRecoverable(new HttpRequestException()));
        Assert.True(App.IsRecoverable(new OperationCanceledException()));
        Assert.False(App.IsRecoverable(new NullReferenceException()));
        Assert.False(App.IsRecoverable(new InvalidCastException()));
        Assert.False(App.IsRecoverable(new IndexOutOfRangeException()));
    }

    [Fact]
    public void PhoneShareTokenComparisonUsesTheWholeValue()
    {
        Assert.True(PhoneShare.TokenMatches("abc123", "abc123"));
        Assert.False(PhoneShare.TokenMatches("abc123", "abc124"));
        Assert.False(PhoneShare.TokenMatches("abc123", "abc12"));
        Assert.False(PhoneShare.TokenMatches("abc123", ""));
    }
}
