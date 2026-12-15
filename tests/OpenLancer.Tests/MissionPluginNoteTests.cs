using OpenLancer.Data.Export;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The note of the Export dialog at the retail targets of a mod with new missions. The dialog only draws the
/// note of <see cref="MissionPlugin.ExportNote"/> and its tooltip.</summary>
public sealed class MissionPluginNoteTests
{
    /// <summary>A mod without a mission list gets no note. An export with only the target OpenLancer needs no plugin, so
    /// it gets no note either.</summary>
    [Fact]
    public void NoListOrNoRetailTargetGivesNoNote()
    {
        using var game = new ExportGame();
        var plugin = game.Plugin();

        Assert.Null(MissionPlugin.ExportNote(false, [ExportTarget.Vanilla, ExportTarget.HdEdition], plugin));
        Assert.Null(MissionPlugin.ExportNote(false, [ExportTarget.Vanilla], null));
        Assert.Null(MissionPlugin.ExportNote(true, [ExportTarget.OpenLancer], null));
        Assert.Null(MissionPlugin.ExportNote(true, [], plugin));
    }

    /// <summary>With the plugin, the note tells that each retail package that the export writes carries it, and that
    /// the retail route is a preview. The FLMM package can refuse a mod with text, so the note does not claim it. The tooltip gives the SHA-256 of the plugin, its line and the preview note.</summary>
    [Fact]
    public void WithThePluginTheNoteTellsThatThePackagesCarryIt()
    {
        using var game = new ExportGame();
        var plugin = game.Plugin();

        var note = MissionPlugin.ExportNote(true, [ExportTarget.OpenLancer, ExportTarget.Vanilla], plugin)!;

        Assert.False(note.Refused);
        Assert.Equal("New missions: each retail package that the export writes carries the mission plugin " +
                     "olmissions.dll. The retail route is a preview.", note.Text);
        Assert.Equal("This mod has a mission list. Its new missions need the mission plugin olmissions.dll in the retail " +
                     $"games. Each retail package that the export writes carries olmissions.dll with the SHA-256 " +
                     $"{plugin.Sha256}. It adds the " +
                     "line \"DLL = olmissions.dll, olmissions, NORMAL\" as the last DLL line of [Initial SP DLLs] in " +
                     @"EXE\freelancer.ini. The README of the package names them. " + MissionPlugin.PreviewText +
                     " Test the packages in your game before you publish them.", note.Tooltip);
    }

    /// <summary>Without the plugin, the note tells before the export that the export refuses the retail packages. The
    /// tooltip gives the reason of the refusal, with the build script of a source build.</summary>
    [Fact]
    public void WithoutThePluginTheNoteTellsTheRefusal()
    {
        var note = MissionPlugin.ExportNote(true, [ExportTarget.HdEdition], null)!;

        Assert.True(note.Refused);
        Assert.Equal("New missions: the export refuses the retail packages, because this program has no mission plugin.",
            note.Text);
        Assert.Equal("This mod has a mission list. Its new missions need the mission plugin olmissions.dll in the retail " +
                     "games. " + MissionPlugin.MissingText, note.Tooltip);
        Assert.Contains("native/olmissions/build.ps1", note.Tooltip);
    }
}
