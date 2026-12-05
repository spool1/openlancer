using System;
using System.IO;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Editing;

/// <summary>
/// The state of a binary file of the mod: its bytes, or "gone" for a file that does not exist. The state is immutable.
/// It keeps a copy of the bytes that it gets, and gives a copy. Two states are equal when they have the same content
/// (the SHA-256 of the bytes), so <see cref="ChangeSet.ChangesState"/> compares the content and not the arrays.
/// </summary>
internal sealed record AssetState : IFileState
{
    private readonly byte[]? bytes;

    private AssetState(byte[]? bytes)
    {
        this.bytes = bytes;
        Hash = bytes == null ? null : ContentHash.Of(bytes);
    }

    /// <summary>The state of a file that does not exist.</summary>
    public static AssetState Gone { get; } = new((byte[]?)null);

    /// <summary>The state of a file with a copy of some bytes.</summary>
    public static AssetState Of(ReadOnlySpan<byte> content) => new(content.ToArray());

    /// <summary>True when the file exists in this state.</summary>
    public bool Exists => bytes != null;

    /// <summary>The SHA-256 of the bytes (see <see cref="ContentHash"/>), or null for a file that does not
    /// exist.</summary>
    public string? Hash { get; }

    /// <summary>A copy of the bytes, or null for a file that does not exist.</summary>
    public byte[]? ToArray() => bytes?.Clone() as byte[];

    public bool Equals(AssetState? other) =>
        other is not null && string.Equals(Hash, other.Hash, StringComparison.Ordinal);

    public override int GetHashCode() => Hash == null ? 0 : StringComparer.Ordinal.GetHashCode(Hash);
}

/// <summary>
/// A binary file of the active mod, for example a voice bank or a sound file: a file of the edit session beside the
/// INI files (<see cref="EditDocument"/>), the cutscenes (<see cref="ThnDocument"/>) and the editor files
/// (<see cref="ModFileDocument"/>). The edit history and the save transaction cover it, so one undo step can change
/// INI files, cutscenes, editor files and binary files together.
/// </summary>
/// <remarks>
/// <para>The key of the file in the session is its install path in <see cref="VfsPath.Normalize"/> form. A binary file
/// is never an INI file or a cutscene, so the key never names a document or a cutscene of the session.</para>
/// <para>A binary file of the active mod is a voice bank, <c>DATA\AUDIO\&lt;name&gt;.utf</c>, or a file below the folder
/// of the mod, <c>DATA\MODS\&lt;mod id&gt;</c> (see <see cref="PlaceProblem"/>). The games read a voice bank only from
/// <c>DATA\AUDIO</c>.</para>
/// <para>A command gets the new bytes from its caller and puts them into a new state. It never changes a state in
/// place. A save writes the file into the <c>files</c> folder of the mod, or deletes it for a state that is
/// gone.</para>
/// </remarks>
internal sealed class ModAssetDocument : IEditFile
{
    /// <summary>The folder of the voice banks, as an install path with <c>\</c> at its end.</summary>
    private const string BankFolder = @"DATA\AUDIO\";

    /// <summary>The extension of a voice bank.</summary>
    private const string BankExtension = ".utf";

    private AssetState state;

    private ModAssetDocument(string path, AssetState state, string? sourceHash)
    {
        Path = path;
        this.state = state;
        Initial = state;
        SourceHash = sourceHash;
    }

    /// <summary>The install path in <see cref="VfsPath.Normalize"/> form. It is the key of the file in the
    /// session.</summary>
    public string Path { get; }

    public AssetState State => state;

    IFileState IEditFile.State => state;

    /// <summary>The state when the session opened the file, or after the last save. Its
    /// <see cref="AssetState.Exists"/> tells if the file was on the disk then.</summary>
    public AssetState Initial { get; }

    /// <summary>The hash of the file on the disk when the session read it (see <see cref="ContentHash"/>), or null when
    /// it did not exist. The save compares it with the file on the disk.</summary>
    public string? SourceHash { get; }

    /// <summary>True when a save writes or deletes the file.</summary>
    public bool HasChanges => !state.Equals(Initial);

    /// <summary>A copy of the bytes that a save writes, or null for a file that does not exist.</summary>
    public byte[]? Bytes => state.ToArray();

    public void Restore(AssetState restored) => state = restored;

    void IEditFile.Restore(IFileState restored) => Restore((AssetState)restored);

    /// <summary>
    /// Why an install path cannot be the path of a binary file of a mod, as a message, or null when it can. A binary
    /// file is a voice bank directly in <c>DATA\AUDIO</c>, or a file below <c>DATA\MODS\&lt;mod id&gt;</c>. It is not an
    /// INI file or a cutscene.
    /// </summary>
    /// <param name="normal">An install path in normal form.</param>
    public static string? PlaceProblem(string normal, string modId)
    {
        if (normal.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ||
            normal.EndsWith(".thn", StringComparison.OrdinalIgnoreCase))
            return $"{normal} is an INI file or a cutscene. The editor changes such a file through its sections or " +
                   "its cutscene commands.";
        return IsBankPath(normal) || ContentPaths.IsOwnFile(normal, modId)
            ? null
            : $@"{normal} is not a place of a binary file of the mod. A voice bank goes into DATA\AUDIO as a .utf file. " +
              $"Another binary file goes into the folder {ContentPaths.OwnFolder(modId)} of the active mod.";
    }

    /// <summary>True when an install path in normal form is a place of a voice bank: a <c>.utf</c> file directly in
    /// <c>DATA\AUDIO</c>.</summary>
    internal static bool IsBankPath(string normal) =>
        normal.Length > BankFolder.Length + BankExtension.Length &&
        normal.StartsWith(BankFolder, StringComparison.OrdinalIgnoreCase) &&
        normal.IndexOf('\\', BankFolder.Length) < 0 &&
        normal.EndsWith(BankExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the file of the active mod at an install path.</summary>
    /// <param name="normal">The install path in normal form.</param>
    /// <param name="file">The file on the disk, or null when the active mod has no file at the path.</param>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be read.</exception>
    public static ModAssetDocument Open(string normal, string? file) =>
        From(normal, file != null && File.Exists(file) ? File.ReadAllBytes(file) : null);

    /// <summary>The document that the bytes of a save give, so that its state is what a reload gives.</summary>
    /// <param name="content">The saved bytes, or null for a deleted file.</param>
    public ModAssetDocument Reopen(byte[]? content) => From(Path, content);

    private static ModAssetDocument From(string normal, byte[]? bytes)
    {
        var read = bytes == null ? AssetState.Gone : AssetState.Of(bytes);
        return new ModAssetDocument(normal, read, read.Hash);
    }
}
