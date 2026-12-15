using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Schema.MissionLists;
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
/// same code. The offer is one object argument, so the arguments have the form of the page. The commit check of the
/// mission editor also compares the link checks, so strict mode refuses a new error of a link (see
/// <see cref="MissionEditor.LinkChecks"/>). A remove of a link that other links wait for is not such an error. The lines
/// that wait show "Missing", so the remove asks for <c>confirm: true</c>, as each delete that leaves "Missing" lines
/// does (decision D712).
/// </summary>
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

    public static ToolInput SetLinkInput { get; } = new(EditTools.Input(true,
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
    /// the link, and for a reference of <c>after</c> that is not a script. Each error of the two commands and of the
    /// edit call, also <see cref="EditErrorKind.NewErrors"/> of strict mode for a new error of a link.</exception>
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
        return EditTools.Apply(call, scope => scope.RunMission(new MissionBatch(command.HistoryLabel, [command]),
            error => LinkField(error, after), ownField: true));
    }

    /// <summary>The argument of an error of the link commands. A script of <c>after</c> without a link names its row.
    /// An error of a field names the argument of the field, and each other error names <c>script</c>.</summary>
    /// <remarks>The target of the error is the <c>msn:</c> reference of the script.</remarks>
    private static string LinkField(EditError error, IReadOnlyList<ScriptRef> after)
    {
        if (error is { Detail: MissionErrors.AfterNotLinked, Target: { } target })
        {
            for (var i = 0; i < after.Count; i++)
            {
                if (VfsPath.Comparer.Equals("msn:" + (VfsPath.Normalize(after[i].Path) ?? after[i].Path), target))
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
