using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Audio;
using LibreLancer.Data.Schema.Voices;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.EditSessionTests;

namespace OpenLancer.Tests;

/// <summary>
/// The schemas of the voices files and the sounds files: the files that the <c>voices</c> and <c>sounds</c> lines of
/// <c>freelancer.ini</c> name. The Inspector, the raw INI block, the checks and <c>set_fields</c> use the keys of the fork
/// data classes, and a comm line also has the retail key <c>file</c>. The data is invented.
/// </summary>
public sealed class VoiceSchemaTests
{
    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");
    private static readonly string SoundsFile = ContentPaths.SoundsFile("act");

    private const string VoicesText = """
        [Voice]
        nickname = act_voice
        script = sc_act_head
        [Sound]
        msg = act_line_01
        attenuation = -6
        file = audio\act_line_01.wav
        """;

    private const string SoundsText = """
        [Sound]
        nickname = act_sound
        file = mods\act\audio\act_sound.wav
        type = voice
        is_2d = true
        """;

    private static readonly string[] VoiceKeys = ["nickname", "extend", "script"];

    private static readonly string[] LineKeys = ["msg", "attenuation", "duration", "priority", "file"];

    /// <summary>A session of the active mod with a new voices file and a new sounds file. With
    /// <paramref name="dataLines"/>, <c>freelancer.ini</c> of W names both files.</summary>
    private static EditSession Session(TestWorkspace ws, string voices = VoicesText, bool dataLines = true)
    {
        var session = ws.Session("act");
        List<EditCommand> commands =
        [
            EditCommand.NewFile(VoicesFile, ContentPathsTests.Sections(voices)),
            EditCommand.NewFile(SoundsFile, ContentPathsTests.Sections(SoundsText)),
        ];
        if (dataLines)
        {
            commands.Add(FreelancerIniData.AddLine("voices", ContentPaths.DataValue(VoicesFile)!));
            commands.Add(FreelancerIniData.AddLine("sounds", ContentPaths.DataValue(SoundsFile)!));
        }
        session.Execute(EditCommand.Group("New audio", commands));
        return session;
    }

    private static SectionRef Only(EditSession session, string path, string type) =>
        Assert.Single(session.Sections(path), s => s.Id.Type == type);

    private static IEnumerable<string> Names(IReadOnlyList<KeySchema> keys) => keys.Select(k => k.Name);

    [Fact]
    public void TheForkClassesOfTheVoicesFileKeepTheirNames()
    {
        // The class of [Voice] is internal in the fork, so the catalog finds it by its full name.
        var voice = typeof(ParsedIniAttribute).Assembly.GetType(SchemaCatalog.VoiceSectionClass);

        Assert.NotNull(voice);
        Assert.Same(voice, SchemaCatalog.VoicesFileSection("voice")!.Class);
        Assert.Equal(VoiceKeys, Names(SchemaCatalog.VoicesFileSection("Voice")!.Keys));
        Assert.Same(typeof(VoiceMessage), SchemaCatalog.VoicesFileSection("Sound")!.Class);
        Assert.Same(typeof(AudioEntry), SchemaCatalog.SoundsFileSection("Sound")!.Class);
        Assert.Same(typeof(VoiceProp), SchemaCatalog.VoicesFileSection("mVoiceProp")!.Class);
        Assert.Null(SchemaCatalog.VoicesFileSection("Voices"));
        Assert.Null(SchemaCatalog.SoundsFileSection("Voice"));
    }

    [Fact]
    public void TheVoicesAndSoundsFilesOfTheModGetTheKeysOfTheGameBeforeTheSave()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = Session(ws);

        Assert.True(session.KnowsSchema(VoicesFile));
        Assert.True(session.KnowsSchema(SoundsFile));
        var voice = Only(session, VoicesFile, "Voice");
        var line = Only(session, VoicesFile, "Sound");
        var sound = Only(session, SoundsFile, "Sound");
        Assert.Equal(VoiceKeys, Names(session.Schema(voice)));
        Assert.Equal(LineKeys, Names(session.Schema(line)));
        Assert.Equal(typeof(float), session.Schema(line, "attenuation")!.ClrType);
        Assert.True(session.Schema(line, "msg")!.Required);
        Assert.Equal(["nickname", "file", "type", "crv_pitch", "attenuation", "is_2d", "streamer", "range", "persistent",
            "pitch_bendable"], Names(session.Schema(sound)));
        Assert.Empty(session.Check(voice));
        Assert.Empty(session.Check(line));
        Assert.Empty(session.Check(sound));
        // The voices file of the game has the schema too.
        Assert.True(session.KnowsSchema(ListWorkspace.VoicesPath));
        Assert.Equal(VoiceKeys, Names(session.Schema(session.Sections(ListWorkspace.VoicesPath)[0])));
    }

    [Fact]
    public void AFileThatNoDataLineNamesHasNoAudioSchema()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = Session(ws, dataLines: false);

        Assert.False(session.KnowsSchema(VoicesFile));
        Assert.False(session.KnowsSchema(SoundsFile));
        Assert.Empty(session.Schema(Only(session, VoicesFile, "Sound")));
        Assert.Empty(session.Schema(Only(session, SoundsFile, "Sound")));
    }

    [Fact]
    public void TheFileKeyOfACommLineGivesNoProblemButAnUnknownKeyAndABadValueDo()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = Session(ws, VoicesText + "\nloud = 1\nduration = long\n");

        var problems = session.Check(Only(session, VoicesFile, "Sound"));

        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Severity == DiagnosticSeverity.Warning && p.Key == "loud" &&
                                       p.Message.EndsWith("the section type has no key 'loud'. The game ignores the line."));
        Assert.Contains(problems, p => p.Severity == DiagnosticSeverity.Error && p.Key == "duration");
        Assert.DoesNotContain(problems, p => p.Key == "file");
    }

    /// <summary>The rows of the Inspector lock the keys that only a rename changes: the nickname of a voice, the msg of
    /// a comm line, and the nickname and the file of a sound. The rename moves the audio with the name. The file of a
    /// comm line and the other keys stay open.</summary>
    [Fact]
    public void TheRowsLockTheKeysThatOnlyARenameChanges()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = Session(ws);
        var voice = Only(session, VoicesFile, "Voice");
        var line = Only(session, VoicesFile, "Sound");
        var sound = Only(session, SoundsFile, "Sound");
        string? Reason(SectionRef section, string key) =>
            FieldBinding.Create(session, section, session.Get(section)!, key).ReadOnlyReason;

        Assert.Equal(FieldBinding.VoiceNameReason, Reason(line, "msg"));
        Assert.Equal(FieldBinding.VoiceNameReason, Reason(sound, "file"));
        Assert.NotNull(Reason(voice, "nickname"));
        Assert.NotNull(Reason(sound, "nickname"));
        Assert.Null(Reason(line, "file"));
        Assert.Null(Reason(line, "attenuation"));
        Assert.Null(Reason(voice, "script"));
        Assert.Null(Reason(sound, "is_2d"));
    }

    [Fact]
    public void SetFieldsChangesTheAttenuationAndTheFileOfACommLine()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var session = Session(ws);
        var line = Only(session, VoicesFile, "Sound");

        session.Execute(FieldCommands.SetFields(session, line,
            [KeyValuePair.Create("attenuation", JsonNode.Parse("-5"))]).Command!);
        session.Execute(FieldCommands.SetFields(session, line,
            [KeyValuePair.Create("file", (JsonNode?)JsonValue.Create(@"audio\act_line_02.wav"))]).Command!);

        Assert.Equal(["-5"], Values(session, line, "attenuation"));
        Assert.Equal([@"audio\act_line_02.wav"], Values(session, line, "file"));
        var refused = Assert.Throws<EditException>(() => FieldCommands.SetFields(session, line,
            [KeyValuePair.Create("attenuation", (JsonNode?)JsonValue.Create("loud"))]));
        Assert.Equal(EditErrorKind.InvalidValue, refused.Error.Kind);
        Assert.Equal(["-5"], Values(session, line, "attenuation"));
    }
}
