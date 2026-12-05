using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The audio import folder of a profile and the rules of its file names (section E.1 of the dialogue design). Only a
/// name or a relative path in the folder passes. A drive, a stream name, a root, a <c>..</c> part, a device name, a
/// junction and a symbolic link fail, so an agent cannot read other files of the user. The files are in a temporary
/// folder on the volume of the test.
/// </summary>
public sealed class AudioFolderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));
    private readonly AudioFolder folder;
    private readonly byte[] wav = AudioImportTests.Wav(22050, 1, 0.2, AudioImportTests.Sine(0.25));

    public AudioFolderTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "profiles"));
        folder = new AudioFolder(Path.Combine(root, "profiles", "test.json"));
        Directory.CreateDirectory(Path.Combine(folder.FullPath, "vane"));
        Directory.CreateDirectory(Path.Combine(root, "outside"));
        File.WriteAllBytes(Path.Combine(folder.FullPath, "line.wav"), wav);
        File.WriteAllBytes(Path.Combine(folder.FullPath, "vane", "line_01.wav"), wav);
        File.WriteAllBytes(Path.Combine(root, "outside", "x.wav"), wav);
    }

    public void Dispose()
    {
        // A link goes first, so the delete of the tree does not follow it.
        foreach (var link in new[] { Path.Combine(folder.FullPath, "link"), Path.Combine(folder.FullPath, "sym.wav") })
        {
            if (Directory.Exists(link))
                Directory.Delete(link);
            else if (File.Exists(link))
                File.Delete(link);
        }
        Directory.Delete(root, true);
    }

    private EditError Refused(string? name) => Assert.Throws<EditException>(() => folder.Read(name)).Error;

    [Fact]
    public void TheDefaultFolderIsImportAudioNextToTheProfile()
    {
        var profile = Path.Combine(root, "profiles", "test.json");

        Assert.Equal(Path.Combine(root, "profiles", "import", "audio"), folder.FullPath);
        Assert.Equal(Path.Combine(root, "profiles", "sounds"), new AudioFolder(profile, "sounds").FullPath);
        Assert.Equal(Path.Combine(root, "outside"), new AudioFolder(profile, Path.Combine(root, "outside")).FullPath);
    }

    /// <summary>A blank setting gives the default folder, not the folder of the profile file. Else the agent could
    /// read the audio files of each mod of the profile.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ABlankFolderGivesTheDefaultFolder(string blank)
    {
        Assert.Equal(folder.FullPath, new AudioFolder(Path.Combine(root, "profiles", "test.json"), blank).FullPath);
    }

    [Fact]
    public void ANameAndARelativePathInTheFolderPass()
    {
        var name = folder.Read("line.wav");
        var nested = folder.Read("vane/line_01.wav");

        Assert.Equal(("line.wav", AudioSource.Of("x", wav).Sha256, (long)wav.Length), (name.Name, name.Sha256, name.Size));
        Assert.Equal(wav, name.Bytes);
        Assert.Equal(@"vane\line_01.wav", nested.Name);
        Assert.Equal(name.Sha256, nested.Sha256);
    }

    [Theory]
    [InlineData(@"..\x.wav")]
    [InlineData(@"vane\..\line.wav")]
    [InlineData(@"C:\x.wav")]
    [InlineData("C:x.wav")]
    [InlineData("line.wav:stream")]
    [InlineData(@"\line.wav")]
    [InlineData(@"\\server\share\x.wav")]
    [InlineData("x*.wav")]
    [InlineData("line?.wav")]
    [InlineData("a|b.wav")]
    [InlineData(@"vane\<line>.wav")]
    [InlineData("a\"b.wav")]
    [InlineData("")]
    [InlineData(null)]
    public void ANameOutsideTheRulesFails(string? name)
    {
        var error = Refused(name);

        Assert.Equal((EditErrorKind.InvalidArgument, AudioFolder.PathNotAllowed), (error.Kind, error.Detail));
        Assert.Equal(
            $"The audio file must be a name inside the import folder {folder.FullPath}, with no drive, no '..' and no link. Copy the file there, then call the tool again.",
            error.Message);
    }

    /// <summary>A name with a part that names a Windows device, or that starts or ends with a space or a dot, fails with
    /// the rule of that part. A file of the folder can have such a name, for example <c>.take1.wav</c>. Its row in the
    /// list then names the rule, not a path outside the folder.</summary>
    [Theory]
    [InlineData("CON.wav", "The part 'CON.wav' is the name of a Windows device.")]
    [InlineData("vane/nul.WAV", "The part 'nul.WAV' is the name of a Windows device.")]
    [InlineData("com1.wav", "The part 'com1.wav' is the name of a Windows device.")]
    [InlineData("line.wav.", "The part 'line.wav.' starts or ends with a space or a dot.")]
    [InlineData(".take1.wav", "The part '.take1.wav' starts or ends with a space or a dot.")]
    [InlineData(@".takes\line.wav", "The part '.takes' starts or ends with a space or a dot.")]
    [InlineData(@"vane\ take1.wav", "The part ' take1.wav' starts or ends with a space or a dot.")]
    public void ANameWithADevicePartOrAPartWithASpaceOrADotAtAnEndFailsWithTheRule(string name, string rule)
    {
        var error = Refused(name);

        Assert.Equal((EditErrorKind.InvalidArgument, AudioFolder.PathNotAllowed), (error.Kind, error.Detail));
        Assert.Equal(
            $"OpenLancer cannot read an audio file with this name. {rule} Rename the file in the import folder, then call the tool again.",
            error.Message);
    }

    [Fact]
    public void AJunctionInTheFolderFails()
    {
        var link = Junction();

        Assert.True(File.Exists(Path.Combine(link, "x.wav")));
        Assert.Equal(AudioFolder.PathNotAllowed, Refused(@"link\x.wav").Detail);
    }

    /// <summary>Makes the junction <c>link</c> in the folder to the folder <c>outside</c>. The test skips on a system
    /// without junctions.</summary>
    private string Junction()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions are a Windows feature.");
        var link = Path.Combine(folder.FullPath, "link");
        var info = new ProcessStartInfo("cmd.exe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, Path.Combine(root, "outside") })
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(30)));
        Assert.True(process.ExitCode == 0, "mklink /J failed.");
        return link;
    }

    /// <summary>The list of the files has each file of the folder and its subfolders, by name without letter case, with
    /// the names that <see cref="AudioFolder.Read"/> takes. A file with another extension is in the list too.</summary>
    [Fact]
    public void TheListHasEachFileOfTheFolderAndItsSubfoldersByName()
    {
        File.WriteAllText(Path.Combine(folder.FullPath, "Notes.txt"), "text");

        var files = folder.Files();

        Assert.Equal([("line.wav", (long)wav.Length), ("Notes.txt", 4L), (@"vane\line_01.wav", (long)wav.Length)],
            files.Select(f => (f.Name, f.Size)));
        Assert.All(files.Where(f => f.Name.EndsWith(".wav", StringComparison.Ordinal)), f => folder.Read(f.Name));
    }

    /// <summary>The list leaves out hidden files and does not go into a junction, because a read refuses a link.</summary>
    [Fact]
    public void TheListLeavesOutHiddenFilesAndLinks()
    {
        var hidden = Path.Combine(folder.FullPath, "hidden.wav");
        File.WriteAllBytes(hidden, wav);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Junction();

        Assert.Equal(["line.wav", @"vane\line_01.wav"], folder.Files().Select(f => f.Name));
    }

    [Fact]
    public void AFolderThatDoesNotExistHasNoFiles()
    {
        Assert.Empty(new AudioFolder(Path.Combine(root, "profiles", "test.json"), "missing").Files());
    }

    [Fact]
    public void ASymbolicLinkInTheFolderFails()
    {
        var link = Path.Combine(folder.FullPath, "sym.wav");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(root, "outside", "x.wav"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"Windows does not let this user make a symbolic link: {e.Message}");
        }

        Assert.True(File.Exists(link));
        Assert.Equal(AudioFolder.PathNotAllowed, Refused("sym.wav").Detail);
    }

    [Fact]
    public void ANameWithNoFileFails()
    {
        Directory.CreateDirectory(Path.Combine(folder.FullPath, "folder.wav"));

        var missing = Refused("other.wav");
        var inMissingFolder = Refused(@"other\line.wav");
        var aFolder = Refused("folder.wav");

        Assert.Equal((EditErrorKind.NotFound, AudioFolder.Missing), (missing.Kind, missing.Detail));
        Assert.Equal("The import folder has no file other.wav. list_audio_files gives the files.", missing.Message);
        Assert.Equal(AudioFolder.Missing, inMissingFolder.Detail);
        Assert.Equal(AudioFolder.Missing, aFolder.Detail);
    }

    [Fact]
    public void AFileWithAnotherExtensionFails()
    {
        File.WriteAllBytes(Path.Combine(folder.FullPath, "notes.txt"), wav);
        File.WriteAllBytes(Path.Combine(folder.FullPath, "line.opus"), wav);

        var error = Refused("notes.txt");
        // The builds do not have the library that the engine decoder needs for Opus.
        var opus = Refused("line.opus");
        var upper = folder.Read("LINE.WAV");

        Assert.Equal((EditErrorKind.InvalidValue, AudioImport.Unreadable), (error.Kind, error.Detail));
        Assert.Equal(
            "OpenLancer cannot read notes.txt: its extension is not .wav, .mp3, .ogg or .flac. Give a WAV, MP3, Ogg or FLAC file.",
            error.Message);
        Assert.Equal(
            "OpenLancer cannot read line.opus: its extension is not .wav, .mp3, .ogg or .flac. Give a WAV, MP3, Ogg or FLAC file.",
            opus.Message);
        Assert.Equal("LINE.WAV", upper.Name);
    }

    [Fact]
    public void ANamePartLongerThan255CharactersFails()
    {
        var tooLong = Refused(new string('a', 252) + ".wav");
        var longest = Refused(new string('a', 251) + ".wav");

        Assert.Equal((EditErrorKind.InvalidArgument, AudioFolder.PathNotAllowed), (tooLong.Kind, tooLong.Detail));
        Assert.Equal((EditErrorKind.NotFound, AudioFolder.Missing), (longest.Kind, longest.Detail));
    }

    [Fact]
    public void AFolderAtADriveRootFindsItsFiles()
    {
        var drive = Path.GetPathRoot(root)!;
        var rootFolder = new AudioFolder(Path.Combine(root, "profiles", "test.json"), drive);
        var name = "openlancer-no-file-" + Guid.NewGuid().ToString("N") + ".wav";

        var error = Assert.Throws<EditException>(() => rootFolder.Read(name)).Error;

        Assert.Equal(drive, rootFolder.FullPath);
        Assert.Equal((EditErrorKind.NotFound, AudioFolder.Missing), (error.Kind, error.Detail));
    }

    [Fact]
    public void AFileLargerThan50MbFailsBeforeTheRead()
    {
        using (var stream = File.Create(Path.Combine(folder.FullPath, "big.wav")))
            stream.SetLength(AudioImport.MaxInputBytes + 1);

        var error = Refused("big.wav");

        Assert.Equal((EditErrorKind.Limit, AudioImport.TooLarge), (error.Kind, error.Detail));
    }
}
