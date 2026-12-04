using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Mods;
using Xunit;
using static OpenLancer.Tests.EditSessionTests;

namespace OpenLancer.Tests;

/// <summary>
/// The binary files of the active mod as files of the edit session: a voice bank in <c>DATA\AUDIO</c> and a sound file
/// below <c>DATA\MODS\&lt;mod id&gt;</c>. The edit history, the save transaction and the repo guard cover them, as they
/// cover the INI files. The data is invented.
/// </summary>
public sealed class ModAssetDocumentTests
{
    internal const string Bank = @"DATA\AUDIO\act_voice.utf";
    internal const string Sound = @"DATA\MODS\act\AUDIO\act_hello.wav";
    internal const string SavedBank = @"DATA\AUDIO\act_saved.utf";
    private const string VoicesPath = @"DATA\MODS\act\AUDIO\voices.ini";

    internal static readonly byte[] BankBytes = [0x55, 0x54, 0x46, 0x20, 0x01, 0x01, 0x00, 0x00, 0x2A];
    internal static readonly byte[] OtherBankBytes = [0x55, 0x54, 0x46, 0x20, 0x01, 0x01, 0x00, 0x00, 0x2B, 0x2C];
    internal static readonly byte[] SoundBytes = [0x52, 0x49, 0x46, 0x46, 0x10, 0x00, 0x00, 0x00];

    /// <summary>A new file, a change and a delete are three steps of the history. The bytes of W follow each undo and
    /// redo, and each change names the file and no section.</summary>
    [Fact]
    public void ANewFileAChangeAndADeleteAreStepsThatUndoAndRedoPutBack()
    {
        using var ws = ListWorkspace.Create();
        var session = ws.Session("act");
        var changes = new List<EditChange>();
        session.Changed += changes.Add;
        Assert.Null(session.AssetBytes(Bank));

        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.Equal("New file act_voice.utf", session.UndoLabel);
        Assert.Equal(BankBytes, session.AssetBytes(Bank));
        Assert.Equal([Bank], session.EditedPaths);
        session.Execute(EditCommand.SetAsset("data/audio/ACT_VOICE.utf", OtherBankBytes));
        Assert.Equal("Set file ACT_VOICE.utf", session.UndoLabel);
        Assert.Equal(OtherBankBytes, session.AssetBytes(Bank));
        session.Execute(EditCommand.SetAsset(Bank, null));
        Assert.Equal("Delete file act_voice.utf", session.UndoLabel);
        Assert.Null(session.AssetBytes(Bank));

        session.Undo();
        Assert.Equal(OtherBankBytes, session.AssetBytes(Bank));
        session.Undo();
        Assert.Equal(BankBytes, session.AssetBytes(Bank));
        session.Undo();
        Assert.Null(session.AssetBytes(Bank));
        Assert.False(session.IsDirty);
        session.Redo();
        session.Redo();
        Assert.Equal(OtherBankBytes, session.AssetBytes(Bank));
        Assert.True(session.IsDirty);

        Assert.Equal(8, changes.Count);
        Assert.All(changes, c => Assert.Equal([Bank], c.ModAssets));
        Assert.All(changes, c => Assert.Empty(c.Sections));
        Assert.All(changes, c => Assert.Empty(c.Files));
    }

    /// <summary>The state of a binary file is equal by its content, not by its array. So bytes that a step puts back
    /// change nothing, and the command keeps a copy of the bytes of its caller.</summary>
    [Fact]
    public void TheStateOfABinaryFileIsEqualByItsContent()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        var saved = session.AssetBytes(SavedBank)!;

        session.Execute(EditCommand.Group("Set and set back",
            [EditCommand.SetAsset(SavedBank, BankBytes), EditCommand.SetAsset(SavedBank, saved.ToArray())]));
        Assert.False(session.CanUndo);
        Assert.False(session.IsDirty);

        var bytes = BankBytes.ToArray();
        var command = EditCommand.NewAsset(Bank, bytes);
        bytes[0] = 0;
        session.Execute(command);
        Assert.Equal(BankBytes, session.AssetBytes(Bank));
        session.AssetBytes(Bank)![0] = 0;
        Assert.Equal(BankBytes, session.AssetBytes(Bank));
        Assert.Equal(AssetState.Of(BankBytes), AssetState.Of(BankBytes.ToArray()));
        Assert.NotEqual(AssetState.Of(BankBytes), AssetState.Gone);
    }

    /// <summary>One edit can make a whole voices file of the folder of the mod, a voice bank and a change of a mission
    /// script. One undo takes all three back, and one save writes all three.</summary>
    [Fact]
    public void OneGroupChangesAVoicesFileABankAndAMissionScriptAsOneStep()
    {
        using var ws = WholeFileScriptTests.Workspace();
        var session = ws.Session("act");
        var changes = new List<EditChange>();
        session.Changed += changes.Add;

        session.Execute(EditCommand.Group("New voice",
        [
            EditCommand.NewFile(VoicesPath, ContentPathsTests.Sections("[Voice]\nnickname = act_voice\n")),
            EditCommand.NewAsset(Bank, BankBytes),
            MissionTestData.Raw(EditCommand.SetLinesFromText(WholeFileScriptTests.Next, "Cnd_Timer", ["5"])),
        ]));

        Assert.Equal("New voice", session.UndoLabel);
        Assert.Equal([Bank], changes[^1].ModAssets);
        Assert.Equal([WholeFileScriptTests.ScriptPath, VoicesPath], changes[^1].Files);
        Assert.Equal([Bank, WholeFileScriptTests.ScriptPath, VoicesPath],
            session.EditedPaths.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        session.Undo();
        Assert.Null(session.AssetBytes(Bank));
        Assert.Empty(session.Sections(VoicesPath));
        Assert.Equal(["3"], Values(session, WholeFileScriptTests.Next, "Cnd_Timer"));
        Assert.False(session.IsDirty);
        session.Redo();
        Assert.Equal(BankBytes, session.AssetBytes(Bank));
        Assert.Single(session.Sections(VoicesPath));
        Assert.Equal(["5"], Values(session, WholeFileScriptTests.Next, "Cnd_Timer"));

        var result = session.Save();

        AssertSaved(result);
        Assert.Equal(3, result.Written.Count);
        Assert.Equal(BankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
        Assert.Contains("nickname = act_voice", ws.ReadModFile(@"files\" + VoicesPath));
        Assert.Contains("Cnd_Timer = 5", ws.ReadModFile(WholeFileScriptTests.WholeFile));
        session.Dispose();
        var reopened = ws.Session("act");
        Assert.Equal(BankBytes, reopened.AssetBytes(Bank));
        reopened.Execute(EditCommand.SetAsset(Bank, OtherBankBytes));
        AssertSaved(reopened.Save());
        Assert.Equal(OtherBankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
    }

    /// <summary>A save writes a voice bank into <c>files\DATA\AUDIO</c> and a sound file into the folder of the mod below
    /// <c>files</c>. It deletes a file that W deleted. After an undo, the next save writes the file again.</summary>
    [Fact]
    public void ASaveWritesABankAndASoundFileAndDeletesAGoneFile()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        session.Execute(EditCommand.NewAsset(Sound, SoundBytes));

        var result = session.Save();

        AssertSaved(result);
        Assert.Equal([FileOf(ws, Bank), FileOf(ws, Sound)],
            result.Written.Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(BankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
        Assert.Equal(SoundBytes, File.ReadAllBytes(FileOf(ws, Sound)));
        Assert.False(session.IsDirty);
        Assert.False(Directory.Exists(Path.Combine(ws.ModFolder("act"), Mod.PatchesFolder)));

        session.Execute(EditCommand.SetAsset(Sound, null));
        session.Execute(EditCommand.SetAsset(SavedBank, null));
        var deleted = session.Save();

        AssertSaved(deleted);
        Assert.Equal([FileOf(ws, SavedBank), FileOf(ws, Sound)],
            deleted.Deleted.Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase));
        Assert.False(File.Exists(FileOf(ws, Sound)));
        Assert.False(File.Exists(FileOf(ws, SavedBank)));
        Assert.True(File.Exists(FileOf(ws, Bank)));

        session.Undo();
        var written = session.Save();
        AssertSaved(written);
        Assert.Equal([FileOf(ws, SavedBank)], written.Written.Select(Path.GetFullPath));
        Assert.Equal("saved bank"u8.ToArray(), File.ReadAllBytes(FileOf(ws, SavedBank)));
    }

    /// <summary>A save that writes and deletes binary files stops after its commit point. The next open completes it
    /// from the journal.</summary>
    [Fact]
    public void AnOpenCompletesAStoppedSaveOfBinaryFiles()
    {
        for (var k = 0; k <= 2; k++)
        {
            using var ws = Workspace();
            var session = ws.Session("act");
            session.Execute(EditCommand.NewAsset(Bank, BankBytes));
            session.Execute(EditCommand.NewAsset(Sound, SoundBytes));
            session.Execute(EditCommand.SetAsset(SavedBank, null));
            var stop = k;
            Assert.Throws<EditorStopped>(() => session.Save(false, done =>
            {
                if (done == stop)
                    throw new EditorStopped();
            }));
            session.Abandon();

            var reopened = ws.Session("act");

            Assert.Empty(reopened.OpenProblems);
            Assert.Equal(BankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
            Assert.Equal(SoundBytes, File.ReadAllBytes(FileOf(ws, Sound)));
            Assert.False(File.Exists(FileOf(ws, SavedBank)));
            Assert.Equal(SoundBytes, reopened.AssetBytes(Sound));
            Assert.Null(reopened.AssetBytes(SavedBank));
        }
    }

    /// <summary>A binary file that changed on the disk after the session read it stops the save. A file that came on
    /// the disk at the path of a new file stops it too. Save with overwrite replaces the file.</summary>
    [Fact]
    public void AFileThatChangedOnTheDiskStopsTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetAsset(SavedBank, BankBytes));
        session.Execute(EditCommand.NewAsset(Bank, OtherBankBytes));
        File.WriteAllText(FileOf(ws, SavedBank), "changed outside");
        Directory.CreateDirectory(Path.GetDirectoryName(FileOf(ws, Bank))!);
        File.WriteAllText(FileOf(ws, Bank), "new outside");

        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Equal([FileOf(ws, SavedBank), FileOf(ws, Bank)],
            result.ChangedOnDisk.Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal("changed outside", File.ReadAllText(FileOf(ws, SavedBank)));
        Assert.True(session.Save(overwrite: true).Saved);
        Assert.Equal(BankBytes, File.ReadAllBytes(FileOf(ws, SavedBank)));
        Assert.Equal(OtherBankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
    }

    /// <summary>A lower mod that gets a file at the path of a new binary file after the open stops the save. The new
    /// file would replace the file of the lower mod.</summary>
    [Fact]
    public void ANewFileOfTheLowerLayerAtThePathStopsTheSave()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        File.WriteAllText(Path.Combine(ws.ModFolder("lower"), Mod.FilesFolder, Bank), "lower bank");

        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Contains(result.Problems, p => p.Severity == DiagnosticSeverity.Error && p.Source == Bank);
        Assert.False(File.Exists(FileOf(ws, Bank)));
    }

    [Fact]
    public void NewAssetAndSetAssetRefuseEachCase()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        void Refused<T>(EditCommand command, string? message = null) where T : Exception
        {
            var e = Assert.Throws<T>(() => session.Execute(command));
            if (message != null)
                Assert.StartsWith(message, e.Message);
        }

        // A file of the game data or of a lower mod, also in the folder of the active mod.
        const string replace = "The editor does not replace a file of the game or of a lower mod.";
        foreach (var path in new[] { @"DATA\AUDIO\retail.utf", @"data\audio\LOWER_VOICE.utf", @"DATA\MODS\act\AUDIO\shared.wav" })
        {
            Refused<InvalidOperationException>(EditCommand.NewAsset(path, BankBytes), replace);
            Refused<InvalidOperationException>(EditCommand.SetAsset(path, BankBytes), replace);
            Refused<InvalidOperationException>(EditCommand.SetAsset(path, null), replace);
        }
        // A path outside the folder of the voice banks and the folder of the mod, an INI file and a cutscene.
        const string place = "is not a place of a binary file of the mod.";
        foreach (var path in new[] { @"DATA\AUDIO\SUB\x.utf", @"DATA\AUDIO\x.wav", @"DATA\SHIPS\x.utf", @"DATA\MODS\other\x.wav", @"DATA\MODS\act" })
        {
            var e = Assert.Throws<ArgumentException>(() => session.Execute(EditCommand.NewAsset(path, BankBytes)));
            Assert.Contains(place, e.Message);
        }
        Refused<ArgumentException>(EditCommand.NewAsset(@"DATA\MODS\act\AUDIO\voices.ini", BankBytes),
            @"DATA\MODS\act\AUDIO\voices.ini is an INI file or a cutscene.");
        Refused<ArgumentException>(EditCommand.SetAsset(@"DATA\MODS\act\x.thn", null), @"DATA\MODS\act\x.thn is an INI file");
        Refused<ArgumentException>(EditCommand.NewAsset(@"C:\DATA\AUDIO\x.utf", BankBytes));
        // A path that the active mod or W has, in any letter case. A change of a file that W does not have.
        const string taken = "The game data, a mod or an unsaved edit has a file at";
        Refused<InvalidOperationException>(EditCommand.NewAsset(@"data\audio\ACT_SAVED.UTF", BankBytes), taken);
        Refused<ArgumentException>(EditCommand.SetAsset(Bank, BankBytes), @"The edit view has no file DATA\AUDIO\act_voice.utf.");
        Assert.False(session.IsDirty);
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Refused<InvalidOperationException>(EditCommand.NewAsset(@"DATA\AUDIO\ACT_VOICE.UTF", BankBytes), taken);
        Assert.Equal("New file act_voice.utf", session.UndoLabel);

        // A read-only session, and a session without an active mod.
        var second = ws.SecondSession("act");
        Assert.NotNull(second.ReadOnlyReason);
        Assert.Equal(second.ReadOnlyReason, Assert.Throws<InvalidOperationException>(() =>
            second.Execute(EditCommand.NewAsset(@"DATA\AUDIO\other.utf", BankBytes))).Message);
        var none = ws.SecondSession(null);
        Assert.Throws<InvalidOperationException>(() => none.Execute(EditCommand.NewAsset(@"DATA\AUDIO\other.utf", BankBytes)));
        Assert.Throws<ArgumentNullException>(() => EditCommand.NewAsset(Bank, null!));
    }

    /// <summary>A new binary file takes its path before the save, in any letter case. A deleted file frees its path, so a
    /// new file can take it again.</summary>
    [Fact]
    public void ContentPathsTakenCountsTheUnsavedBinaryFiles()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        Assert.False(ContentPaths.Taken(session, Bank));
        Assert.True(ContentPaths.Taken(session, SavedBank));
        Assert.True(ContentPaths.Taken(session, @"DATA\AUDIO\retail.utf"));

        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.True(ContentPaths.Taken(session, Bank));
        Assert.True(ContentPaths.Taken(session, "data/audio/ACT_VOICE.UTF"));
        session.Undo();
        Assert.False(ContentPaths.Taken(session, Bank));

        session.Execute(EditCommand.SetAsset(SavedBank, null));
        Assert.False(ContentPaths.Taken(session, SavedBank));
        session.Execute(EditCommand.NewAsset(SavedBank, OtherBankBytes));
        Assert.True(ContentPaths.Taken(session, SavedBank));
        Assert.Equal(OtherBankBytes, session.AssetBytes(SavedBank));
        Assert.Equal("game bank"u8.ToArray(), session.AssetBytes(@"DATA\AUDIO\retail.utf"));
    }

    /// <summary>The editor writes no binary file into a mod in the OpenLancer repo, as it writes no whole INI file there
    /// (decision D70). So the commands refuse such a mod. The save refuses a new file, but it deletes a file.</summary>
    [Fact]
    public void AModInTheRepoGetsNoBinaryFileButTheSaveDeletesOne()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetAsset(SavedBank, null));
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        File.WriteAllText(Path.Combine(ws.Root, RepoCheck.MarkerFile), "<Solution />");

        Assert.Equal(RepoMessage(ws), Assert.Throws<InvalidOperationException>(() =>
            session.Execute(EditCommand.NewAsset(Sound, SoundBytes))).Message);
        var result = session.Save();

        Assert.False(result.Saved);
        Assert.Equal(RepoMessage(ws), Assert.Single(result.Problems, p => p.Severity == DiagnosticSeverity.Error).Message);
        Assert.False(File.Exists(FileOf(ws, Bank)));
        Assert.True(File.Exists(FileOf(ws, SavedBank)));

        session.Undo();
        AssertSaved(session.Save());
        Assert.False(File.Exists(FileOf(ws, SavedBank)));
    }

    /// <summary>The workspace: a voice bank of the game data and of the lower mod, a sound file of the lower mod in the
    /// folder of the active mod, and a saved voice bank of the active mod.</summary>
    private static TestWorkspace Workspace()
    {
        var ws = ListWorkspace.Create(
            lowerFiles: new()
            {
                [@"files\DATA\AUDIO\lower_voice.utf"] = "lower bank",
                [@"files\DATA\MODS\act\AUDIO\shared.wav"] = "lower sound",
            },
            activeFiles: new() { [@"files\" + SavedBank] = "saved bank" });
        ws.WriteBase(@"DATA\AUDIO\retail.utf", "game bank");
        return ws;
    }

    /// <summary>The full path of the file of an install path in the <c>files</c> folder of the active mod.</summary>
    private static string FileOf(TestWorkspace ws, string installPath) =>
        Path.GetFullPath(Path.Combine(ws.ModFolder("act"), Mod.FilesFolder, installPath));

    private static void AssertSaved(SaveResult result)
    {
        Assert.True(result.Saved, string.Join("\n", result.Problems));
        Assert.DoesNotContain(result.Problems, p => p.Severity == DiagnosticSeverity.Error);
    }

    private static string RepoMessage(TestWorkspace ws) =>
        $"The mod 'act' is in the OpenLancer repo {ws.Root}. The editor writes no binary file into it, because the " +
        "content scan cannot tell such a file from a copy of a retail file.";

    private sealed class EditorStopped : Exception;
}
