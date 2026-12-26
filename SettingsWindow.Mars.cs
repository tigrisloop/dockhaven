using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;

namespace Dockhaven;

/// <summary>Settings, Mars: the provider (off until one is chosen), its address, key and model, the shortcuts and the person's own actions.</summary>
public partial class SettingsWindow
{
    private void BuildMarsPanel(StackPanel panel)
    {
        var app = (App)Application.Current;
        var view = new MarsSettingsView(() => _preferences.Current, change => SaveFeature(change), () => app.Shortcuts,
            (settings, token) => AskAiClient.ModelsAsync(settings, token),
            host => AiKeyStore.Load(host), (key, host) => AiKeyStore.Save(key, host), () => AiKeyStore.Hosts(), LocalWhisper.Shared);
        panel.Children.Add(view);
        OnFeatureRefresh(view.Refresh);
    }
}

/// <summary>
/// The controls of Settings, Mars. Each change is saved when it is made; the key goes to its own encrypted file. Voice input is
/// not a setting: it is on when <see cref="LocalWhisper"/> has been downloaded.
/// </summary>
internal sealed class MarsSettingsView : StackPanel
{
    private readonly Func<DockSettings> _settings;
    private readonly Action<Func<DockSettings, DockSettings>> _save;
    private readonly Func<MarsSettings, CancellationToken, Task<(IReadOnlyList<string> Models, string? ErrorKey)>> _list;
    private readonly Func<string, string?> _keyOf;
    private readonly Func<string, string, bool> _saveKey;
    private readonly Func<IReadOnlyList<string>> _keyHosts;
    private readonly LocalWhisper? _whisper;
    private LocalWhisper? _watched;
    private bool _filling, _removeFailed;

    internal ComboBox Provider { get; } = Choice("AiProvider");
    internal StackPanel ProviderPanel { get; } = new();
    internal TextBlock Destination { get; } = Note();
    internal StackPanel AddressRow { get; } = new();
    internal TextBox Address { get; } = Field("AiAddress", 300);
    internal StackPanel KeyRow { get; } = new();
    internal PasswordBox KeyBox { get; } = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 500 };
    internal Button SaveKey { get; } = Press("AiKeySave");
    internal TextBlock KeyStatus { get; } = Note();
    internal TextBox Model { get; } = Field("AiModel", 100);
    internal Button LoadModels { get; } = Press("MarsLoadModels");
    internal ComboBox Models { get; } = Choice("MarsModels");
    internal TextBlock Message { get; } = Note();
    internal ComboBox LanguageBox { get; } = Choice("MarsLanguage");
    internal List<ShortcutRecorderBox> Shortcuts { get; }
    internal List<(TextBox Name, TextBox Prompt)> Custom { get; } = [];
    internal ComboBox VoiceModel { get; } = Choice("MarsVoiceModel");
    internal TextBlock VoiceSize { get; } = Note();
    internal TextBlock VoiceStatus { get; } = Note();
    internal Button VoiceDownload { get; } = Press("MarsVoiceDownload");
    internal Button VoiceCancel { get; } = Press("MarsVoiceCancel");
    internal Button VoiceRemove { get; } = Press("MarsVoiceRemove");
    internal StackPanel SavedKeys { get; } = new();

    private MarsSettings Now => _settings().Mars ?? new();

    internal MarsSettingsView(Func<DockSettings> settings, Action<Func<DockSettings, DockSettings>> save, Func<ShortcutHost?> host,
        Func<MarsSettings, CancellationToken, Task<(IReadOnlyList<string> Models, string? ErrorKey)>> list,
        Func<string, string?> keyOf, Func<string, string, bool> saveKey, Func<IReadOnlyList<string>> keyHosts, LocalWhisper? whisper = null)
    {
        (_settings, _save, _list, _keyOf, _saveKey, _keyHosts, _whisper) = (settings, save, list, keyOf, saveKey, keyHosts, whisper);

        Children.Add(Text("MarsIntro"));
        Provider.ItemsSource = new[] { UiText.Get("MarsOff") }.Concat(Mars.Providers.Select(Mars.Name)).ToList();
        Labelled(this, "AiProvider", Provider);

        AutomationProperties.SetName(KeyBox, UiText.Get("AiKey"));
        // Settings has a look for text boxes and none for password boxes.
        KeyBox.Padding = new Thickness(10, 8, 10, 8);
        KeyBox.SetResourceReference(Control.BackgroundProperty, "SettingsControl");
        KeyBox.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        KeyBox.SetResourceReference(PasswordBox.CaretBrushProperty, "TextPrimary");
        KeyBox.SetResourceReference(Control.BorderBrushProperty, "MenuStroke");
        ProviderPanel.Children.Add(Destination);
        Labelled(AddressRow, "AiAddress", Address);
        ProviderPanel.Children.Add(AddressRow);
        Labelled(KeyRow, "AiKey", KeyBox);
        KeyRow.Children.Add(SaveKey);
        KeyRow.Children.Add(KeyStatus);
        ProviderPanel.Children.Add(KeyRow);
        Labelled(ProviderPanel, "AiModel", Model);
        ProviderPanel.Children.Add(LoadModels);
        Models.Visibility = Visibility.Collapsed;
        ProviderPanel.Children.Add(Models);
        Children.Add(ProviderPanel);
        Message.Foreground = System.Windows.Media.Brushes.OrangeRed;
        AutomationProperties.SetLiveSetting(Message, AutomationLiveSetting.Polite);
        Children.Add(Message);
        Children.Add(SavedKeys); // also while Mars is off, and for hosts that are not used any more

        LanguageBox.ItemsSource = new[] { UiText.Get("MarsSameLanguage") }
            .Concat(Enum.GetValues<AppLanguage>().Select(language => UiText.Languages[language].Name)).ToList();
        Labelled(this, "MarsLanguage", LanguageBox);
        if (whisper is not null) AddVoice(whisper);

        Heading("MarsKeys");
        Shortcuts = new[] { "mars", "marscopy", "marsreplace", "marsfollowup", "marstranslate", "marsread" }
            .Select(id => new ShortcutRecorderBox(id, settings, save, host) { Margin = new Thickness(0, 0, 0, 8) }).ToList();
        foreach (var row in Shortcuts) Children.Add(row);

        Heading("MarsCustom");
        for (var i = 0; i < MarsSettings.CustomSlots; i++)
        {
            var name = Field(UiText.Format("MarsCustomName", i + 1), MarsSettings.NameChars, literal: true);
            var prompt = Field(UiText.Format("MarsCustomPrompt", i + 1), MarsSettings.PromptChars, literal: true);
            prompt.AcceptsReturn = true;
            prompt.TextWrapping = TextWrapping.Wrap;
            prompt.MaxHeight = 90;
            prompt.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            foreach (var box in new[] { name, prompt })
            {
                Children.Add(new TextBlock { Text = AutomationProperties.GetName(box), Margin = new Thickness(0, 8, 0, 2) });
                box.LostKeyboardFocus += (_, _) => SaveCustom();
                Children.Add(box);
            }
            Custom.Add((name, prompt));
        }

        Provider.SelectionChanged += (_, _) =>
        {
            if (_filling || Provider.SelectedIndex < 0) return;
            var chosen = Provider.SelectedIndex == 0 ? "" : Mars.Providers[Provider.SelectedIndex - 1];
            Models.Visibility = Visibility.Collapsed;
            Say("");
            // Another provider has its own address and models: none is carried over.
            Change(mars => mars with { Provider = chosen, Endpoint = "", Model = "" });
        };
        Address.LostKeyboardFocus += (_, _) => SaveAddress();
        Model.LostKeyboardFocus += (_, _) => SaveModel();
        SaveKey.Click += (_, _) => StoreKey();
        LoadModels.Click += async (_, _) => await LoadAsync();
        Models.SelectionChanged += (_, _) =>
        {
            if (_filling || Models.SelectedItem is not string model) return;
            Model.Text = model;
            SaveModel();
        };
        LanguageBox.SelectionChanged += (_, _) =>
        {
            if (_filling || LanguageBox.SelectedIndex < 0) return;
            var language = LanguageBox.SelectedIndex == 0 ? "" : Enum.GetNames<AppLanguage>()[LanguageBox.SelectedIndex - 1];
            Change(mars => mars with { Language = language });
        };

        // A window that closes does not take the focus from a box first, so what is typed there is saved then.
        Window? window = null;
        void Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveAddress();
            SaveModel();
            SaveCustom();
        }
        Loaded += (_, _) =>
        {
            if (window is not null) return;
            window = Window.GetWindow(this);
            if (window is not null) window.Closing += Closing;
        };
        // Also when the page is rebuilt (another language): an old copy must not write its boxes over newer settings.
        Unloaded += (_, _) =>
        {
            if (window is not null) window.Closing -= Closing;
            window = null;
        };
        Refresh();
    }

    /// <summary>Shows what is saved now. A box that is being typed in is left alone.</summary>
    internal void Refresh()
    {
        _filling = true;
        var mars = Now;
        var on = Mars.IsProvider(mars.Provider);
        Provider.SelectedIndex = on ? Array.IndexOf(Mars.Providers, mars.Provider) + 1 : 0;
        ProviderPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AddressRow.Visibility = mars.Provider is Mars.Anthropic or Mars.Gemini ? Visibility.Collapsed : Visibility.Visible;
        KeyRow.Visibility = Mars.RunsHere(mars.Provider) ? Visibility.Collapsed : Visibility.Visible;
        Destination.Text = on ? MarsBoxView.DestinationOf(mars) : "";
        Fill(Address, mars.Endpoint);
        Fill(Model, mars.Model);
        KeyStatus.Text = UiText.Get(Mars.Address(mars) is { } address && _keyOf(address.Host) is not null ? "AiKeySaved" : "AiKeyNone");
        LanguageBox.SelectedIndex = Array.IndexOf(Enum.GetNames<AppLanguage>(), mars.Language) + 1;
        for (var i = 0; i < Custom.Count; i++)
        {
            var action = mars.Custom?.ElementAtOrDefault(i) ?? new();
            Fill(Custom[i].Name, action.Name);
            Fill(Custom[i].Prompt, action.Prompt);
        }
        foreach (var row in Shortcuts) row.Refresh();
        _filling = false;
        ShowKeys();
        ShowVoice();
    }

    /// <summary>One row for each host with a key. Rebuilt only when the hosts change, so the keyboard stays where it is.</summary>
    private void ShowKeys()
    {
        var hosts = _keyHosts();
        SavedKeys.Visibility = hosts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (SavedKeys.Children.OfType<StackPanel>().Select(row => (string)row.Tag).SequenceEqual(hosts)) return;
        SavedKeys.Children.Clear();
        if (hosts.Count == 0) return;
        SavedKeys.Children.Add(new TextBlock { Text = UiText.Get("MarsSavedKeys"), Margin = new Thickness(0, 12, 0, 0) });
        foreach (var host in hosts)
        {
            var remove = Press("MarsRemoveKey");
            remove.Margin = new Thickness(10, 0, 0, 0);
            AutomationProperties.SetName(remove, $"{UiText.Get("MarsRemoveKey")}: {host}");
            remove.Click += (_, _) =>
            {
                WriteKey("", host);
                Provider.Focus(); // the button is gone with its row
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Tag = host };
            row.Children.Add(new TextBlock { Text = host, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(remove);
            SavedKeys.Children.Add(row);
        }
    }

    private static string Megabytes(long bytes) => Math.Round(bytes / 1_000_000.0).ToString("0");

    private void AddVoice(LocalWhisper whisper)
    {
        Heading("MarsVoice");
        Children.Add(Text("MarsVoiceIntro"));
        VoiceModel.ItemsSource = whisper.Offered.Select(model => UiText.Format("MarsVoiceItem", model.Name, Megabytes(model.File.Size))).ToList();
        var start = whisper.Installed ?? whisper.Offered.FirstOrDefault(model => model.Id == "base") ?? whisper.Offered[0];
        VoiceModel.SelectedIndex = whisper.Offered.ToList().IndexOf(start);
        Labelled(this, "MarsVoiceModel", VoiceModel);
        AutomationProperties.SetLiveSetting(VoiceStatus, AutomationLiveSetting.Polite);
        foreach (var control in new FrameworkElement[] { VoiceSize, VoiceDownload, VoiceCancel, VoiceStatus, VoiceRemove }) Children.Add(control);

        VoiceModel.SelectionChanged += (_, _) => ShowVoice();
        VoiceDownload.Click += async (_, _) =>
        {
            _removeFailed = false;
            var download = whisper.InstallAsync(whisper.Offered[VoiceModel.SelectedIndex]);
            ShowVoice();
            await download;
        };
        VoiceCancel.Click += (_, _) => whisper.CancelInstall();
        VoiceRemove.Click += (_, _) =>
        {
            _removeFailed = !whisper.Remove();
            ShowVoice();
        };
        // The download goes on when this page is left; the page only watches it while it is shown.
        Loaded += (_, _) =>
        {
            if (_watched is not null) return;
            (_watched = whisper).Changed += VoiceChanged;
            ShowVoice();
        };
        Unloaded += (_, _) =>
        {
            if (_watched is not null) _watched.Changed -= VoiceChanged;
            _watched = null;
        };
    }

    private void VoiceChanged()
    {
        if (Dispatcher.CheckAccess()) ShowVoice();
        else Dispatcher.BeginInvoke(ShowVoice);
    }

    /// <summary>What can be done about voice input now, and where a download is.</summary>
    private void ShowVoice()
    {
        if (_whisper is null || VoiceModel.SelectedIndex < 0) return;
        var busy = _whisper.Installing;
        var installed = _whisper.Installed;
        if (busy is not null) VoiceModel.SelectedIndex = _whisper.Offered.ToList().IndexOf(busy);
        var chosen = _whisper.Offered[VoiceModel.SelectedIndex];

        VoiceModel.IsEnabled = busy is null;
        var offered = busy is null && chosen != installed;
        VoiceDownload.Visibility = VoiceSize.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        if (offered) VoiceSize.Text = UiText.Format("MarsVoiceSize", Megabytes(_whisper.DownloadSize(chosen)));
        VoiceCancel.Visibility = busy is null ? Visibility.Collapsed : Visibility.Visible;
        VoiceRemove.Visibility = busy is null && _whisper.HasFiles ? Visibility.Visible : Visibility.Collapsed;

        var status = busy is not null ? UiText.Format("MarsVoiceDownloading", _whisper.Percent)
            : _removeFailed ? UiText.Get("MarsVoiceRemoveFailed")
            : _whisper.ErrorKey is { } error ? UiText.Get(error)
            : installed is null ? UiText.Get("MarsVoiceNotInstalled") : UiText.Format("MarsVoiceInstalled", installed.Name);
        if (VoiceStatus.Text == status) return;
        VoiceStatus.Text = status;
        // Not every percent: Narrator would not stop talking.
        if (busy is null) UIElementAutomationPeer.CreatePeerForElement(VoiceStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void Fill(TextBox box, string text)
    {
        if (!box.IsKeyboardFocused && box.Text != text) box.Text = text;
    }

    private void Change(Func<MarsSettings, MarsSettings> change)
    {
        _save(settings => settings with { Mars = change(settings.Mars ?? new()).Clean() });
        Refresh();
    }

    /// <summary>Saves the address when Mars would use it; an empty one means the provider's usual address.</summary>
    internal void SaveAddress()
    {
        var typed = Address.Text.Trim();
        var mars = Now;
        if (!Mars.IsProvider(mars.Provider) || typed == mars.Endpoint) return;
        if (typed.Length > 0 && Mars.Address(mars with { Endpoint = typed }) is null)
        {
            Say("AiBadAddress");
            return;
        }
        Say("");
        Change(m => m with { Endpoint = typed });
    }

    private void SaveModel()
    {
        var typed = Model.Text.Trim();
        if (Mars.IsProvider(Now.Provider) && typed != Now.Model) Change(m => m with { Model = typed });
    }

    internal void SaveCustom()
    {
        var typed = Custom.Select(row => new MarsCustomAction(row.Name.Text.Trim(), row.Prompt.Text.Trim())).ToList();
        var mars = Now;
        var cleaned = (mars with { Custom = typed }).Clean().Custom;
        if ((cleaned ?? []).SequenceEqual(mars.Custom ?? [])) return;
        Change(m => m with { Custom = cleaned });
    }

    private void StoreKey()
    {
        // The field is empty after every save: an empty one must not remove the key that was saved.
        if (string.IsNullOrWhiteSpace(KeyBox.Password)) return;
        SaveAddress();
        // A typed address that was refused is not the saved one: the key would be kept for, and sent to, the wrong host.
        if (AddressRow.Visibility == Visibility.Visible && Address.Text.Trim() != Now.Endpoint || Mars.Address(Now) is not { } address)
        {
            Say("AiBadAddress");
            return;
        }
        WriteKey(KeyBox.Password, address.Host);
        KeyBox.Clear();
    }

    /// <summary>Saves the key of one host; an empty one removes it.</summary>
    private void WriteKey(string key, string host)
    {
        try
        {
            Say(_saveKey(key, host) ? "" : "AiWrongKey");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            AppLog.Write("Mars key: " + ex.GetType().Name);
            Say("AiFailed");
        }
        Refresh();
    }

    private async Task LoadAsync()
    {
        var asked = Now;
        LoadModels.IsEnabled = false;
        Say("AiWaiting");
        var (models, error) = await _list(asked, CancellationToken.None);
        LoadModels.IsEnabled = true;
        if (Now.Provider != asked.Provider) return; // an answer about the provider chosen before
        _filling = true;
        Models.ItemsSource = models;
        Models.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _filling = false;
        Say(error switch { null => "", "AiTimeout" => "MarsTimeout", _ => error });
    }

    private void Say(string key)
    {
        var text = key.Length == 0 ? "" : UiText.Get(key);
        var changed = Message.Text != text;
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (changed && text.Length > 0) UIElementAutomationPeer.CreatePeerForElement(Message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static TextBlock Note() => new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

    private static TextBlock Text(string key)
    {
        var note = Note();
        note.Text = UiText.Get(key);
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        return note;
    }

    private void Heading(string key)
    {
        var heading = new TextBlock { Text = UiText.Get(key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 8) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
        Children.Add(heading);
    }

    private static void Labelled(Panel panel, string key, Control control)
    {
        panel.Children.Add(new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 2) });
        panel.Children.Add(control);
    }

    private static ComboBox Choice(string key)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, UiText.Get(key));
        return box;
    }

    private static TextBox Field(string key, int most, bool literal = false)
    {
        var box = new TextBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = most };
        AutomationProperties.SetName(box, literal ? key : UiText.Get(key));
        return box;
    }

    private static Button Press(string key)
    {
        var button = new Button { Content = UiText.Get(key), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(button, UiText.Get(key));
        return button;
    }
}
