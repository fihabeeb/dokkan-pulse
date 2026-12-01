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

    [Fact]
    public void Edited_row_is_the_one_whose_id_matches()
    {
        var c = new AllEqualConverter();
        Assert.Equal(true, c.Convert([166472L, (long?)166472L], typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, c.Convert([166472L, (long?)1166472L], typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, c.Convert([166472L, null], typeof(bool), null, CultureInfo.InvariantCulture));
    }
}
