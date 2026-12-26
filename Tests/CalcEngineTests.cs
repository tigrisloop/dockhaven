using Dockhaven.Widgets;

namespace Dockhaven.Tests;

public class CalcEngineTests
{
    [Theory]
    [InlineData("2+3*4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("10 - 4 - 3", 3)]
    [InlineData("-5 + 2", -3)]
    [InlineData("2^3^2", 512)]            // power is right-associative
    [InlineData("sqrt(16) + 1", 5)]
    [InlineData("15% of 2400000", 360000)]
    [InlineData("200 + 10%", 220)]         // a bare percent after + means a share of the left side
    [InlineData("200 - 10%", 180)]
    [InlineData("1,000 + 1", 1001)]        // a comma before exactly three digits separates thousands
    [InlineData("1,5+1", 2.5)]             // any other comma is a decimal point
    [InlineData("1,234,567 + 1", 1234568)]
    [InlineData("0,25 * 8", 2)]
    [InlineData("1,5000 + 1", 2.5)]
    [InlineData("٣٫٥ + 1", 4.5)]           // the Arabic decimal sign
    [InlineData("١٬٠٠٠ + ١", 1001)]        // the Arabic thousands sign
    [InlineData("2 x 3", 6)]
    [InlineData("6 × 7", 42)]
    [InlineData("9 ÷ 3", 3)]
    [InlineData("٣ + ٤", 7)]              // Arabic-Indic digits
    [InlineData("۳ + ۴", 7)]              // Persian digits
    [InlineData("1.5 * 4", 6)]
    [InlineData("0,125*8", 1)]             // "0,125" is never a thousands group
    [InlineData("-0,125*8", -1)]
    [InlineData("0.125*8", 1)]
    [InlineData("10,000+1", 10001)]
    [InlineData("-2^2", -4)]               // the sign is applied to the power
    [InlineData("(-2)^2", 4)]
    [InlineData("2^-1", 0.5)]
    [InlineData("10% of 2^3", 0.8)]        // and so is "n% of"
    [InlineData("200 + -10%", 180)]
    public void Evaluates(string text, double expected)
    {
        Assert.Equal(expected, CalcEngine.Evaluate(text)!.Value, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("10 / 0")]
    [InlineData("(1 + 2")]
    [InlineData("sqrt(-4)")]
    [InlineData("2 +")]
    [InlineData("abc")]
    [InlineData("1 2")]
    [InlineData("1e999")]
    public void Rejects(string text) => Assert.Null(CalcEngine.Evaluate(text));

    [Fact]
    public void ATextTooLongToBeASumIsRefused() => Assert.Null(CalcEngine.Evaluate(new string('(', 200_000) + "1"));

    [Theory]
    [InlineData(1234.5, "1,234.5")]
    [InlineData(0, "0")]
    [InlineData(1000000, "1,000,000")]
    [InlineData(0.1 + 0.2, "0.3")]         // floating-point noise is rounded away
    [InlineData(-2.25, "-2.25")]
    public void Formats(double value, string expected) => Assert.Equal(expected, CalcEngine.Format(value));
}
