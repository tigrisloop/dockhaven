using Dockhaven.Services.Widgets;
using Xunit;

namespace Dockhaven.Tests;

public class PowerModeTests
{
    [Theory]
    [InlineData("961cc777-2547-4f9d-8174-7d86181b8a7a", PowerMode.Mode.Efficiency)]
    [InlineData("00000000-0000-0000-0000-000000000000", PowerMode.Mode.Balanced)]
    [InlineData("3af9b8d9-7c97-431d-ad78-34a8bfea439f", PowerMode.Mode.Balanced)]
    [InlineData("ded574b5-45a0-4f42-8737-46345c09c238", PowerMode.Mode.Performance)]
    [InlineData("11111111-1111-1111-1111-111111111111", null)]
    public void MapsKnownWindowsModesOnly(string id, PowerMode.Mode? mode)
    {
        Assert.Equal(mode, PowerMode.FromOverlay(Guid.Parse(id)));
    }
}
