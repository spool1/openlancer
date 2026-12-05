using System.Diagnostics;
using System.Linq;
using LibreLancer;
using OpenLancer.Editor;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The comm line page on the vanilla voices (section F.1 of the dialogue design). The page of a line of the voice with
/// the most lines reads the leaf of the line and the mission lines that name it. A line of the base game is read-only,
/// and Play plays it. The engine decoder gives the length, the format and the level. The test writes the times, with no
/// gate. It holds no retail text: the line comes from the data at run time.
/// </summary>
public sealed class CommLinePageRetailTests(ITestOutputHelper output)
{
    // The decoder of the engine is a native library in the folder of the platform.
    static CommLinePageRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void ALineOfTheVoiceWithTheMostLinesHasAReadOnlyPageThatPlays()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c9commline");
        using var session = workspace.Open();
        var most = session.Voices.Voices.MaxBy(v => v.Lines.Count)!;
        var line = most.Lines.First(l => session.Voices.Playable(most, l));

        var start = Stopwatch.GetTimestamp();
        var view = Assert.IsType<AudioItemPageView>(AudioItemViews.Line(session, line.Section));
        output.WriteLine($"Comm line page: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, " +
                         $"{view.MissionUsers.Count} mission lines");

        Assert.Equal((line.Name, most.Nickname), (view.Name, view.Voice));
        Assert.False(view.CanEdit);
        Assert.Equal(view.LockReason, view.FieldLock);
        Assert.Equal(LineAudioState.Ok, view.Audio.State);
        Assert.Equal(LinePlaySource.Staged, EditorAudio.SourceOf(view.Audio.State, false));
        start = Stopwatch.GetTimestamp();
        var measured = view.Audio.Measure();
        output.WriteLine($"Decode: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, " +
                         $"{AudioItemPage.FormatText(measured.Format, measured.SampleRate)}");
        Assert.True(measured.Seconds > 0, $"The line has the length {measured.Seconds}.");
        Assert.NotEqual("", AudioItemPage.FormatText(measured.Format, measured.SampleRate));
        Assert.NotNull(measured.RmsDb);
    }
}
