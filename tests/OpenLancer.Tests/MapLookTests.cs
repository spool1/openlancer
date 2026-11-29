using System;
using OpenLancer.Data.Editing.Scene;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The named looks of an area on the nav map (milestone C6, step 3). The first texture bit picks the look. Without a
/// texture bit, the nebula bit gives the look nebula. A new look keeps the other bits, also the hole bits.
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
    // The hole bits and the bit of the gas pockets give no look.
    [InlineData(0x10000, "none")]
    [InlineData(0x20000 | 0x8000, "nebula")]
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
            Assert.Equal(look, MapLook.Of(MapLook.With(flags, look)));
        Assert.Throws<ArgumentException>(() => MapLook.With(flags, "gold"));
    }

    [Fact]
    public void TheNamesAndTheHoleBitsAreTheRetailOnes()
    {
        Assert.Equal(["rock", "debris", "ice", "lava", "nomad", "crystal", "mines", "badlands", "nebula", "none"],
            MapLook.Names);
        // Retail nebula holes use 65536, field holes 131072, and holes of both 196608.
        Assert.Equal((65536, 131072), (MapLook.NebulaHole, MapLook.FieldHole));
        Assert.True(MapLook.IsHole(196608));
        Assert.True(MapLook.IsHole(65536 | 0x8000));
        Assert.False(MapLook.IsHole(0x8000 | 0x2000));
    }
}
