using System;
using System.Linq;
using System.Text;
using OpenLancer.Data.Editing;
using OpenLancer.Editor.Agent;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The voiced batch of section H.1 of the dialogue design: one <c>edit_batch</c> makes the first voice of the mod with
/// its <c>[Data]</c> line, adds two comm lines, an NPC with the voice, a ship of the NPC and a conversation that names
/// the new lines. The batch runs in the host of the editor and in the headless host.
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    /// <summary>The batch. The closed list of the comm lines takes the new lines in the same batch, because the voice
    /// index reads W.</summary>
    private static readonly string VoicedBatch = $$"""
        { "label": "Add the talk of Vane", "steps": [
          { "tool": "voice_create", "arguments": { "nickname": "act_vane" } },
          { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav",
              "transcript": "Hold your fire." } },
          { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "line": "act_vane_02", "audio_file": "vane_02.wav",
              "transcript": "Follow me to the station." } },
          { "tool": "mission_add_item", "arguments": { "script": "msn:{{Escaped(Script)}}", "kind": "npc",
              "nickname": "ol_vane_npc", "fields": { "voice": "act_vane" } } },
          { "tool": "mission_add_item", "arguments": { "script": "msn:{{Escaped(Script)}}", "kind": "ship",
              "nickname": "ol_vane_ship", "fields": { "npc": "ol_vane_npc", "system": "Li01", "position": [0, 0, 500] } } },
          { "tool": "mission_add_item", "arguments": { "script": "msn:{{Escaped(Script)}}", "kind": "conversation",
              "nickname": "ol_vane_talk", "fields": { "system": "Li01", "line": [
                { "speaker": "ol_vane_ship", "listener": "Player", "line": "act_vane_01" },
                { "speaker": "ol_vane_ship", "listener": "Player", "line": "act_vane_02" } ] } } } ] }
        """;

    private static string Escaped(string path) => path.Replace(@"\", @"\\");

    /// <summary>The parts of W that the batch changes: the <c>[Data]</c> lines of <c>freelancer.ini</c>, the voices
    /// file, the bank, the mission script and the editor entries of the lines.</summary>
    private static string VoicedState(EditSession session)
    {
        string Sections(string path) => session.WorkingSections(path) is { } sections
            ? string.Join("\n", sections.Select(s => $"[{s.Name}]\n" + string.Join("\n",
                s.Select(e => $"{e.Name} = {string.Join(", ", e.Select(v => v.ToString()))}"))))
            : "none";
        return string.Join("\n---\n",
            "data\n" + (session.DataLines!.Bytes is { } data ? Encoding.UTF8.GetString(data) : "none"),
            "voices\n" + Sections(VoicesFile),
            "bank\n" + (session.AssetBytes(Bank) is { } bank ? Convert.ToHexString(bank) : "none"),
            "script\n" + Sections(Script),
            "lines\n" + (session.ModFileText(ModFileDocument.AudioLinesPath) ?? "none"));
    }

    /// <summary>
    /// One batch makes the voice, its lines, the NPC, the ship and the conversation. The preview changes nothing. The
    /// commit is one entry of the edit history: one undo restores the <c>freelancer.ini</c> patch, the voices file, the
    /// bank and the mission script together, and redo brings all of them back.
    /// </summary>
    [Theory]
    [InlineData(AgentHostKind.Editor)]
    [InlineData(AgentHostKind.Headless)]
    public void OneBatchMakesAVoicedConversationAsOneUndoStep(AgentHostKind kind)
    {
        using var ws = Workspace();
        WriteImportFiles(ws);
        using var headless = kind == AgentHostKind.Headless ? HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions()) : null;
        AgentHost host = headless ?? (AgentHost)new EditorAgentHost(new FakeAgentEditor { Edits = ws.Session("act") });
        var session = host.Session!;
        var before = VoicedState(session);
        var revision = session.Revision;
        // The batch makes the first voice of the mod, so it also adds the [Data] line of its voices file.
        Assert.DoesNotContain(@"voices = MODS\act\AUDIO\voices.ini", before, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("voices\nnone", before);

        var preview = Ok(host, "edit_batch", VoicedBatch.TrimEnd()[..^1] + """, "preview": true }""");

        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Equal((before, revision), (VoicedState(session), session.Revision));
        Assert.False(session.CanUndo);

        var done = Ok(host, "edit_batch", VoicedBatch);

        Assert.Equal(("applied", "Agent: Add the talk of Vane"), ((string?)done["status"], (string?)done["undo_label"]));
        Assert.DoesNotContain(done["new_problems"]!.AsArray(), p => (string?)p!["severity"] == "error");
        var after = VoicedState(session);
        Assert.Contains(@"voices = MODS\act\AUDIO\voices.ini", after, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(session.AssetBytes(Bank));
        Assert.Equal(["act_vane_01", "act_vane_02"], session.Voices.Find("act_vane")!.Lines.Select(l => l.Name));
        Assert.Equal(["ol_vane_ship, Player, act_vane_01", "ol_vane_ship, Player, act_vane_02"],
            KeyedIn(session, Script, "line"));
        Assert.Equal(["base_pilot", "act_vane"], KeyedIn(session, Script, "voice"));

        Ok(host, "undo");

        Assert.Equal(before, VoicedState(session));
        Assert.False(session.CanUndo);
        Assert.Null(session.Voices.Find("act_vane"));

        Ok(host, "redo");

        Assert.Equal(after, VoicedState(session));
        Assert.Equal("Agent: Add the talk of Vane", session.UndoLabel);

        // The closed list of the comm lines takes the new lines because it reads W. A line that no voice has adds an
        // error, so strict mode refuses it.
        var unknown = Error(host, "mission_add_item", $$"""
            { "script": "msn:{{Escaped(Script)}}", "kind": "conversation", "nickname": "ol_vane_more", "fields": {
              "system": "Li01", "line": [ { "speaker": "ol_vane_ship", "listener": "Player", "line": "act_vane_09" } ] } }
            """);
        Assert.Equal(("new_errors", "NewErrors"), (unknown.Code, unknown.Detail));
        Assert.Contains("Comm line 'act_vane_09' is in no voices file.", unknown.Message);
    }
}
