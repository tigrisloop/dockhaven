namespace Dockhaven.Services;

internal sealed class WindowOpacity
{
    /// <summary>A window never gets less visible than this, in percent: it must stay findable and clickable.</summary>
    internal const int Least = 30;
}
