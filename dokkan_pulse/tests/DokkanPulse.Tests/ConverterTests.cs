using System.Globalization;
using DokkanPulse.App;

namespace DokkanPulse.Tests;

public sealed class ConverterTests
{
    [Fact]
    public void Unused_values_are_dimmed()
    {
        var c = new UsedToOpacityConverter();
        Assert.Equal(1.0, c.Convert(true, typeof(double), null, CultureInfo.InvariantCulture));
        Assert.Equal(0.45, c.Convert(false, typeof(double), null, CultureInfo.InvariantCulture));
        Assert.Equal(1.0, c.Convert(null, typeof(double), null, CultureInfo.InvariantCulture));
    }
}
