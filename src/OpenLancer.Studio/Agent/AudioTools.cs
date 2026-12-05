using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Runtime.Audio;

namespace OpenLancer.Studio.Agent;

/// <summary>The audio files of the import folder (tool <c>list_audio_files</c>).</summary>
/// <param name="Folder">The absolute path of the import folder.</param>
/// <param name="Rows">The files of the page.</param>
/// <param name="Total">The number of files of all pages.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last page.</param>
internal sealed record AudioFilesView(string Folder, IReadOnlyList<AudioFileRow> Rows, int Total, string? NextCursor);

/// <summary>A file of the import folder. A file that OpenLancer cannot read has only its name, its size and the
/// reason.</summary>
/// <param name="Name">The name for <c>audio_file</c>: the path in the folder.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Seconds">The length of the audio, or null.</param>
/// <param name="Channels">The channels, or null.</param>
/// <param name="SampleRate">The sample rate in Hz, or null.</param>
/// <param name="Format">The container and the codec, for example <c>ogg_vorbis</c>, or null.</param>
/// <param name="Readable">True when OpenLancer can read the file.</param>
/// <param name="Reason">Why OpenLancer cannot read the file, or null.</param>
internal sealed record AudioFileRow(string Name, long Size, double? Seconds, int? Channels, int? SampleRate,
    string? Format, bool Readable, string? Reason);

/// <summary>
/// The agent tools of the audio files (section E of the dialogue design). A tool reads an audio file only from the
/// import folder of the profile (<see cref="AudioFolder"/>).
/// </summary>
internal static class AudioTools
{
    /// <summary>
    /// One page of the files of the import folder, with the facts of each file that the engine decoder reads. A file
    /// that it cannot read is a row with the reason, not an error. The session part only finds the folder and checks
    /// the limit. The tail lists the folder, takes the page and decodes the files of the page on a thread of its own
    /// (<see cref="OwnThread"/>), because the folder can be large and a decode of a large file takes time. The tail
    /// reads only the folder, the arguments and the limits, not the session.
    /// </summary>
    public static ToolStep ListAudioFiles(ToolCall call)
    {
        var folder = call.ImportFolder;
        var text = call.Args.Text("text");
        call.RowLimit();
        return ToolStep.Then(cancel => OwnThread.Run(() =>
        {
            var page = call.Paged(folder.Files().Where(f => ToolCall.Matches(text, f.Name)).ToList(), file => file);
            var rows = new List<AudioFileRow>();
            foreach (var file in page.Rows)
            {
                cancel.ThrowIfCancellationRequested();
                rows.Add(Row(folder, file));
            }
            return ToolResult.Of(new AudioFilesView(folder.FullPath, rows, page.Total, page.NextCursor));
        }, cancel));
    }

    /// <summary>The row of a file: the facts of the decoder, or the reason of the refusal of
    /// <see cref="AudioFolder.Read"/> or of the decoder.</summary>
    private static AudioFileRow Row(AudioFolder folder, AudioFolderFile file)
    {
        AudioFacts? facts;
        EditError? refusal;
        try
        {
            facts = AudioImport.Describe(folder.Read(file.Name), out refusal);
        }
        catch (EditException e)
        {
            (facts, refusal) = (null, e.Error);
        }
        return facts != null
            ? new AudioFileRow(file.Name, file.Size, Math.Round(facts.Seconds, 3), facts.Channels, facts.SampleRate,
                facts.Format, true, null)
            : new AudioFileRow(file.Name, file.Size, null, null, null, null, false, refusal!.Message);
    }
}
