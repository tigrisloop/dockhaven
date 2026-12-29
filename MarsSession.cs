using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Ai;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// What the Mars shortcut does: reads the selection, opens the ring at the pointer and then the box. One of the two is open at a
/// time, and pressing the shortcut again closes it. With nothing to work on, the box offers to read text from the screen or to
/// chat. Nothing runs while no window of Mars is open.
/// </summary>
internal static class MarsSession
{
    private static MarsRingWindow? _ring;
    private static MarsBoxWindow? _box, _chat;
    private static MarsSettings? _chatSettings;
    private static bool _starting; // the selection, or a part of the screen, is being read

    internal static async void Toggle(App app)
    {
        try { await StartAsync(app); }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or ArgumentException or Win32Exception)
        {
            AppLog.Write("Mars: " + ex.GetType().Name); // the message could hold text of the screen
        }
    }

    private static async Task StartAsync(App app)
    {
        if (_ring is { } ring)
        {
            ring.Close();
            return;
        }
        if (_box is { } open)
        {
            var front = open.IsActive;
            open.Close();
            if (front) return; // else something new was selected elsewhere: start over with it
        }
        var preferences = app.FeaturePreferences.Current;
        if (_starting || preferences.Mars is not { } settings || !Mars.IsProvider(settings.Provider)) return;
        var pointer = Cursor();
        var trigger = ShortcutActions.ChordOf(preferences, ShortcutActions.ById("mars")!)?.Key ?? 0;

        nint source;
        bool isPrivate;
        Selection read;
        _starting = true;
        try
        {
            using var desk = new WindowsSelectionDesk();
            source = desk.ForegroundWindow();
            isPrivate = AskAi.LooksPrivate(TitleOf(source));
            read = await SelectionGrab.GrabAsync(trigger, desk); // before anything of ours takes the focus
        }
        finally { _starting = false; }
        // They may have changed while the selection was read.
        if (app.FeaturePreferences.Current.Mars is not { } now || !Mars.IsProvider(now.Provider)) return;
        settings = now;

        var why = read.Status switch
        {
            SelectionStatus.Nothing => "MarsNothing",
            SelectionStatus.Elevated => "MarsElevated",
            SelectionStatus.Password => "MarsPasswordField",
            _ => null
        };
        // A password box only gets the reason: a picture of it shows dots.
        if (read.Status is SelectionStatus.Nothing or SelectionStatus.Elevated) Offer(app, settings, why!, isPrivate, pointer);
        else if (why is not null) ShowBox(app, MarsBoxView.Message(UiText.Get(why)), pointer, keys: false);
        else if (read.Status == SelectionStatus.Text) ShowRing(app, settings, read, isPrivate, source, pointer);
    }

    /// <summary>Says why there is nothing to work on and offers the two things that work without a selection.</summary>
    private static void Offer(App app, MarsSettings settings, string why, bool isPrivate, Point pointer) =>
        ShowBox(app, MarsBoxView.Message(UiText.Get(why),
            () => ReadScreen(app, settings, isPrivate),
            () => OpenChat(app, settings, pointer)), pointer, keys: false);

    private static async void ReadScreen(App app, MarsSettings settings, bool isPrivate)
    {
        try
        {
            string? text, error;
            _starting = true; // the shortcut waits while the screen is being chosen
            try { (text, error) = await ScreenTextGrab.ReadRegionAsync(delayMs: 200); }
            finally { _starting = false; }
            // They may have changed while the part of the screen was chosen.
            if (app.FeaturePreferences.Current.Mars is not { } now || !Mars.IsProvider(now.Provider)) return;
            settings = now;

            if (error is not null) Offer(app, settings, error, isPrivate, Cursor());
            // No window to paste into: what was read from a picture cannot be replaced.
            else if (text is not null) ShowRing(app, settings, FromScreen(text), isPrivate, source: 0, Cursor());
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or ArgumentException or Win32Exception)
        {
            AppLog.Write("Mars: " + ex.GetType().Name);
        }
    }

    /// <summary>One chat at a time: a second request brings the open one to the front, unless the settings have changed since.</summary>
    private static void OpenChat(App app, MarsSettings settings, Point pointer)
    {
        if (_chat is { } open)
        {
            if (_chatSettings == settings)
            {
                open.Activate();
                return;
            }
            open.Close(); // it names, and would send to, what was set before
        }
        var view = new MarsChatView(settings, (prompt, onText, token) => AskAiClient.StreamAsync(settings, prompt, onText, token), Ear());
        var chat = new MarsBoxWindow(view, pointer);
        CloseWhenMoved(chat, app.FeaturePreferences, settings);
        chat.Closed += (_, _) => { if (_chat == chat) _chat = null; };
        (_chat, _chatSettings) = (chat, settings);
        chat.Present();
    }

    private static void ShowRing(App app, MarsSettings settings, Selection read, bool isPrivate, nint source, Point pointer)
    {
        var view = new MarsRingView(MarsActions.All(settings, UiText.Current.Language), MarsBoxView.DestinationOf(settings),
            isPrivate ? UiText.Get("AiPrivate") : null);
        var ring = new MarsRingWindow(view, pointer);
        CloseWhenMoved(ring, app.FeaturePreferences, settings);
        ring.Closed += (_, _) => { if (_ring == ring) _ring = null; };
        view.Picked += action =>
        {
            ring.Close();
            var box = new MarsBoxView(new MarsBox(settings, action.Title, read.Text, read.Clipped, isPrivate,
                (prompt, onText, token) => AskAiClient.StreamAsync(settings, prompt, onText, token),
                Copy,
                source == 0 ? null : (answer, closed) => ReplaceAsync(app, source, read, answer, closed),
                link => OpenLinkAsync(link, (text, token) => LinkGuard.AllowedAsync(text, token), Ui.Open),
                MarsActions.All(settings, UiText.Current.Language)[0].Instruction,
                (text, token) => MarsSpeech.SpeakAsync(text, LanguageOf(settings), token), Ear()));
            ShowBox(app, box, pointer, keys: true);
            _ = box.SendAsync(Mars.Ask(action.Instruction, read.Text));
        };
        _ring = ring;
        ring.Present();
    }

    /// <summary>With <paramref name="keys"/> the box's own shortcuts are taken until it closes.</summary>
    private static void ShowBox(App app, MarsBoxView view, Point pointer, bool keys)
    {
        var box = new MarsBoxWindow(view, pointer);
        if (app.FeaturePreferences.Current.Mars is { } settings) CloseWhenMoved(box, app.FeaturePreferences, settings);
        Action<string> press = box.Press;
        box.Closed += (_, _) =>
        {
            app.Shortcuts?.CloseBox(press);
            if (_box == box) _box = null;
        };
        _box = box;
        box.Present();
        if (keys) app.Shortcuts?.OpenBox(press);
    }

    /// <summary>A window of Mars holds what was set when it opened: it closes when the provider, its address or the model changes.</summary>
    internal static void CloseWhenMoved(Window window, ApplicationPreferences preferences, MarsSettings openedWith)
    {
        // Listened to only while the window is open.
        void Changed(object? sender, EventArgs e)
        {
            if (!SameDestination(openedWith, preferences.Current.Mars)) window.Close(); // closing stops what it has running
        }
        preferences.Changed += Changed;
        window.Closed += (_, _) => preferences.Changed -= Changed;
    }

    private static bool SameDestination(MarsSettings opened, MarsSettings? now) =>
        now is not null && (opened.Provider, Mars.Address(opened), opened.Model) == (now.Provider, Mars.Address(now), now.Model);

    /// <summary>Voice input, or null while Local Whisper is not installed: then there is no microphone button.</summary>
    private static MarsHear? Ear() => LocalWhisper.Shared.Installed is null ? null : LocalWhisper.Shared.HearAsync;

    /// <summary>The language the person expects answers in, as a tag: the one set for Mars, else the interface's.</summary>
    private static string LanguageOf(MarsSettings settings) =>
        UiText.Languages[Enum.TryParse<AppLanguage>(settings.Language, out var chosen) ? chosen : UiText.Current.Language].Culture;

    /// <summary>Text read from a picture of the screen, taken as a selection is: trimmed, and cut when it is very long.</summary>
    internal static Selection FromScreen(string text) => SelectionGrab.Cut(text.Trim());

    private static bool Copy(string answer)
    {
        try
        {
            Clipboard.SetDataObject(answer.ReplaceLineEndings(), true);
            return true;
        }
        catch (ExternalException) { return false; }
    }

    private static async Task<bool> ReplaceAsync(App app, nint source, Selection read, string answer, CancellationToken closed)
    {
        using var desk = new WindowsSelectionDesk();
        var key = ShortcutActions.ChordOf(app.FeaturePreferences.Current, ShortcutActions.ById("marsreplace")!)?.Key ?? 0;
        return await SelectionGrab.PasteAsync(source, answer, key, desk, read, closed);
    }

    /// <summary>A link out of an answer: opened only as <see cref="LinkGuard"/> returned it, and only when a launch is allowed.</summary>
    internal static async Task<bool> OpenLinkAsync(string link, Func<string, CancellationToken, Task<Uri?>> guard, Action<string> open)
    {
        if (await guard(link, CancellationToken.None) is not { } address || !ShortcutPolicy.Allowed(address.AbsoluteUri)) return false;
        open(address.AbsoluteUri);
        return true;
    }

    private static Point Cursor()
    {
        GetCursorPos(out var at);
        return new(at.X, at.Y);
    }

    private static string TitleOf(nint window)
    {
        var title = new StringBuilder(256);
        GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int count);
}
