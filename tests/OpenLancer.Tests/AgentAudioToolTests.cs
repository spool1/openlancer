using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using LibreLancer;
using OpenLancer.Editor;
using OpenLancer.Editor.Agent;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The audio import folder in the agent hosts and the tool <c>list_audio_files</c> (sections E.1, E.2 and K3 of the
/// dialogue design). studio_status gives the folder in both hosts. The tool lists the files of the folder with the
/// facts of the engine decoder. A file that OpenLancer cannot read is a row with the reason. The tests write tone WAV
/// files into the folder of a test profile.
/// </summary>
public sealed class AgentAudioToolTests
{
    static AgentAudioToolTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>The default folder of the profile of a workspace: <c>import\audio</c> next to the profile file.</summary>
    private static string DefaultFolder(TestWorkspace ws) => InProfiles(ws, "import", "audio");

    /// <summary>The full path of a folder in the folder of the profile file of a workspace.</summary>
    private static string InProfiles(TestWorkspace ws, params string[] parts) =>
        Path.GetFullPath(Path.Combine([Path.GetDirectoryName(ws.ProfilePath)!, .. parts]));

    /// <summary>A host with a session of the scene workspace, and four files in the import folder: two WAV files, a
    /// file with a WAV name that is not audio, and a text file.</summary>
    private static (TestWorkspace Ws, TestAgentHost Host, string Folder) WithFiles()
    {
        var ws = SceneWorkspace.Create();
        var host = new TestAgentHost(ws.Session("act"));
        var folder = DefaultFolder(ws);
        Directory.CreateDirectory(Path.Combine(folder, "vane"));
        File.WriteAllBytes(Path.Combine(folder, "vane_01.wav"),
            AudioImportTests.Wav(44100, 2, 1.5, AudioImportTests.Sine(0.25)));
        File.WriteAllBytes(Path.Combine(folder, "vane", "line_02.wav"),
            AudioImportTests.Wav(22050, 1, 0.5, AudioImportTests.Sine(0.25)));
        File.WriteAllBytes(Path.Combine(folder, "notes.wav"), Encoding.ASCII.GetBytes("This text is not audio."));
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "Lines of Vane.");
        return (ws, host, folder);
    }

    private static JsonObject Row(JsonObject result, string name) =>
        result["rows"]!.AsArray().Select(r => r!.AsObject()).Single(r => (string?)r["name"] == name);

    [Fact]
    public void StudioStatusOfTheHostWithoutAWindowGivesTheDefaultFolder()
    {
        using var ws = SceneWorkspace.Create();
        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());

        Assert.Equal(DefaultFolder(ws), (string?)Ok(host, "studio_status")["import_folder"]);
    }

    /// <summary>The editor host gives the folder of its agent settings: the default folder without a setting or with a
    /// blank one, an absolute folder as it is, and a relative folder next to the profile file.</summary>
    [Fact]
    public void StudioStatusOfTheEditorHostGivesTheFolderOfTheAgentSettings()
    {
        using var ws = SceneWorkspace.Create();
        var editor = new FakeAgentEditor { Edits = ws.Session("act") };
        var host = new EditorAgentHost(editor);
        string? Folder() => (string?)Ok(host, "studio_status")["import_folder"];
        var other = Path.GetFullPath(Path.Combine(ws.Root, "voice files"));

        Assert.Equal(DefaultFolder(ws), Folder());
        editor.Settings.AudioFolder = other;
        Assert.Equal(other, Folder());
        editor.Settings.AudioFolder = "lines";
        Assert.Equal(InProfiles(ws, "lines"), Folder());
        editor.Settings.AudioFolder = " ";
        Assert.Equal(DefaultFolder(ws), Folder());
    }

    /// <summary>Without a profile, studio_status gives no folder, and list_audio_files gives not_available, as the other
    /// tools that read the profile do.</summary>
    [Fact]
    public void WithoutAProfileThereIsNoFolder()
    {
        var host = new EditorAgentHost(new FakeAgentEditor());

        Assert.Null(Ok(host, "studio_status")["import_folder"]);
        var (code, detail, _) = Error(host, "list_audio_files");
        Assert.Equal(("not_available", "NoProfile"), (code, detail));
    }

    /// <summary>A readable file gives its length, its channels, its sample rate and its format. A file that the
    /// decoder cannot read, and a file with another extension, give readable false and the reason. The rows have the
    /// order of the names, and the name of a file in a subfolder has the subfolder.</summary>
    [Fact]
    public void TheListGivesTheFactsOfEachFileAndTheReasonOfAnUnreadableFile()
    {
        var (ws, host, folder) = WithFiles();
        using var _ = ws;
        File.WriteAllBytes(Path.Combine(folder, "vane", "line_03.ogg"), AudioSamples.Ogg);

        var result = Ok(host, "list_audio_files");

        Assert.Equal(folder, (string?)result["folder"]);
        Assert.Equal(5, (int)result["total"]!);
        Assert.Null(result["next_cursor"]);
        Assert.Equal(["notes.wav", "readme.txt", @"vane\line_02.wav", @"vane\line_03.ogg", "vane_01.wav"],
            result["rows"]!.AsArray().Select(r => (string?)r!["name"]));
        var stereo = Row(result, "vane_01.wav");
        Assert.Equal((new FileInfo(Path.Combine(folder, "vane_01.wav")).Length, 1.5, 2, 44100, "wav", true),
            ((long)stereo["size"]!, (double)stereo["seconds"]!, (int)stereo["channels"]!, (int)stereo["sample_rate"]!,
                (string?)stereo["format"], (bool)stereo["readable"]!));
        Assert.Null(stereo["reason"]);
        var ogg = Row(result, @"vane\line_03.ogg");
        Assert.Equal((0.75, 1, 48000, "ogg_vorbis", true), ((double)ogg["seconds"]!, (int)ogg["channels"]!,
            (int)ogg["sample_rate"]!, (string?)ogg["format"], (bool)ogg["readable"]!));
        Assert.Equal((0.5, 1, 22050), ((double)Row(result, @"vane\line_02.wav")["seconds"]!,
            (int)Row(result, @"vane\line_02.wav")["channels"]!, (int)Row(result, @"vane\line_02.wav")["sample_rate"]!));

        var notAudio = Row(result, "notes.wav");
        Assert.False((bool)notAudio["readable"]!);
        Assert.Equal((new FileInfo(Path.Combine(folder, "notes.wav")).Length, null, null, null, null),
            ((long)notAudio["size"]!, (double?)notAudio["seconds"],
            (int?)notAudio["channels"], (int?)notAudio["sample_rate"], (string?)notAudio["format"]));
        Assert.Equal("OpenLancer cannot read notes.wav: unable to detect file type. Give a WAV, MP3, Ogg or FLAC file.",
            (string?)notAudio["reason"]);
        var text = Row(result, "readme.txt");
        Assert.False((bool)text["readable"]!);
        Assert.Equal(
            "OpenLancer cannot read readme.txt: its extension is not .wav, .mp3, .ogg or .flac. Give a WAV, MP3, Ogg or FLAC file.",
            (string?)text["reason"]);
    }

    [Fact]
    public void TheTextShowsOnlyTheFilesWhoseNameHoldsIt()
    {
        var (ws, host, _) = WithFiles();
        using var _ = ws;

        var result = Ok(host, "list_audio_files", """{ "text": "VANE" }""");

        Assert.Equal(2, (int)result["total"]!);
        Assert.Equal([@"vane\line_02.wav", "vane_01.wav"], result["rows"]!.AsArray().Select(r => (string?)r!["name"]));
    }

    /// <summary>The files come in pages, as the rows of the other list tools do. A cursor that the tool did not give is
    /// an error.</summary>
    [Fact]
    public void TheFilesComeInPagesWithTheCursor()
    {
        var (ws, host, _) = WithFiles();
        using var _ = ws;

        var first = Ok(host, "list_audio_files", """{ "limit": 3 }""");
        var second = Ok(host, "list_audio_files", $$"""{ "limit": 3, "cursor": {{Json((string)first["next_cursor"]!)}} }""");

        Assert.Equal((4, 3, 4, 1), ((int)first["total"]!, first["rows"]!.AsArray().Count, (int)second["total"]!,
            second["rows"]!.AsArray().Count));
        Assert.Equal("vane_01.wav", (string?)second["rows"]![0]!["name"]);
        Assert.Null(second["next_cursor"]);
        Assert.Equal("invalid_argument", Error(host, "list_audio_files", """{ "cursor": "x" }""").Code);
    }

    /// <summary>A file of the folder with a name that the name rules refuse is a row whose reason names the rule. The
    /// reason does not tell the agent to copy the file into the folder, because the file is there.</summary>
    [Theory]
    [InlineData(".take1.wav")]
    [InlineData(" take1.wav")]
    public void AFileWithANameThatTheRulesRefuseGivesTheRule(string name)
    {
        var (ws, host, folder) = WithFiles();
        using var _ = ws;
        File.WriteAllBytes(Path.Combine(folder, name), AudioImportTests.Wav(44100, 1, 0.5, AudioImportTests.Sine(0.25)));

        var row = Row(Ok(host, "list_audio_files"), name);

        Assert.False((bool)row["readable"]!);
        Assert.Equal(
            $"OpenLancer cannot read an audio file with this name. The part '{name}' starts or ends with a space or a dot. Rename the file in the import folder, then call the tool again.",
            (string?)row["reason"]);
    }

    /// <summary>The session part of the call only finds the folder and checks the limit, so a large folder does not
    /// stop the editor. The tail lists the folder: a file that comes after the session part is in the rows.</summary>
    [Fact]
    public void TheTailListsTheFolderAndTheSessionPartChecksTheLimit()
    {
        var (ws, host, folder) = WithFiles();
        using var _ = ws;

        var step = AgentTools.Run(host, "list_audio_files", new JsonObject());
        File.WriteAllBytes(Path.Combine(folder, "vane_04.wav"), AudioImportTests.Wav(44100, 1, 0.5, AudioImportTests.Sine(0.25)));
        using var limit = new CancellationTokenSource(AgentTools.Find("list_audio_files")!.TailLimit(host.Limits));
        var result = step.Tail!(limit.Token, ToolProgress.None).WaitAsync(limit.Token).GetAwaiter().GetResult();

        Assert.Null(step.Result);
        Assert.False(result.IsError, result.Text);
        Assert.Equal(5, (int)result.Content["total"]!);
        Assert.Contains(result.Content["rows"]!.AsArray(), r => (string?)r!["name"] == "vane_04.wav");
        var small = new TestAgentHost(host.Session) { TestLimits = new AgentLimits { MaxListRows = 1 } };
        var tooMany = AgentTools.Run(small, "list_audio_files", JsonNode.Parse("""{ "limit": 2 }""")!.AsObject());
        Assert.Equal("limit", (string?)tooMany.Result?.Content["code"]);
    }

    /// <summary>A folder that does not exist yet gives no rows, and the result names the folder, so the agent can make
    /// it.</summary>
    [Fact]
    public void AFolderThatDoesNotExistGivesNoRows()
    {
        using var ws = SceneWorkspace.Create();
        var host = new TestAgentHost(ws.Session("act"));

        var result = Ok(host, "list_audio_files");

        Assert.Equal((DefaultFolder(ws), 0, 0), ((string?)result["folder"], (int)result["total"]!,
            result["rows"]!.AsArray().Count));
    }

    /// <summary>The field of the agent settings shows the absolute folder of the open profile. Without a profile, it
    /// shows the setting, or the default folder next to the profile file.</summary>
    [Fact]
    public void TheSettingsFieldShowsTheFolderOfTheOpenProfile()
    {
        var settings = new AgentSettings();
        var profiles = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "profiles"));
        var profile = Path.Combine(profiles, "test.json");

        Assert.Equal(Path.Combine(profiles, "import", "audio"), AgentMenu.AudioFolderText(settings, profile));
        Assert.Equal(Path.Combine("import", "audio") + " next to the profile file", AgentMenu.AudioFolderText(settings, null));
        settings.AudioFolder = "lines";
        Assert.Equal(Path.Combine(profiles, "lines"), AgentMenu.AudioFolderText(settings, profile));
        Assert.Equal("lines", AgentMenu.AudioFolderText(settings, null));
    }
}
