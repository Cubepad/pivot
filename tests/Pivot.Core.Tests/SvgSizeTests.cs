using System.Text;
using Pivot.Core.Images;

namespace Pivot.Core.Tests;

public class SvgSizeTests
{
    [Theory]
    [InlineData("<svg viewBox=\"0 0 400 400\">", 100, 100)]
    [InlineData("<svg viewBox=\"0 0 151 200\">", 75.5, 100)]
    [InlineData("<svg viewBox='0,0,200,50'>", 100, 25)]
    [InlineData("<svg width=\"20\">", 100, 100)]
    [InlineData("<svg viewBox=\"0 0 0 50\">", 100, 100)]
    [InlineData("", 100, 100)]
    public void Fits_the_drawing_inside_the_square(string svg, double width, double height)
    {
        var size = SvgSize.Fit(Encoding.UTF8.GetBytes(svg), 100);
        Assert.Equal(width, size.Width, 3);
        Assert.Equal(height, size.Height, 3);
    }
}
