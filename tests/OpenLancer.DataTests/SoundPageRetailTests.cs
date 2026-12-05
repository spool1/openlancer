using System.Diagnostics;
using System.Linq;
using LibreLancer;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The sound page on the vanilla sounds (section F.1 of the dialogue design). Each sound of the list of the sounds has a
/// page, and the test makes the pages of the first ones. A sound of the base game is read-only for the rename and the
/// delete, and a patch can change its volume. The section "Cutscenes" finds the SOUND entities of the room cutscenes
/// that play a sound. The test writes the times and the counts, with no gate. It holds no retail text: the sounds come
/// from the data at run time.
/// </summary>
public sealed class SoundPageRetailTests(ITestOutputHelper output)
{
    // The decoder of the engine is a native library in the folder of the platform.
    static SoundPageRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>The sounds whose page the test makes. Each page reads the WAV file and the mission scripts.</summary>
    private const int PageSounds = 50;

    [Fact]
    public void EachVanillaSoundHasAPageAndSomeCutscenesPlayASound()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c9soundpage");
        using var session = workspace.Open();
        var sounds = session.Lists.List("sound")!.Entries.Where(e => e.Section != null).ToList();
        Assert.NotEmpty(sounds);

        var start = Stopwatch.GetTimestamp();
        var views = sounds.Take(PageSounds).Select(s => AudioItemViews.Sound(session, s.Section!)).ToList();
        output.WriteLine($"{views.Count} sound pages: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        Assert.All(views, v => Assert.NotNull(v));
        Assert.All(views, v => Assert.False(v!.CanEdit));
        Assert.Contains(views, v => v!.FieldLock == null && v.Audio.State == LineAudioState.Ok);

        // The call waits for the word index of the cutscenes.
        session.StoryMentions(sounds[0].Value);
        start = Stopwatch.GetTimestamp();
        var played = sounds.Select(s => (s.Value, Uses: AudioItemViews.CutscenesOf(session, s.Value)!))
            .Where(s => s.Uses.Count > 0).ToList();
        output.WriteLine($"Cutscenes of {sounds.Count} sounds: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} " +
                         $"ms, {played.Count} sounds with cutscenes, {played.Sum(p => p.Uses.Count)} entities");
        Assert.NotEmpty(played);
        Assert.All(played.SelectMany(p => p.Uses), u => Assert.EndsWith(".thn", u.Path,
            System.StringComparison.OrdinalIgnoreCase));
    }
}
