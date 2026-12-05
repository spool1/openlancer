using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The audio import folder of a profile. An agent tool reads an audio file only from this folder. This is the one
/// exception to the rule that no tool takes a path on the disk. The default folder is <c>import\audio</c> next to the
/// profile file. A name of a file in this folder follows the rules of <see cref="InstallPaths"/> and has no <c>..</c>
/// part. It has only the characters and the part lengths that Windows allows in a file name. The final path must stay
/// in the folder and go through no reparse point (a junction or a symbolic link). So an agent cannot read other files
/// of the user.
/// </summary>
public sealed class AudioFolder
{
    /// <summary>The detail code of a name that is not a name in the folder.</summary>
    public const string PathNotAllowed = "AudioPathNotAllowed";

    /// <summary>The detail code of a name with no file in the folder.</summary>
    public const string Missing = "AudioMissing";

    /// <summary>The characters that Windows does not allow in a file name and that <see cref="InstallPaths"/> does not
    /// refuse. Windows gives an error for such a name, not "no such file".</summary>
    private static readonly char[] NameCharsNotAllowed = ['"', '<', '>', '|', '?', '*'];

    /// <summary>The longest part of a path that Windows allows, in UTF-16 code units.</summary>
    private const int MaxPartLength = 255;

    /// <summary>The default folder, relative to the folder of the profile file.</summary>
    public static readonly string DefaultFolder = Path.Combine("import", "audio");

    /// <param name="profilePath">The path of the profile file.</param>
    /// <param name="folder">The import folder, or null or a blank text for <see cref="DefaultFolder"/>. A relative
    /// folder is relative to the folder of the profile file. A blank text does not give the folder of the profile
    /// file, because the agent could then read the files of each mod of the profile.</param>
    public AudioFolder(string profilePath, string? folder = null)
    {
        var profileFolder = Path.GetDirectoryName(Path.GetFullPath(profilePath))!;
        FullPath = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder, profileFolder));
    }

    /// <summary>The absolute path of the folder.</summary>
    public string FullPath { get; }

    /// <summary>
    /// Reads an audio file of the folder. The name of the result is the name in the normal form of
    /// <see cref="VfsPath.Normalize"/>, and the result has the SHA-256 and the size for the audit line.
    /// </summary>
    /// <param name="audioFile">A file name or a relative path in the folder, for example <c>vane\line_01.ogg</c>.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> <see cref="PathNotAllowed"/>: the
    /// name has a drive, a <c>:</c>, a root, a <c>..</c> part, a device name, a character that Windows does not allow
    /// in a file name or a part longer than 255 characters. Or the path leaves the folder or goes through a reparse
    /// point. <see cref="EditErrorKind.NotFound"/> <see cref="Missing"/>: the folder has no such file.
    /// <see cref="EditErrorKind.InvalidValue"/> <see cref="AudioImport.Unreadable"/>: the extension is not in
    /// <see cref="AudioImport.Extensions"/>, or the file does not open. <see cref="EditErrorKind.Limit"/>
    /// <see cref="AudioImport.TooLarge"/>: the file is larger than <see cref="AudioImport.MaxInputBytes"/>.</exception>
    public AudioSource Read(string? audioFile)
    {
        if (audioFile == null || audioFile.Split('\\', '/').Contains("..") || audioFile.IndexOfAny(NameCharsNotAllowed) >= 0)
            throw NotAllowed();
        if (InstallPaths.Problem(audioFile) != null)
            throw NotAllowed(PartRule(audioFile));
        var name = VfsPath.Normalize(audioFile)!;
        if (name.Split('\\').Any(part => part.Length > MaxPartLength))
            throw NotAllowed();
        if (AudioImport.ExtensionProblem(name) is { } extension)
            throw new EditException(extension);
        var path = Path.GetFullPath(Path.Combine(FullPath, name));
        // A drive root keeps its separator at the end, so add one only when the folder has none.
        var inside = Path.EndsInDirectorySeparator(FullPath) ? FullPath : FullPath + Path.DirectorySeparatorChar;
        if (!path.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            throw NotAllowed();

        // GetAttributes gives the attributes of a link itself, so a link to a file or a folder outside shows here.
        var part = FullPath;
        foreach (var step in name.Split('\\'))
        {
            part = Path.Combine(part, step);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(part);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                throw MissingFile(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw VoiceCommands.NotOpened(name, e);
            }
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw NotAllowed();
            if (part.Length == path.Length && attributes.HasFlag(FileAttributes.Directory))
                throw MissingFile(name);
        }
        return VoiceCommands.ReadFile(path, name);
    }

    /// <summary>
    /// The files of the folder and of its subfolders, ordered by name without letter case. The list leaves out hidden
    /// files, system files and links. It does not go into a linked folder, because <see cref="Read"/> refuses a link. A
    /// folder that does not exist has no files.
    /// </summary>
    public IReadOnlyList<AudioFolderFile> Files()
    {
        if (!Directory.Exists(FullPath))
            return [];
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        return new DirectoryInfo(FullPath).EnumerateFiles("*", options)
            .Select(f => new AudioFolderFile(VfsPath.Normalize(Path.GetRelativePath(FullPath, f.FullName))!, f.Length))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The rule of <see cref="InstallPaths.PartProblem"/> that a part of the name breaks, or null. A file of
    /// the folder can have such a name, for example <c>.take1.wav</c>, so its row then names the rule.</summary>
    private static string? PartRule(string audioFile) =>
        VfsPath.Normalize(audioFile)?.Split('\\').Where(part => part.Length > 0).Select(InstallPaths.PartProblem)
            .FirstOrDefault(problem => problem != null);

    /// <param name="rule">The rule that a part of the name breaks, or null for a name that is not a name inside the
    /// folder.</param>
    private EditException NotAllowed(string? rule = null) =>
        new(new EditError(EditErrorKind.InvalidArgument, PathNotAllowed, rule == null
            ? $"The audio file must be a name inside the import folder {FullPath}, with no drive, no '..' and no link. Copy the file there, then call the tool again."
            : $"OpenLancer cannot read an audio file with this name. {rule} Rename the file in the import folder, then call the tool again."));

    private static EditException MissingFile(string name) =>
        new(new EditError(EditErrorKind.NotFound, Missing,
            $"The import folder has no file {name}. list_audio_files gives the files."));
}

/// <summary>A file of the audio import folder.</summary>
/// <param name="Name">The name for <c>audio_file</c>: the path in the folder, with <c>\</c> between the parts.</param>
/// <param name="Size">The size in bytes.</param>
public sealed record AudioFolderFile(string Name, long Size);
