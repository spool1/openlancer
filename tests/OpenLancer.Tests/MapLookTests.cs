using System;
using OpenLancer.Data.Editing.Scene;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The named looks of an area on the nav map (milestone C6, step 3, and C7, step 4). A hole bit gives the look hole,
/// because the nav map draws such a zone black. Else the first texture bit picks the look. Without a texture bit, the
/// nebula bit gives the look nebula. A new look of <see cref="MapLook.With"/> keeps the other bits, also the hole bits.
/// A new look of <see cref="MapLook.Set"/> also sets or removes the hole bits.
/// </summary>
public sealed class MapLookTests
{
    [Theory]
    [InlineData(0, "none")]
    [InlineData(0x40, "rock")]
    [InlineData(0x80, "debris")]
    [InlineData(0x100, "ice")]
    [InlineData(0x200, "lava")]
    [InlineData(0x400, "nomad")]
    [InlineData(0x800, "crystal")]
    [InlineData(0x1000, "mines")]
    [InlineData(0x2000, "badlands")]
    [InlineData(0x8000, "nebula")]
    // The first set texture bit wins, also over the nebula bit. The Badlands field of Li01 has 0x2008.
    [InlineData(0x40 | 0x2000, "rock")]
    [InlineData(0x2000 | 0x8, "badlands")]
    [InlineData(0x100 | 0x8000, "ice")]
    // A hole bit wins over each other bit. The bit of the gas pockets gives no look.
    [InlineData(0x10000, "hole")]
    [InlineData(0x20000 | 0x8000, "hole")]
    [InlineData(0x30000 | 0x40, "hole")]
    [InlineData(0x4000, "none")]
    public void OfGivesTheLookOfTheBits(int flags, string look) => Assert.Equal(look, MapLook.Of(flags));

    [Fact]
    public void WithSetsTheLookAndKeepsTheOtherBits()
    {
        // A nebula hole with a danger bit and the nebula look.
        const int flags = MapLook.NebulaHole | 0x8 | 0x8000;

        Assert.Equal(MapLook.NebulaHole | 0x8 | 0x100, MapLook.With(flags, "ice"));
        Assert.Equal(MapLook.NebulaHole | 0x8, MapLook.With(flags, "none"));
        Assert.Equal(MapLook.NebulaHole | 0x8 | 0x2000, MapLook.With(flags | 0x40 | 0x800, "BADLANDS"));
        Assert.Equal(0x8000 | 0x4000, MapLook.With(0x200 | 0x4000, "nebula"));
        foreach (var look in MapLook.Names)
            Assert.Equal(look, MapLook.Of(MapLook.With(flags & ~MapLook.HoleBits, look)));
        Assert.Throws<ArgumentException>(() => MapLook.With(flags, "gold"));
        Assert.Throws<ArgumentException>(() => MapLook.With(flags, "hole"));
    }

    /// <summary>
    /// The hole look of <see cref="MapLook.Set"/> takes the place of the look bits with the given hole bits. Each other
    /// look removes both hole bits, so the nav map shows the look. The other bits stay.
    /// </summary>
    [Fact]
    public void SetGivesTheHoleLookOrRemovesTheHoleBits()
    {
        const int flags = MapLook.NebulaHole | 0x8 | 0x40;

        Assert.Equal(MapLook.HoleBits | 0x8, MapLook.Set(flags, "HOLE", MapLook.HoleBits));
        Assert.Equal(MapLook.FieldHole | 0x8, MapLook.Set(flags, "hole", MapLook.FieldHole));
        Assert.Equal(0x8 | 0x100, MapLook.Set(flags, "ice", MapLook.FieldHole));
        Assert.Equal(0x8, MapLook.Set(flags, "none", MapLook.FieldHole));
        foreach (var look in MapLook.AllNames)
            Assert.Equal(look, MapLook.Of(MapLook.Set(flags, look, MapLook.NebulaHole)));
        Assert.Throws<ArgumentException>(() => MapLook.Set(flags, "gold", MapLook.NebulaHole));
        Assert.Throws<ArgumentException>(() => MapLook.Set(flags, "hole", 0x8));
        Assert.True(MapLook.HasLook(0x8000));
        Assert.False(MapLook.HasLook(MapLook.HoleBits | 0x8));
    }

    [Fact]
    public void TheNamesAndTheHoleBitsAreTheRetailOnes()
    {
        Assert.Equal(["rock", "debris", "ice", "lava", "nomad", "crystal", "mines", "badlands", "nebula", "none"],
            MapLook.Names);
        Assert.Equal([.. MapLook.Names, "hole"], MapLook.AllNames);
        // Retail nebula holes use 65536, field holes 131072, and holes of both 196608.
        Assert.Equal((65536, 131072), (MapLook.NebulaHole, MapLook.FieldHole));
        Assert.True(MapLook.IsHole(196608));
        Assert.True(MapLook.IsHole(65536 | 0x8000));
        Assert.False(MapLook.IsHole(0x8000 | 0x2000));
    }
}
