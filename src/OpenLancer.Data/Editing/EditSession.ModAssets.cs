using System;
using System.Collections.Generic;
using System.IO;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    /// <summary>The binary files of the active mod that the session opened, by their install path (see
    /// <see cref="ModAssetDocument"/>).</summary>
    private readonly Dictionary<string, ModAssetDocument> modAssets = new(VfsPath.Comparer);

    /// <summary>The install paths of the binary files that a command changed, also when an undo took the change
    /// back.</summary>
    private readonly HashSet<string> touchedModAssets = new(VfsPath.Comparer);

    /// <summary>
    /// The bytes of a file in W: the bytes of the binary file of the active mod when the session opened it (see
    /// <see cref="ModAssetDocument"/>), else the bytes of the file of the edit view. Null when W has no file at the
    /// path. It opens no document.
    /// </summary>
    /// <param name="path">An install path in any form.</param>
    /// <exception cref="ArgumentException">The path is not an install path.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be read.</exception>
    internal byte[]? AssetBytes(string path)
    {
        var normal = InstallPaths.TryParse(path) ?? throw new ArgumentException(InstallPaths.Problem(path), nameof(path));
        if (modAssets.TryGetValue(normal, out var asset))
            return asset.State.ToArray();
        return EditViewFiles.FileExists(normal) ? EditViewFiles.ReadAllBytes(normal) : null;
    }

    /// <summary>
    /// The bytes of a file in W at the last save: for a binary file of the active mod that the session opened, its
    /// bytes before the edits that the session did not save (see <see cref="ModAssetDocument.Initial"/>). Else the same
    /// bytes as <see cref="AssetBytes"/>. Null when W had no file at the path.
    /// </summary>
    /// <param name="path">An install path in any form.</param>
    /// <exception cref="ArgumentException">The path is not an install path.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be read.</exception>
    internal byte[]? SavedAssetBytes(string path)
    {
        var normal = InstallPaths.TryParse(path) ?? throw new ArgumentException(InstallPaths.Problem(path), nameof(path));
        return modAssets.TryGetValue(normal, out var asset) ? asset.Initial.ToArray() : AssetBytes(normal);
    }

    /// <summary>What a command does with a binary file of the active mod (see <see cref="EditableAsset"/>).</summary>
    private enum AssetUse
    {
        /// <summary>Makes a new file. W and the lower layer must have no file at the path.</summary>
        New,

        /// <summary>Changes or deletes a file of the active mod that W has.</summary>
        Change,

        /// <summary>Puts back the state of the recovery file. W can have a file at the path or not.</summary>
        Restore,
    }

    /// <summary>
    /// The document of a binary file of the active mod, to change it (see <see cref="CommandScope.NewAsset"/> and
    /// <see cref="CommandScope.Asset"/>). The session opens the document at the first use.
    /// </summary>
    /// <exception cref="ArgumentException">The path is not an install path or not the place of a binary file of the
    /// active mod. To change a file, W must have it.</exception>
    /// <exception cref="InvalidOperationException">The session is read-only or has no active mod. The call also throws
    /// it when the lower layer has a file at the path, or when the active mod is in the OpenLancer repo. For a new file,
    /// it also throws it when W has a file at the path.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be read.</exception>
    private ModAssetDocument EditableAsset(string path, AssetUse use)
    {
        ThrowIfReadOnly();
        var mod = ActiveMod ?? throw new InvalidOperationException(NoActiveModForFile);
        var normal = InstallPaths.TryParse(path) ?? throw new ArgumentException(InstallPaths.Problem(path), nameof(path));
        if (ModAssetDocument.PlaceProblem(normal, mod.Id) is { } place)
            throw new ArgumentException(place, nameof(path));
        if (LowerLayerHas(normal))
            throw new InvalidOperationException("The editor does not replace a file of the game or of a lower mod.");
        if (AssetInRepo(mod) is { } inRepo)
            throw new InvalidOperationException(inRepo);
        var document = ModAsset(normal, mod);
        // The open document tells if W has the file, also a file that a command made or deleted.
        if (use == AssetUse.New && ContentPaths.Taken(this, normal))
            throw new InvalidOperationException(
                $"The game data, a mod or an unsaved edit has a file at {normal}. Use another path.");
        if (use == AssetUse.Change && !document.State.Exists)
            throw new ArgumentException($"The edit view has no file {normal}.", nameof(path));
        return document;
    }

    /// <summary>The document of a binary file of the active mod. Opens it at the first use, and takes the fingerprint
    /// of the path in the lower layer then, so a later file of the lower layer at the path stops the save.</summary>
    /// <param name="normal">An install path in normal form.</param>
    private ModAssetDocument ModAsset(string normal, Mod active)
    {
        if (modAssets.TryGetValue(normal, out var document))
            return document;
        // The key has the letter case of the files, as the key of an INI document has.
        normal = LetterCaseOfFiles(normal);
        inputs.Remember(normal, lower);
        document = ModAssetDocument.Open(normal, active.Files.GetValueOrDefault(normal));
        modAssets[normal] = document;
        return document;
    }
}
