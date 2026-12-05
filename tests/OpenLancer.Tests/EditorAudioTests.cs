using System;
using LibreLancer;
using LibreLancer.Data;
using LibreLancer.Data.IO;
using LibreLancer.Resources;
using OpenLancer.Editor;
using OpenLancer.Editor.Logs;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The source of the Play button of a comm line (see <see cref="EditorAudio.SourceOf"/>): a line that the session did
/// not save plays its bytes of W, a loose file plays its bytes of W, and a saved line of a bank plays from the loaded game
/// data when that data has it. The tests run without an audio device.
/// </summary>
public sealed class EditorAudioTests
{
    [Theory]
    [InlineData(nameof(LineAudioState.Missing), true, nameof(LinePlaySource.None))]
    [InlineData(nameof(LineAudioState.Unreadable), true, nameof(LinePlaySource.None))]
    [InlineData(nameof(LineAudioState.Missing), false, nameof(LinePlaySource.None))]
    [InlineData(nameof(LineAudioState.Unsaved), true, nameof(LinePlaySource.Staged))]
    [InlineData(nameof(LineAudioState.Unsaved), false, nameof(LinePlaySource.Staged))]
    [InlineData(nameof(LineAudioState.Ok), true, nameof(LinePlaySource.Loaded))]
    [InlineData(nameof(LineAudioState.Ok), false, nameof(LinePlaySource.Staged))]
    public void AnUnsavedLinePlaysFromWAndASavedLineFromTheLoadedData(string state, bool loaded, string source) =>
        Assert.Equal(Enum.Parse<LinePlaySource>(source), EditorAudio.SourceOf(Enum.Parse<LineAudioState>(state), loaded));

    /// <summary>The engine plays a comm line only from the bank, so a loose file plays its bytes of W, as the retail
    /// games play it. This is also true when the loaded game data has the line.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALooseFilePlaysItsBytesOfW(bool loaded) =>
        Assert.Equal(LinePlaySource.LooseFile, EditorAudio.SourceOf(LineAudioState.LooseFile, loaded));

    /// <summary>Without loaded game data, no line is in the loaded data, so a saved line plays from W.</summary>
    [Fact]
    public void NoLoadedDataHasNoLine() => Assert.False(EditorAudio.HasLine(null, "pilot_f", "pilot_line"));

    /// <summary>
    /// A new load of the game data takes the place of the old load, so that the old data and its sounds do not stay in
    /// memory after a reload. The same load stays, and a reset forgets the data. No audio device opens, because no line
    /// plays.
    /// </summary>
    [Fact]
    public void ANewLoadOfTheGameDataTakesThePlaceOfTheOldLoad()
    {
        using var ws = new TestWorkspace();
        // A freelancer.ini without the resource DLLs, so the game data loads no string resources.
        ws.WriteBase(@"EXE\freelancer.ini", "[Freelancer]\ndata path = ..\\data\n");
        var files = FileSystem.FromPath(ws.Base);
        GameDataManager Load() => new(new GameItemDb(files), new ServerResourceManager(null, files));
        var (first, second) = (Load(), Load());
        using var audio = new EditorAudio(new QueuedUIThread(), new ConsoleLog());

        audio.Use(first);
        Assert.Same(first, audio.Data);
        audio.Use(first);
        Assert.Same(first, audio.Data);
        audio.Use(second);
        Assert.Same(second, audio.Data);
        audio.Reset();
        Assert.Null(audio.Data);
    }
}
