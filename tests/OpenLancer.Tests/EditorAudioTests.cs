using System;
using OpenLancer.Editor;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The source of the Play button of a comm line (see <see cref="EditorAudio.SourceOf"/>): a line that the session did
/// not save plays its bytes of W, and a saved line plays from the loaded game data when that data has it. The tests run
/// without an audio device.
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
    [InlineData(nameof(LineAudioState.LooseFile), true, nameof(LinePlaySource.Loaded))]
    [InlineData(nameof(LineAudioState.Ok), false, nameof(LinePlaySource.Staged))]
    [InlineData(nameof(LineAudioState.LooseFile), false, nameof(LinePlaySource.Staged))]
    public void AnUnsavedLinePlaysFromWAndASavedLineFromTheLoadedData(string state, bool loaded, string source) =>
        Assert.Equal(Enum.Parse<LinePlaySource>(source), EditorAudio.SourceOf(Enum.Parse<LineAudioState>(state), loaded));

    /// <summary>Without loaded game data, no line is in the loaded data, so a saved line plays from W.</summary>
    [Fact]
    public void NoLoadedDataHasNoLine() => Assert.False(EditorAudio.HasLine(null, "pilot_f", "pilot_line"));
}
