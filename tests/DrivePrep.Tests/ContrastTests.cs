using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace DrivePrep.Tests;

public class ContrastTests
{
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    static Dictionary<string, string> Colours(string theme, [CallerFilePath] string here = "")
    {
        var file = Path.Combine(here, "..", "..", "..", "src", "DrivePrep", "Theme.xaml");
        return XDocument.Load(file).Descendants().Single(e => (string?)e.Attribute(X + "Key") == theme).Elements()
            .Where(e => e.Name.LocalName == "SolidColorBrush").ToDictionary(e => (string?)e.Attribute(X + "Key") ?? "", e => (string?)e.Attribute("Color") ?? "");
    }

    static double Light(string colour)
    {
        double Part(int at)
        {
            var part = int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(1) + 0.7152 * Part(3) + 0.0722 * Part(5);
    }

    static double Contrast(string a, string b)
    {
        var (low, high) = (Math.Min(Light(a), Light(b)), Math.Max(Light(a), Light(b)));
        return (high + 0.05) / (low + 0.05);
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("Light")]
    public void WordsStandOutInLightAndDark(string theme)
    {
        var colours = Colours(theme);
        foreach (var words in new[] { "DpText", "DpSub", "DpGood", "DpWarn", "DpBad", "DpLive" })
            foreach (var under in new[] { "DpBg", "DpCard", "DpSel" })
                Assert.True(Contrast(colours[words], colours[under]) >= 4.5, $"{words} on {under}, {theme}: {Contrast(colours[words], colours[under]):0.0}");
        Assert.True(Contrast(colours["DpOnErase"], colours["DpErase"]) >= 4.5);
    }
}
