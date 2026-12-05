using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The hash and the size of each audio file of a call in the audit log, and the replay rule for an audio file that
/// changed after the recorded call (section E.1 of the dialogue design).
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    /// <summary>The import folder of the profile of a workspace.</summary>
    private static string ImportFolder(TestWorkspace ws) =>
        Path.Combine(Path.GetDirectoryName(ws.ProfilePath)!, "import", "audio");

    /// <summary>The SHA-256 of a file in lowercase hex, as the audit line writes it.</summary>
    private static string Sha256Of(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>Runs calls through a queue with an audit log and gives the lines of the log, as JSON and as entries.</summary>
    private static async Task<(List<JsonObject> Lines, List<AuditEntry> Entries)> Audited(AgentHost host, string file,
        params (string Tool, string Arguments)[] calls)
    {
        using (var log = new AuditLog(file))
        using (var queue = new ToolQueue(host, new FakeClock(), log))
        {
            foreach (var (tool, arguments) in calls)
            {
                var call = queue.CallAsync(tool, JsonNode.Parse(arguments)!.AsObject(), null,
                    TestContext.Current.CancellationToken);
                queue.RunNext();
                await call.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            }
        }
        var lines = File.ReadAllLines(file).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        using var reader = new StreamReader(file);
        return (lines, AuditLog.Read(reader).ToList());
    }

    private static readonly (string Tool, string Arguments)[] AuditCalls =
    [
        ("voice_create", """{ "nickname": "act_vane" }"""),
        ("voice_add_line", """{ "voice": "act_vane", "audio_file": "vane_01.wav" }"""),
        ("edit_batch", """
            { "steps": [
                { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "vane_02.wav" } },
                { "tool": "sound_create", "arguments": { "nickname": "act_hello", "audio_file": "vane_02.wav" } },
                { "tool": "sound_create", "arguments": { "nickname": "act_bye", "audio_file": "vane_01.wav" } }
            ] }
            """),
        ("voice_add_line", """{ "voice": "act_vane", "audio_file": "long.wav" }"""),
    ];

    /// <summary>The audit line of a call that reads audio files names each file once, with its SHA-256 and its size.
    /// A batch names the files of all its steps. A call that reads a file and gives an error names the file too. A
    /// call that reads no file has no inputs.</summary>
    [Fact]
    public async Task TheAuditLineNamesTheHashAndTheSizeOfEachAudioFile()
    {
        var (ws, _, host) = EditHost();
        using var __ = ws;
        var folder = ImportFolder(ws);
        var one = new AuditInput("vane_01.wav", Sha256Of(Path.Combine(folder, "vane_01.wav")),
            new FileInfo(Path.Combine(folder, "vane_01.wav")).Length);
        var two = new AuditInput("vane_02.wav", Sha256Of(Path.Combine(folder, "vane_02.wav")),
            new FileInfo(Path.Combine(folder, "vane_02.wav")).Length);

        var (lines, entries) = await Audited(host, Path.Combine(ws.Root, "agent.jsonl"), AuditCalls);

        Assert.Equal(["ok", "ok", "ok", "error"], entries.Select(e => e.Expected!.Status));
        Assert.False(lines[0].ContainsKey("inputs"));
        Assert.Null(entries[0].Inputs);
        Assert.Equal([one], entries[1].Inputs!);
        Assert.Equal([two, one], entries[2].Inputs!);
        Assert.Equal("long.wav", Assert.Single(entries[3].Inputs!).File);
        Assert.Equal(one.Sha256, (string?)lines[1]["inputs"]![0]!["sha256"]);
        Assert.Equal(one.Size, (long)lines[1]["inputs"]![0]!["size"]!);
        Assert.Matches("^[0-9a-f]{64}$", one.Sha256);
    }

    /// <summary>The replay reads each audio file in the import folder of its own profile. With the same files it gives
    /// the same results. A file that changed or that is gone stops the replay before its call.</summary>
    [Fact]
    public async Task TheReplayStopsBeforeACallWhoseAudioFileChanged()
    {
        var (ws, _, host) = EditHost();
        using var __ = ws;
        var file = Path.Combine(ws.Root, "agent.jsonl");
        await Audited(host, file, AuditCalls);
        var log = File.ReadAllText(file);

        var (same, sameSession, sameHost) = EditHost();
        using (same)
        {
            Assert.Null(AgentReplay.Run(sameHost, new StringReader(log), new StringWriter()));
            Assert.Equal(2, sameSession.Voices.Find("act_vane")!.Lines.Count);
            Assert.NotNull(sameSession.Lists.List("sound")!.Find("act_bye"));
        }

        var (changed, changedSession, changedHost) = EditHost();
        using (changed)
        {
            File.WriteAllBytes(Path.Combine(ImportFolder(changed), "vane_02.wav"),
                AudioImportTests.Wav(22050, 1, 0.75, AudioImportTests.Sine(0.4)));
            var output = new StringWriter();

            Assert.Equal("Line 3: the audio file vane_02.wav changed after the recorded call.",
                AgentReplay.Run(changedHost, new StringReader(log), output));
            Assert.Equal(2, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Single(changedSession.Voices.Find("act_vane")!.Lines);
        }

        var (gone, _, goneHost) = EditHost();
        using (gone)
        {
            File.Delete(Path.Combine(ImportFolder(gone), "vane_01.wav"));

            Assert.Equal("Line 2: the audio file vane_01.wav changed after the recorded call.",
                AgentReplay.Run(goneHost, new StringReader(log), new StringWriter()));
        }
    }
}
