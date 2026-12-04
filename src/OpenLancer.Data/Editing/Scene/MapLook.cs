using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.GameData.World;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// The named looks of an area on the nav map, from the <c>property_flags</c> bits of its zone. The first set bit of
/// the texture bits (rock to badlands) picks the texture of the area. Without a texture bit, the nebula bit shows the
/// area in the <c>property_fog_color</c> of the zone. A zone with a hole bit shows black on the nav map, whatever its
/// other bits.
/// </summary>
/// <remarks>The tools set a look by its name, so a modder needs no bit values. The crystal bit shows the ice texture in
/// retail. The nav map shows an area only after the player visits it. Retail draws the zones with a hole bit last, in
/// black.</remarks>
internal static class MapLook
{
    /// <summary>The look without a texture bit and without the nebula bit.</summary>
    public const string None = "none";

    /// <summary>The look of the nebula bit.</summary>
    public const string Nebula = "nebula";

    /// <summary>The look of a zone with a hole bit. The nav map draws such a zone black.</summary>
    public const string Hole = "hole";

    /// <summary>The bit of a hole of a nebula. Retail nebula holes have it.</summary>
    public const int NebulaHole = (int)ZonePropFlags.Exclusion1;

    /// <summary>The bit of a hole of an asteroid field. Retail field holes have it.</summary>
    public const int FieldHole = (int)ZonePropFlags.Exclusion2;

    /// <summary>Both hole bits.</summary>
    public const int HoleBits = NebulaHole | FieldHole;

    /// <summary>The texture looks in the order of their bits. The first set bit wins.</summary>
    private static readonly (string Name, ZonePropFlags Bit)[] Textures =
    [
        ("rock", ZonePropFlags.Rock),
        ("debris", ZonePropFlags.Debris),
        ("ice", ZonePropFlags.Ice),
        ("lava", ZonePropFlags.Lava),
        ("nomad", ZonePropFlags.Nomad),
        ("crystal", ZonePropFlags.Crystal),
        ("mines", ZonePropFlags.Mines),
        ("badlands", ZonePropFlags.Badlands),
    ];

    /// <summary>The bits that choose a look: the texture bits and the nebula bit.</summary>
    private static readonly int LookBits = Textures.Aggregate(0, (all, t) => all | (int)t.Bit) | (int)ZonePropFlags.Cloud;

    /// <summary>The names of the looks of a zone that is not a hole. These are the texture looks in the order of their
    /// bits, then <see cref="Nebula"/> and <see cref="None"/>. A new nebula or asteroid field takes one of
    /// them.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Textures.Select(t => t.Name), Nebula, None];

    /// <summary>The names of all looks: the names of <see cref="Names"/>, then <see cref="Hole"/>.</summary>
    public static IReadOnlyList<string> AllNames { get; } = [.. Names, Hole];

    /// <summary>The look that the nav map shows for the bits of a zone. A hole bit gives <see cref="Hole"/>, because the
    /// nav map draws such a zone black.</summary>
    public static string Of(int flags)
    {
        if (IsHole(flags))
            return Hole;
        foreach (var (name, bit) in Textures)
        {
            if ((flags & (int)bit) != 0)
                return name;
        }
        return (flags & (int)ZonePropFlags.Cloud) != 0 ? Nebula : None;
    }

    /// <summary>
    /// The bits of a zone with another look: the bit of the look takes the place of each texture bit and of the nebula
    /// bit. The other bits stay, for example the hole bits, the danger bits and the density bits.
    /// </summary>
    /// <param name="look">A name of <see cref="Names"/>, without letter case.</param>
    /// <exception cref="ArgumentException">The look is not a name of <see cref="Names"/>.</exception>
    public static int With(int flags, string look) =>
        BitOf(look) is { } bit
            ? flags & ~LookBits | bit
            : throw new ArgumentException($"The nav map has no look '{look}'. Use one of: {string.Join(", ", Names)}.",
                nameof(look));

    /// <summary>
    /// The bits of a zone with another look of <see cref="AllNames"/>. The hole look takes the place of each look bit
    /// with the hole bits of <paramref name="holeBits"/>. Each other look takes the place of the look bits and of both
    /// hole bits, so the nav map shows the look. The other bits stay.
    /// </summary>
    /// <param name="look">A name of <see cref="AllNames"/>, without letter case.</param>
    /// <param name="holeBits">The hole bits of the hole look: <see cref="NebulaHole"/>, <see cref="FieldHole"/> or
    /// both. Each other look ignores them.</param>
    /// <exception cref="ArgumentException">The look is not a name of <see cref="AllNames"/>, or the hole look has no
    /// hole bit.</exception>
    public static int Set(int flags, string look, int holeBits)
    {
        if (look.Equals(Hole, StringComparison.OrdinalIgnoreCase))
        {
            if ((holeBits & HoleBits) == 0)
                throw new ArgumentException("The hole look needs a hole bit.", nameof(holeBits));
            return flags & ~LookBits & ~HoleBits | holeBits & HoleBits;
        }
        return BitOf(look) is { } bit
            ? flags & ~LookBits & ~HoleBits | bit
            : throw new ArgumentException($"The nav map has no look '{look}'. Use one of: {string.Join(", ", AllNames)}.",
                nameof(look));
    }

    /// <summary>True when the bits of a zone make it a hole of a nebula, of a field or of both. The nav map shows a hole
    /// black.</summary>
    public static bool IsHole(int flags) => (flags & HoleBits) != 0;

    /// <summary>True when the bits of a zone have a texture bit or the nebula bit.</summary>
    public static bool HasLook(int flags) => (flags & LookBits) != 0;

    /// <summary>The bit of a look of <see cref="Names"/> without letter case, 0 for <see cref="None"/>, or null for
    /// another name.</summary>
    private static int? BitOf(string look)
    {
        if (look.Equals(None, StringComparison.OrdinalIgnoreCase))
            return 0;
        if (look.Equals(Nebula, StringComparison.OrdinalIgnoreCase))
            return (int)ZonePropFlags.Cloud;
        foreach (var (name, bit) in Textures)
        {
            if (name.Equals(look, StringComparison.OrdinalIgnoreCase))
                return (int)bit;
        }
        return null;
    }
}
