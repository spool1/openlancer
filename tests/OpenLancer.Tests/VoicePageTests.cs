using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LibreLancer;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor;
using OpenLancer.Editor.Inspector;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice page of the Inspector (section F.1 of the dialogue design): the view of a voice from W (see
/// <see cref="VoiceViews"/>), its completeness panel with the go-to targets and the fix, the line rows, a read-only voice
/// of the base game, and the hand edits of the page: "Import audio...", the name and the face. The audio is PCM WAV that
/// the tests make. The data is invented.
/// </summary>
public sealed class VoicePageTests
{
    // The audio import and the decoder of the engine use a native library in the folder of the platform.
    static VoicePageTests() => AppHandler.ConsoleInit(silent: true);

    private static readonly string VoicesFile = ContentPaths.VoicesFile("act");

    /// <summary>The <c>[Voice]</c> of the base voice.</summary>
    internal static readonly SectionRef PilotVoice = new(ListWorkspace.VoicesPath, new SectionIdentity("Voice", "pilot_f"));

    /// <summary>
    /// The workspace of <see cref="FreelancerIniDataTests.Workspace"/> with a base voice <c>pilot_f</c> whose face has other
    /// animations and whose line has no audio, a voice of the lower mod, and the new player with the base voice.
    /// </summary>
    internal static TestWorkspace Workspace(Dictionary<string, string>? activeFiles = null)
    {
        var ws = FreelancerIniDataTests.Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\lower\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\lower\AUDIO\voices.ini"] = "[Voice]\nnickname = low_voice\n[Sound]\nmsg = low_line\n",
        }, activeFiles);
        ws.WriteBase(ListWorkspace.VoicesPath, """
            [Voice]
            nickname = pilot_f
            script = SC_OL_HEAD_TEST
            script = SC_OL_BODY_TEST
            [Sound]
            msg = pilot_line
            """);
        return ws;
    }

    /// <summary>Half a second of a tone, as a file that the user picks.</summary>
    internal static string ToneFile(TestWorkspace ws, string name = "vane_01.wav")
    {
        var folder = Path.Combine(ws.Root, "picked");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, AudioImportTests.Wav(44100, 2, 0.5, AudioImportTests.Sine(0.5)));
        return path;
    }

    private static void Run(EditSession session, EditPlan? plan)
    {
        Assert.NotNull(plan);
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>A new voice of the active mod and its <c>[Voice]</c>.</summary>
    internal static SectionRef NewVoice(EditSession session, string nickname = "act_vane")
    {
        Run(session, VoiceCommands.CreateVoice(session, nickname));
        return new SectionRef(VoicesFile, new SectionIdentity("Voice", nickname));
    }

    private static VoicePageView Page(EditSession session, SectionRef section) =>
        Assert.IsType<VoicePageView>(VoiceViews.Page(session, section));

    private static CompletenessStep Step(VoicePageView view, string name) =>
        view.Completeness.Steps.Single(s => s.Name == name);

    [Fact]
    public void ANewVoiceMissesItsBankAndItsLinesAndBothStepsHaveTheImportFix()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewVoice(session);

        var view = Page(session, section);

        Assert.Equal(("act_vane", VoicesFile, ValueOrigin.ActiveMod), (view.Nickname, view.File, view.Origin));
        Assert.True(view.CanEdit);
        Assert.Null(view.LockReason);
        Assert.Equal("Male", view.Face.Label);
        Assert.Equal(VoicePlans.MaleScripts, view.Scripts);
        Assert.Empty(view.Lines);
        Assert.Equal(VoiceViews.CompletenessTitle, view.Completeness.Title);
        Assert.Equal("1 of 3 steps complete", view.Completeness.Summary);
        Assert.Equal(CompletenessState.Done, Step(view, VoiceViews.SectionStep).State);
        var bank = Step(view, VoiceViews.BankStep);
        Assert.Equal((CompletenessState.Missing, VoiceViews.ImportFix), (bank.State, bank.Fix));
        Assert.Contains(@"DATA\AUDIO\act_vane.utf", bank.Reason);
        var lines = Step(view, VoiceViews.LinesStep);
        Assert.Equal((CompletenessState.Missing, VoiceViews.ImportFix), (lines.State, lines.Fix));
        Assert.False(view.Completeness.HasError);
        foreach (var step in view.Completeness.Steps)
        {
            Assert.Empty(SteLint.Problems(step.Reason));
            Assert.Empty(SteLint.Problems(step.Detail ?? ""));
        }
    }

    /// <summary>"Import audio..." runs the add line plan with the file that the user picks. The voice is then complete,
    /// and the line plays its bytes of W until the save.</summary>
    [Fact]
    public void AnImportedFileBecomesALineThatCompletesTheVoiceAndPlaysFromW()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewVoice(session);

        var plan = VoicePage.ImportPlan(session, "act_vane", ToneFile(ws), out var error);
        Assert.Null(error);
        Assert.Equal("Add comm line act_vane_01", plan!.Label);
        Run(session, plan);

        var view = Page(session, section);
        Assert.True(view.Completeness.Complete);
        var line = Assert.Single(view.Lines);
        Assert.Equal(("act_vane_01", LineAudioState.Unsaved, -6), (line.Name, line.Audio, line.Attenuation));
        Assert.NotNull(line.Wav);
        Assert.Null(line.Transcript);
        Assert.Equal(new SectionRef(VoicesFile, new SectionIdentity("Sound", "act_vane_01")).Path, line.Section.Path);
        Assert.Equal(VoiceBankState.Unsaved, view.BankState);
        var lengths = new[] { double.NaN };
        VoicePage.MeasureLengths(view.Lines, lengths, CancellationToken.None);
        Assert.Equal(0.5, lengths[0], 2);

        Assert.True(session.Save().Saved);
        Assert.Equal(LineAudioState.Ok, Assert.Single(Page(session, section).Lines).Audio);

        session.Undo();
        Assert.Empty(Page(session, section).Lines);
    }

    [Fact]
    public void AnImportOfAFileThatDoesNotReadGivesTheReasonAndNoPlan()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        NewVoice(session);
        var text = Path.Combine(ws.Root, "notes.txt");
        File.WriteAllText(text, "not audio");

        Assert.Null(VoicePage.ImportPlan(session, "act_vane", text, out var wrongType));
        Assert.Contains("notes.txt", wrongType);
        Assert.Null(VoicePage.ImportPlan(session, "act_vane", Path.Combine(ws.Root, "gone.wav"), out var missing));
        Assert.Equal("The audio file gone.wav does not exist. Give the path of an audio file.", missing);
    }

    /// <summary>A line without audio misses the lines step. Its Go to selects the first silent line, and the detail
    /// names the lines.</summary>
    [Fact]
    public void ALineWithoutAudioMissesTheLinesStepAndGoesToTheLine()
    {
        using var ws = Workspace(new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\act\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\act\AUDIO\voices.ini"] =
                "[Voice]\nnickname = act_hand\n[Sound]\nmsg = act_hand_1\n[Sound]\nmsg = act_hand_2\n",
        });
        var session = ws.Session("act");
        var section = new SectionRef(VoicesFile, new SectionIdentity("Voice", "act_hand"));

        var view = Page(session, section);

        Assert.Equal([LineAudioState.Missing, LineAudioState.Missing], view.Lines.Select(l => l.Audio));
        Assert.All(view.Lines, l => Assert.Null(l.Wav));
        var lines = Step(view, VoiceViews.LinesStep);
        Assert.Equal(CompletenessState.Missing, lines.State);
        Assert.Equal(view.Lines[0].Section, lines.GoTo);
        Assert.Equal("2 of 2 comm lines have no audio: act_hand_1, act_hand_2.", lines.Detail);
        Assert.Null(lines.Fix);
        Assert.Equal(CompletenessState.Missing, Step(view, VoiceViews.BankStep).State);
    }

    /// <summary>A voice of the base game is read-only. The reason names only the edits that the plans refuse, because a
    /// patch can still change the fields of the [Voice]. Its missing steps are hidden, because the base game misses them
    /// too. Play still finds its audio state. A missing step of a voice of a lower mod names the mod and has no fix,
    /// because the page cannot import audio for it.</summary>
    [Fact]
    public void AVoiceOfTheBaseGameIsReadOnlyAndHidesItsMissingSteps()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var view = Page(session, PilotVoice);

        Assert.False(view.CanEdit);
        Assert.Equal("The voice pilot_f is a voice of the base game. A mod cannot rename it, remove it or add comm lines " +
                     "to it.", view.LockReason);
        Assert.Equal(VoiceViews.OtherFace, view.Face.Label);
        Assert.Equal(["SC_OL_HEAD_TEST", "SC_OL_BODY_TEST"], view.Scripts);
        Assert.Equal(CompletenessState.Hidden, Step(view, VoiceViews.BankStep).State);
        Assert.Equal(CompletenessState.Hidden, Step(view, VoiceViews.LinesStep).State);
        Assert.True(view.Completeness.Complete);
        Assert.Equal(LineAudioState.Missing, Assert.Single(view.Lines).Audio);

        var lower = Page(session, new SectionRef(@"DATA\MODS\lower\AUDIO\voices.ini",
            new SectionIdentity("Voice", "low_voice")));
        Assert.Equal("The voice low_voice is a voice of the mod lower. A mod cannot rename it, remove it or add comm " +
                     "lines to it.", lower.LockReason);
        Assert.Equal(CompletenessState.Missing, Step(lower, VoiceViews.LinesStep).State);
        var bank = Step(lower, VoiceViews.BankStep);
        Assert.Equal((CompletenessState.Missing, (string?)null), (bank.State, bank.Fix));
        Assert.Equal("The voice has no bank. It is a voice of the mod lower, so the active mod cannot make its bank.",
            bank.Detail);
        Assert.Empty(SteLint.Problems(lower.LockReason!));
        Assert.Empty(SteLint.Problems(bank.Detail!));
    }

    /// <summary>A lower voice without comm lines names its mod in the lines step and has no fix.</summary>
    [Fact]
    public void ALowerVoiceWithoutLinesNamesItsModAndHasNoFix()
    {
        using var ws = FreelancerIniDataTests.Workspace(lowerFiles: new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\lower\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\lower\AUDIO\voices.ini"] = "[Voice]\nnickname = low_quiet\n",
        });
        var session = ws.Session("act");

        var lines = Step(Page(session, new SectionRef(@"DATA\MODS\lower\AUDIO\voices.ini",
            new SectionIdentity("Voice", "low_quiet"))), VoiceViews.LinesStep);

        Assert.Equal((CompletenessState.Missing, (string?)null), (lines.State, lines.Fix));
        Assert.Equal("The voice has no comm lines. It is a voice of the mod lower, so the active mod cannot add lines " +
                     "to it.", lines.Detail);
        Assert.Empty(SteLint.Problems(lines.Detail!));
    }

    /// <summary>A bank that the game cannot read gives the problem and what to do. The step has no Go to, because the
    /// page of the voice shows already, and no fix, because an import does not replace such a bank.</summary>
    [Fact]
    public void AnUnreadableBankTellsWhatToDoAndHasNoGoToAndNoFix()
    {
        using var ws = Workspace(new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\act\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\act\AUDIO\voices.ini"] = "[Voice]\nnickname = act_hand\n[Sound]\nmsg = act_hand_1\n",
            [@"files\DATA\AUDIO\act_hand.utf"] = "not a bank",
        });
        var session = ws.Session("act");

        var view = Page(session, new SectionRef(VoicesFile, new SectionIdentity("Voice", "act_hand")));

        Assert.Equal(VoiceBankState.Unreadable, view.BankState);
        var bank = Step(view, VoiceViews.BankStep);
        Assert.Equal((CompletenessState.Missing, true), (bank.State, bank.IsError));
        Assert.Null(bank.GoTo);
        Assert.Null(bank.Fix);
        Assert.EndsWith(". Correct or delete the bank file of the mod.", bank.Detail);
        Assert.DoesNotContain("..", bank.Detail);
    }

    /// <summary>The face dropdown offers male, female, no face and the face of each voice with other animations. A choice
    /// writes the script lines in one undo step with a plain label.</summary>
    [Fact]
    public void AFaceChoiceWritesItsScriptLinesInOneUndoStep()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var section = NewVoice(session);
        var view = Page(session, section);
        Assert.Equal(["Male", "Female", "No face", "Same as pilot_f"], view.FaceChoices.Select(c => c.Label));

        var female = VoiceCommands.SetFace(session, section, view.FaceChoices[1]);
        Assert.Equal("Set face Female", female.Label);
        Run(session, female);
        Assert.Equal("Female", Page(session, section).Face.Label);
        Assert.Equal(VoicePlans.FemaleScripts, Page(session, section).Scripts);

        Run(session, VoiceCommands.SetFace(session, section, view.FaceChoices[3]));
        view = Page(session, section);
        Assert.Equal(("Same as pilot_f", 2), (view.Face.Label, view.Scripts.Count));
        Assert.Equal("Other", VoiceViews.FaceText(VoiceFace.Other));

        Run(session, VoiceCommands.SetFace(session, section, view.FaceChoices[2]));
        view = Page(session, section);
        Assert.Equal("No face", view.Face.Label);
        Assert.Empty(view.Scripts);

        session.Undo();
        session.Undo();
        session.Undo();
        Assert.Equal("Male", Page(session, section).Face.Label);
    }

    /// <summary>The Name row renames through the rename plan. The page then selects the <c>[Voice]</c> with the new
    /// name.</summary>
    [Fact]
    public void ANewNameRenamesTheVoiceAndGivesItsNewSection()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        NewVoice(session);

        var plan = VoiceCommands.RenameVoice(session, "act_vane", "act_cole");
        Run(session, plan);

        var renamed = Assert.IsType<SectionRef>(plan.SelectAfter);
        Assert.Equal("act_cole", renamed.Id.Key);
        Assert.Equal("act_cole", Page(session, renamed).Nickname);
        Assert.Null(VoiceViews.Page(session, new SectionRef(VoicesFile, new SectionIdentity("Voice", "act_vane"))));
        Assert.False(VoiceCommands.RenameVoice(session, "pilot_f", "act_pilot").CanRun);
    }

    /// <summary>An extend section and a repeated voice have no voice page. Each gets a note, and an extend section links
    /// to its voice.</summary>
    [Fact]
    public void AnExtendSectionAndARepeatedVoiceHaveANoteInsteadOfThePage()
    {
        using var ws = Workspace(new()
        {
            [@"patches\EXE\freelancer.ini"] = "[Data]\nol.append = true\nvoices = MODS\\act\\AUDIO\\voices.ini\n",
            [@"files\DATA\MODS\act\AUDIO\voices.ini"] =
                "[Voice]\nextend = pilot_f\n[Sound]\nmsg = act_more\n[Voice]\nnickname = PILOT_F\n",
        });
        var session = ws.Session("act");
        var extend = new SectionRef(VoicesFile, new SectionIdentity("Voice", null));
        var repeated = new SectionRef(VoicesFile, new SectionIdentity("Voice", "PILOT_F"));

        Assert.True(VoicePage.Shows(session, extend));
        Assert.Null(VoiceViews.Page(session, extend));
        Assert.Equal("This section adds comm lines to the voice pilot_f. The page of the voice shows them.",
            VoiceViews.NoPageReason(session, extend, out var voice));
        Assert.Equal(PilotVoice, voice);
        Assert.Equal("An earlier [Voice] has the nickname PILOT_F. The game keeps only the first voice of a name and " +
                     "drops the lines of this section.", VoiceViews.NoPageReason(session, repeated, out var none));
        Assert.Null(none);
        Assert.Null(VoiceViews.NoPageReason(session, PilotVoice, out _));
        Assert.Equal(["pilot_line", "act_more"], Page(session, PilotVoice).Lines.Select(l => l.Name));
        Assert.False(VoicePage.Shows(session, new SectionRef(VoicesFile, new SectionIdentity("Sound", "act_more"))));
    }

    /// <summary>Used by lists the INI lines that name the voice, for example the voice of an object of a system, and
    /// the mission lines.</summary>
    [Fact]
    public void UsedByListsTheLinesThatNameTheVoice()
    {
        using var ws = Workspace();
        var session = ws.Session("act");

        var view = Page(session, PilotVoice);

        var use = Assert.Single(view.IniUsers);
        Assert.Equal(("voice", "Object", ListWorkspace.Li01Path), (use.Key, use.Section.Id.Type, use.Section.Path));
        Assert.Empty(view.MissionUsers);
        Assert.Empty(Page(session, NewVoice(session)).IniUsers);
    }

    [Theory]
    [InlineData(nameof(LineAudioState.Ok), "Audio")]
    [InlineData(nameof(LineAudioState.Unsaved), "Unsaved")]
    [InlineData(nameof(LineAudioState.LooseFile), "Loose file")]
    [InlineData(nameof(LineAudioState.Missing), "No audio")]
    [InlineData(nameof(LineAudioState.Unreadable), "Cannot play")]
    public void EachAudioStateHasAPlainWordAndATooltip(string state, string text)
    {
        var audio = Enum.Parse<LineAudioState>(state);
        Assert.Equal(text, AudioTexts.StateText(audio));
        Assert.Empty(SteLint.Problems(AudioTexts.StateTip(audio)));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData("Dock now.", "Dock now.")]
    [InlineData("Dock now.\nThen wait.", "Dock now....")]
    [InlineData("This text has more than forty characters in its first line.", "This text has more than forty characters...")]
    public void ALineRowShowsTheStartOfItsTranscript(string? transcript, string start) =>
        Assert.Equal(start, AudioTexts.TranscriptStart(transcript));

    [Theory]
    [InlineData(double.NaN, "")]
    [InlineData(-1, "?")]
    [InlineData(2.345, "2.35 s")]
    public void ALineRowShowsTheLengthOfItsAudio(double seconds, string text) =>
        Assert.Equal(text, AudioTexts.LengthText(seconds));

    [Fact]
    public void TheHelpTextsAndTooltipsOfThePageAreSimpleEnglish()
    {
        foreach (var help in new[] { VoicePage.CompletenessHelp, VoicePage.VoiceHelp, VoicePage.LinesHelp })
        {
            Assert.Empty(SteLint.Problems(help.WhatItIs));
            Assert.Empty(SteLint.Problems(help.WhatItWrites));
        }

        foreach (var text in new[]
                 {
                     VoicePage.NameTip, VoicePage.LockedNameTip, VoicePage.FaceTip, VoicePage.FileTip,
                     VoicePage.ImportTip,
                 }.Concat(Enum.GetValues<LinePlaySource>().Select(s => AudioPageParts.PlayTip(s, "line"))))
        {
            Assert.Empty(SteLint.Problems(text));
        }
    }
}
