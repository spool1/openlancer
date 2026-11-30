using System.Globalization;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Ini;

namespace OpenLancer.Data.Export;

/// <summary>
/// The text that FLMM writes when it converts a binary INI file to text before it edits the file. Each line is
/// <c>key = v1, v2</c>. An integer writes its digits. A float writes six decimals, as the C format <c>%f</c> writes them,
/// for example <c>16.299999</c> for the float of 16.3. A string writes its text. This class writes a line without a
/// value as the key alone. The sample mods and the FLMM test have no such line, so nobody tested this form.
/// </summary>
/// <remarks>Each <c>dest</c> line of the FLMM sample mods on a binary file of the game has this form. So the anchors and the
/// <c>dest</c> lines of an FLMM script on a binary file come from this text. The export gives a warning for each binary
/// file, so that the author checks the package with FLMM before a publish.</remarks>
internal static class FlmmText
{
    /// <summary>The text of a binary file after the conversion of FLMM, with CR LF line ends and the code page of text
    /// files.</summary>
    public static byte[] Of(IniDocument document) =>
        IniDocument.TextEncoding.GetBytes(IniLines.Text(document.Sections, Value));

    /// <summary>The text of one value of a binary file after the conversion of FLMM.</summary>
    public static string Value(ValueBase value) => value switch
    {
        Int32Value number => ((int)number).ToString(CultureInfo.InvariantCulture),
        SingleValue single => ((double)(float)single).ToString("F6", CultureInfo.InvariantCulture),
        _ => RetailText.Of(value),
    };
}
