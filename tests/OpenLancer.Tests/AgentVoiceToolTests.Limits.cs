using System.IO;
using OpenLancer.Data.Editing;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The audio limits of an agent call: the seconds of new audio of one call, also in all steps of <c>edit_batch</c>, and
/// the seconds of one audio file (sections C.4, E.3 and E.5 of the dialogue design). Both are settings of the host.
/// </summary>
public sealed partial class AgentVoiceToolTests
{
    /// <summary>The voice workspace with one more tone file of 1.5 s, which has no silence to trim.</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) LimitHost()
    {
        var (ws, session, host) = EditHost();
        File.WriteAllBytes(Path.Combine(ImportFolder(ws), "vane_15.wav"),
            AudioImportTests.Wav(22050, 1, 1.5, AudioImportTests.Sine(0.5)));
        return (ws, session, host);
    }

    /// <summary>The limits are settings with a range, and <c>studio_status</c> gives them.</summary>
    [Fact]
    public void TheAudioLimitsHaveDefaultsARangeAndShowInTheStatus()
    {
        var (ws, _, host) = EditHost();
        using var __ = ws;

        var status = Ok(host, "studio_status");
        var low = new AgentLimits { AudioSeconds = 0, LineSeconds = 0 }.Clamped();
        var high = new AgentLimits { AudioSeconds = 99999, LineSeconds = 99999 }.Clamped();

        Assert.Equal((600, 60), ((int)status["limits"]!["audio_seconds"]!, (int)status["limits"]!["line_seconds"]!));
        Assert.Equal((1, 1), (low.AudioSeconds, low.LineSeconds));
        Assert.Equal((1800, 600), (high.AudioSeconds, high.LineSeconds));
    }

    /// <summary>One call with more new audio than the limit gives <c>limit</c> <c>AudioSeconds</c> and changes
    /// nothing. A preview gives the same error.</summary>
    [Fact]
    public void OneCallWithMoreAudioThanTheLimitChangesNothing()
    {
        var (ws, session, host) = LimitHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        host.TestLimits = new AgentLimits { AudioSeconds = 1 };
        var revision = session.Revision;

        var result = Call(host, "voice_add_line", """{ "voice": "act_vane", "audio_file": "vane_15.wav" }""");

        Assert.Equal(("limit", "AudioSeconds", "audio_file"), Refusal(host, "voice_add_line",
            """{ "voice": "act_vane", "audio_file": "vane_15.wav", "preview": true }"""));
        Assert.Equal(("limit", "AudioSeconds", "audio_file"),
            Refusal(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_15.wav" }"""));
        Assert.True(result.IsError, result.Text);
        Assert.Equal("This call adds 1.5 s of audio. One call adds at most 1 s. Use more calls.",
            (string?)result.Content["message"]);
        Assert.Equal(revision, session.Revision);
        Assert.Empty(session.Voices.Find("act_vane")!.Lines);
        Assert.Null(session.Lists.List("sound")?.Find("act_hello"));
    }

    /// <summary>The audio limit counts all steps of a batch. The error names the step whose audio goes above the
    /// limit, keeps the kind <c>limit</c>, and the batch changes nothing.</summary>
    [Fact]
    public void TheAudioOfAllStepsOfABatchCountsAgainstTheLimit()
    {
        var (ws, session, host) = LimitHost();
        using var _ = ws;
        host.TestLimits = new AgentLimits { AudioSeconds = 1 };
        var revision = session.Revision;

        var result = Call(host, "edit_batch", """
            { "steps": [
                { "tool": "voice_create", "arguments": { "nickname": "act_vane" } },
                { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "vane_01.wav" } },
                { "tool": "voice_add_line", "arguments": { "voice": "act_vane", "audio_file": "vane_02.wav" } }
            ] }
            """);

        Assert.True(result.IsError, result.Text);
        Assert.Empty(SchemaCheck.Problems(AgentTools.Find("edit_batch")!.OutputSchema, result.Content));
        Assert.Equal(("limit", "AudioSeconds", "steps[2].arguments.audio_file", 2),
            ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"],
                (int?)result.Content["index"]));
        Assert.Equal("This call adds 1.25 s of audio. One call adds at most 1 s. Use more calls.",
            (string?)result.Content["message"]);
        Assert.Equal(revision, session.Revision);
        Assert.Null(session.Voices.Find("act_vane"));
    }

    /// <summary>The line limit is a setting. A smaller limit refuses a file that the default takes, with the limit in
    /// the message, and a larger limit takes a file that the default refuses.</summary>
    [Fact]
    public void TheLineLimitOfTheSettingsRefusesOrTakesALongFile()
    {
        var (ws, session, host) = LimitHost();
        using var _ = ws;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        host.TestLimits = new AgentLimits { LineSeconds = 1 };

        var shorter = Call(host, "voice_add_line", """{ "voice": "act_vane", "audio_file": "vane_15.wav" }""");
        var sound = Refusal(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_15.wav" }""");
        host.TestLimits = new AgentLimits { LineSeconds = 120 };
        var longer = Ok(host, "voice_add_line", """{ "voice": "act_vane", "audio_file": "long.wav" }""");

        Assert.True(shorter.IsError, shorter.Text);
        Assert.Equal(("limit", "AudioTooLong", "audio_file"),
            ((string?)shorter.Content["code"], (string?)shorter.Content["detail"], (string?)shorter.Content["field"]));
        Assert.Contains("A line can have at most 1 s.", (string?)shorter.Content["message"]);
        Assert.Equal(("limit", "AudioTooLong", "audio_file"), sound);
        Assert.Equal(61.0, (double)longer["audio"]!["seconds"]!, 2);
        Assert.Single(session.Voices.Find("act_vane")!.Lines);
    }
}
