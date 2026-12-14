using System;
using System.Text.RegularExpressions;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The text of a game file after the <c>sectionappend</c> operations of an FLMM script. Each operation finds the lines of
/// its <c>section</c> and adds the lines of its <c>source</c> after them, as FLMM does. FLMM takes the first match, and
/// the script lets an anchor occur only once as whole lines. So the test checks that the first match is the only match,
/// with exact letter case and with any letter case, and that it is whole lines.
/// </summary>
internal static partial class FlmmSectionAppend
{
    /// <summary>Applies the sectionappend operations of a script on one file, in script order.</summary>
    /// <param name="text">The text of the game file. Each line end becomes CR LF, as the script has it.</param>
    /// <param name="xml">The text of <c>script.xml</c>.</param>
    /// <param name="file">The <c>file</c> attribute of the operations, for example <c>EXE\freelancer.ini</c>.</param>
    public static string Apply(string text, string xml, string file)
    {
        text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        foreach (Match op in Operation().Matches(xml))
        {
            if (!op.Groups["file"].Value.Equals(file, StringComparison.OrdinalIgnoreCase))
                continue;
            var anchor = op.Groups["section"].Value.TrimEnd('\r', '\n');
            var source = op.Groups["source"].Value.TrimEnd('\r', '\n');
            var at = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, $"FLMM finds no '{anchor}' in {file}.");
            foreach (var comparison in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
            {
                Assert.Equal(at, text.IndexOf(anchor, comparison));
                Assert.Equal(at, text.LastIndexOf(anchor, comparison));
            }
            var end = at + anchor.Length;
            Assert.True(at == 0 || text[at - 1] == '\n', $"'{anchor}' does not start at a line start.");
            Assert.True(end == text.Length || text[end] == '\r', $"'{anchor}' does not end at a line end.");
            text = text[..end] + "\r\n" + source + text[end..];
        }
        return text;
    }

    [GeneratedRegex("<data file=\"(?<file>[^\"]*)\" method=\"sectionappend\">\r\n<section>\r\n(?<section>.*?)</section>\r\n" +
                    "<source>\r\n(?<source>.*?)</source>", RegexOptions.Singleline)]
    private static partial Regex Operation();
}
