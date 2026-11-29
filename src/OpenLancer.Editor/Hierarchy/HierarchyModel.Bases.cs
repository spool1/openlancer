using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Hierarchy;

/// <summary>The Bases group of the tree of a system (section F of the bases design).</summary>
internal sealed partial class HierarchyModel
{
    /// <summary>The tooltip of the Market row of a base.</summary>
    internal const string MarketTip =
        "The market lines of the base: the goods that its dealers buy and sell. Select the row to change them.";

    /// <summary>
    /// The views of the bases of a system from W, in the order of <c>universe.ini</c> (see
    /// <see cref="BaseCommands.OfSystem"/>). A new base shows before the save.
    /// </summary>
    internal static IReadOnlyList<BaseView> BasesOf(EditSession edits, string system) =>
        BaseCommands.OfSystem(edits, system).Select(e => edits.Base(e.Id.Key!)).OfType<BaseView>().ToList();

    /// <summary>
    /// The group "Bases": one row for each base, sorted by name. A base row selects its <c>[Base]</c>. Its parts are the
    /// group "Rooms" with a row for each <c>[Room]</c> and the group "Characters" with a row for each <c>[GF_NPC]</c>.
    /// The last part is the row "Market" (see <see cref="BaseMarket"/>). A group without rows does not show.
    /// </summary>
    private static HierarchyNode BasesGroup(IReadOnlyList<BaseView> bases, Func<object, string, string> text)
    {
        var group = new HierarchyNode("bases", ObjectKinds.Base, "Bases");
        AddSorted(group, bases.Select(b => BaseNode(b, text)));
        return group;
    }

    private static HierarchyNode BaseNode(BaseView view, Func<object, string, string> text)
    {
        var id = "b:" + view.Nickname;
        var name = text(view.Entry, "strid_name");
        var kind = ObjectKinds.Base;
        var tooltip = $"Base {view.Nickname}, {KindText(view.Kind).ToLowerInvariant()}. Select it to show the base page.";
        var node = name.Length == 0
            ? new HierarchyNode(id, kind, view.Nickname, "", view.Entry, tooltip) { IsCompound = true }
            : new HierarchyNode(id, kind, name, view.Nickname, view.Entry, tooltip) { IsCompound = true };

        var rooms = new HierarchyNode(id + "/rooms", ObjectKinds.Room, "Rooms");
        foreach (var room in view.Rooms.Where(r => r.Nickname.Length > 0))
        {
            rooms.Add(new HierarchyNode($"{id}/r:{room.Nickname}", ObjectKinds.Room, room.Nickname,
                RoomDetail(view, room), room.Section, RoomTip(room)));
        }

        AddGroup(node, rooms);
        var characters = new HierarchyNode(id + "/characters", ObjectKinds.Character, "Characters");
        AddSorted(characters, view.Characters.Select(c => CharacterNode(id, c, text)));
        AddGroup(node, characters);

        var goods = BaseMarkets.KeptLines(view.Market, r => r.Good, r => r.Line.Values).Count;
        node.Add(new HierarchyNode(id + "/market", ObjectKinds.Market, "Market", goods == 1 ? "1 good" : $"{goods} goods",
            new BaseMarket(view.Entry), MarketTip)
        {
            MarkSections = view.Market.Select(r => r.Line.Section).Distinct().ToList(),
        });
        return node;
    }

    /// <summary>The row of a character: the person of its name text, or its nickname, and its role.</summary>
    private static HierarchyNode CharacterNode(string baseId, BaseCharacter character, Func<object, string, string> text)
    {
        // The person is the last line of the name text. A bartender or a dealer has three lines: the faction, the title
        // and the person. A character of the crowd has two lines: the faction and the person.
        var person = text(character.Section, "individual_name").Split('\n', StringSplitOptions.TrimEntries)[^1];
        var role = RoleText(character.Role);
        var tooltip = character.Room is { } room ? $"{role} in the room {room}." : $"{role}.";
        return new HierarchyNode($"{baseId}/c:{character.Nickname}", ObjectKinds.Character,
            person.Length > 0 ? person : character.Nickname, role, character.Section, tooltip, character.Nickname);
    }

    /// <summary>The plain name of the role of a fixture, or "Crowd" for a character without a fixture.</summary>
    internal static string RoleText(string? role) => role?.ToLowerInvariant() switch
    {
        null => "Crowd",
        "bartender" => "Bartender",
        "trader" => "Commodity trader",
        "equipment" => "Equipment dealer",
        "shipdealer" => "Ship dealer",
        _ => role,
    };

    /// <summary>The dim text of a room row: "start room" and the dealers of the room.</summary>
    private static string RoomDetail(BaseView view, BaseRoomView room)
    {
        var parts = new List<string>();
        if (string.Equals(view.StartRoom, room.Nickname, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("start room");
        }

        parts.AddRange(room.Dealers.Select(DealerText));
        return string.Join(", ", parts);
    }

    private static string RoomTip(BaseRoomView room) =>
        (room.File == null ? "The room names no file." : $"Room file {room.File}.") +
        (room.Own ? " The active mod adds this room file." : room.Shared ? " Other bases use this room file too." : "");

    /// <summary>The plain name of a dealer.</summary>
    internal static string DealerText(BaseDealer dealer) => dealer switch
    {
        BaseDealer.CommodityTrader => "commodity trader",
        BaseDealer.EquipmentDealer => "equipment dealer",
        _ => "ship dealer",
    };

    /// <summary>The plain name of the kind of a base.</summary>
    internal static string KindText(BaseKind kind) => kind switch
    {
        BaseKind.Station => "Station",
        BaseKind.Planet => "Planet",
        _ => "Other",
    };
}
