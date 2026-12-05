using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using Xunit;
using static OpenLancer.Tests.FreelancerIniDataTests;
using static OpenLancer.Tests.ModAssetDocumentTests;

namespace OpenLancer.Tests;

/// <summary>
/// The recovery file keeps the unsaved <c>[Data]</c> lines of the mod and the unsaved binary files of the mod. The lines
/// are the patch at <c>EXE\freelancer.ini</c>. The bytes of each binary file go into
/// <c>.olsave\recovery-assets\&lt;hash&gt;.bin</c>, and format 4 of the recovery file names them. The data is invented.
/// </summary>
public sealed class AssetRecoveryTests
{
    private const string ModChanged =
        "The mod changed after the editor wrote the recovery file, so the edits do not apply to it.";

    private const string NoValidCopy =
        "The recovery file has no valid copy of the unsaved bytes of this file, so the edits do not apply to it.";

    /// <summary>A workspace of format version 2 with a saved bank and a saved sound file in the active mod.</summary>
    private static TestWorkspace AssetWorkspace() => Workspace(activeFiles: new()
    {
        [@"files\" + SavedBank] = "saved bank",
        [@"files\" + Sound] = "saved sound",
    });

    private static string ModFolder(TestWorkspace ws) => ws.ModFolder("act");

    private static string FileOf(TestWorkspace ws, string installPath) =>
        Path.Combine(ModFolder(ws), Mod.FilesFolder, installPath);

    private static JsonNode RecoveryJson(TestWorkspace ws) =>
        JsonNode.Parse(File.ReadAllText(RecoveryFile.PathOf(ModFolder(ws))))!;

    /// <summary>The names of the files that keep unsaved bytes.</summary>
    private static string[] Copies(TestWorkspace ws)
    {
        var folder = RecoveryFile.AssetsFolderOf(ModFolder(ws));
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)!).Order().ToArray()
            : [];
    }

    private static string CopyName(byte[] bytes) => Path.GetFileName(RecoveryFile.AssetPathOf("x", ContentHash.Of(bytes)));

    private static void WriteRecoveryJson(TestWorkspace ws, string json)
    {
        var file = RecoveryFile.PathOf(ModFolder(ws));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, json);
    }

    private static void AssertSaved(SaveResult result)
    {
        Assert.True(result.Saved, string.Join("\n", result.Problems));
        Assert.DoesNotContain(result.Problems, p => p.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>An unsaved line and its new voices file restore in a new session as one step. The recovery file needs
    /// no format 4 for them.</summary>
    [Fact]
    public void AnUnsavedDataLineRestoresInANewSession()
    {
        using var ws = Workspace();
        var session = ws.Session("act");
        session.Execute(NewVoices());
        Assert.Empty(session.WriteRecovery());
        session.Dispose();

        var json = RecoveryJson(ws);
        Assert.Equal(3, (int)json["formatVersion"]!);
        var entry = Assert.Single(json["files"]!.AsArray(), f => (string)f!["path"]! == ModOverlay.FreelancerIniPath)!;
        Assert.Equal("patch", (string)entry["kind"]!);
        Assert.Null(entry["knownHash"]);
        Assert.Equal(FreelancerIniData.TextOf([new DataLine("voices", VoicesValue)]), (string)entry["text"]!);
        Assert.Null(entry["bytesHash"]);
        Assert.Empty(Copies(ws));

        var restored = ws.Session("act");
        Assert.True(restored.HasRecovery);
        Assert.Empty(restored.RestoreRecovery());
        Assert.Equal(new[] { new DataLine("voices", VoicesValue) }, restored.DataLines!.Lines);
        Assert.True(HasVoice(restored, "act_voice"));
        Assert.Equal(EditOrigin.Recovery, restored.UndoOrigin);
        restored.Undo();
        Assert.Empty(restored.DataLines.Lines);
        Assert.False(HasVoice(restored, "act_voice"));
        Assert.False(restored.CanUndo);
        restored.Redo();
        AssertSaved(restored.Save());
        Assert.Equal(FreelancerIniData.TextOf([new DataLine("voices", VoicesValue)]), File.ReadAllText(PatchFile(ws)));
    }

    /// <summary>The remove of the last line is a recovery entry without text. A patch that changed on the disk after the
    /// write stops the restore.</summary>
    [Fact]
    public void ARemovedLineRestoresAndAChangedPatchOnTheDiskGivesAProblem()
    {
        using var ws = Workspace();
        var first = ws.Session("act");
        first.Execute(NewVoices());
        AssertSaved(first.Save());
        first.Execute(FreelancerIniData.RemoveLine("voices", VoicesValue));
        Assert.Empty(first.WriteRecovery());
        first.Dispose();
        var entry = Assert.Single(RecoveryJson(ws)["files"]!.AsArray())!;
        Assert.Null(entry["text"]);
        Assert.Equal(ContentHash.Of(File.ReadAllBytes(PatchFile(ws))), (string)entry["knownHash"]!);

        var restored = ws.Session("act");
        Assert.Empty(restored.RestoreRecovery());
        Assert.Empty(restored.DataLines!.Lines);
        restored.Undo();
        Assert.Single(restored.DataLines.Lines);
        restored.Redo();
        Assert.Empty(restored.WriteRecovery());
        restored.Dispose();
        File.AppendAllText(PatchFile(ws), "; changed\r\n");

        var changed = ws.Session("act");
        var problem = Assert.Single(changed.RestoreRecovery());
        Assert.Equal(ModOverlay.FreelancerIniPath, problem.Source);
        Assert.Equal(ModChanged, problem.Message);
        Assert.Single(changed.DataLines!.Lines);
        Assert.False(changed.CanUndo);
        Assert.True(changed.HasRecovery);
    }

    /// <summary>A patch text of freelancer.ini that is not a patch of [Data] lines restores nothing.</summary>
    [Fact]
    public void APatchTextThatIsNotADataAppendGivesAProblem()
    {
        using var ws = Workspace();
        WriteRecoveryJson(ws, """
            { "formatVersion": 2, "files": [ { "path": "EXE\\freelancer.ini", "kind": "patch",
              "text": "[Data]\r\nvoices = MODS\\act\\AUDIO\\voices.ini\r\n" } ] }
            """);
        var session = ws.Session("act");

        var problem = Assert.Single(session.RestoreRecovery());

        Assert.Equal("The recovery file has a text for freelancer.ini that is not a patch of [Data] lines, so the edits " +
                     "do not apply to it.", problem.Message);
        Assert.Empty(session.DataLines!.Lines);
        Assert.True(session.HasRecovery);
    }

    /// <summary>An unsaved new bank and a changed sound file restore in a new session as one step. Format 4 names the
    /// copies of their bytes, and the restore deletes the copies with the recovery file. The save after the restore
    /// writes the files that the edits gave.</summary>
    [Fact]
    public void AnUnsavedNewBankAndAChangedSoundRestoreInANewSession()
    {
        using var ws = AssetWorkspace();
        var before = TestWorkspace.Files(ModFolder(ws));
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        session.Execute(EditCommand.SetAsset(Sound, SoundBytes));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();

        var json = RecoveryJson(ws);
        Assert.Equal(4, (int)json["formatVersion"]!);
        var entries = json["files"]!.AsArray().Select(f => f!).ToList();
        Assert.All(entries, e => Assert.Equal("asset", (string)e["kind"]!));
        Assert.All(entries, e => Assert.Null(e["text"]));
        Assert.Equal([Bank, Sound], entries.Select(e => (string)e["path"]!));
        Assert.Equal(new[] { null, ContentHash.Of("saved sound"u8.ToArray()) }, entries.Select(e => (string?)e["knownHash"]));
        Assert.Equal([ContentHash.Of(BankBytes), ContentHash.Of(SoundBytes)], entries.Select(e => (string)e["bytesHash"]!));
        Assert.Equal(new[] { CopyName(BankBytes), CopyName(SoundBytes) }.Order(), Copies(ws));
        Assert.Equal(before, TestWorkspace.Files(ModFolder(ws), exclude: SaveTransaction.FolderName));

        var restored = ws.Session("act");
        Assert.Empty(restored.RestoreRecovery());
        Assert.Equal(BankBytes, restored.AssetBytes(Bank));
        Assert.Equal(SoundBytes, restored.AssetBytes(Sound));
        Assert.Empty(Copies(ws));
        Assert.False(File.Exists(RecoveryFile.PathOf(ModFolder(ws))));
        restored.Undo();
        Assert.Null(restored.AssetBytes(Bank));
        Assert.Equal("saved sound"u8.ToArray(), restored.AssetBytes(Sound));
        Assert.False(restored.CanUndo);
        restored.Redo();
        AssertSaved(restored.Save());
        Assert.Equal(BankBytes, File.ReadAllBytes(FileOf(ws, Bank)));
        Assert.Equal(SoundBytes, File.ReadAllBytes(FileOf(ws, Sound)));
    }

    /// <summary>A deleted binary file is an entry without the hash of bytes and without a copy. It restores, and the
    /// save deletes the file.</summary>
    [Fact]
    public void AGoneBinaryFileRestores()
    {
        using var ws = AssetWorkspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetAsset(SavedBank, null));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();
        var entry = Assert.Single(RecoveryJson(ws)["files"]!.AsArray())!;
        Assert.Equal("asset", (string)entry["kind"]!);
        Assert.Null(entry["bytesHash"]);
        Assert.Empty(Copies(ws));

        var restored = ws.Session("act");
        Assert.Empty(restored.RestoreRecovery());
        Assert.Null(restored.AssetBytes(SavedBank));
        AssertSaved(restored.Save());
        Assert.False(File.Exists(FileOf(ws, SavedBank)));
    }

    /// <summary>A binary file of the mod that changed on the disk, and a copy of bytes with another hash, stop the
    /// restore. Each gives its problem, and nothing restores.</summary>
    [Fact]
    public void AChangedFileOnTheDiskAndABadCopyGiveProblems()
    {
        using var ws = AssetWorkspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.SetAsset(SavedBank, OtherBankBytes));
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();
        File.WriteAllText(FileOf(ws, SavedBank), "changed bank");
        File.WriteAllBytes(RecoveryFile.AssetPathOf(ModFolder(ws), ContentHash.Of(BankBytes)), OtherBankBytes);

        var restored = ws.Session("act");
        var problems = restored.RestoreRecovery();

        Assert.Equal([(SavedBank, ModChanged), (Bank, NoValidCopy)],
            problems.Select(p => (p.Source, p.Message)).OrderBy(p => p.Message));
        Assert.Null(restored.AssetBytes(Bank));
        Assert.Equal("changed bank"u8.ToArray(), restored.AssetBytes(SavedBank));
        Assert.False(restored.CanUndo);
        Assert.True(restored.HasRecovery);
    }

    /// <summary>A missing copy of bytes stops the restore too.</summary>
    [Fact]
    public void AMissingCopyGivesAProblem()
    {
        using var ws = AssetWorkspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();
        File.Delete(RecoveryFile.AssetPathOf(ModFolder(ws), ContentHash.Of(BankBytes)));

        var restored = ws.Session("act");

        Assert.Equal((Bank, NoValidCopy), restored.RestoreRecovery().Select(p => (p.Source, p.Message)).Single());
        Assert.Null(restored.AssetBytes(Bank));
    }

    /// <summary>The recovery file keeps only the copies that it names. A save and a discard delete the copies with the
    /// recovery file, and so does a write without unsaved edits.</summary>
    [Fact]
    public void TheCopiesFollowTheRecoveryFileAndASaveAndADiscardDeleteThem()
    {
        using var ws = AssetWorkspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.Empty(session.WriteRecovery());
        Assert.Equal([CopyName(BankBytes)], Copies(ws));
        session.Execute(EditCommand.SetAsset(Bank, OtherBankBytes));
        Assert.Empty(session.WriteRecovery());
        Assert.Equal([CopyName(OtherBankBytes)], Copies(ws));
        session.Undo();
        session.Undo();
        Assert.Empty(session.WriteRecovery());
        Assert.Empty(TestWorkspace.SaveFiles(ModFolder(ws)));

        session.Redo();
        Assert.Empty(session.WriteRecovery());
        Assert.NotEmpty(Copies(ws));
        AssertSaved(session.Save());
        Assert.Empty(TestWorkspace.SaveFiles(ModFolder(ws)));

        session.Execute(EditCommand.SetAsset(Bank, OtherBankBytes));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();
        var discard = ws.Session("act");
        Assert.True(discard.HasRecovery);
        discard.DiscardRecovery();
        Assert.Empty(TestWorkspace.SaveFiles(ModFolder(ws)));
        Assert.Equal(BankBytes, discard.AssetBytes(Bank));
    }

    /// <summary>A file of format 3 still restores. Format 3 cannot hold a binary file, and only a binary file has the
    /// hash of bytes. The hash must have the form of a hash, so an entry cannot name a file outside the folder of the
    /// copies.</summary>
    [Theory]
    [InlineData(3, "asset", null, null)]
    [InlineData(4, "asset", "..\\\\..\\\\mod", null)]
    [InlineData(4, "asset", null, "text")]
    [InlineData(4, "patch", "0000000000000000000000000000000000000000000000000000000000000000", null)]
    public void AnEntryOfAnotherFormIsNotAValidRecoveryFile(int format, string kind, string? bytesHash, string? text)
    {
        using var ws = AssetWorkspace();
        var hash = bytesHash == null ? "null" : $"\"{bytesHash}\"";
        var value = text == null ? "null" : $"\"{text}\"";
        WriteRecoveryJson(ws, $$"""
            { "formatVersion": {{format}}, "files": [ { "path": "DATA\\AUDIO\\act_voice.utf", "kind": "{{kind}}",
              "bytesHash": {{hash}}, "text": {{value}} } ] }
            """);
        var session = ws.Session("act");

        Assert.EndsWith("this is not a recovery file of this editor version.", Assert.Single(session.RestoreRecovery()).Message);
        Assert.Null(session.AssetBytes(Bank));
    }

    /// <summary>A file of format 3 that an earlier editor wrote still restores in this editor.</summary>
    [Fact]
    public void AFormat3FileStillRestores()
    {
        using var ws = Workspace();
        WriteRecoveryJson(ws, $$"""
            { "formatVersion": 3, "files": [ { "path": "EXE\\freelancer.ini", "kind": "patch", "knownHash": null,
              "text": "[Data]\r\nol.append = true\r\nvoices = {{VoicesValue.Replace(@"\", @"\\")}}\r\n" } ] }
            """);
        var session = ws.Session("act");

        Assert.Empty(session.RestoreRecovery());

        Assert.Equal(new[] { new DataLine("voices", VoicesValue) }, session.DataLines!.Lines);
    }

    /// <summary>A mod whose [Data] lines the editor cannot change, for example a mod of format version 1, restores no
    /// line. The problem tells why, and the recovery file stays.</summary>
    [Fact]
    public void AModThatCannotHaveTheLinesRestoresNoLine()
    {
        using var ws = ListWorkspace.Create();
        WriteRecoveryJson(ws, """
            { "formatVersion": 2, "files": [ { "path": "EXE\\freelancer.ini", "kind": "patch",
              "text": "[Data]\r\nol.append = true\r\nvoices = MODS\\act\\AUDIO\\voices.ini\r\n" } ] }
            """);
        var session = ws.Session("act");

        var problem = Assert.Single(session.RestoreRecovery());

        Assert.Equal(ModOverlay.FreelancerIniPath, problem.Source);
        Assert.StartsWith("The mod uses formatVersion 1.", problem.Message);
        Assert.False(session.CanUndo);
        Assert.True(session.HasRecovery);
    }

    /// <summary>A whole file in place of the patch of freelancer.ini is not a patch of [Data] lines, so it restores
    /// nothing.</summary>
    [Fact]
    public void AWholeFreelancerIniInTheRecoveryFileGivesAProblem()
    {
        using var ws = Workspace();
        WriteRecoveryJson(ws, """
            { "formatVersion": 2, "files": [ { "path": "EXE\\freelancer.ini", "kind": "file",
              "text": "[Freelancer]\r\ndata path = ..\\data\r\n" } ] }
            """);
        var session = ws.Session("act");

        var problem = Assert.Single(session.RestoreRecovery());

        Assert.Equal("The recovery file has a text for freelancer.ini that is not a patch of [Data] lines, so the edits " +
                     "do not apply to it.", problem.Message);
        Assert.Empty(session.DataLines!.Lines);
        Assert.True(session.HasRecovery);
    }

    /// <summary>The base data gets a file at the path of an unsaved new bank after the recovery write. The problem names
    /// the bank, and no edit applies.</summary>
    [Fact]
    public void AFileOfTheLowerLayerAtThePathOfANewBankGivesAProblem()
    {
        using var ws = AssetWorkspace();
        var session = ws.Session("act");
        session.Execute(EditCommand.NewAsset(Bank, BankBytes));
        Assert.Empty(session.WriteRecovery());
        session.Dispose();
        ws.WriteBase(Bank, "a file of the base data");

        var restored = ws.Session("act");
        var problem = Assert.Single(restored.RestoreRecovery());

        Assert.Equal((Bank, "The base data or a lower mod now has a file at this path, so the edits do not apply to it."),
            (problem.Source, problem.Message));
        Assert.False(restored.CanUndo);
        Assert.True(restored.HasRecovery);
    }
}
