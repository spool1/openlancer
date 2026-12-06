using System.Diagnostics;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The base scene page on the vanilla base scenes (section F.1 of the dialogue design). Each scene of the list of the
/// base scenes has a read-only page. The retail game plays these scenes, so the completeness panel shows no missing
/// step: each step is done, or hidden as a problem of the base game. The test writes the counts and the times, with no
/// gate. It holds no retail text: the scenes come from the data at run time.
/// </summary>
public sealed class BaseScenePageRetailTests(ITestOutputHelper output)
{
    // The cutscene scripts need the native library in the x64 folder of the test output.
    static BaseScenePageRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void EachVanillaBaseSceneHasAReadOnlyPageWithoutAMissingStep()
    {
        using var workspace = new RetailWorkspace(GameDataPaths.RequireBase(), "c9basescenepage");
        using var session = workspace.Open();
        var scenes = session.Lists.List("base_scene")!.Entries.Select(e => e.Detail!).ToList();

        var start = Stopwatch.GetTimestamp();
        var pages = scenes.Select(path => BaseSceneViews.Page(session, session.Sections(path)[0])).ToList();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        Assert.NotEmpty(scenes);
        Assert.All(pages, Assert.NotNull);
        Assert.All(pages, p => Assert.False(p!.CanEdit));
        Assert.All(pages, p => Assert.NotNull(p!.AutoplayLock));
        Assert.All(pages, p => Assert.Empty(p!.Completeness.Missing));
        Assert.All(pages, p => Assert.NotNull(p!.BaseSection));
        Assert.All(pages, p => Assert.NotNull(p!.RoomSection));
        var hidden = pages.Sum(p => p!.Completeness.Steps.Count(s => s.State == CompletenessState.Hidden));
        output.WriteLine($"Base scene pages: {pages.Count} in {elapsed:0} ms, {hidden} hidden steps, " +
                         $"{pages.Count(p => p!.AddedBy.Count == 0)} scenes that no trigger adds, " +
                         $"{pages.Sum(p => p!.Characters.Count)} characters.");
    }
}
