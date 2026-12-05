using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.Missions;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The audio rows of the mission studio and the comm line picker on the vanilla story scripts (section F.1 of the
/// dialogue design). Each comm line of a story script gets the voice that plays it. The rows that are not in the voice
/// of the speaker are the comm lines of the voice rule of the save checks. The picker holds each comm line of each
/// voice. The test writes the times, with no gate. It holds no retail text: the names come from the data at run time.
/// </summary>
public sealed class MissionAudioRetailTests(ITestOutputHelper output)
{
    // The decoder of the engine is a native library in the folder of the platform.
    static MissionAudioRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void TheStoryScriptsGetTheAudioOfEachCommLineAndThePickerHoldsEachLine()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c9missionaudio");
        var session = workspace.Open();
        var models = MissionSchema.Retail.StorySlots.Select(s => session.DataPath(s.Path)!)
            .Where(p => session.OpenDocument(p) is { HoldsScript: true }).Select(session.Missions.Model).ToList();
        var audio = new MissionAudio(session);

        var start = Stopwatch.GetTimestamp();
        var lines = models.SelectMany(m => audio.Lines(m.Index)).ToList();
        output.WriteLine($"Rows of {models.Count} story scripts: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, " +
                         $"{lines.Count} rows");
        var states = lines.GroupBy(l => l.State).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (state, count) in states)
            output.WriteLine($"{state}: {count}");

        Assert.Equal(14, models.Count);
        Assert.Equal(0, states.GetValueOrDefault(CommLineState.Missing));
        // The voice rule of the save checks finds the same five lines of the story scripts.
        Assert.Equal(5, states.GetValueOrDefault(CommLineState.NotInVoice));
        Assert.Equal(0, states.GetValueOrDefault(CommLineState.NoAudio));
        Assert.All(lines.Where(l => l.State == CommLineState.Audio), l => Assert.NotNull(l.Audio!.Wav));
        Assert.All(lines, l => Assert.Equal(LineAudioState.Ok, l.Audio!.Audio));

        start = Stopwatch.GetTimestamp();
        var choices = audio.Choices();
        var voice = models.SelectMany(m => m.Index.Lines.Select(l => audio.VoiceOf(m.Document, l)))
            .OfType<LineVoice>().First();
        var picker = CommLinePicker.Model(choices, voice, "", none: false);
        output.WriteLine($"Picker of {picker.Rows.Count} rows: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");

        Assert.Equal(session.Voices.Voices.Sum(v => v.Lines.Count), choices.Count);
        Assert.Equal(choices.Count, picker.Rows.Count);
        Assert.Equal($"{voice.Voice}: the voice of {voice.Speaker ?? "this line"}", picker.Rows[0].Group);
    }
}
