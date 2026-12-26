using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>Settings of "Mouse tools": every tool has its own switch. A missing record means all of them are off.</summary>
public sealed record MouseToolsSettings
{
    /// <summary>Shaking the pointer makes it large for a moment.</summary>
    public bool Shake { get; init; }

    /// <summary>Two taps of Ctrl do the same.</summary>
    public bool CtrlTwice { get; init; }

    public bool HideWhileTyping { get; init; }

    public bool ClickRings { get; init; }

    /// <summary>The <see cref="ShortcutActions"/> id each button opens; null leaves the button to Windows.</summary>
    public string? Middle { get; init; }
    public string? Back { get; init; }
    public string? Forward { get; init; }

    /// <summary>Settings from a file are untrusted: an action that is not in the table is dropped, and the button stays Windows' own.</summary>
    public MouseToolsSettings Clean() => this with { Middle = Known(Middle), Back = Known(Back), Forward = Known(Forward) };

    private static string? Known(string? id) => ShortcutActions.ById(id) is null ? null : id;
}
