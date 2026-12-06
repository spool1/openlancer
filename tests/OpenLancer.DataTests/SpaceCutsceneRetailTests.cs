using System;
using System.Linq;
using LibreLancer;
using OpenLancer.Data.IO;
using OpenLancer.Data.Thn;
using OpenLancer.Runtime.Thn;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The space cutscenes of the retail data: the scripts that an <c>Act_CallThorn</c> line plays. The test reads the
/// local game data at run time. It names no retail path or value in the product code.
/// </summary>
public sealed class SpaceCutsceneRetailTests(ITestOutputHelper output)
{
    private const string SpaceKey = "Act_CallThorn";

    static SpaceCutsceneRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>
    /// The value of the user property <c>main_object</c> of a new space cutscene is the value that most retail space
    /// scripts give it. Most such scripts have one entity with the property, a MARKER. Each retail space script is
    /// space kind.
    /// </summary>
    [Fact]
    public void TheMainObjectMarkerOfANewSpaceCutsceneHasTheMostCommonRetailValue()
    {
        GameDataPaths.RequireBase();
        var items = RetailGame.Instance.Data.Items;
        var references = ThnReferences.Scan(items.VFS);
        var evaluator = ThornEvaluator.Instance;
        var scripts = references.All.Where(r => r.Key.Equals(SpaceKey, StringComparison.OrdinalIgnoreCase))
            .Select(r => ThnReferences.PathOf(r.Value)!).Distinct(VfsPath.Comparer).Where(items.VFS.FileExists).ToList();

        var bound = scripts.Select(path =>
        {
            var model = ThnScriptModel.From(evaluator.Evaluate(items.VFS.ReadAllBytes(path), path),
                ThnElementId.Counter());
            Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(model, references.PlaysInSpace(path)));
            return model.Entities.Select(e => (e, Props: e.Table["userprops"] as ThnTable))
                .Select(p => (Entity: p.e, Value: p.Props?.Record
                    .Where(f => f.Key.Equals(ThnTemplates.MainObjectKey, StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.Value).FirstOrDefault()))
                .Where(p => p.Value != null)
                .Select(p => (Type: ThnSchema.TypeOf(ThnElementKind.Entity, p.Entity.Table, evaluator.Symbols),
                    Value: p.Value!))
                .ToList();
        }).ToList();

        var withOne = bound.Count(b => b.Count == 1);
        var markers = bound.SelectMany(b => b).Where(b => b.Type == "MARKER").ToList();
        var forms = markers.GroupBy(m => m.Value).OrderByDescending(g => g.Count()).ToList();
        output.WriteLine($"{scripts.Count} space scripts, {withOne} with one main_object entity, " +
                         $"{bound.Count(b => b.Count == 0)} with none, {markers.Count} markers.");
        foreach (var form in forms)
            output.WriteLine($"{form.Key}: {form.Count()} markers.");

        Assert.Equal(60, scripts.Count);
        Assert.Equal(47, withOne);
        Assert.Equal(47, markers.Count);
        Assert.Equal(forms[0].Key, ThnTemplates.MainObjectValue);
    }
}
