namespace Dockhaven.DesktopWidgets;

/// <summary>A shortcut on a shelf. Removing it forgets the shortcut; what it points to is never touched.</summary>
public sealed class ShelfLink
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}
