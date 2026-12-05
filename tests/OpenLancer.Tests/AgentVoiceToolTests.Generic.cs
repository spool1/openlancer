using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Strings;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The generic edit tools on the voices, the comm lines and the sounds of the active mod (section E.4 of the dialogue
/// design). <c>rename_item</c> and <c>delete_items</c> call the rename and the delete of the voice plans, which move the
/// audio with the item. <c>set_fields</c> changes the other keys. <c>duplicate_items</c> refuses, because a copy needs
/// new audio. <c>set_text</c> sets the name of a speaker.
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    private const string UserScript = @"DATA\MISSIONS\OL_VOICE\ol_voice_2.ini";

    private const string SoundWav = @"DATA\MODS\act\AUDIO\act_hum.wav";

    private const string BaseSounds = @"DATA\AUDIO\story_sounds.ini";

    /// <summary>A script of the base data that uses the voice <c>act_vane</c> of the active mod and its line
    /// <c>act_vane_01</c>.</summary>
    private const string UserScriptText = """
        [Mission]

        [NPC]
        nickname = ol_vane_npc
        voice = act_vane

        [MsnShip]
        nickname = ol_vane_ship
        NPC = ol_vane_npc

        [Trigger]
        nickname = ol_vane_talk
        InitState = ACTIVE
        Cnd_True = no_params
        Act_SendComm = ol_vane_ship, Player, act_vane_01, -1, act_vane, 0, ol_head, ol_body

        [Trigger]
        nickname = ol_vane_wait
        Cnd_CommComplete = act_vane_01
        Act_ChangeState = SUCCEED
        """;

    /// <summary>The voice workspace with the voice <c>act_vane</c>, its line <c>act_vane_01</c> and the sound
    /// <c>act_hum</c> of the active mod. With <paramref name="used"/>, a script of the base data uses the voice and the
    /// line, and an object of Li01 talks with the voice. The base data also has the sound <c>base_snd</c>.</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) ItemHost(bool used = false)
    {
        var ws = Workspace();
        ws.WriteBase(@"EXE\freelancer.ini", ListWorkspace.FreelancerIni + "\nsounds = audio\\story_sounds.ini\n");
        ws.WriteBase(@"DATA\AUDIO\story_sounds.ini", "[Sound]\nnickname = base_snd\nfile = audio\\base_snd.wav\n");
        if (used)
        {
            ws.WriteBase(UserScript, UserScriptText);
            ws.WriteBase(ListWorkspace.Li01Path, ListWorkspace.Li01Text +
                                                 "\n[Object]\nnickname = ol_station_talk\nvoice = base_loose\n" +
                                                 "\n[Object]\nnickname = ol_buoy_talk\nvoice = act_vane\n");
        }
        var (_, session, host) = EditHost(ws);
        Ok(host, "edit_batch", """
            { "steps": [
              { "tool": "voice_create", "arguments": { "nickname": "act_vane" } },
              { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav" } },
              { "tool": "sound_create", "arguments": { "nickname": "act_hum", "audio_file": "vane_02.wav" } } ] }
            """);
        return (ws, session, host);
    }

    /// <summary>The value texts of each line of a key in a file of W, in file order.</summary>
    private static List<string> KeyedIn(EditSession session, string path, string key) =>
        session.WorkingSections(path)!.SelectMany(s => s).Where(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()))).ToList();

    private static (string? From, string? To) Renamed(JsonObject result)
    {
        var rename = Assert.Single(result["renames"]!.AsArray())!;
        return ((string?)rename["from"], (string?)rename["to"]);
    }

    /// <summary>rename_item gives a voice, a comm line and a sound of the active mod a new name with the rename of the
    /// voice plans. The bank, the leaf and the WAV file move with the name. The result gives the old and the new
    /// reference of each item. Each call is one Undo step.</summary>
    [Fact]
    public void RenameItemGivesAVoiceALineAndASoundANewNameAndMovesTheirAudio()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var audio = session.AssetBytes(Bank)!;

        var voice = Ok(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren" }""");
        var line = Ok(host, "rename_item", """{ "ref": "comm:act_wren/act_vane_01", "new_name": "act_wren_hello" }""");
        var sound = Ok(host, "rename_item", """{ "ref": "list:sound/act_hum", "new_name": "act_buzz" }""");

        Assert.Equal(("voice:act_vane", "voice:act_wren"), Renamed(voice));
        Assert.Equal(("comm:act_wren/act_vane_01", "comm:act_wren/act_wren_hello"), Renamed(line));
        Assert.Equal(("list:sound/act_hum", "list:sound/act_buzz"), Renamed(sound));
        Assert.Equal("Agent: Rename act_vane to act_wren", (string?)voice["undo_label"]);
        Assert.Null(session.AssetBytes(Bank));
        Assert.NotNull(session.Voices.Find("act_wren")!.Line("act_wren_hello"));
        Assert.NotNull(session.AssetBytes(@"DATA\AUDIO\act_wren.utf"));
        Assert.Null(session.AssetBytes(SoundWav));
        Assert.NotNull(session.AssetBytes(@"DATA\MODS\act\AUDIO\act_buzz.wav"));
        Assert.All([voice, line, sound], r => Assert.False((bool?)r["needs_confirmation"] ?? false));

        Ok(host, "undo");
        Ok(host, "undo");
        Ok(host, "undo");

        Assert.Null(session.Voices.Find("act_wren"));
        Assert.Equal(audio, session.AssetBytes(Bank));
        Assert.NotNull(session.AssetBytes(SoundWav));
    }

    /// <summary>A rename that changes the lines of other files asks for confirm: true. The preview tells why and
    /// changes nothing. With confirm: true, the mission lines and the object of the system file get the new
    /// name.</summary>
    [Fact]
    public void ARenameThatChangesOtherFilesNeedsAConfirmation()
    {
        var (ws, session, host) = ItemHost(used: true);
        using var _ = ws;
        var revision = session.Revision;

        var preview = Ok(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren", "preview": true }""");
        var asks = Error(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren" }""");
        Assert.Equal(revision, session.Revision);
        Ok(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren", "confirm": true }""");

        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("ol_voice_2.ini", asks.Message);
        Assert.Equal(["act_wren"], KeyedIn(session, UserScript, "voice"));
        Assert.Equal(["ol_vane_ship, Player, act_vane_01, -1, act_wren, 0, ol_head, ol_body"],
            KeyedIn(session, UserScript, "Act_SendComm"));
        Assert.Contains("act_wren", KeyedIn(session, ListWorkspace.Li01Path, "voice"));
        Assert.DoesNotContain("act_vane", KeyedIn(session, ListWorkspace.Li01Path, "voice"));
    }

    /// <summary>A delete that leaves "Missing" mission lines and an object with a voice that goes asks for
    /// confirm: true. The question names the object. With confirm: true, the voice goes with its line and its bank in
    /// one Undo step, and undo brings them back.</summary>
    [Fact]
    public void ADeleteThatLeavesMissingLinesOrAnObjectWithoutItsVoiceNeedsAConfirmation()
    {
        var (ws, session, host) = ItemHost(used: true);
        using var _ = ws;
        var revision = session.Revision;

        var preview = Ok(host, "delete_items", """{ "refs": ["voice:act_vane"], "preview": true }""");
        var asks = Error(host, "delete_items", """{ "refs": ["voice:act_vane"] }""");
        var line = Error(host, "delete_items", """{ "refs": ["comm:act_vane/act_vane_01"] }""");
        Assert.Equal(revision, session.Revision);
        var done = Ok(host, "delete_items", """{ "refs": ["voice:act_vane", "list:sound/act_hum"], "confirm": true }""");

        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("The object ol_buoy_talk keeps the voice act_vane, which is gone. The object then plays no sound.",
            asks.Message);
        Assert.Contains("ol_voice_2.ini", asks.Message);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (line.Code, line.Detail));
        Assert.Equal("Agent: Delete voice act_vane and 1 more", (string?)done["undo_label"]);
        Assert.Null(session.Voices.Find("act_vane"));
        Assert.Null(session.AssetBytes(Bank));
        Assert.Null(session.AssetBytes(SoundWav));

        Ok(host, "undo");

        Assert.NotNull(session.Voices.Find("act_vane")!.Line("act_vane_01"));
        Assert.NotNull(session.AssetBytes(Bank));
        Assert.NotNull(session.AssetBytes(SoundWav));
    }

    /// <summary>A comm line of the active mod that nothing uses goes with its leaf without a question. The voice keeps
    /// its other lines.</summary>
    [Fact]
    public void ALineThatNothingUsesGoesWithoutAQuestion()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        Ok(host, "voice_add_line", """{ "voice": "act_vane", "line": "act_vane_02", "audio_file": "vane_02.wav" }""");

        var done = Ok(host, "delete_items", """{ "refs": ["comm:act_vane/act_vane_01"] }""");

        Assert.Equal("Agent: Delete comm line act_vane_01", (string?)done["undo_label"]);
        var voice = session.Voices.Find("act_vane")!;
        Assert.Null(voice.Line("act_vane_01"));
        Assert.NotNull(voice.Line("act_vane_02"));
        Assert.NotNull(session.AssetBytes(Bank));
    }

    /// <summary>A voice, a comm line or a sound of the base game or of a lower mod keeps its name and stays. Each
    /// refusal names the reference of the item, and the delete names its place in refs.</summary>
    [Fact]
    public void AVoiceALineOrASoundOfTheBaseGameOrALowerModKeepsItsNameAndStays()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var revision = session.Revision;

        Assert.Equal(("refused", "BaseGameVoice", "ref"),
            Refusal(host, "rename_item", """{ "ref": "voice:base_pilot", "new_name": "act_pilot" }"""));
        Assert.Equal(("refused", "BaseGameLine", "ref"),
            Refusal(host, "rename_item", """{ "ref": "comm:base_pilot/base_line_a", "new_name": "act_line" }"""));
        Assert.Equal(("refused", "BaseGameSound", "ref"),
            Refusal(host, "rename_item", """{ "ref": "list:sound/base_snd", "new_name": "act_snd" }"""));
        Assert.Equal(("refused", "BaseGameVoice", "refs[1]"),
            Refusal(host, "delete_items", """{ "refs": ["list:sound/act_hum", "voice:low_voice"] }"""));
        Assert.Equal(("refused", "BaseGameLine", "refs[0]"),
            Refusal(host, "delete_items", """{ "refs": ["comm:base_pilot/base_line_a"] }"""));
        Assert.Equal(("refused", "BaseGameSound", "refs[0]"),
            Refusal(host, "delete_items", """{ "refs": ["list:sound/base_snd"] }"""));

        Assert.Equal("A comm line of the base game keeps its name. Its audio is in a file of the game.",
            Error(host, "rename_item", """{ "ref": "comm:base_pilot/base_line_a", "new_name": "act_line" }""").Message);
        Assert.Equal("The voice base_pilot is a voice of the base game. A mod cannot remove it.",
            Error(host, "delete_items", """{ "refs": ["voice:base_pilot"] }""").Message);
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>A new name that the game cannot use, or that another item has, refuses with the argument
    /// new_name.</summary>
    [Fact]
    public void ARenameRefusesANameThatTheGameCannotUseOrThatAnotherItemHas()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        Ok(host, "voice_add_line", """{ "voice": "act_vane", "line": "act_vane_02", "audio_file": "vane_02.wav" }""");
        var revision = session.Revision;

        Assert.Equal(("invalid_value", "NameInvalid", "new_name"),
            Refusal(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "COM1" }"""));
        Assert.Equal(("name_taken", "VoiceTaken", "new_name"),
            Refusal(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "base_pilot" }"""));
        Assert.Equal(("name_taken", "LineTaken", "new_name"),
            Refusal(host, "rename_item", """{ "ref": "comm:act_vane/act_vane_01", "new_name": "act_vane_02" }"""));
        Assert.Equal(("name_taken", "SoundTaken", "new_name"),
            Refusal(host, "rename_item", """{ "ref": "list:sound/act_hum", "new_name": "base_snd" }"""));
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>set_fields changes the other keys of a voice, a comm line and a sound of the active mod in one Undo
    /// step. The name keys and the WAV file of a sound are locked, and the refusal names rename_item. The file of a comm
    /// line names a loose WAV file, which a rename does not change, so it stays open.</summary>
    [Fact]
    public void SetFieldsChangesTheOtherKeysAndLocksTheNameAndTheFileOfTheAudio()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;

        Ok(host, "set_fields", """{ "ref": "comm:act_vane/act_vane_01", "fields": { "attenuation": -10 } }""");
        var sound = Ok(host, "set_fields", """{ "ref": "list:sound/act_hum", "fields": { "attenuation": -4, "is_2d": false } }""");
        Ok(host, "set_fields", """{ "ref": "voice:act_vane", "fields": { "script": [["SC_FMHEAD_OL_TEST"], ["SC_FMBODY_OL_TEST"]] } }""");

        Assert.Equal(["act_vane_01", "-10"], KeyedIn(session, VoicesFile, "msg").Concat(KeyedIn(session, VoicesFile, "attenuation")));
        Assert.Equal(["-4"], KeyedIn(session, SoundsFile, "attenuation"));
        Assert.Equal("false", Assert.Single(KeyedIn(session, SoundsFile, "is_2d")), ignoreCase: true);
        Assert.Equal("Agent: Set 2 fields of act_hum", (string?)sound["undo_label"]);
        Assert.Equal(["SC_FMHEAD_OL_TEST", "SC_FMBODY_OL_TEST"], KeyedIn(session, VoicesFile, "script"));
        var revision = session.Revision;
        var locked = new[]
        {
            ("voice:act_vane", "nickname"), ("comm:act_vane/act_vane_01", "msg"), ("list:sound/act_hum", "nickname"),
            ("list:sound/act_hum", "file"),
        };
        foreach (var (reference, key) in locked)
        {
            var error = Error(host, "set_fields", $$"""{ "ref": "{{reference}}", "fields": { "{{key}}": "act_other" } }""");
            Assert.Equal(("refused", "KeyLine"), (error.Code, error.Detail));
            Assert.Contains("Use rename_item", error.Message);
        }
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>get_item marks the name keys and the WAV file of a sound as locked, as set_fields refuses them. The
    /// other keys stay open.</summary>
    [Fact]
    public void GetItemMarksTheNameAndTheWavFileOfASoundAsLocked()
    {
        var (ws, _, host) = ItemHost();
        using var __ = ws;

        bool Locked(string reference, string key) => (bool)Ok(host, "get_item", $$"""{ "ref": "{{reference}}" }""")
            ["section"]!["fields"]!.AsArray().Single(f => (string?)f!["key"] == key)!["locked"]!;

        Assert.True(Locked("comm:act_vane/act_vane_01", "msg"));
        Assert.False(Locked("comm:act_vane/act_vane_01", "attenuation"));
        Assert.True(Locked("list:sound/act_hum", "file"));
        Assert.False(Locked("list:sound/act_hum", "attenuation"));
    }

    /// <summary>set_fields changes the fields of a voice of a lower mod and of a sound of the base game with a patch,
    /// also the file of the sound. A comm line of such a voice refuses, because a patch cannot find it. The refusal gives
    /// the reason of the voice plans: the game reads the comm lines of such a voice only from its own bank.</summary>
    [Fact]
    public void SetFieldsPatchesAVoiceAndASoundOfALowerLayerButNotTheirLines()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var revision = session.Revision;

        var line = Error(host, "set_fields", """{ "ref": "comm:base_pilot/base_line_a", "fields": { "attenuation": -10 } }""");

        Assert.Equal(("refused", "ReadOnlySection"), (line.Code, line.Detail));
        Assert.Equal("A comm line of the base game stays as it is. Its audio is in a file of the game.", line.Message);
        Assert.Equal(revision, session.Revision);
        // The Inspector and the raw INI block show the same reason in place of the reason of the patch layer.
        var section = session.Voices.Find("base_pilot")!.Line("base_line_a")!.Section;
        Assert.Equal(line.Message, FieldBinding.SectionLockText(session, section, session.Get(section)!));

        Ok(host, "set_fields", """{ "ref": "voice:low_voice", "fields": { "script": [["SC_FMHEAD_OL_TEST"]] } }""");
        Ok(host, "set_fields", """{ "ref": "list:sound/base_snd", "fields": { "attenuation": -4, "file": "audio\\other_snd.wav" } }""");

        Assert.Equal(revision + 2, session.Revision);
        Assert.Equal(["SC_FMHEAD_OL_TEST"], KeyedIn(session, LowerVoicesPath, "script"));
        Assert.Equal(["-4"], KeyedIn(session, BaseSounds, "attenuation"));
        Assert.Equal([@"audio\other_snd.wav"], KeyedIn(session, BaseSounds, "file"));
    }

    /// <summary>A comm line that the voices file of the active mod adds to a voice of the base game is in a file of the
    /// mod. So set_fields changes it, also its msg, because a rename does not move audio of such a line.</summary>
    [Fact]
    public void SetFieldsChangesALineThatTheModAddsToAVoiceOfTheBaseGame()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        session.Execute(EditCommand.AddSection(VoicesFile, "Voice", [ListWorkspace.Line("extend", "base_pilot")]));
        session.Execute(EditCommand.AddSection(VoicesFile, "Sound", [ListWorkspace.Line("msg", "act_extra")]));
        var section = session.Voices.Find("base_pilot")!.Line("act_extra")!.Section;

        Assert.Null(FieldBinding.SectionLockText(session, section, session.Get(section)!));
        Assert.Null(FieldBinding.Create(session, section, session.Get(section)!, "msg").ReadOnlyReason);
        Ok(host, "set_fields", """{ "ref": "comm:base_pilot/act_extra", "fields": { "attenuation": -8, "msg": "act_more" } }""");

        Assert.Equal(["act_vane_01", "act_more"], KeyedIn(session, VoicesFile, "msg"));
        Assert.Equal(["-8"], KeyedIn(session, VoicesFile, "attenuation").Skip(1));
    }

    /// <summary>The file of a sound of the active mod is locked only while it names the WAV file of the name of the
    /// sound, because only then does a rename change it. A file line that names another WAV file stays on a rename, so
    /// set_fields changes it.</summary>
    [Fact]
    public void SetFieldsChangesTheFileOfASoundThatNamesAnotherWavFile()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var section = session.Lists.List("sound")!.Find("act_hum")!.Section!;
        string? Reason(string key) => FieldBinding.Create(session, section, session.Get(section)!, key).ReadOnlyReason;
        Assert.Equal(FieldBinding.VoiceNameReason, Reason("file"));

        session.Execute(EditCommand.SetLinesFromText(section, "file", [@"audio\shared_hum.wav"]));

        Assert.Null(Reason("file"));
        Assert.NotNull(Reason("nickname"));
        Ok(host, "set_fields", """{ "ref": "list:sound/act_hum", "fields": { "file": "audio\\other_hum.wav" } }""");
        Assert.Equal([@"audio\other_hum.wav"], KeyedIn(session, SoundsFile, "file"));
    }

    /// <summary>duplicate_items refuses a voice, a comm line and a sound, because a copy needs new audio.</summary>
    [Fact]
    public void DuplicateItemsRefusesAVoiceALineAndASound()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var revision = session.Revision;

        foreach (var reference in new[] { "voice:act_vane", "comm:act_vane/act_vane_01", "list:sound/act_hum" })
        {
            var error = Error(host, "duplicate_items", $$"""{ "refs": ["{{reference}}"] }""");
            Assert.Equal(("refused", ItemEditTools.VoiceCopy), (error.Code, error.Detail));
            Assert.Equal("A copy of a voice needs new audio. Use voice_create and voice_add_line.", error.Message);
        }
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>A voice and a comm line are in the group Missions, and a sound is in the group Cutscenes. So the generic
    /// tools refuse them while the user hides that group, as the tools that make them do.</summary>
    [Fact]
    public void AHiddenGroupRefusesTheGenericEditsOfItsItems()
    {
        var (ws, session, host) = ItemHost();
        using var _ = ws;
        var revision = session.Revision;

        host.Hidden.Add(ToolGroup.Missions);
        var voice = Refusal(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren" }""");
        var line = Refusal(host, "delete_items", """{ "refs": ["comm:act_vane/act_vane_01"] }""");
        Ok(host, "set_fields", """{ "ref": "list:sound/act_hum", "fields": { "attenuation": -4 } }""");
        host.Hidden.Clear();
        host.Hidden.Add(ToolGroup.Cutscenes);
        var sound = Refusal(host, "delete_items", """{ "refs": ["list:sound/act_hum"] }""");

        Assert.All([voice, line, sound], e => Assert.Equal(("not_available", "GroupHidden"), (e.Code, e.Detail)));
        Assert.Equal(revision + 1, session.Revision);
    }

    /// <summary>set_text gives a speaker its name: the individual_name of a mission [NPC], and value 5 of an
    /// Act_SendComm line, the name of the comm window (section C.10 of the dialogue design). Each text goes into the
    /// strings.json of the active mod.</summary>
    [Fact]
    public void SetTextGivesTheNameOfTheNpcAndTheNameOfTheCommWindow()
    {
        var (ws, session, host) = ItemHost(used: true);
        using var _ = ws;
        var normal = UserScript.Replace(@"\", @"\\");
        string TextOf(string value) => session.Text(StringPlaceholder.TryParse(value, out var key) ? key : throw new
            InvalidOperationException(value))!;
        string[] Values(string section, string key) => session.WorkingSections(UserScript)!
            .Single(s => s.Name == section && s.Any(e => e.Name == "nickname" && e.First().ToString() is "ol_vane_npc" or "ol_vane_talk"))
            .First(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(v => v.ToString()!).ToArray();

        Ok(host, "set_text", $$"""{ "ref": "sec:{{normal}}#NPC/ol_vane_npc", "field": "individual_name", "text": "Captain Vane" }""");
        Ok(host, "set_text", $$"""{ "ref": "line:{{normal}}#Trigger/ol_vane_talk/3", "field": "name", "text": "Vane" }""");

        Assert.Equal("Captain Vane", TextOf(Values("NPC", "individual_name")[0]));
        var comm = Values("Trigger", "Act_SendComm");
        Assert.Equal(["ol_vane_ship", "Player", "act_vane_01", "-1", "act_vane"], comm[..5]);
        Assert.Equal("Vane", TextOf(comm[5]));
        Assert.Equal(["ol_head", "ol_body"], comm[6..]);

        Ok(host, "set_text", $$"""{ "ref": "trg:{{normal}}#ol_vane_talk", "field": "Act_SendComm", "text": "Lt. Vane" }""");
        Assert.Equal("Lt. Vane", TextOf(Values("Trigger", "Act_SendComm")[5]));
    }
}
