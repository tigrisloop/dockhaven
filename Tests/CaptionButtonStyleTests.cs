using System.Windows;
using System.Windows.Controls;

namespace Dockhaven.Tests;

public class CaptionButtonStyleTests
{
    [Theory]
    [InlineData("CaptionButton"), InlineData("CloseCaptionButton"), InlineData("MaximizeCaptionButton")]
    public void TheCaptionButtonTemplatesLoadAndAreBigEnoughToHit(string key) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var button = new Button { Style = (Style)Application.Current.FindResource(key) };
        button.ApplyTemplate();
        button.Measure(new Size(200, 200));
        Assert.True(button.DesiredSize.Width >= 24 && button.DesiredSize.Height >= 24, $"{key} is {button.DesiredSize}");
        Assert.NotNull(button.Template.FindName("Glyph", button));
    });
}
