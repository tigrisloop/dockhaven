using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The question before a tool runs as administrator, built but never shown.</summary>
[Collection("UiText")]
public sealed class ElevatedToolDialogTests
{
    [Fact]
    public void TheCommandIsReadLeftToRightAndEnterDoesNotRunIt() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        const string command = @"C:\Windows\System32\reg.exe delete ""HKLM\SOFTWARE\Example App"" /f";

        var (dialog, box) = GlassDialog.BuildCommand("Title", "Message", command, "Continue", "Cancel");

        Assert.Equal(command, box.Text);
        Assert.Equal(FlowDirection.LeftToRight, box.FlowDirection);
        Assert.True(box.IsReadOnly);
        var panel = (StackPanel)dialog.Content;
        Assert.Same(box, panel.Children[1]);
        var buttons = ((StackPanel)panel.Children[^1]).Children.Cast<Button>().ToList();
        Assert.False(buttons[0].IsDefault);
        Assert.True(buttons[1].IsDefault && buttons[1].IsCancel);
    });
}
