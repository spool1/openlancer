using System;
using System.Collections.Generic;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>The role of a new character of a base (see <see cref="BasePlans.SetCharacters"/>).</summary>
public enum CharacterRole
{
    /// <summary>The bartender: a fixture with the role <c>bartender</c>.</summary>
    Bartender,

    /// <summary>The commodity trader: a fixture with the role <c>trader</c>.</summary>
    Trader,

    /// <summary>The equipment dealer: a fixture with the role <c>Equipment</c>.</summary>
    Equipment,

    /// <summary>The ship dealer: a fixture with the role <c>ShipDealer</c>.</summary>
    ShipDealer,

    /// <summary>A character of the bar crowd: a character with a <c>room</c> line and an <c>npc</c> line of its
    /// faction.</summary>
    Crowd,
}

/// <summary>
/// One new character of a base (see <see cref="BasePlans.SetCharacters"/>). The look comes from a character of the edit
/// view, from the parts of the row, or from both. A part of the row takes the place of the part of that character.
/// </summary>
/// <param name="Role">The role of the character.</param>
/// <param name="Room">The room of the base where the character stands.</param>
public sealed record CharacterRow(CharacterRole Role, string Room)
{
    /// <summary>The faction of the character, or null for the faction that owns the base.</summary>
    public string? Faction { get; init; }

    /// <summary>A <c>[GF_NPC]</c> of <c>mBases.ini</c> whose look and voice the character copies, or null.</summary>
    public SectionRef? LookFrom { get; init; }

    /// <summary>The head of the list <c>head</c>, or null.</summary>
    public string? Head { get; init; }

    /// <summary>The body of the list <c>body</c>, or null.</summary>
    public string? Body { get; init; }

    /// <summary>The accessory of the list <c>accessory</c>, or null.</summary>
    public string? Accessory { get; init; }

    /// <summary>The voice of the list <c>voice</c>, or null.</summary>
    public string? Voice { get; init; }

    /// <summary>The name of the person, or null for the name of the character of <see cref="LookFrom"/>.</summary>
    public string? Name { get; init; }
}

/// <summary>A request to change the characters of a base that the active mod adds (see
/// <see cref="BasePlans.SetCharacters"/>).</summary>
/// <param name="Base">The nickname of the base.</param>
public sealed record CharacterSpec(string Base)
{
    /// <summary>The new characters, in order.</summary>
    public IReadOnlyList<CharacterRow> Add { get; init; } = [];

    /// <summary>The nicknames of the characters of the base that go.</summary>
    public IReadOnlyList<string> Remove { get; init; } = [];

    /// <summary>The faction that owns the base, or null to keep it. It is also the reputation of each dock
    /// object.</summary>
    public string? LocalFaction { get; init; }

    /// <summary>
    /// Gives the text of a text key of a section of W, for example the <c>ids_name</c> of a faction, or null. The host
    /// knows the texts of the game. Without it, the plan knows only the texts of the mods.
    /// </summary>
    public Func<SectionRef, string, string?>? Text { get; init; }
}
