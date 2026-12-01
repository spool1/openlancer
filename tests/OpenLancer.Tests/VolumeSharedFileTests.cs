using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using static OpenLancer.Tests.AgentEditToolTests;

namespace OpenLancer.Tests;

/// <summary>
/// The confirmation of a change of a shared nebula or field file (content phase C6, step 5, owner decision O31). A
/// change of a file that two or more items use also changes the other items. A change of a Unity material changes each
/// renderer in the same way. So the plan asks first, and an agent gives <c>confirm: true</c>. A file with one user does not ask.
/// </summary>
public sealed class VolumeSharedFileTests
{
    /// <summary>Li01 with five nebulae that use the cloud file.</summary>
    private static readonly string FiveUsers = SceneWorkspace.Li01Text + string.Concat(Enumerable.Range(1, 4).Select(i => $"""

        [zone]
        nickname = Zone_more_{i}
        pos = {i * 10000}, 0, 0
        shape = SPHERE
        size = 1000
        [Nebula]
        file = solar\nebula\cloud.ini
        zone = Zone_more_{i}
        """));

    private const string Question = @"The file DATA\SOLAR\NEBULA\cloud.ini is also the file of nebula:Zone_cloud, " +
                                    "nebula:Zone_more_1, nebula:Zone_more_2, nebula:Zone_more_3, nebula:Zone_more_4. This " +
                                    "change changes them too. Show this to the user and ask first. Or call " +
                                    "scene_make_volume_unique first.";

    private static SectionRef Fog(EditSession session) =>
        session.Sections(SceneWorkspace.CloudPath).First(s => s.Id.Type == "Fog");

    private static IReadOnlyList<KeyValuePair<string, JsonNode?>> Fields(string json) =>
        JsonNode.Parse(json)!.AsObject().ToList();

    /// <summary>A plan that changes a file with five users asks, and the question names the other users. A plan that
    /// changes the file through one user does not name that user. A file with one user does not ask.</summary>
    [Fact]
    public void APlanThatChangesASharedFileAsksAndNamesTheUsers()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, FiveUsers);
        var session = ws.Session("act");
        var fog = Fog(session);
        Assert.Equal(5, session.FieldFiles.UsersOf(SceneWorkspace.CloudPath).Count);

        var plan = new CommandPlan(EditCommand.SetLinesFromText(fog, "near", ["10"]), [fog]);
        VolumePlans.AskWhenShared(session, plan, SceneWorkspace.CloudPath);
        var through = new CommandPlan(EditCommand.SetLinesFromText(fog, "near", ["10"]), [fog]);
        VolumePlans.AskWhenShared(session, through, SceneWorkspace.CloudPath, SceneWorkspace.Li01("Nebula", "Zone_cloud"));
        var single = new CommandPlan(EditCommand.SetLinesFromText(fog, "near", ["10"]), [fog]);
        VolumePlans.AskWhenShared(session, single, SceneWorkspace.RocksPath);

        Assert.True(plan.NeedsConfirmation);
        Assert.Equal(Question, plan.Question);
        Assert.StartsWith(Question, EditTools.ConfirmationOf(session, plan));
        Assert.DoesNotContain("nebula:Zone_cloud,", through.Question);
        Assert.Contains("nebula:Zone_more_4", through.Question);
        Assert.False(single.NeedsConfirmation);
        Assert.Null(single.Question);
    }

    /// <summary>
    /// set_fields on a section of a shared file gives needs_confirmation with the question, and changes nothing. With
    /// confirm: true, it applies the change as one Undo step. A section of a file with one user does not ask. The command
    /// of the field edits gives the same question.
    /// </summary>
    [Fact]
    public void SetFieldsOnASharedFileNeedsConfirm()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(SceneWorkspace.Li01Path, FiveUsers);
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        var fog = Json(ItemRefs.Canonical(session, Fog(session)));

        var command = FieldCommands.SetFields(session, Fog(session), Fields("""{ "near": 10 }"""));
        var refused = Error(host, "set_fields", $$"""{ "ref": {{fog}}, "fields": { "near": 10 } }""");
        var preview = Ok(host, "set_fields", $$"""{ "ref": {{fog}}, "fields": { "near": 10 }, "preview": true }""");
        Assert.False(session.CanUndo);
        var applied = Ok(host, "set_fields", $$"""{ "ref": {{fog}}, "fields": { "near": 10 }, "confirm": true }""");
        var field = Json(ItemRefs.Canonical(session, session.Sections(SceneWorkspace.RocksPath).First(s => s.Id.Type == "Field")));
        var single = Ok(host, "set_fields", $$"""{ "ref": {{field}}, "fields": { "fill_dist": 900 } }""");

        Assert.True(command.NeedsConfirmation);
        Assert.Equal(Question, command.Question);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (refused.Code, refused.Detail));
        Assert.StartsWith(Question, refused.Message);
        Assert.True((bool?)preview["needs_confirmation"]);
        Assert.Equal("applied", (string?)applied["status"]);
        Assert.Equal("applied", (string?)single["status"]);
        Assert.Equal("10", Line(session, Fog(session), "near"));
        Assert.Equal(2, session.Revision);
        session.Undo();
        session.Undo();
        Assert.Null(Line(session, Fog(session), "near"));
        Assert.False(session.CanUndo);
    }
}
