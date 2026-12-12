using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WinGetUpdatesTests
{
    [Fact]
    public void ReadsLocalizedTableAndSkipsIncompleteIds()
    {
        const string columns = """
            Nom             ID             Version   Disponible  Source
            -----------------------------------------------------------
            Lecteur vidéo Vendor.Player  1.0       2.0         winget
            Other tool      Tool…          0.1       0.2         winget
            2 mises à niveau disponibles.
            """;
        var update = Assert.Single(DockUtilities.ReadUpdates(columns));
        Assert.Equal(new DockUtilities.Update("Lecteur vidéo", "Vendor.Player", "1.0", "2.0", "winget"), update);
    }
}
