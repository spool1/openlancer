using System;
using System.Text.RegularExpressions;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The text of a game file after the <c>filereplace</c> operations of an FLMM script. Each operation replaces the text
/// of its <c>dest</c> with the text of its <c>source</c>, as FLMM does. The script lets a <c>dest</c> occur only once,
/// so the test checks that the first match is the only match.
/// </summary>
internal static partial class FlmmFileReplace
{
    /// <summary>Applies the filereplace operations of a script on one file, in script order.</summary>
    /// <param name="text">The text of the game file. Each line end becomes CR LF, as the script has it.</param>
    /// <param name="xml">The text of <c>script.xml</c>.</param>
    /// <param name="file">The <c>file</c> attribute of the operations, for example
    /// <c>DATA\UNIVERSE\universe.ini</c>.</param>
    public static string Apply(string text, string xml, string file)
    {
        text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        foreach (Match op in Operation().Matches(xml))
        {
            if (!op.Groups["file"].Value.Equals(file, StringComparison.OrdinalIgnoreCase))
                continue;
            var dest = op.Groups["dest"].Value.TrimEnd('\r', '\n');
            var source = op.Groups["source"].Value.TrimEnd('\r', '\n');
            var at = text.IndexOf(dest, StringComparison.Ordinal);
            Assert.True(at >= 0, $"FLMM finds no '{dest}' in {file}.");
            Assert.Equal(at, text.LastIndexOf(dest, StringComparison.Ordinal));
            text = text[..at] + source + text[(at + dest.Length)..];
        }
        return text;
    }

    [GeneratedRegex("<data file=\"(?<file>[^\"]*)\" method=\"filereplace\">\r\n<dest>\r\n(?<dest>.*?)</dest>\r\n" +
                    "<source>\r\n(?<source>.*?)</source>", RegexOptions.Singleline)]
    private static partial Regex Operation();
}
