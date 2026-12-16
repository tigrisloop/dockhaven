using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven;

/// <summary>Ask AI about the window in front. Nothing is read until the hotkey is pressed, the text is shown in full and can be edited, and nothing is sent until Send is clicked. The answer is only shown, never run.</summary>
internal sealed class AskAiWindow : Window
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int count);

    private static AskAiWindow? _open;
    private readonly TextBox _content = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 190 };
    private readonly TextBox _question = new() { MaxLength = AskAi.MaxQuestionChars };
    private readonly TextBlock _destination = new() { Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Orange, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _answer = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 130, Visibility = Visibility.Collapsed };
    private readonly Button _send = new() { Padding = new Thickness(16, 6, 16, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ApplicationPreferences _preferences;
    private CancellationTokenSource? _request;

    private AskAiWindow(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        Title = UiText.Get("AiTitle");
        Width = 560; SizeToContent = SizeToContent.Height; MaxHeight = 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true; ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x24)); Foreground = Brushes.White;
        FlowDirection = UiText.Current.FlowDirection;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = UiText.Get("AiPreview"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(_content);
        panel.Children.Add(_destination);
        panel.Children.Add(_warning);
        panel.Children.Add(new TextBlock { Text = UiText.Get("AiQuestion"), Margin = new Thickness(0, 10, 0, 2) });
        panel.Children.Add(_question);
        _send.Content = UiText.Get("AiSend");
        _send.Click += async (_, _) => await SendAsync();
        panel.Children.Add(_send);
        panel.Children.Add(_answer);
        Content = panel;
        AutomationProperties.SetName(_content, UiText.Get("AiPreview"));
        AutomationProperties.SetName(_question, UiText.Get("AiQuestion"));
        AutomationProperties.SetName(_send, UiText.Get("AiSend"));
        AutomationProperties.SetName(_answer, UiText.Get("AiAnswer"));
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Closed += (_, _) => { _request?.Cancel(); _open = null; };
    }

    /// <summary>Hotkey entry: reads the front window (text only), then shows what would be sent. Does nothing when Ask AI is off.</summary>
    public static async void Open(ApplicationPreferences preferences)
    {
        if (!AskAi.Clean(preferences.Current.AskAi).Enabled) return;
        if (_open is not null) { _open.Close(); return; }
        var handle = GetForegroundWindow();
        var title = new StringBuilder(256); GetWindowText(handle, title, 256);
        var read = await Task.Run(() => ReadWindow(handle));
        var window = _open = new AskAiWindow(preferences);
        window._content.Text = read.Text;
        var set = AskAi.Clean(preferences.Current.AskAi);
        window._destination.Text = UiText.Format("AiDestination", AskAi.ValidateEndpoint(set.Endpoint, set.Provider)?.Host ?? "?");
        var notes = new List<string>();
        if (read.HadPassword) notes.Add(UiText.Get("AiPassword"));
        if (AskAi.LooksPrivate(title.ToString())) notes.Add(UiText.Get("AiPrivate"));
        if (read.Text.Length == 0) notes.Add(UiText.Get("AiNoText"));
        window._warning.Text = string.Join("\n", notes);
        window.Show(); window._question.Focus();
    }

    private async Task SendAsync()
    {
        var settings = AskAi.Clean(_preferences.Current.AskAi);
        if (!settings.Enabled) return;
        _send.IsEnabled = false; _answer.Visibility = Visibility.Visible; _answer.Text = UiText.Get("AiWaiting");
        _request?.Cancel(); _request = new CancellationTokenSource();
        var host = AskAi.ValidateEndpoint(settings.Endpoint, settings.Provider)?.Host ?? "";
        var key = AiKeyStore.Load(host);
        var (answer, error) = settings.Provider == AskAi.Key && key is null && AiKeyStore.Has()
            ? (null, "AiKeyHost")   // the address is not the one the key was saved for
            : await AskAiClient.AskAsync(settings, key, _question.Text, _content.Text, _request.Token);
        if (!IsLoaded) return;
        _answer.Text = answer ?? UiText.Get(error ?? "AiFailed");
        _answer.FlowDirection = answer is not null && AskAi.IsRightToLeft(answer) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _send.IsEnabled = true;
        AppLog.Write("Ask AI: " + (answer is null ? "failed (" + error + ")" : "answered")); // never the text or the answer
    }

    /// <summary>The visible text of a window through UI Automation. Password boxes are skipped (and reported). Capped in size and time.</summary>
    private static (string Text, bool HadPassword) ReadWindow(nint handle)
    {
        var text = new StringBuilder();
        var password = false;
        try
        {
            if (handle == 0) return ("", false);
            var root = AutomationElement.FromHandle(handle);
            var seen = new HashSet<string>();
            var started = Environment.TickCount64;
            var count = 0;
            foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition))
            {
                if (++count > 800 || text.Length >= AskAi.MaxContextChars || Environment.TickCount64 - started > 2500) break;
                try
                {
                    if (element.Current.IsPassword) { password = true; continue; }
                    string? piece = null;
                    if (element.TryGetCurrentPattern(TextPattern.Pattern, out var tp)) piece = ((TextPattern)tp).DocumentRange.GetText(AskAi.MaxContextChars);
                    else if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var vp)) piece = ((ValuePattern)vp).Current.Value;
                    else if (element.Current.ControlType == ControlType.Text) piece = element.Current.Name;
                    piece = piece?.Trim();
                    if (!string.IsNullOrEmpty(piece) && seen.Add(piece)) text.AppendLine(piece);
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.ComponentModel.Win32Exception or COMException) { }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or COMException) { }
        return (AskAi.Clip(text.ToString(), AskAi.MaxContextChars), password);
    }
}
