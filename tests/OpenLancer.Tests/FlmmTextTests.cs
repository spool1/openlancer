using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The text that FLMM writes when it converts a binary INI file to text. The <c>dest</c> lines of the sample mods of
/// FLMM on binary files have this form. An integer has its digits, and a string stays as it is. A float has six
/// decimals, as the C format <c>%f</c> writes them. The data is invented.
/// </summary>
public sealed class FlmmTextTests
{
    [Theory]
    [InlineData(16.3f, "16.299999")]
    [InlineData(91.5f, "91.500000")]
    [InlineData(0.001f, "0.001000")]
    [InlineData(-2.5f, "-2.500000")]
    [InlineData(5f, "5.000000")]
    [InlineData(1239.5f, "1239.500000")]
    public void AFloatHasSixDecimals(float value, string text) =>
        Assert.Equal(text, FlmmText.Value(new SingleValue(value, null)));

    [Theory]
    [InlineData(5, "5")]
    [InlineData(-1, "-1")]
    [InlineData(int.MinValue, "-2147483648")]
    public void AnIntegerHasItsDigits(int value, string text) => Assert.Equal(text, FlmmText.Value(new Int32Value(value)));

    [Fact]
    public void AStringIsAsItIs() =>
        Assert.Equal(@"equipment\models\x.mat", FlmmText.Value(new StringValue(@"equipment\models\x.mat")));

    /// <summary>The text of a whole binary file. Each line is <c>key = v1, v2</c>, with one space around <c>=</c> and a
    /// comma and a space between values. An empty line comes between two sections, and the lines end with CR
    /// LF.</summary>
    [Fact]
    public void TheTextOfABinaryFileHasTheValueTypesOfTheFile()
    {
        using var bytes = new MemoryStream();
        IniWriter.WriteBini(bytes, IniFile.ParseFile("goods.ini", new MemoryStream(Encoding.ASCII.GetBytes(
            "[Good]\nnickname = g2\nprice = 91.5\nhit_pts = 4, 0.3\n\n[Good]\nnickname = g3\nprice = 5\n"))).ToArray());
        var document = IniDocument.Parse("goods.ini", bytes.ToArray());

        var text = IniDocument.TextEncoding.GetString(FlmmText.Of(document));

        Assert.True(document.IsBinary);
        Assert.Equal("[Good]\r\nnickname = g2\r\nprice = 91.500000\r\nhit_pts = 4, 0.300000\r\n\r\n[Good]\r\n" +
                     "nickname = g3\r\nprice = 5\r\n", text);
    }

    /// <summary>A line without a value is the key alone, with no <c> = </c>. The sample mods and the FLMM test have no
    /// such line, so nobody tested this form. The warning of each binary file asks for an FLMM check.</summary>
    [Fact]
    public void ALineWithoutAValueIsTheKeyAlone()
    {
        using var bytes = new MemoryStream();
        IniWriter.WriteBini(bytes, IniFile.ParseFile("navbar.ini", new MemoryStream(Encoding.ASCII.GetBytes(
            "[NavBar]\nhardpoint\nnickname = n1\n"))).ToArray());
        var document = IniDocument.Parse("navbar.ini", bytes.ToArray());

        var text = IniDocument.TextEncoding.GetString(FlmmText.Of(document));

        Assert.True(document.IsBinary);
        Assert.Equal("[NavBar]\r\nhardpoint\r\nnickname = n1\r\n", text);
    }
}
