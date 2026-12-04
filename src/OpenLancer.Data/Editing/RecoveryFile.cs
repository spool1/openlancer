using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;

namespace OpenLancer.Data.Editing;

/// <summary>What the text of a recovered file is.</summary>
internal enum RecoveredKind
{
    /// <summary>A patch of an INI file or a THN patch of a cutscene.</summary>
    Patch,

    /// <summary>The whole file of a cutscene, or a whole INI file of the kind "whole file", that the active mod
    /// has.</summary>
    WholeFile,

    /// <summary>An editor file of the active mod (see <see cref="ModFileDocument"/>). Its path is relative to the mod
    /// folder. Format 3 adds it.</summary>
    ModFile,

    /// <summary>A binary file of the active mod (see <see cref="ModAssetDocument"/>). The recovery file keeps its bytes
    /// in a file of its own (see <see cref="RecoveryFile.AssetPathOf"/>). Format 4 adds it.</summary>
    Asset,
}

/// <summary>The file of the active mod that unsaved edits give for one install path or one editor file.</summary>
/// <param name="Path">The install path, in <see cref="VfsPath.Normalize"/> form. For an editor file, the path relative
/// to the mod folder, in the form of <see cref="ModFileDocument.Normalize"/>.</param>
/// <param name="KnownHash">The hash of the file of the mod that the edits change (see <see cref="ContentHash"/>), or
/// null when the mod had no such file.</param>
/// <param name="Text">The text of the file, or null for no patch. A whole file without text is the delete of a new
/// cutscene: an undo of New cutscene after its save (section 5.4 of the M8b design). An editor file without text is
/// the delete of the file. A binary file has no text. The patch at <c>EXE\freelancer.ini</c> holds the <c>[Data]</c>
/// lines of the mod (see <see cref="FreelancerIniData"/>).</param>
/// <param name="BytesHash">Only for a binary file: the hash of its unsaved bytes, which is also the name of the file that
/// keeps them (see <see cref="RecoveryFile.AssetPathOf"/>). Null for the delete of the file.</param>
internal sealed record RecoveredFile(
    string Path,
    RecoveredKind Kind,
    string? KnownHash,
    string? Text,
    string? BytesHash = null);

/// <summary>The text of the mod with unsaved edits.</summary>
/// <param name="KnownHash">The hash of the strings.json file that the edits change, or null when there was none.</param>
internal sealed record RecoveredText(string? KnownHash, ModText Text);

/// <summary>
/// The unsaved edits of an editor session, in <c>.olsave\recovery.json</c> of the active mod. The editor keeps this
/// file while it has unsaved edits, and offers to restore them at the next open (decision D8). A close of the window
/// asks to save the edits first (roadmap decision D78), so the file is for a crash or a kill of the editor. Don't Save
/// at the close deletes the file.
/// </summary>
/// <remarks>
/// <para>The file holds the text that a save would write for each changed file, and the text of the mod. Each part
/// also holds the hash of the file on disk that the edits change. When a file of the mod changes after the editor
/// wrote the recovery file, the edits do not apply to it any more.</para>
/// <para>Format 2 adds the cutscenes: the THN patch or the whole file of each, with its kind. Format 1 holds only
/// INI patches. Format 3 adds the editor files of the mod with the kind <c>modfile</c>, and the whole INI files of the
/// mission files with the kind <c>file</c> (section 6.8 of the M6b design). Format 4 adds the binary files of the mod
/// with the kind <c>asset</c>. The editor reads formats 1 to 4. It writes the lowest format that can hold the entries,
/// so that an earlier editor can restore the file.</para>
/// <para>JSON is not a good place for the bytes of a binary file. So the editor writes the unsaved bytes of each binary
/// file to <c>.olsave\recovery-assets\&lt;hash&gt;.bin</c>, and the entry names the hash. The <c>[Data]</c> lines of
/// the mod need no new kind: they are the patch at <c>EXE\freelancer.ini</c>.</para>
/// </remarks>
internal sealed record RecoveryFile(IReadOnlyList<RecoveredFile> Files, RecoveredText? Text)
{
    public const string FileName = "recovery.json";

    /// <summary>The folder in <c>.olsave</c> that keeps the unsaved bytes of the binary files of the mod.</summary>
    public const string AssetsFolderName = "recovery-assets";

    private const string AssetExtension = ".bin";
    private const int FormatVersion = 4;
    private const int ModFilesVersion = 3;
    private const int CutscenesVersion = 2;
    private const int PatchesOnlyVersion = 1;
    private const string PatchKind = "patch";
    private const string WholeFileKind = "file";
    private const string ModFileKind = "modfile";
    private const string AssetKind = "asset";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string PathOf(string modFolder) => System.IO.Path.Combine(modFolder, SaveTransaction.FolderName, FileName);

    /// <summary>The folder that keeps the unsaved bytes of the binary files of the mod.</summary>
    public static string AssetsFolderOf(string modFolder) =>
        System.IO.Path.Combine(modFolder, SaveTransaction.FolderName, AssetsFolderName);

    /// <summary>The file that keeps unsaved bytes with a hash (see <see cref="ContentHash"/>).</summary>
    public static string AssetPathOf(string modFolder, string bytesHash) =>
        System.IO.Path.Combine(AssetsFolderOf(modFolder), bytesHash + AssetExtension);

    /// <summary>True for a hash of <see cref="ContentHash"/>: 64 hex digits in lowercase. Only such a name goes into a
    /// path, so an entry cannot name a file outside <see cref="AssetsFolderOf"/>.</summary>
    private static bool IsHash(string text) =>
        text.Length == 64 && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <exception cref="InvalidDataException">The file is not a valid recovery file.</exception>
    public static RecoveryFile Read(string path)
    {
        FileJson? json;
        try
        {
            json = JsonSerializer.Deserialize<FileJson>(File.ReadAllBytes(path), JsonOptions);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{path}: {e.Message}", e);
        }
        var entries = json?.FormatVersion switch
        {
            PatchesOnlyVersion when json.Files == null && (json.Patches ?? []).All(p => p.Kind == null) => json.Patches ?? [],
            >= CutscenesVersion and <= FormatVersion when json.Patches == null &&
                                                          (json.Files ?? []).All(f => VersionOf(f) <= json.FormatVersion)
                => json.Files ?? [],
            _ => null,
        };
        var files = entries?.Select(Recovered).ToList();
        if (json == null || files == null || files.Any(f => f == null))
            throw new InvalidDataException($"{path}: this is not a recovery file of this editor version.");
        var text = json.Text == null
            ? null
            : new RecoveredText(json.Text.KnownHash, ModText.From(json.Text.Strings ?? new(), json.Text.Infocards ?? new()));
        if (text != null && text.Text.Strings.Concat(text.Text.Infocards)
                .Any(e => !ModStrings.IsValidKey(e.Key) || string.IsNullOrEmpty(e.Value)))
            throw new InvalidDataException($"{path}: a text key or a text is not valid.");
        return new RecoveryFile(files!, text);
    }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(new FileJson
    {
        FormatVersion = Files.Any(f => f.Kind == RecoveredKind.Asset) ? FormatVersion
            : Files.Any(NeedsFormat3) ? ModFilesVersion
            : CutscenesVersion,
        Files = Files.Select(f => new FileEntryJson
        {
            Path = f.Path,
            Kind = f.Kind switch
            {
                RecoveredKind.WholeFile => WholeFileKind,
                RecoveredKind.ModFile => ModFileKind,
                RecoveredKind.Asset => AssetKind,
                _ => PatchKind,
            },
            KnownHash = f.KnownHash,
            Text = f.Text,
            BytesHash = f.BytesHash,
        }).ToList(),
        Text = Text == null
            ? null
            : new TextJson
            {
                KnownHash = Text.KnownHash,
                Strings = new Dictionary<string, string>(Text.Text.Strings),
                Infocards = new Dictionary<string, string>(Text.Text.Infocards),
            },
    }, JsonOptions);

    /// <summary>True for an entry that format 2 cannot hold: an editor file, or a whole INI file.</summary>
    private static bool NeedsFormat3(RecoveredFile file) =>
        file.Kind == RecoveredKind.ModFile ||
        file.Kind == RecoveredKind.WholeFile && !file.Path.EndsWith(".thn", StringComparison.OrdinalIgnoreCase);

    /// <summary>The lowest format that can hold an entry. Format 2 also reads a whole INI file, as the editor of format
    /// 2 did.</summary>
    private static int VersionOf(FileEntryJson entry) => entry.Kind switch
    {
        ModFileKind => ModFilesVersion,
        AssetKind => FormatVersion,
        _ => CutscenesVersion,
    };

    /// <summary>An entry as a recovered file, or null when it is not valid. An entry without a kind is a patch, as in
    /// format 1. The path of an editor file must be in its folders, and the path of another file must be an install
    /// path. Only a binary file has the hash of its bytes, and it has no text.</summary>
    private static RecoveredFile? Recovered(FileEntryJson entry)
    {
        RecoveredKind? kind = entry.Kind switch
        {
            null or PatchKind => RecoveredKind.Patch,
            WholeFileKind => RecoveredKind.WholeFile,
            ModFileKind => RecoveredKind.ModFile,
            AssetKind => RecoveredKind.Asset,
            _ => null,
        };
        if (kind is not { } k || entry.Path == null)
            return null;
        var valid = k == RecoveredKind.Asset
            ? entry.Text == null && (entry.BytesHash == null || IsHash(entry.BytesHash))
            : entry.BytesHash == null;
        var normal = k == RecoveredKind.ModFile ? ModFileDocument.Normalize(entry.Path) : Commands.InstallPaths.TryParse(entry.Path);
        return valid && normal == entry.Path
            ? new RecoveredFile(entry.Path, k, entry.KnownHash, entry.Text, entry.BytesHash)
            : null;
    }

    private sealed class FileJson
    {
        public int FormatVersion { get; set; }

        /// <summary>The entries of format 1.</summary>
        public List<FileEntryJson>? Patches { get; set; }

        /// <summary>The entries of formats 2 to 4.</summary>
        public List<FileEntryJson>? Files { get; set; }

        public TextJson? Text { get; set; }
    }

    private sealed class FileEntryJson
    {
        public string? Path { get; set; }
        public string? Kind { get; set; }
        public string? KnownHash { get; set; }
        public string? Text { get; set; }

        /// <summary>Only in format 4, so an entry of an earlier format has no such key.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BytesHash { get; set; }
    }

    private sealed class TextJson
    {
        public string? KnownHash { get; set; }
        public Dictionary<string, string>? Strings { get; set; }
        public Dictionary<string, string>? Infocards { get; set; }
    }
}
