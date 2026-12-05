using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    /// <summary>
    /// True when the active mod has a recovery file from an earlier session that <see cref="RestoreRecovery"/> or
    /// <see cref="DiscardRecovery"/> did not handle yet. Until then, the session takes no edits. So the session never
    /// has edits that the recovery file cannot keep. A session without the lock of the mod does not read the recovery
    /// file, because it can belong to the editor that holds the lock.
    /// </summary>
    public bool HasRecovery { get; private set; }

    /// <summary>
    /// Writes the unsaved edits to the recovery file of the active mod, or deletes the file when there are none.
    /// Call it after edits, so that a window close or a crash does not lose them (decision D8). Does nothing while
    /// <see cref="HasRecovery"/> is true, because the file then holds the edits of the earlier session. Does nothing
    /// without the lock of the mod.
    /// </summary>
    /// <remarks>The recovery file also keeps the <c>[Data]</c> lines of the mod and the binary files of the mod. The
    /// unsaved bytes of each binary file go into a file of their own (see <see cref="RecoveryFile.AssetPathOf"/>). The
    /// write deletes each such file that the recovery file does not name any more.</remarks>
    /// <returns>The problems: a file whose patch the writer cannot write is not in the recovery file.</returns>
    public IReadOnlyList<Diagnostic> WriteRecovery()
    {
        if (ActiveMod == null || HasRecovery || modLock == null)
            return [];
        var problems = new List<Diagnostic>();
        var files = new List<RecoveredFile>();
        foreach (var key in touchedModFiles.Order(StringComparer.OrdinalIgnoreCase))
        {
            var modFile = modFiles[key];
            if (modFile.HasChanges)
                files.Add(new RecoveredFile(modFile.RelativePath, RecoveredKind.ModFile, modFile.SourceHash, modFile.Text));
        }
        foreach (var path in touched.Order(StringComparer.OrdinalIgnoreCase))
        {
            if (cutscenes.TryGetValue(path, out var cutscene))
            {
                if (cutscene.ChangedFile() is not { } changed)
                    continue;
                if (changed.Problem == null)
                    files.Add(new RecoveredFile(path, cutscene.IsWholeFile ? RecoveredKind.WholeFile : RecoveredKind.Patch,
                        cutscene.SourceHash, changed.Text));
                else
                    problems.Add(Diagnostic.Error(path, changed.Problem));
                continue;
            }
            var document = documents[path];
            if (document.IsWholeFile)
            {
                // A whole file without text is the delete of the file (DeleteScript).
                if (document.ChangedWholeFile() is { } whole)
                    files.Add(new RecoveredFile(path, RecoveredKind.WholeFile, document.SourceHash,
                        whole.Bytes == null ? null : IniDocument.TextEncoding.GetString(whole.Bytes)));
                continue;
            }
            var patch = document.ChangedPatch();
            if (patch == null)
                continue;
            if (patch.Succeeded)
                files.Add(new RecoveredFile(path, RecoveredKind.Patch, document.SourceHash,
                    patch.Sections.Count == 0 ? null : patch.Text));
            else
                problems.AddRange(patch.Problems);
        }
        var assets = touchedModAssets.Order(StringComparer.OrdinalIgnoreCase).Select(p => modAssets[p])
            .Where(a => a.HasChanges).ToList();
        files.AddRange(assets.Select(a =>
            new RecoveredFile(a.Path, RecoveredKind.Asset, a.SourceHash, Text: null, BytesHash: a.State.Hash)));
        if (touchedDataLines && dataLines is { HasChanges: true } data)
            files.Add(new RecoveredFile(ModOverlay.FreelancerIniPath, RecoveredKind.Patch, data.SourceHash,
                data.Lines.IsEmpty ? null : FreelancerIniData.TextOf(data.Lines)));
        var recoveredText = text.SameAs(savedText) ? null : new RecoveredText(textHash, text);
        var file = RecoveryFile.PathOf(ActiveMod.Folder);
        try
        {
            if (files.Count == 0 && recoveredText == null)
                DeleteRecoveryFile();
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // The bytes go first, so the recovery file never names bytes that are not on the disk.
                var kept = assets.Select(a => WriteRecoveryAsset(a.State)).OfType<string>()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                AtomicFile.WriteAllBytes(file, new RecoveryFile(files, recoveredText).ToBytes());
                DeleteRecoveryAssets(kept);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add(Diagnostic.Error(file, e.Message));
        }
        return problems;
    }

    /// <summary>
    /// Restores the edits of the recovery file as one entry of the edit history, then deletes the file. When a file
    /// of the mod changed after the editor wrote the recovery file, this restores nothing and returns the problems. It
    /// also restores nothing when the copy of the unsaved bytes of a binary file is missing or has another hash. The
    /// edits then do not apply, so <see cref="DiscardRecovery"/> is the next step.
    /// </summary>
    /// <exception cref="InvalidOperationException">A transaction or a batch is open.</exception>
    public IReadOnlyList<Diagnostic> RestoreRecovery()
    {
        ThrowIfBusy();
        if (ActiveMod == null || !HasRecovery)
            return [];
        var file = RecoveryFile.PathOf(ActiveMod.Folder);
        RecoveryFile recovery;
        try
        {
            recovery = RecoveryFile.Read(file);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return [Diagnostic.Error(file, e.Message)];
        }

        var problems = new List<Diagnostic>();
        var change = new ChangeSet("Restore unsaved edits", EditOrigin.Recovery);
        var scope = new CommandScope(this, change);
        try
        {
            foreach (var recovered in recovery.Files)
            {
                if (recovered.Kind == RecoveredKind.Asset)
                {
                    RestoreAsset(scope, recovered, problems);
                    continue;
                }
                // The patch of freelancer.ini holds the [Data] lines of the mod. The session keeps them apart from the
                // read-only document of the file (see FreelancerIniData).
                if (VfsPath.Comparer.Equals(recovered.Path, ModOverlay.FreelancerIniPath))
                {
                    RestoreDataLines(scope, recovered, problems);
                    continue;
                }
                if (recovered.Kind == RecoveredKind.ModFile)
                {
                    var modFile = scope.ModFile(recovered.Path);
                    if (modFile.SourceHash != recovered.KnownHash)
                        problems.Add(Diagnostic.Error(Path.Combine(ActiveMod.Folder, recovered.Path), ModChangedMessage));
                    else
                        modFile.SetText(recovered.Text);
                    continue;
                }
                if (recovered.Path.EndsWith(".thn", StringComparison.OrdinalIgnoreCase))
                {
                    // A new cutscene that the earlier session did not save has no file, so the session cannot open
                    // it. The restore makes its absent document first, when the path and name rules of a new cutscene
                    // allow the path. It does not use the read-only rule of New cutscene: the session is read-only
                    // while it has the recovery file.
                    if (!TryCutscene(recovered.Path, out _) && recovered.Kind == RecoveredKind.WholeFile &&
                        ThnEdits.NewCutscenePathProblem(ActiveMod, recovered.Path) == null)
                        NewCutsceneDocument(VfsPath.Normalize(recovered.Path)!);
                    var cutscene = scope.Cutscene(recovered.Path, absent: true);
                    // Only a new cutscene has a whole file without text: the delete after an undo of New cutscene.
                    if (cutscene.SourceHash != recovered.KnownHash ||
                        cutscene.IsWholeFile != (recovered.Kind == RecoveredKind.WholeFile) ||
                        recovered is { Kind: RecoveredKind.WholeFile, Text: null } && cutscene.Kind != ThnFileKind.NewHere)
                    {
                        problems.Add(Diagnostic.Error(recovered.Path, ModChangedMessage));
                        continue;
                    }
                    var reopened = cutscene.Reopen(recovered.Text == null ? null : Encoding.ASCII.GetBytes(recovered.Text), file);
                    if (reopened.ReadOnlyReason != null)
                        problems.Add(Diagnostic.Error(recovered.Path, reopened.ReadOnlyReason));
                    else
                        cutscene.Restore(reopened.State);
                    continue;
                }
                // A new script or a new file of the mod folder has no file when the earlier session did not save it. So
                // the session makes its document first (decision D680).
                if (recovered is { Kind: RecoveredKind.WholeFile, KnownHash: null } && OpenDocument(recovered.Path) == null &&
                    EditDocument.EditsWholeFile(recovered.Path, ActiveMod.Id))
                    NewWholeDocument(recovered.Path);
                var document = scope.Document(recovered.Path);
                if (document.SourceHash != recovered.KnownHash ||
                    recovered.Kind != (document.IsWholeFile ? RecoveredKind.WholeFile : RecoveredKind.Patch))
                {
                    problems.Add(Diagnostic.Error(recovered.Path, ModChangedMessage));
                    continue;
                }
                if (document.IsWholeFile)
                {
                    try
                    {
                        document.Restore(recovered.Text == null
                            ? document.Initial with { Working = [], Exists = false }
                            : document.WholeState(IniDocument.TextEncoding.GetBytes(recovered.Text)));
                    }
                    catch (Exception e) when (e is not InvalidOperationException)
                    {
                        problems.Add(Diagnostic.Error(recovered.Path, e.Message));
                    }
                    continue;
                }
                var diagnostics = new List<Diagnostic>();
                var bytes = recovered.Text == null ? null : Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(recovered.Text)).ToArray();
                var restored = document.Reopen(ActiveMod.Id, file, bytes, diagnostics);
                if (restored.ReadOnlyReason != null)
                    problems.AddRange(diagnostics.Where(IsError));
                else
                    document.Restore(restored.State);
            }
            if (recovery.Text != null)
            {
                if (recovery.Text.KnownHash != textHash)
                    problems.Add(Diagnostic.Error(Path.Combine(ActiveMod.Folder, Mod.StringsFile), ModChangedMessage));
                else
                    scope.Text = recovery.Text.Text;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or
                                       UnauthorizedAccessException)
        {
            problems.Add(Diagnostic.Error(file, e.Message));
        }
        if (problems.Count > 0)
        {
            text = change.Undo(FileAt) ?? text;
            CacheRevision++;
            return problems;
        }
        change.NoteStructural();
        Push(change);
        DiscardRecovery();
        return [];
    }

    /// <summary>Restores the unsaved bytes of a binary file of the mod, or its delete. The bytes come from the file that
    /// the entry names, and their hash must be the hash of the entry.</summary>
    private void RestoreAsset(CommandScope scope, RecoveredFile recovered, List<Diagnostic> problems)
    {
        // A binary file of the mod never replaces a file of the lower layer.
        if (LowerLayerHas(recovered.Path))
        {
            problems.Add(Diagnostic.Error(recovered.Path, "The base data or a lower mod now has a file at this path, so " +
                                                          "the edits do not apply to it."));
            return;
        }
        var asset = scope.Asset(recovered.Path, absent: true);
        if (asset.SourceHash != recovered.KnownHash)
        {
            problems.Add(Diagnostic.Error(recovered.Path, ModChangedMessage));
            return;
        }
        if (recovered.BytesHash is not { } hash)
        {
            asset.Restore(AssetState.Gone);
            return;
        }
        var copy = RecoveryFile.AssetPathOf(ActiveMod!.Folder, hash);
        var bytes = File.Exists(copy) ? File.ReadAllBytes(copy) : null;
        if (bytes == null || ContentHash.Of(bytes) != hash)
        {
            problems.Add(Diagnostic.Error(recovered.Path, "The recovery file has no valid copy of the unsaved bytes of " +
                                                          "this file, so the edits do not apply to it."));
            return;
        }
        asset.Restore(AssetState.Of(bytes));
    }

    /// <summary>Restores the <c>[Data]</c> lines of the mod from the text of their patch (see
    /// <see cref="FreelancerIniData"/>).</summary>
    private void RestoreDataLines(CommandScope scope, RecoveredFile recovered, List<Diagnostic> problems)
    {
        var data = DataLines!;
        if (data.SourceHash != recovered.KnownHash)
        {
            problems.Add(Diagnostic.Error(recovered.Path, ModChangedMessage));
            return;
        }
        if (data.Refusal is { } refusal)
        {
            problems.Add(Diagnostic.Error(recovered.Path, refusal.Message));
            return;
        }
        var restored = recovered.Kind == RecoveredKind.Patch
            ? data.Reopen(recovered.Text == null ? null : IniDocument.TextEncoding.GetBytes(recovered.Text))
            : null;
        if (restored is not { Refusal: null })
        {
            problems.Add(Diagnostic.Error(recovered.Path, "The recovery file has a text for freelancer.ini that is not a " +
                                                          "patch of [Data] lines, so the edits do not apply to it."));
            return;
        }
        scope.DataLines().Restore(restored.State);
    }

    /// <summary>Deletes the recovery file of an earlier session. Does nothing without the lock of the mod.</summary>
    /// <exception cref="IOException">The file could not be deleted.</exception>
    public void DiscardRecovery()
    {
        if (ActiveMod == null || modLock == null)
            return;
        DeleteRecoveryFile();
        HasRecovery = false;
    }

    /// <summary>Deletes the recovery file and the unsaved bytes of the binary files of the mod.</summary>
    private void DeleteRecoveryFile()
    {
        var file = RecoveryFile.PathOf(ActiveMod!.Folder);
        if (File.Exists(file))
            File.Delete(file);
        DeleteRecoveryAssets(keep: new HashSet<string>());
        var folder = Path.GetDirectoryName(file)!;
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    /// <summary>Writes the unsaved bytes of a binary file of the mod for the recovery file, when they are not on the
    /// disk yet.</summary>
    /// <returns>The file of the bytes, or null for a file that does not exist in the state.</returns>
    private string? WriteRecoveryAsset(AssetState state)
    {
        if (state.Hash is not { } hash)
            return null;
        // The name is the hash of the bytes, and an atomic write never leaves a part of a file. So a file with the name
        // has the bytes.
        var copy = RecoveryFile.AssetPathOf(ActiveMod!.Folder, hash);
        if (!File.Exists(copy))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            AtomicFile.WriteAllBytes(copy, state.ToArray()!);
        }
        return copy;
    }

    /// <summary>Deletes the files of unsaved bytes that the recovery file does not name, and their folder when it is
    /// empty.</summary>
    /// <param name="keep">The full paths of the files that the recovery file names.</param>
    private void DeleteRecoveryAssets(IReadOnlySet<string> keep)
    {
        var folder = RecoveryFile.AssetsFolderOf(ActiveMod!.Folder);
        if (!Directory.Exists(folder))
            return;
        foreach (var copy in Directory.EnumerateFiles(folder).Where(f => !keep.Contains(f)).ToList())
            File.Delete(copy);
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    private const string ModChangedMessage =
        "The mod changed after the editor wrote the recovery file, so the edits do not apply to it.";
}
