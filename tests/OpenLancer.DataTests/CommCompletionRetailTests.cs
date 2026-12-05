using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Missions;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof for the comm completion rules of F5 (engine change OL-0090), for both games. The proof finds each comm
/// line of the story scripts that is not in the voice that plays it, with the voice of the retail rules (see
/// <see cref="VoiceIndex.LineVoice"/>). The retail games play nothing for such a line. They end it at once while
/// another comm line plays, else never. F5 has no comm queue and ends it at once. The proof also finds the triggers
/// that wait for the end of such a line, or of a later row of its conversation. Their result in the retail games
/// depends on the other comm lines at that time. A line that a trigger sends, or a row of a conversation that a trigger
/// starts, can play. The test writes the lines to its output, writes nothing below the game folder and holds no retail
/// text.
/// </summary>
public sealed class CommCompletionRetailTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCommLinesThatAreNotInTheirVoiceInVanilla() =>
        Check(GameDataPaths.RequireBase(), "commcompletion", notInVoice: 5, waited: 1, oldEnd: 4, objects: 4);

    [Fact]
    public void TheCommLinesThatAreNotInTheirVoiceInHdEdition() =>
        Check(GameDataPaths.RequireHde(), "commcompletionhde", notInVoice: 1, waited: 1, oldEnd: 0, objects: 0);

    /// <param name="notInVoice">The lines that play a comm line that is not in their voice. The count is the count of
    /// the voice rule of the mission checks for the story scripts.</param>
    /// <param name="waited">The lines of <paramref name="notInVoice"/> that can play and that a trigger waits for.</param>
    /// <param name="oldEnd">The lines whose speaker voice the engine does not find. The engine plays such a line with
    /// its fallback voice and keeps its old end.</param>
    /// <param name="objects">The lines of a system object with a voice. The engine does not read the voice of a system
    /// object, so these lines are also in <paramref name="oldEnd"/>.</param>
    private void Check(string baseFolder, string modId, int notInVoice, int waited, int oldEnd, int objects)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var voices = session.Voices;
        var models = MissionSchema.Retail.StorySlots.Select(s => session.DataPath(s.Path)!)
            .Where(p => session.OpenDocument(p) is { HoldsScript: true }).Select(session.Missions.Model).ToList();

        var stops = new List<string>();
        var stopsThatAreWaited = new List<string>();
        var kept = new List<string>();
        var objectLines = 0;
        foreach (var model in models)
        {
            // The game finds the line that Cnd_CommComplete waits for by its name only.
            var waits = model.Index.Lines.Where(l => Is(l.Key, "Cnd_CommComplete"))
                .Select(l => SpeakerVoices.NonEmpty(l.Value(0))).OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var started = model.Index.Lines.Where(l => Is(l.Key, "Act_StartDialog"))
                .Select(l => SpeakerVoices.NonEmpty(l.Value(0))).OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var line in model.Index.Lines.Where(SpeakerVoices.Sends))
            {
                if (SpeakerVoices.CommLineOf(line) is not { } name)
                    continue;
                var where = $"{model.Script} {line.Section.Nickname} {line.Key} {name}";
                if (KeepsOldEnd(voices, model.Document, line))
                    kept.Add(where);
                if (IsObject(voices, model.Document, line))
                    objectLines++;
                if (voices.LineVoice(model.Document, line) is not { } voice || voices.Find(voice) is not { } found ||
                    found.Line(name) != null)
                    continue;
                stops.Add($"{where} (voice {voice}, bank leaf {found.Bank?.HasLeaf(FLHash.CreateID(name))})");
                // A conversation stops at this row when the line never ends, so its later rows never play either. A
                // later comm line of a trigger is a separate comm.
                var stopped = line.Section.Kind == MissionSectionKind.Conversation
                    ? model.Index.Lines
                        .Where(l => l.Section == line.Section && l.Entry >= line.Entry && SpeakerVoices.Sends(l))
                        .Select(SpeakerVoices.CommLineOf).OfType<string>().ToList()
                    : [name];
                var plays = line.Trigger != null || started.Contains(line.Section.Nickname ?? "");
                if (plays && stopped.Any(waits.Contains))
                    stopsThatAreWaited.Add(where);
            }
        }

        output.WriteLine($"Story scripts: {models.Count}. Lines that are not in their voice: {stops.Count}. Such " +
                         $"lines that can play and that a trigger waits for: {stopsThatAreWaited.Count}. Lines with the " +
                         $"old end: {kept.Count}. Lines from a system object: {objectLines}.");
        foreach (var line in stops)
            output.WriteLine($"Not in the voice: {line}");
        foreach (var line in stopsThatAreWaited)
            output.WriteLine($"A trigger waits for it: {line}");
        foreach (var line in kept)
            output.WriteLine($"Old end: {line}");
        Assert.Equal(14, models.Count);
        Assert.Equal(notInVoice, stops.Count);
        Assert.Equal(waited, stopsThatAreWaited.Count);
        Assert.Equal(oldEnd, kept.Count);
        Assert.Equal(objects, objectLines);
    }

    /// <summary>
    /// True when the engine does not find the voice of the speaker of a line, so it plays the line with its fallback
    /// voice and keeps its old end. The engine finds the voice of <c>Player</c>, of a mission ship with a voice and of
    /// a mission solar with a voice. A line of <c>Act_EtherComm</c> has its own voice.
    /// </summary>
    private static bool KeepsOldEnd(VoiceIndex voices, MissionDocument script, MissionLine line) =>
        SpeakerVoices.SpeakerOf(line) is { } speaker && !SpeakerVoices.IsPlayer(speaker) &&
        !(new[] { MissionSectionKind.Ship, MissionSectionKind.Solar }.Any(k => IsItem(script, k, speaker)) &&
          SpeakerVoices.Of(voices, script, speaker).Voice != null);

    /// <summary>True when the speaker of a line is a system object with a voice, and no item of the script.</summary>
    private static bool IsObject(VoiceIndex voices, MissionDocument script, MissionLine line) =>
        SpeakerVoices.SpeakerOf(line) is { } speaker && !SpeakerVoices.IsPlayer(speaker) &&
        !new[] { MissionSectionKind.Ship, MissionSectionKind.Formation, MissionSectionKind.Loot, MissionSectionKind.Solar }
            .Any(k => IsItem(script, k, speaker)) &&
        ((ISpeakerFacts)voices).TryObjectVoice(speaker, out var voice) && voice != null;

    private static bool IsItem(MissionDocument script, MissionSectionKind kind, string nickname) =>
        script.OfKind(kind).Any(s => s.Nickname?.Trim().Equals(nickname.Trim(), StringComparison.OrdinalIgnoreCase) == true);

    private static bool Is(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);
}
