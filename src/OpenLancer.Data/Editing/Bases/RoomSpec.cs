using System;
using System.Collections.Generic;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>One new room of a base (see <see cref="BasePlans.SetRooms"/>): a room of another base, with its room file
/// and the dealers at its places.</summary>
/// <param name="Room">The nickname of the room in the base of <paramref name="From"/>, for example ShipDealer.</param>
/// <param name="From">The nickname of the base that has the room. It must be a base of the same kind.</param>
public sealed record RoomRow(string Room, string From);

/// <summary>A request to change the rooms of a base that the active mod adds (see
/// <see cref="BasePlans.SetRooms"/>).</summary>
/// <param name="Base">The nickname of the base.</param>
public sealed record RoomSpec(string Base)
{
    /// <summary>The new rooms, in order.</summary>
    public IReadOnlyList<RoomRow> Add { get; init; } = [];

    /// <summary>The nicknames of the rooms of the base that go.</summary>
    public IReadOnlyList<string> Remove { get; init; } = [];

    /// <summary>The room where the player lands, or null to keep it.</summary>
    public string? StartRoom { get; init; }

    /// <summary>
    /// Gives the text of a text key of a section of W, for example the name of a dealer of the base of a new room, or
    /// null. The host knows the texts of the game. Without it, the plan knows only the texts of the mods.
    /// </summary>
    public Func<SectionRef, string, string?>? Text { get; init; }
}
