using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;
using OpenLancer.Editor;
using OpenLancer.Editor.Inspector;
using OpenLancer.Editor.Missions;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The models of the mission pages of the Inspector (section 10 of the M6a design), on synthetic scripts.
/// </summary>
public sealed class MissionPageModelTests
{
    private const string Script = @"DATA\MISSIONS\M01A\m01a.ini";

    private const string Full = Story + """

        [Trigger]
        nickname = t_more
        repeatable = true
        Cnd_True = no_params
        Act_SetTitle = 1234

        [NNObjective]
        nickname = o1
        type = ids, 3001

        [MsnShip]
        nickname = s1
        """;

    private static (MissionRunResult Result, MissionAnalysis Analysis) Run(string text)
    {
        using var folder = new MissionFolder();
        folder.Write(Script, text);
        var result = MissionRun.Execute(folder.Inputs());
        return (result, result.Of(Script)!);
    }

    /// <summary>The Mission page of a run with the texts of <see cref="TextOf"/>.</summary>
    private static MissionPageModel MissionPage(MissionRunResult result, MissionAnalysis analysis, bool showBaseGame = false,
        bool hidesOpenLancer = false, Func<MissionIndex, IReadOnlyList<MissionCommLine>>? commLines = null,
        Func<string, string?>? systemName = null) =>
        MissionPageModel.Mission(new PageContext(result, analysis, showBaseGame, hidesOpenLancer)
        {
            Text = TextOf,
            CommLines = commLines,
            SystemName = systemName,
        });

    /// <summary>A comm line of an invented voice with an invented audio state.</summary>
    internal static CommLineAudio Audio(string line, LineAudioState state, string? transcript = null) =>
        new("ol_voice", line, new SectionRef(VoicesFile, new SectionIdentity("Sound", line)), VoicesFile, -6, state,
            transcript, state is LineAudioState.Missing or LineAudioState.Unreadable ? null : [1, 2, 3]);

    private const string VoicesFile = @"DATA\AUDIO\ol_voices.ini";

    private static string TextOf(int id) => id switch
    {
        1234 => "Invented title",
        3001 => "Invented objective",
        _ => "",
    };

    [Fact]
    public void TheMissionPageGivesItsNamedSections()
    {
        var (result, analysis) = Run(Full.Replace("[Mission]", "[Mission]\nmission_title = 5"));

        var page = MissionPage(result, analysis);

        Assert.Equal(["slot", "overview", "problems", "openlancer", "voice", "text", "files", "advanced"],
            page.Sections.Select(s => s.Id));
        Assert.Equal("Mission", page.Kind);
        Assert.StartsWith("M01a: ", page.Title);
        Assert.NotNull(page.Completeness);
        Assert.Equal(["Title", "Objective"], page.Section("text")!.Fields.Select(f => f.Label));
        Assert.Equal(["Invented title (1234)", "Invented objective (3001)"], page.Section("text")!.Fields.Select(f => f.Value));
        Assert.Equal("Start trigger", page.Section("overview")!.Fields.Single(f => f.Value == "t_start").Label);
        var advanced = page.Section("advanced")!;
        Assert.True(advanced.Advanced);
        // The help of a key that the game does not use comes from the rule data (decision D426).
        Assert.Equal(MissionSchema.Retail.Section("Mission")!.Key("mission_title")!.Help, Assert.Single(advanced.Fields).Help);
        Assert.StartsWith("The game does not use this value.", Assert.Single(advanced.Fields).Help);
    }

    /// <summary>The systems of the Overview are chips with the names of the systems. A
    /// click on a chip opens the system.</summary>
    [Fact]
    public void TheSystemsOfTheOverviewAreChips()
    {
        var (result, analysis) = Run(Full + "\n[MsnShip]\nnickname = s2\nsystem = sys_b\n\n[MsnSolar]\nnickname = sol1\n" +
                                     "system = sys_a\n");

        var page = MissionPage(result, analysis, systemName: system => system == "sys_a" ? "Invented System" : null);

        var systems = page.Section("overview")!.Fields.Single(f => f.Label == "Systems");
        Assert.Equal(["Invented System", "sys_b"], systems.Chips.Select(c => c.Text));
        Assert.Equal(new SystemLink("sys_a"), systems.Chips[0].Link);
        Assert.Null(systems.Chips[1].Link);
        Assert.Contains("(sys_a)", systems.Chips[0].Tooltip);
    }

    /// <summary>Each kind has its glyph and its info text, and a row of the Files
    /// section does what its tooltip says.</summary>
    [Fact]
    public void EachKindHasItsGlyphAndTheFilesRowsAreLinks()
    {
        var (result, analysis) = Run(Full);
        var page = MissionPage(result, analysis);
        var schema = MissionSchema.Retail;

        Assert.Equal(Editor.Ui.EditorIcons.Route, page.Glyph);
        Assert.Equal(Editor.Ui.EditorIcons.Bolt, MissionPageModel.KindOf(MissionItemKind.Trigger, null, schema).Glyph);
        Assert.Equal(schema.Help["otherSection"], MissionPageModel.KindOf(MissionItemKind.OtherSection, null, schema).Help);
        Assert.Equal("Spawn wave", MissionPageModel.KindOf(MissionItemKind.PrefabInstance, "spawnWave|t1", schema).Help.Title);
        Assert.Equal(Editor.Ui.EditorIcons.ExclamationTriangle, page.Section("problems")!.Glyph);
        var files = page.Section("files")!.Fields.ToDictionary(f => f.Label);
        Assert.IsType<BundleLink>(files["Script"].Link);
        Assert.EndsWith("Click to open the mission.", files["Script"].Help);
        Assert.Null(files["News and rumors"].Link);
        Assert.DoesNotContain("Double-click", files["News and rumors"].Help);
    }

    /// <summary>The OpenLancer section lists the gaps of the report of the data layer.</summary>
    [Fact]
    public void TheOpenLancerSectionListsTheGaps()
    {
        var (result, analysis) = Run(Full);

        var section = MissionPage(result, analysis).Section("openlancer")!;

        Assert.Equal(MissionSummary.OpenLancer(analysis.Index).Gaps.Select(g => (g.Name, g.Text)),
            section.Fields.Select(f => (f.Label, f.Value)));
    }

    [Fact]
    public void TheOpenLancerSectionHidesForAModWithoutOpenLancer()
    {
        var (result, analysis) = Run(Full);

        var page = MissionPage(result, analysis, hidesOpenLancer: true);

        Assert.Null(page.Section("openlancer"));
    }

    [Fact]
    public void TheProblemsFollowTheToggle()
    {
        var (result, analysis) = Run(Story + "\n[Trigger]\nnickname = t_x\nCnd_True = no_params\n");

        var hidden = MissionPage(result, analysis).Section("problems")!;
        var shown = MissionPage(result, analysis, showBaseGame: true).Section("problems")!;

        Assert.Empty(hidden.Fields);
        Assert.Equal(["1 base-game message is hidden."], hidden.Notes);
        var field = Assert.Single(shown.Fields);
        // The label is the place of the problem in plain words, not the rule id (UI rule 1).
        Assert.Equal(("Trigger t_x", true, DiagnosticSeverity.Warning), (field.Label, field.Muted, field.Severity));
        Assert.IsType<LineLink>(field.Link);
        Assert.Empty(shown.Notes);
    }

    [Fact]
    public void TheTriggerPageHasItsFieldsInTheTriggerSectionAndNotInAdvanced()
    {
        var (_, analysis) = Run(Full);
        var trigger = analysis.Index.Trigger("t_more")!;

        var page = MissionPageModel.For(new PageContext(Run(Full).Result, analysis, false, false),
            new MissionRef(Script, MissionItemKind.Trigger, trigger.Section.Ref));

        Assert.Equal("Trigger", page.Kind);
        Assert.Equal("t_more", page.Title);
        var section = page.Section("trigger")!;
        Assert.Equal("Trigger", section.Title);
        Assert.False(section.Advanced);
        Assert.Equal(["Starts with the mission", "Repeats"], section.Fields.Select(f => f.Label));
        // The schema marks both fields as hard, so their labels get the help glyph.
        Assert.Equal([true, true], section.Fields.Select(f => f.Hard));
        Assert.Equal(["No", "Yes"], section.Fields.Select(f => f.Value));
        // The Advanced section holds only the compact list of the lines, not the fields that decide when the trigger
        // runs.
        Assert.DoesNotContain(page.Section("advanced")!.Fields, f => f.Label is "Starts with the mission" or "Repeats");
        Assert.Equal(trigger.Section.Ref, page.Ini);
    }

    [Fact]
    public void EachItemKindGivesAPage()
    {
        var (_, analysis) = Run(Full);
        var ship = analysis.Document.OfKind(MissionSectionKind.Ship).Single();

        foreach (var kind in Enum.GetValues<MissionItemKind>())
        {
            var page = MissionPageModel.Item(analysis, new MissionRef(Script, kind, ship.Ref), false);
            Assert.False(string.IsNullOrEmpty(page.Kind), kind.ToString());
            Assert.NotNull(page.Section("problems"));
        }
        Assert.Equal("Mission ship", MissionPageModel.Item(analysis, new MissionRef(Script, MissionItemKind.Ship, ship.Ref),
            false).Kind);
    }

    [Fact]
    public void AMissingCommLineIsAnError()
    {
        var (result, analysis) = Run(Full + "\n[Trigger]\nnickname = t_comm\nCnd_True = no_params\n" +
                                     "Act_SendComm = s1, Player, comm_known\nAct_SendComm = s1, Player, comm_gone\n");
        IReadOnlyList<MissionCommLine> CommLines(MissionIndex index) =>
        [
            new("comm_known", CommLineState.Audio, Audio("comm_known", LineAudioState.Ok), null),
            new("comm_gone", CommLineState.Missing, null, null),
        ];

        var voice = MissionPage(result, analysis, commLines: CommLines).Section("voice")!;
        var unknown = MissionPage(result, analysis).Section("voice")!;
        var empty = MissionPage(Run(Full).Result, Run(Full).Analysis).Section("voice")!;

        Assert.Equal(["comm_known", "comm_gone"], voice.Fields.Select(f => f.Label));
        Assert.Equal(MissionFiles.Display(VoicesFile), voice.Fields[0].Value);
        Assert.Null(voice.Fields[0].Severity);
        Assert.Equal(("Missing", DiagnosticSeverity.Error), (voice.Fields[1].Value, voice.Fields[1].Severity));
        Assert.Null(voice.Fields[1].Audio);
        // Without the voices of W, each comm line of the script is missing.
        Assert.Equal(["Missing", "Missing"], unknown.Fields.Select(f => f.Value));
        Assert.Equal(["The script names no comm line."], empty.Notes);
    }

    /// <summary>The rows of the section "Voice lines" (section F.1 of the dialogue design): each row has the audio part
    /// with the Play button, the length and the transcript. A silent line shows "No audio" or "Cannot play" as a
    /// warning. A line that is not in the voice of its speaker shows that state as an error, with the reason.</summary>
    [Fact]
    public void TheVoiceLinesRowsGiveTheAudioPartWithItsState()
    {
        var (result, analysis) = Run(Full);
        const string reason = "s1 talks with the voice ol_voice, and that voice has no comm line comm_c.";
        IReadOnlyList<MissionCommLine> CommLines(MissionIndex index) =>
        [
            new("comm_a", CommLineState.Audio, Audio("comm_a", LineAudioState.Ok, "Hold the lane."), null),
            new("comm_b", CommLineState.NoAudio, Audio("comm_b", LineAudioState.Missing), "No audio here."),
            new("comm_c", CommLineState.NotInVoice, Audio("comm_c", LineAudioState.Ok), reason),
            new("comm_d", CommLineState.Audio, Audio("comm_d", LineAudioState.Unsaved), null),
            new("comm_e", CommLineState.NoAudio, Audio("comm_e", LineAudioState.Unreadable), "Cannot play here."),
        ];

        var fields = MissionPage(result, analysis, commLines: CommLines).Section("voice")!.Fields;

        var audio = fields.Select(f => f.Audio!).ToList();
        Assert.Equal(["comm_a", "comm_b", "comm_c", "comm_d", "comm_e"], audio.Select(a => a.Line.Line));
        Assert.Equal("Hold the lane.", audio[0].Line.Transcript);
        Assert.Equal((null, null, null), (audio[0].State, audio[0].StateTip, audio[0].Severity));
        Assert.Equal(("No audio", "No audio here.", DiagnosticSeverity.Warning),
            (audio[1].State, audio[1].StateTip, audio[1].Severity));
        Assert.Equal((PageAudio.NotInVoice, reason, DiagnosticSeverity.Error),
            (audio[2].State, audio[2].StateTip, audio[2].Severity));
        Assert.Equal(("Unsaved", (DiagnosticSeverity?)null), (audio[3].State, audio[3].Severity));
        Assert.Equal(AudioTexts.StateTip(LineAudioState.Unsaved), audio[3].StateTip);
        Assert.Equal(("Cannot play", DiagnosticSeverity.Warning), (audio[4].State, audio[4].Severity));
        Assert.Equal($"The comm line comm_a of the voice ol_voice, in {MissionFiles.Display(VoicesFile)}.",
            fields[0].Help);
        Assert.All(fields, f => Assert.Null(f.Severity));
        Assert.Empty(SteLint.Problems(PageAudio.NotInVoice));
    }

    /// <summary>The edit of the comm line value of a line holds the line. So the comm line picker finds the voice of the
    /// speaker of the line and shows its comm lines first.</summary>
    [Fact]
    public void TheCommLineFieldOfALineKnowsItsLineForThePicker()
    {
        var (result, analysis) = Run(Full + "\n[Trigger]\nnickname = t_comm\nCnd_True = no_params\n" +
                                     "Act_SendComm = s1, Player, comm_a\n");
        var trigger = analysis.Index.Trigger("t_comm")!;

        var page = MissionPageModel.For(new PageContext(result, analysis, false, false) { ReadOnlyOf = _ => null },
            new MissionRef(Script, MissionItemKind.Trigger, trigger.Section.Ref));

        var edit = page.Sections.SelectMany(s => s.Fields).Select(f => f.Edit)
            .Single(e => e?.List == CommLinePicker.List)!;
        Assert.Equal("comm_a", edit.Value);
        Assert.Equal("Act_SendComm", edit.Line!.Key);
        Assert.Same(trigger.Actions.Single(), edit.Line);
    }

    /// <summary>A row of a trigger card shows the start of the transcript of its comm line, at most 60 characters,
    /// and the length after the line name. The tooltip shows all of the transcript, the length and the state of a
    /// silent line.</summary>
    [Fact]
    public void ATriggerCardRowGivesTheTranscriptStartAndTheLength()
    {
        var transcript = new string('a', 70) + "\nThe second line.";

        Assert.Equal("  \"" + new string('a', PageAudio.CardChars) + "...\" 2.35 s", PageAudio.CardText(transcript, 2.351));
        Assert.Equal("  \"Hold the lane.\"", PageAudio.CardText("Hold the lane.", double.NaN));
        Assert.Equal("  1.00 s", PageAudio.CardText(null, 1));
        Assert.Equal("", PageAudio.CardText(" ", double.NaN));

        var line = new MissionCommLine("comm_a", CommLineState.Audio, Audio("comm_a", LineAudioState.Ok, transcript),
            null);
        Assert.Equal([$"Transcript: {transcript}", "Length: 2.35 s"], PageAudio.CardTip(line, 2.351));
        var silent = new MissionCommLine("comm_b", CommLineState.NotInVoice, Audio("comm_b", LineAudioState.Ok),
            "Not in the voice.");
        Assert.Equal([$"{PageAudio.NotInVoice}. Not in the voice."], PageAudio.CardTip(silent, double.NaN));
        // A line that the session did not save keeps the plain look. The card does not repeat that state.
        var unsaved = new MissionCommLine("comm_c", CommLineState.Audio, Audio("comm_c", LineAudioState.Unsaved), null);
        Assert.Empty(PageAudio.CardTip(unsaved, double.NaN));
        Assert.Empty(PageAudio.CardTip(new MissionCommLine("comm_d", CommLineState.Missing, null, null), double.NaN));
    }

    /// <summary>The row "Voice lines" of the section "Files" counts the comm lines that the game plays without audio,
    /// only when the page knows the audio.</summary>
    [Fact]
    public void TheFilesRowOfTheVoiceLinesCountsTheLinesWithoutAudio()
    {
        var (result, analysis) = Run(Full + "\n[Trigger]\nnickname = t_comm\nCnd_True = no_params\n" +
                                     "Act_SendComm = s1, Player, comm_a\nAct_SendComm = s1, Player, comm_b\n" +
                                     "Act_SendComm = s1, Player, comm_c\n");
        IReadOnlyList<MissionCommLine> CommLines(MissionIndex index) =>
        [
            new("comm_a", CommLineState.Audio, Audio("comm_a", LineAudioState.Ok), null),
            new("comm_b", CommLineState.NoAudio, Audio("comm_b", LineAudioState.Missing), "No audio here."),
            new("comm_c", CommLineState.NotInVoice, Audio("comm_c", LineAudioState.Ok), "Not in the voice."),
        ];

        var known = MissionPage(result, analysis, commLines: CommLines).Section("files")!.Fields
            .Single(f => f.Label == "Voice lines");
        var unknown = MissionPage(result, analysis).Section("files")!.Fields.Single(f => f.Label == "Voice lines");

        Assert.Equal("3 comm lines, 0 missing, 2 without audio", known.Value);
        Assert.Equal("3 comm lines, 0 missing", unknown.Value);
    }
}
