using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Services.Mcp;

namespace Dockhaven;

/// <summary>Settings, MCP server: a master switch, one choice per tool (Off / Ask each time / Allow), and the config text for Claude Desktop and Claude Code.</summary>
public partial class SettingsWindow
{
    private McpSettings McpNow => McpPermissions.Clean(_preferences.Current.Mcp);

    private void SaveMcp(McpSettings value) => _preferences.Save(_preferences.Current with { Mcp = McpPermissions.Clean(value) });

    private void ShowMcp()
    {
        _fillingHotCorners = true;
        McpPanel.Children.Clear();
        var now = McpNow;
        var on = new CheckBox { Content = UiText.Get("McpOn"), IsChecked = now.Enabled, Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetName(on, UiText.Get("McpOn"));
        on.Click += (_, _) => SaveMcp(McpNow with { Enabled = on.IsChecked == true });
        McpPanel.Children.Add(on);
        foreach (var tool in McpServer.Tools)
        {
            var states = tool.Name == "read_notifications" ? new[] { "off", "ask" } : McpPermissions.States;
            var current = Math.Max(0, Array.IndexOf(states, now.Tools?.GetValueOrDefault(tool.Name) ?? "off"));
            var (row, box) = Combo((tool.IsAction ? UiText.Get("McpAction") : UiText.Get("McpRead")) + ": " + tool.Name, states.Select(s => UiText.Get("McpState_" + s)).ToList(), current);
            ((TextBlock)((StackPanel)row).Children[0]).Width = 300;
            ((TextBlock)((StackPanel)row).Children[0]).ToolTip = tool.Description;
            var name = tool.Name;
            box.SelectionChanged += (_, _) =>
            {
                if (_fillingHotCorners || box.SelectedIndex < 0) return;
                var tools = (McpNow.Tools ?? new Dictionary<string, string>()).ToDictionary(p => p.Key, p => p.Value);
                tools[name] = states[box.SelectedIndex];
                SaveMcp(McpNow with { Tools = tools });
            };
            McpPanel.Children.Add(row);
        }
        var exe = Environment.ProcessPath ?? "Dockhaven.exe";
        var desktop = "{ \"mcpServers\": { \"dockhaven\": { \"command\": " + System.Text.Json.JsonSerializer.Serialize(exe) + ", \"args\": [\"--mcp\"] } } }";
        var code = "claude mcp add dockhaven -- " + (exe.Contains(' ') ? "\"" + exe + "\"" : exe) + " --mcp";
        McpPanel.Children.Add(CopyButton(UiText.Get("McpCopyDesktop"), desktop));
        McpPanel.Children.Add(CopyButton(UiText.Get("McpCopyCode"), code));
        _fillingHotCorners = false;
    }

    private static Button CopyButton(string text, string payload)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        button.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => { try { Clipboard.SetText(payload); } catch (System.Runtime.InteropServices.COMException) { } };
        return button;
    }
}
