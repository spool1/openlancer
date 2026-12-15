using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;
using OpenLancer.Editor.Missions;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.LinkCheckData;
using Keys = OpenLancer.Data.Missions.MissionLinkFields.Keys;

namespace OpenLancer.Tests;

/// <summary>
/// The Mission link page: the fields of a link for each start, the command of each change with all fields, one Undo step
/// for each change, the read-only reasons, the rows of "Missions done first" and the problems at their fields.
/// </summary>
public sealed class MissionLinkPageModelTests
{
    private const string SlotScript = @"DATA\MISSIONS\M01A\m01a.ini";

    [Fact]
    public void ALaunchLinkShowsItsValuesAndHidesTheOfferFields()
    {
        using var ws = Workspace(Link("delay = 2", "worth_min = 1000", "after = low_rescue"));
        var session = ws.Session("act");

        var page = Page(session, Good);

        Assert.True(page.Linked);
        Assert.Null(page.ReadOnly);
        Assert.Equal("act_good", page.Nickname);
        Assert.Equal(@"MISSIONS\ACT\good.ini", page.ScriptText, ignoreCase: true);
        Assert.Equal(("After Mission 3", "After the story", "At a launch from a base", "Planet Manhattan (li01_01_base)"),
            (page.FirstWindowText, page.LastWindowText, page.StartText, page.BaseText));
        Assert.Equal(("2", "1000"), (page.DelayText, MissionLinkPageModel.NumberText(page.Values.WorthMin)));
        Assert.True(page.ShowsDelay);
        Assert.False(page.ShowsOffer);
        var row = Assert.Single(page.AfterRows);
        Assert.Equal(("low_rescue", false), (row.Nickname, row.Missing));
        Assert.Equal(Rescue, row.Script, ignoreCase: true);
        Assert.DoesNotContain(page.Problems, p => p.Key != Keys.Script);
        Assert.Equal("[OLMission]", page.Raw!.Lines[0]);
        Assert.Contains("after = low_rescue", page.Raw.Lines);
        Assert.Empty(page.RawMarks);
    }

    [Fact]
    public void AJobBoardLinkShowsTheOfferFieldsWithThePlainTextsAndAChangeKeepsThem()
    {
        using var ws = Workspace(GoodLink);
        var session = ws.Session("act");
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetMissionLink(new ScriptRef(Unlinked))
        {
            FirstWindow = "after_m03", Start = "jobboard", Base = "li01_01_base", OfferTitle = "Escort the convoy",
            OfferText = "A convoy needs an escort.", OfferBriefing = "Meet the convoy.\nTake it to the station.",
            OfferIcon = 2, OfferReward = 8000,
        }).Status);
        var texts = Texts(session);

        var page = Page(session, Unlinked);

        Assert.Equal(("Escort the convoy", "A convoy needs an escort.", "Meet the convoy.\nTake it to the station."),
            (page.Values.OfferTitle, page.Values.OfferText, page.Values.OfferBriefing));
        Assert.Equal(("2: Destroy an installation", 8000u), (page.IconText, page.Values.OfferReward));
        Assert.True(page.ShowsOffer);
        Assert.False(page.ShowsDelay);

        var batch = page.Set(Keys.WorthMin, v => v with { WorthMin = 500 })!;
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(batch).Status);

        Assert.Contains("worth_min = 500", Page(session, Unlinked).Raw!.Lines);
        Assert.Equal(texts, Texts(session));
    }

    [Fact]
    public void EachChangeIsOneCommandWithAllFieldsAndOneUndoStep()
    {
        using var ws = Workspace(Link("delay = 2", "after = low_rescue"));
        var session = ws.Session("act");
        var before = ListText(session);

        var batch = Page(session, Good).Set(Keys.FirstWindow, v => v with { FirstWindow = "after_m04" })!;

        var command = Assert.IsType<SetMissionLink>(Assert.Single(batch.Commands));
        Assert.Equal(("after_m04", "launch", "li01_01_base", 2.0), (command.FirstWindow, command.Start, command.Base,
            command.Delay!.Value));
        Assert.Equal(Rescue, Assert.Single(command.After).Path, ignoreCase: true);
        Assert.Equal("Set First window of the link", batch.Label);
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(batch).Status);
        Assert.Equal("After Mission 4", Page(session, Good).FirstWindowText);

        session.Undo();

        Assert.Equal(before, ListText(session));
    }

    [Fact]
    public void AStartOnTheJobBoardKeepsItsValuesUntilTheOfferFieldsHaveValuesAndThenWritesOneChange()
    {
        using var ws = Workspace(Link("delay = 2"));
        var session = ws.Session("act");
        var before = ListText(session);
        LinkRefusal? refusal = null;

        // The start on the job board has no delay. The offer fields then show, and the set waits for their values.
        var page = Page(session, Good);
        var batch = page.Set(Keys.Start, v => v with { Start = "jobboard" })!;
        Assert.Null(((SetMissionLink)batch.Commands[0]).Delay);
        Run(batch);
        Assert.NotNull(refusal);
        page = Page(session, Good, refusal);
        Assert.True(page.ShowsOffer);
        Assert.False(page.ShowsDelay);
        Assert.Equal("jobboard", page.Values.Start);
        Assert.Contains(page.ProblemsOf(refusal!.Key), p => p.Message == refusal.Message);
        Assert.Equal(before, ListText(session));

        foreach (var change in new (string Key, System.Func<SetMissionLink, SetMissionLink> Change)[]
                 {
                     (Keys.OfferTitle, v => v with { OfferTitle = "Escort" }),
                     (Keys.OfferText, v => v with { OfferText = "A convoy needs an escort." }),
                     (Keys.OfferBriefing, v => v with { OfferBriefing = "Meet the convoy." }),
                 })
        {
            Run(Page(session, Good, refusal).Set(change.Key, change.Change)!);
            Assert.NotNull(refusal);
        }
        Run(Page(session, Good, refusal).Set(Keys.OfferIcon, v => v with { OfferIcon = 1 })!);

        Assert.Null(refusal);
        page = Page(session, Good);
        Assert.Equal(("jobboard", "Escort", "1: Destroy ships"), (page.Values.Start, page.Values.OfferTitle, page.IconText));
        session.Undo();
        Assert.Equal(before, ListText(session));

        void Run(MissionBatch change) =>
            refusal = LinkRefusal.After(Good, change, session.Missions.Apply(change));
    }

    [Fact]
    public void AScriptWithoutALinkGetsItsLinkWhenTheFirstWindowTheStartAndTheBaseHaveValues()
    {
        using var ws = Workspace(GoodLink);
        var session = ws.Session("act");

        var page = Page(session, Unlinked);
        Assert.False(page.Linked);
        Assert.Null(page.Raw);
        Assert.Null(page.Remove());
        Assert.Equal((MissionLinkPageModel.NotSet, MissionLinkPageModel.NotSet), (page.FirstWindowText, page.StartText));

        var refusal = Run(page.Set(Keys.FirstWindow, v => v with { FirstWindow = "after_m02" })!);
        Assert.NotNull(refusal);
        refusal = Run(Page(session, Unlinked, refusal).Set(Keys.Start, v => v with { Start = "launch" })!);
        Assert.NotNull(refusal);
        Assert.Equal(Keys.Base, refusal!.Key);
        refusal = Run(Page(session, Unlinked, refusal).Set(Keys.Base, v => v with { Base = "li01_01_base" })!);

        Assert.Null(refusal);
        page = Page(session, Unlinked);
        Assert.Equal(("act_test", "After Mission 2", "At a launch from a base"),
            (page.Nickname, page.FirstWindowText, page.StartText));

        LinkRefusal? Run(MissionBatch batch) => LinkRefusal.After(Unlinked, batch, session.Missions.Apply(batch));
    }

    [Fact]
    public void RemoveLinkIsOneUndoStep()
    {
        using var ws = Workspace(GoodLink + PlainLink());
        var session = ws.Session("act");
        var before = ListText(session);

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(Page(session, Good).Remove()!).Status);

        Assert.False(Page(session, Good).Linked);
        Assert.True(Page(session, Plain).Linked);
        session.Undo();
        Assert.Equal(before, ListText(session));
    }

    [Fact]
    public void ThePageIsReadOnlyWithTheReasonForASlotScriptAScriptOfAnotherModAndALinkOfALowerMod()
    {
        using var ws = Workspace(GoodLink, LowList + Section("low_test", @"missions\act\test.ini"));
        var session = ws.Session("act");

        var slot = Page(session, SlotScript);
        var other = Page(session, Rescue);
        var lower = Page(session, Unlinked);

        Assert.Contains("story slot", slot.ReadOnly);
        Assert.Contains("not a whole file of the active mod", other.ReadOnly);
        Assert.Contains("mission list of the mod 'low'", lower.ReadOnly);
        Assert.True(lower.Linked);
        Assert.Equal(("low", "low_test"), (lower.List!.Mod, lower.Nickname));
        foreach (var page in new[] { slot, other, lower })
        {
            Assert.Null(page.Set(Keys.Base, v => v with { Base = "li01_01_base" }));
            Assert.Null(page.Remove());
            Assert.Null(page.RemoveAfter(0));
        }
        Assert.Null(Page(session, Good).ReadOnly);
    }

    [Fact]
    public void AddAndRemoveARowOfMissionsDoneFirst()
    {
        using var ws = Workspace(GoodLink + PlainLink());
        var session = ws.Session("act");
        var before = ListText(session);

        var page = Page(session, Good);
        // The picker has the other new missions with a link: not the script itself and not a story slot.
        Assert.Equal(["act_plain", "low_rescue"], page.AfterChoices.Select(c => c.Nickname).Order());
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(page.AddAfter(Plain)!).Status);

        page = Page(session, Good);
        Assert.Equal(["act_plain"], page.AfterRows.Select(r => r.Nickname));
        Assert.Equal(["low_rescue"], page.AfterChoices.Select(c => c.Nickname));
        Assert.Contains("after = act_plain", page.Raw!.Lines);
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(page.ChangeAfter(0, Rescue)!).Status);
        Assert.Equal(["low_rescue"], Page(session, Good).AfterRows.Select(r => r.Nickname));

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(Page(session, Good).RemoveAfter(0)!).Status);

        // The command writes the script path in the letter case of the data folder.
        Assert.Empty(Page(session, Good).AfterRows);
        Assert.Equal(before, ListText(session), ignoreCase: true);
    }

    /// <summary>
    /// A "Missing" row of "Missions done first" does not block the other fields, as Unity keeps a missing reference in
    /// a list (issue #112). A change of another field keeps its line at its place among the lines of after, also in
    /// strict mode, and the row still shows "Missing". One Undo gives the old state back. A change of another row keeps
    /// it too, and the remove of the row takes only its line.
    /// </summary>
    [Fact]
    public void AMissingRowStaysAtItsPlaceInAChangeOfAnotherFieldAndItsRemoveTakesOnlyItsLine()
    {
        using var ws = Workspace(
            Link("after = low_rescue", "after = act_gone", "after = act_plain", "worth_min = 100") + PlainLink() +
            Section("act_open", @"missions\act\open.ini"));
        var session = ws.Session("act");
        var before = ListText(session);
        var page = Page(session, Good);
        (string?, bool)[] rows = [("low_rescue", false), ("act_gone", true), ("act_plain", false)];

        Assert.Equal(rows, page.AfterRows.Select(r => (r.Nickname, r.Missing)));
        Assert.Contains(page.ProblemsOf(Keys.After), p => p.Rule == "L04");
        var set = page.Set(Keys.WorthMin, v => v with { WorthMin = 200 })!;
        Assert.Equal([new KeptAfterLine("act_gone", 1)], ((SetMissionLink)Assert.Single(set.Commands)).KeepMissing);
        var strict = set with { Options = MissionEditOptions.Strict };
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(strict).Status);

        page = Page(session, Good);
        Assert.Equal(rows, page.AfterRows.Select(r => (r.Nickname, r.Missing)));
        Assert.Equal("Missing: act_gone", page.AfterRows[1].Text);
        Assert.Equal(["after = low_rescue", "after = act_gone", "after = act_plain"],
            page.Raw!.Lines.Where(l => l.StartsWith("after")));
        Assert.Contains("worth_min = 200", page.Raw.Lines);
        session.Undo();
        Assert.Equal(before, ListText(session));
        Assert.Equal(rows, Page(session, Good).AfterRows.Select(r => (r.Nickname, r.Missing)));

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(Page(session, Good).ChangeAfter(2, NoSuccess)!).Status);
        Assert.Equal(["after = low_rescue", "after = act_gone", "after = act_open"],
            Page(session, Good).Raw!.Lines.Where(l => l.StartsWith("after")));
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(Page(session, Good).RemoveAfter(1)!).Status);
        page = Page(session, Good);
        Assert.Equal([("low_rescue", false), ("act_open", false)], page.AfterRows.Select(r => (r.Nickname, r.Missing)));
        Assert.DoesNotContain(page.ProblemsOf(Keys.After), p => p.Rule == "L04");
    }

    /// <summary>The picker of a "Missing" row puts a mission with a link in its place, as a new reference in a Missing
    /// slot of Unity does.</summary>
    [Fact]
    public void AChoiceInAMissingRowPutsTheMissionInItsPlace()
    {
        using var ws = Workspace(Link("after = act_gone", "after = act_plain") + PlainLink() +
                                 Section("act_open", @"missions\act\open.ini"));
        var session = ws.Session("act");

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(Page(session, Good).ChangeAfter(0, NoSuccess)!).Status);

        var page = Page(session, Good);
        Assert.Equal([("act_open", false), ("act_plain", false)], page.AfterRows.Select(r => (r.Nickname, r.Missing)));
        Assert.DoesNotContain(page.ProblemsOf(Keys.After), p => p.Rule == "L04");
    }

    /// <summary>
    /// A remove of a link that another link waits for leaves a "Missing" row on the Mission link page of the other link
    /// (issue #112). The Mission page of that script shows the error L04 with the fix "Remove the line". The fix is one
    /// Undo step. One Undo of the remove makes the row whole again.
    /// </summary>
    [Fact]
    public void ARemovedLinkShowsAMissingRowAndTheMissionPageGivesTheFix()
    {
        using var ws = Workspace(Link("after = act_plain") + PlainLink());
        var session = ws.Session("act");
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new RemoveMissionLink(new ScriptRef(Plain))).Status);

        var row = Assert.Single(Page(session, Good).AfterRows);
        Assert.Equal(("act_plain", true, "Missing: act_plain"), (row.Nickname, row.Missing, row.Text));
        var result = MissionRun.Execute(session.Missions.RunInputs());
        var problem = result.LinkProblemsOf(Good).Single(p => p.Rule == "L04");
        var field = MissionPageModel.Mission(new PageContext(result, result.Of(Good)!, false, false) { ActiveMod = "act" })
            .Section("problems")!.Fields.Single(f => f.Value == problem.Message);
        var action = Assert.Single(field.Actions);
        Assert.Equal("Remove the line", action.Label);
        Assert.Equal(new ApplyFix(new ScriptRef(Good), problem.Subject!, "remove"), Assert.Single(action.Batch!.Commands));
        // A view without the active mod gives no fix, because the fix changes the list of the active mod.
        Assert.Empty(MissionPageModel.Mission(new PageContext(result, result.Of(Good)!, false, false))
            .Section("problems")!.Fields.Single(f => f.Value == problem.Message).Actions);

        Assert.Equal(EditStatus.Applied, session.Missions.Apply(action.Batch).Status);
        Assert.Empty(Page(session, Good).AfterRows);
        session.Undo();
        Assert.True(Assert.Single(Page(session, Good).AfterRows).Missing);
        session.Undo();
        row = Assert.Single(Page(session, Good).AfterRows);
        Assert.Equal(("act_plain", false), (row.Nickname, row.Missing));
        Assert.Equal(Plain, row.Script, ignoreCase: true);
    }

    [Fact]
    public void TheProblemsShowAtTheirFieldsAndInTheRawIni()
    {
        using var ws = Workspace(Link("base = li99_99_base", "delay = 70", "worth_min = 900000") + PlainLink());
        var session = ws.Session("act");

        var page = Page(session, Good);

        Assert.Equal("L02", Assert.Single(page.ProblemsOf(Keys.Base)).Rule);
        Assert.Equal(DiagnosticSeverity.Error, page.ProblemsOf(Keys.Base)[0].Severity);
        Assert.Equal("L08", Assert.Single(page.ProblemsOf(Keys.WorthMin)).Rule);
        Assert.Contains("60", Assert.Single(page.ProblemsOf(Keys.Delay)).Message);
        // The marks of the raw INI: the line of the base, of the delay and of the worth. Line 0 is the header.
        Assert.Equal([5, 6, 7], page.RawMarks.Select(m => m.Line));
        Assert.Equal(DiagnosticSeverity.Error, page.RawMarks[0].Severity);
        // The script rules of a linked script show at the field "Script".
        Assert.Contains(Page(session, Plain).ProblemsOf(Keys.Script), p => p.Rule == "L09");

        // A change writes all fields, so the command refuses the delay outside its range. The reason shows at the field
        // of the delay, and the fields keep the values of the change.
        var batch = page.Set(Keys.FirstWindow, v => v with { FirstWindow = "after_m04" })!;
        var refusal = LinkRefusal.After(Good, batch, session.Missions.Apply(batch));

        Assert.Equal(Keys.Delay, refusal!.Key);
        page = Page(session, Good, refusal);
        Assert.Equal("After Mission 4", page.FirstWindowText);
        Assert.Equal(refusal.Message, Assert.Single(page.ProblemsOf(Keys.Delay)).Message);
        Assert.Empty(page.ProblemsOf(Keys.Base));
    }

    [Fact]
    public void ARefusedChangeGoesAfterAnUndoOrAChangeFromOutsideThePage()
    {
        using var ws = Workspace(Link("delay = 2"));
        var session = ws.Session("act");
        Assert.Equal(EditStatus.Applied,
            session.Missions.Apply(Page(session, Good).Set(Keys.WorthMin, v => v with { WorthMin = 1000 })!).Status);
        var refusal = RefuseJobBoard();
        Assert.Equal(("jobboard", 1000u), (Page(session, Good, refusal).Values.Start, Page(session, Good, refusal).Values.WorthMin));

        // The Undo takes back the worth. The page then shows the link, and the next change does not write the worth again.
        session.Undo();

        var page = Page(session, Good, refusal);
        Assert.Null(page.Refusal);
        Assert.Equal(("launch", (uint?)null), (page.Values.Start, page.Values.WorthMin));
        Assert.Empty(page.ProblemsOf(refusal.Key));
        Assert.Null(((SetMissionLink)page.Set(Keys.FirstWindow, v => v with { FirstWindow = "after_m04" })!.Commands[0]).WorthMin);

        // A change from outside the page, for example an agent tool, also drops the refused change.
        refusal = RefuseJobBoard();
        Assert.Same(refusal, Page(session, Good, refusal).Refusal);
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetMissionLink(new ScriptRef(Good))
        {
            FirstWindow = "after_m03", Start = "launch", Base = "li01_01_base", WorthMin = 200,
        }).Status);

        page = Page(session, Good, refusal);
        Assert.Null(page.Refusal);
        Assert.Equal(("launch", 200u), (page.Values.Start, page.Values.WorthMin));
        // A typed text that is not a value gives a refusal of the revision of the page.
        var typed = page.TypedRefusal(Keys.WorthMin, "Not a number.");
        Assert.Same(typed, Page(session, Good, typed).Refusal);

        LinkRefusal RefuseJobBoard()
        {
            var batch = Page(session, Good).Set(Keys.Start, v => v with { Start = "jobboard" })!;
            return LinkRefusal.After(Good, batch, session.Missions.Apply(batch))!;
        }
    }

    [Fact]
    public void AProblemOfAFieldThatThePageDoesNotShowShowsAtTheTop()
    {
        using var ws = Workspace(Link("offer_icon = big"));
        var session = ws.Session("act");

        var page = Page(session, Good);

        Assert.False(page.ShowsOffer);
        Assert.Empty(page.ProblemsOf(Keys.OfferIcon));
        Assert.Contains(page.ProblemsOf(""), p => p.Message.Contains("big", System.StringComparison.Ordinal));
        Assert.NotEmpty(page.RawMarks);
    }

    [Fact]
    public void ThePageIsReadOnlyWithoutAnActiveModAndAPrefabHasTheReasonOfTheCommand()
    {
        using var ws = Workspace(GoodLink);
        var none = ws.Session(null);

        var page = Page(none, Good);

        Assert.Equal(none.ReadOnlyReason, page.ReadOnly);
        Assert.Null(page.Set(Keys.Base, v => v with { Base = "li01_01_base" }));
        Assert.Null(page.Remove());

        var session = ws.Session("act");
        const string prefab = "prefab:mod:act:escort";
        var reason = session.Missions.LinkReadOnlyReason(prefab, MissionRun.Execute(session.Missions.RunInputs()).Links);
        var refused = session.Missions.Apply(new SetMissionLink(new ScriptRef(prefab))
        {
            FirstWindow = "after_m03", Start = "launch", Base = "li01_01_base",
        });
        Assert.Equal(EditStatus.Refused, refused.Status);
        Assert.Equal(refused.Errors[0].Message, reason);
    }

    [Fact]
    public void AChangeFromTheJobBoardToALaunchDropsTheOfferFieldsAndWrites()
    {
        using var ws = Workspace(GoodLink);
        var session = ws.Session("act");
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new SetMissionLink(new ScriptRef(Unlinked))
        {
            FirstWindow = "after_m03", Start = "jobboard", Base = "li01_01_base", OfferTitle = "Escort the convoy",
            OfferText = "A convoy needs an escort.", OfferBriefing = "Meet the convoy.", OfferIcon = 2, OfferReward = 8000,
        }).Status);

        var batch = Page(session, Unlinked).Set(Keys.Start, v => v with { Start = "launch" })!;

        var command = Assert.IsType<SetMissionLink>(Assert.Single(batch.Commands));
        Assert.True(command is
        {
            OfferTitle: null, OfferText: null, OfferBriefing: null, OfferIcon: null, OfferReward: null, Delay: null,
        });
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(batch).Status);
        var page = Page(session, Unlinked);
        Assert.Equal(("launch", false, true), (page.Values.Start, page.ShowsOffer, page.ShowsDelay));
        Assert.DoesNotContain(page.Raw!.Lines, l => l.StartsWith("offer_", System.StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2.5", 2.5, null)]
    [InlineData(" ", null, null)]
    [InlineData("soon", null, "Delay 'soon' is not a number. Type a number, or clear the field.")]
    public void ATypedDelayIsANumber(string text, double? value, string? problem) =>
        Assert.Equal((value, problem), MissionLinkPageModel.Number(Keys.Delay, text));

    [Theory]
    [InlineData("20,000", 20000u, false)]
    [InlineData("", null, false)]
    [InlineData("-5", null, true)]
    [InlineData("1.5", null, true)]
    public void ATypedWorthIsAWholeNumber(string text, uint? value, bool problem)
    {
        var (worth, reason) = MissionLinkPageModel.WholeNumber(Keys.WorthMin, text);
        Assert.Equal((value, problem), (worth, reason != null));
        Assert.True(reason == null || reason.StartsWith("Worth at least", System.StringComparison.Ordinal));
    }

    [Fact]
    public void ARefusalNamesTheFieldOfItsError()
    {
        var values = new SetMissionLink(new ScriptRef(Good)) { Start = "launch" };
        var batch = new MissionBatch("Set", [values]);
        var refused = new MissionEditResult(EditStatus.Refused)
        {
            Errors = [new EditError(EditErrorKind.InvalidValue, MissionErrors.LinkValue, "No base.") { Field = "BASE" }],
        };

        var refusal = LinkRefusal.After(Good, batch, refused)!;

        Assert.Equal((Keys.Base, "No base.", values), (refusal.Key, refusal.Message, refusal.Values));
        Assert.Null(LinkRefusal.After(Good, batch, new MissionEditResult(EditStatus.Applied)));
        Assert.Null(LinkRefusal.After(Good, batch, null));
        Assert.Equal("", LinkRefusal.KeyOf("index"));
    }

    /// <summary>The model of the page of a script after a new run of the session.</summary>
    private static MissionLinkPageModel Page(EditSession session, string script, LinkRefusal? refusal = null)
    {
        var result = MissionRun.Execute(session.Missions.RunInputs());
        return MissionLinkPageModel.Of(script, new LinkPageContext(result)
        {
            ActiveMod = session.ActiveMod?.Id,
            ReadOnly = session.Missions.LinkReadOnlyReason(script, result.Links),
            Text = new ItemTexts(session, _ => "", _ => "").OfferText,
            BaseName = nickname => nickname == "li01_01_base" ? "Planet Manhattan" : null,
            Refusal = refusal,
            Revision = session.Revision,
        });
    }

    /// <summary>W of the list of the act mod as text.</summary>
    private static string ListText(EditSession session) =>
        session.OpenDocument(ActListPath) is { State.Exists: true } list
            ? string.Join("\n", list.Working.Select(s => MissionLinkLists.ListSection(s).Text))
            : "";

    /// <summary>The strings and the infocards of the text of the mod.</summary>
    private static string Texts(EditSession session) =>
        string.Join("\n", session.CurrentText.Strings.Concat(session.CurrentText.Infocards).Select(p => $"{p.Key} = {p.Value}"));
}
