using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven;

/// <summary>Settings, Ask AI: a switch, the provider (own key, or a local server such as Ollama), the address and model, and the key (kept in its own encrypted file).</summary>
public partial class SettingsWindow
{
    private AskAiSettings AskAiNow => AskAi.Clean(_preferences.Current.AskAi);
    private void SaveAskAi(AskAiSettings value) => _preferences.Save(_preferences.Current with { AskAi = value });

    private void ShowAskAi()
    {
        _fillingHotCorners = true;
        AskAiPanel.Children.Clear();
        var now = AskAiNow;
        var on = new CheckBox { Content = UiText.Get("AiOn"), IsChecked = now.Enabled, Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetName(on, UiText.Get("AiOn"));
        on.Click += (_, _) => SaveAskAi(AskAiNow with { Enabled = on.IsChecked == true });
        AskAiPanel.Children.Add(on);
        var (providerRow, provider) = Combo(UiText.Get("AiProvider"), [UiText.Get("AiProviderKey"), UiText.Get("AiProviderLocal")], now.Provider == AskAi.Local ? 1 : 0);
        provider.SelectionChanged += (_, _) =>
        {
            if (_fillingHotCorners || provider.SelectedIndex < 0) return;
            var local = provider.SelectedIndex == 1;
            SaveAskAi(AskAiNow with { Provider = local ? AskAi.Local : AskAi.Key, Endpoint = local ? "http://localhost:11434/v1" : "https://api.openai.com/v1" });
            ShowAskAi();
        };
        AskAiPanel.Children.Add(providerRow);
        AskAiPanel.Children.Add(Field(UiText.Get("AiAddress"), now.Endpoint, text => SaveAskAi(AskAiNow with { Endpoint = text }), validate: text => AskAi.ValidateEndpoint(text, AskAiNow.Provider) is not null));
        AskAiPanel.Children.Add(Field(UiText.Get("AiModel"), now.Model, text => SaveAskAi(AskAiNow with { Model = text })));
        if (now.Provider == AskAi.Key)
        {
            var key = new PasswordBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetName(key, UiText.Get("AiKey"));
            var status = new TextBlock { Text = UiText.Get(AiKeyStore.Has() ? "AiKeySaved" : "AiKeyNone"), Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) };
            var save = new Button { Content = UiText.Get("AiKeySave"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            save.SetResourceReference(StyleProperty, "SettingsButton");
            AutomationProperties.SetName(save, UiText.Get("AiKeySave"));
            save.Click += (_, _) => { AiKeyStore.Save(key.Password, AskAi.ValidateEndpoint(AskAiNow.Endpoint, AskAiNow.Provider)?.Host ?? ""); key.Clear(); status.Text = UiText.Get(AiKeyStore.Has() ? "AiKeySaved" : "AiKeyNone"); };
            AskAiPanel.Children.Add(new TextBlock { Text = UiText.Get("AiKey"), Margin = new Thickness(0, 8, 0, 0) });
            AskAiPanel.Children.Add(key); AskAiPanel.Children.Add(save); AskAiPanel.Children.Add(status);
        }
        _fillingHotCorners = false;
    }

    private StackPanel Field(string label, string value, Action<string> save, Func<string, bool>? validate = null)
    {
        var box = new TextBox { Text = value, Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetName(box, label);
        box.LostFocus += (_, _) =>
        {
            if (_fillingHotCorners) return;
            if (validate is not null && !validate(box.Text)) { box.BorderBrush = System.Windows.Media.Brushes.OrangeRed; return; }
            box.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
            save(box.Text.Trim());
        };
        var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = label });
        row.Children.Add(box);
        return row;
    }
}
