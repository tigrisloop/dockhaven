using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: "Capture Studio": the folder that Save writes to.</summary>
public partial class SettingsWindow
{
    private void BuildCapturePanel(StackPanel panel)
    {
        var show = CaptureControls(panel, () => _preferences.Current.Capture ?? new(),
            change => SaveFeature(s => s with { Capture = change(s.Capture ?? new()).Clean() }),
            (text, error) => ShowResult(text, error),
            current =>
            {
                var picker = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = System.IO.Directory.Exists(current) ? current : "" };
                return picker.ShowDialog(this) == true ? picker.FolderName : null;
            });
        OnFeatureRefresh(show);
        show();
    }

    /// <summary>Adds the controls; the returned action sets them again from the saved settings.</summary>
    /// <param name="pick">Asks for a folder, starting at the one given; null when the person cancels.</param>
    internal static Action CaptureControls(StackPanel panel, Func<CaptureSettings> now, Action<Func<CaptureSettings, CaptureSettings>> save,
        Action<string, bool> say, Func<string, string?> pick)
    {
        var label = new TextBlock { Text = UiText.Get("CaptureFolder"), Margin = new Thickness(0, 0, 0, 4) };
        // A path reads from the left in every language.
        var folder = new TextBox { IsReadOnly = true, FlowDirection = FlowDirection.LeftToRight, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(folder, UiText.Get("CaptureFolder"));
        static Button Command(string key)
        {
            var button = new Button { Content = UiText.Get(key), Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(button, UiText.Get(key));
            return button;
        }
        var choose = Command("CaptureFolderChoose");
        var reset = Command("CaptureFolderDefault");
        panel.Children.Add(label);
        panel.Children.Add(folder);
        panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { choose, reset } });
        var note = new TextBlock { Text = UiText.Get("CaptureFolderNote"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        panel.Children.Add(note);

        void Show() => folder.Text = CaptureFile.Folder(now().SaveFolder);
        choose.Click += (_, _) =>
        {
            if (pick(folder.Text) is not { } chosen) return;
            if (!CaptureFile.Usable(chosen)) { say(UiText.Get("CaptureFolderNotLocal"), true); return; }
            save(s => s with { SaveFolder = chosen });
            Show();
        };
        reset.Click += (_, _) =>
        {
            save(s => s with { SaveFolder = null });
            Show();
        };
        Show();
        return Show;
    }
}
