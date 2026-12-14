using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using Keys = OpenLancer.Data.Missions.MissionLinkFields.Keys;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The tool <c>mission_set_link</c> (section 7 of the mission link design). It sets, changes or removes the link of a
/// mission script in the mission list of the active mod with <see cref="SetMissionLink"/> or
/// <see cref="RemoveMissionLink"/>. So the Mission link page of the Inspector, <c>mission_edit</c> and this tool use the
/// same code. The offer is one object argument, so the arguments have the form of the page.
/// </summary>
/// <remarks>The strict check of a mission request reads only the problems of the scripts. The link checks of the
/// sections of the lists are problems of the session (see <see cref="MissionEditor.LinkChecks"/>), so the tool compares
/// them before and after the request itself. A new error refuses the call, as strict mode does.</remarks>
internal static partial class MissionEditTools
{
    /// <summary>The arguments of the fields of a link. <c>remove</c> takes none of them.</summary>
    private static readonly string[] LinkArguments =
        ["first_window", "last_window", "start", "base", "delay", "worth_min", "after", "offer"];

    /// <summary>The members of <c>offer</c> by the key of the mission list.</summary>
    private static readonly Dictionary<string, string> OfferMembers = new(StringComparer.OrdinalIgnoreCase)
    {
        [Keys.OfferTitle] = "offer.title",
        [Keys.OfferText] = "offer.text",
        [Keys.OfferBriefing] = "offer.briefing",
        [Keys.OfferIcon] = "offer.icon",
        [Keys.OfferReward] = "offer.reward",
    };

    public static ToolInput SetLinkInput { get; } = new(EditTools.Input(false,
        new TextParam("script", true, null, null),
        new TextParam("first_window", false, [.. MissionWindow.All.Select(w => w.Name)], null),
        new TextParam("last_window", false, [.. MissionWindow.All.Select(w => w.Name)], null),
        new TextParam("start", false, ["launch", "jobboard"], null),
        new TextParam("base", false, null, null),
        new NumberParam("delay", false, 0, MissionLinkFields.MaxDelay),
        new WholeParam("worth_min", 0, maximum: int.MaxValue),
        new TextListParam("after", false),
        new GroupParam("offer", [
            new TextParam("title", false, null, null),
            new TextParam("text", false, null, null, ItemEditTools.MaxText),
            new TextParam("briefing", false, null, null, ItemEditTools.MaxText),
            new WholeParam("icon", 1, maximum: (int)MissionLinkFields.OfferIcons),
            new WholeParam("reward", 0, maximum: int.MaxValue),
        ]),
        new FlagParam("remove")).Parameters.ToArray());

    /// <summary>
    /// The tool <c>mission_set_link</c>: one <see cref="SetMissionLink"/> with the fields of the arguments, or one
    /// <see cref="RemoveMissionLink"/> with <c>remove</c>. The fields replace all lines of the link, as the command
    /// does. An error of a field names its argument, for example <c>offer.title</c> or <c>after[1]</c>.
    /// </summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for <c>remove</c> with a field of
    /// the link, and for a reference of <c>after</c> that is not a script. <see cref="EditErrorKind.NewErrors"/> for a
    /// new error of the link checks, for example a base that does not exist. Each error of the two commands and of the
    /// edit call.</exception>
    public static ToolStep SetLink(ToolCall call)
    {
        var args = call.Args;
        var script = EditTools.At("script", () => ScriptRef.Parse(args.Text("script")!));
        var remove = args.Flag("remove");
        if (remove && LinkArguments.FirstOrDefault(args.Has) is { } field)
            throw ToolInput.Bad(field, AgentTexts.Error("mission_link_remove_fields", ("name", field)));
        var after = args.Texts("after")?
            .Select((text, i) => EditTools.At($"after[{i}]", () => ScriptRef.Parse(text))).ToList() ?? [];
        var offer = args.Group("offer");
        MissionCommand command = remove
            ? new RemoveMissionLink(script)
            : new SetMissionLink(script)
            {
                FirstWindow = args.Text("first_window"),
                LastWindow = args.Text("last_window"),
                Start = args.Text("start"),
                Base = args.Text("base"),
                Delay = args.Number("delay"),
                WorthMin = (uint?)args.Whole("worth_min"),
                After = after,
                OfferTitle = offer?.Text("title"),
                OfferText = offer?.Text("text"),
                OfferBriefing = offer?.Text("briefing"),
                OfferIcon = (uint?)offer?.Whole("icon"),
                OfferReward = (uint?)offer?.Whole("reward"),
            };
        return EditTools.Apply(call, scope =>
        {
            var missions = scope.Session.Missions;
            var before = missions.LinkChecks();
            scope.RunMission(new MissionBatch(command.HistoryLabel, [command]), error => LinkField(error, after),
                ownField: true);
            var now = missions.LinkChecks();
            var added = NewChecks(before, now);
            var errors = added.Where(c => c.Problem.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
            {
                var first = errors[0];
                var own = VfsPath.Comparer.Equals(first.Script, VfsPath.Normalize(script.Path) ?? script.Path);
                throw new EditException(MissionErrors.NewErrorsError(errors.Count, 0, first.Problem.Message) with
                {
                    Field = own && !remove ? ArgumentOf(first.Problem.Key) : "script",
                });
            }
            Problem ProblemOf(MissionLinkCheck check) =>
                MissionQueries.ProblemOf(scope.Session, check.Script ?? script.Path, check.Problem);
            var fixedChecks = NewChecks(now, before);
            if (added.Count > 0 || fixedChecks.Count > 0)
            {
                scope.Report(new EditResult(EditStatus.Applied)
                {
                    NewProblems = [.. added.Select(ProblemOf)],
                    FixedProblems = [.. fixedChecks.Select(ProblemOf)],
                });
            }
        });
    }

    /// <summary>The link checks of a list that the other list does not have, by script and message with counts (see
    /// <see cref="Diagnostic.NewIn"/>).</summary>
    private static List<MissionLinkCheck> NewChecks(IReadOnlyList<MissionLinkCheck> baseline,
        IReadOnlyList<MissionLinkCheck> current)
    {
        static string Key(MissionLinkCheck check) => $"{check.Script}|{check.Problem.Rule}|{check.Problem.Message}";
        var known = baseline.CountBy(Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
        var result = new List<MissionLinkCheck>();
        foreach (var check in current)
        {
            if (known.TryGetValue(Key(check), out var count) && count > 0)
                known[Key(check)] = count - 1;
            else
                result.Add(check);
        }
        return result;
    }

    /// <summary>The argument of an error of the link commands. A script of <c>after</c> without a link names its row.
    /// An error of a field names the argument of the field, and each other error names <c>script</c>.</summary>
    /// <remarks>The target of the error names the script by its path below the data folder (see
    /// <see cref="MissionFiles.Display"/>).</remarks>
    private static string LinkField(EditError error, IReadOnlyList<ScriptRef> after)
    {
        if (error is { Detail: MissionErrors.AfterNotLinked, Target: { } target })
        {
            for (var i = 0; i < after.Count; i++)
            {
                var shown = "msn:" + MissionFiles.Display(VfsPath.Normalize(after[i].Path) ?? after[i].Path);
                if (string.Equals(shown, target, StringComparison.OrdinalIgnoreCase))
                    return $"after[{i}]";
            }
        }
        return ArgumentOf(error.Field);
    }

    /// <summary>The argument of a key of the mission list, for example <c>offer.title</c> for <c>offer_title</c>, or
    /// <c>script</c> for a key without an argument.</summary>
    private static string ArgumentOf(string? key) => key switch
    {
        null => "script",
        _ when OfferMembers.TryGetValue(key, out var member) => member,
        _ when LinkArguments.Contains(key, StringComparer.OrdinalIgnoreCase) => key.ToLowerInvariant(),
        _ => "script",
    };
}
