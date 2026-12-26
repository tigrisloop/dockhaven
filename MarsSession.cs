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
/// time, and pressing the shortcut again closes it. Nothing runs while neither is open.
/// </summary>
internal static class MarsSession
{
    private static MarsRingWindow? _ring;
    private static MarsBoxWindow? _box;
    private static bool _starting;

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
        GetCursorPos(out var cursor);
        var pointer = new Point(cursor.X, cursor.Y);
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

        var why = read.Status switch
        {
            SelectionStatus.Nothing => "MarsNothing",
            SelectionStatus.Elevated => "MarsElevated",
            SelectionStatus.Password => "MarsPasswordField",
            _ => null
        };
        if (why is not null) ShowBox(app, MarsBoxView.Message(UiText.Get(why)), pointer, keys: false);
        else if (read.Status == SelectionStatus.Text) ShowRing(app, settings, read, isPrivate, source, pointer);
    }

    private static void ShowRing(App app, MarsSettings settings, Selection read, bool isPrivate, nint source, Point pointer)
    {
        var view = new MarsRingView(MarsActions.All(settings, UiText.Current.Language), MarsBoxView.DestinationOf(settings),
            isPrivate ? UiText.Get("AiPrivate") : null);
        var ring = new MarsRingWindow(view, pointer);
        ring.Closed += (_, _) => { if (_ring == ring) _ring = null; };
        view.Picked += action =>
        {
            ring.Close();
            var box = new MarsBoxView(new MarsBox(settings, action.Title, read.Text, read.Clipped, isPrivate,
                (prompt, onText, token) => AskAiClient.StreamAsync(settings, prompt, onText, token),
                Copy,
                answer => ReplaceAsync(app, source, answer),
                link => OpenLinkAsync(link, (text, token) => LinkGuard.AllowedAsync(text, token), Ui.Open),
                MarsActions.All(settings, UiText.Current.Language)[0].Instruction,
                (text, token) => MarsSpeech.SpeakAsync(text, LanguageOf(settings), token)));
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
        Action<string> press = view.Press;
        box.Closed += (_, _) =>
        {
            app.Shortcuts?.CloseBox(press);
            if (_box == box) _box = null;
        };
        _box = box;
        box.Present();
        if (keys) app.Shortcuts?.OpenBox(press);
    }

    /// <summary>The language the person expects answers in, as a tag: the one set for Mars, else the interface's.</summary>
    private static string LanguageOf(MarsSettings settings) =>
        UiText.Languages[Enum.TryParse<AppLanguage>(settings.Language, out var chosen) ? chosen : UiText.Current.Language].Culture;

    private static bool Copy(string answer)
    {
        try
        {
            Clipboard.SetDataObject(answer.ReplaceLineEndings(), true);
            return true;
        }
        catch (ExternalException) { return false; }
    }

    private static async Task<bool> ReplaceAsync(App app, nint source, string answer)
    {
        using var desk = new WindowsSelectionDesk();
        var key = ShortcutActions.ChordOf(app.FeaturePreferences.Current, ShortcutActions.ById("marsreplace")!)?.Key ?? 0;
        return await SelectionGrab.PasteAsync(source, answer, key, desk);
    }

    /// <summary>A link out of an answer: opened only as <see cref="LinkGuard"/> returned it, and only when a launch is allowed.</summary>
    internal static async Task<bool> OpenLinkAsync(string link, Func<string, CancellationToken, Task<Uri?>> guard, Action<string> open)
    {
        if (await guard(link, CancellationToken.None) is not { } address || !ShortcutPolicy.Allowed(address.AbsoluteUri)) return false;
        open(address.AbsoluteUri);
        return true;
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
