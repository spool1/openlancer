using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LibreLancer;
using OpenLancer.Editor.Database;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The Database category "Voices" and the voice page on the vanilla voices (section F.1 of the dialogue design). The
/// table has a row for each voice and a child row for each comm line. The voice page of the voice with the most lines
/// reads each line of its bank, and the engine decoder gives the length of the audio. A voice of the base game is
/// read-only, and its completeness panel hides the steps that the base game misses. The test writes the times, with no
/// gate. It holds no retail text: the voice comes from the data at run time.
/// </summary>
public sealed class VoicePageRetailTests(ITestOutputHelper output)
{
    // The decoder of the engine is a native library in the folder of the platform.
    static VoicePageRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>The lines whose length the test measures.</summary>
    private const int MeasuredLines = 20;

    [Fact]
    public void TheVoicesTableAndTheVoicePageReadTheVanillaVoices()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c9voicepage");
        using var session = workspace.Open();

        var start = Stopwatch.GetTimestamp();
        var table = DatabasePanel.VoicesTable(session, _ => false);
        output.WriteLine($"Voices table: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, {table.RowCount} rows");

        var voices = session.Voices.Voices;
        Assert.Equal(voices.Count, table.RowCount);
        Assert.Equal(voices.Sum(v => v.Lines.Count), table.Rows.Sum(r => r.Children?.Count ?? 0));
        Assert.All(table.Rows, r => Assert.Equal("Base data", r.Texts[1]));
        Assert.DoesNotContain(table.Rows, r => r.Marked);

        start = Stopwatch.GetTimestamp();
        var again = DatabasePanel.VoicesTable(session, _ => false);
        output.WriteLine($"Voices table again: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        Assert.Equal(table.RowCount, again.RowCount);

        var most = voices.MaxBy(v => v.Lines.Count)!;
        start = Stopwatch.GetTimestamp();
        var view = Assert.IsType<VoicePageView>(VoiceViews.Page(session, most.Section));
        output.WriteLine($"Voice page of {view.Lines.Count} lines: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");

        Assert.Equal(most.Lines.Count, view.Lines.Count);
        Assert.False(view.CanEdit);
        Assert.True(view.Completeness.Complete);
        Assert.DoesNotContain(view.Lines, l => l.Audio == LineAudioState.Unreadable);
        var played = view.Lines.Where(l => l.Wav != null).Take(MeasuredLines).ToList();
        Assert.NotEmpty(played);
        var lengths = Enumerable.Repeat(double.NaN, played.Count).ToArray();
        start = Stopwatch.GetTimestamp();
        VoicePage.MeasureLengths(played, lengths, CancellationToken.None);
        output.WriteLine($"Lengths of {played.Count} lines: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        Assert.All(lengths, l => Assert.True(l > 0, $"A line has the length {l}."));
    }
}
