using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Audio;

/// <summary>
/// The save checks of the voices files, the voice banks and the sounds files. For the save gate, a check reports only a
/// section, a bank or a line that the active mod adds or changes. <see cref="ProblemsOf"/> reports each problem of one
/// voice. Each message tells what the game does with the data.
/// </summary>
/// <remarks>
/// <para>The checks give an error for each of these problems:</para>
/// <list type="bullet">
/// <item>A <c>[Voice]</c> with the nickname of an earlier voice, also with another letter case. The game drops the
/// comm lines of the second voice.</item>
/// <item>An <c>extend</c> of a voice that no earlier voices file has. The game drops these comm lines.</item>
/// <item>Two comm lines of one voice with the same name or the same FLHash. The game plays only the first one.</item>
/// <item>A comm line of a voice without a bank, and without a <c>file</c> value. The line is silent.</item>
/// <item>A comm line whose bank has no leaf for it. The line is silent.</item>
/// <item>A leaf or a WAV file that the game cannot play (see <see cref="WavProblem"/>). A bank of the active mod that
/// the game does not read (see <see cref="VoiceBankFormat"/>).</item>
/// <item>A <c>script</c> or <c>file</c> line of a voices file without a value. The game reads a text from it and can
/// close.</item>
/// <item>A sound that names a file that no layer has. The same for a <c>file</c> value of a comm line of a voice
/// without a bank. The game plays nothing for it.</item>
/// <item>A sound type that the game does not know. The game logs a line and keeps the default type.</item>
/// </list>
/// <para>The checks give a warning for each of these problems:</para>
/// <list type="bullet">
/// <item>A bank of the active mod with a leaf that no comm line of its voice names. The packages ship the leaf
/// anyway.</item>
/// <item>A comm line whose name another voice also has. A trigger that waits for the line starts after either
/// line.</item>
/// <item>A comm line of a voice without a bank that plays from a loose <c>file</c> value. OpenLancer Play plays only
/// the bank.</item>
/// </list>
/// <para>The mission checks give the problems of the comm lines of a mission script (see
/// <see cref="SpeakerVoices"/>).</para>
/// <para>The key rule of the base game: a problem that the base game has too is a warning with the origin base game,
/// so it does not stop the save. That is true when each line that the problem reads comes from the base game (see
/// <see cref="EditSession.IsBaseGameKey"/>). Each file that it reads must also come from the lower layer. For example,
/// the active mod changes the face of a voice of the base game. A comm line of that voice has no audio in the base game
/// too.</para>
/// </remarks>
internal static class VoiceChecks
{
    /// <summary>The highest sample rate that the retail WAV reader keeps. It puts the rate in a 16-bit field.</summary>
    public const int MaxSampleRate = 65535;

    private const int PcmTag = 1;

    private const int Mp3Tag = 0x55;

    /// <summary>The sound types that the game knows, without letter case.</summary>
    private static readonly string[] SoundTypes = ["normal", "interface", "voice", "music", "ambience"];

    /// <summary>
    /// The errors and the warnings of the voices, the comm lines, the banks and the sounds that the active mod adds or
    /// changes, for the save gate. A problem of the base game is a warning with the origin base game. Empty without an
    /// active mod.
    /// </summary>
    public static IReadOnlyList<Diagnostic> SaveProblems(EditSession session)
    {
        if (session.ActiveMod == null)
            return [];
        var checker = new Checker(session, onlyActiveMod: true);
        return checker.Run()
            .Select(f => checker.IsBaseGame(f) ? EditSession.BaseGameWarning(f.Problem) : f.Problem)
            .ToList();
    }

    /// <summary>
    /// The errors and the warnings of one voice, also of a voice of the base game or of a lower mod: its sections, its
    /// comm lines, its bank, and each section of the voices files that names the voice and that the game drops. A
    /// problem of the base game is a warning with the origin base game. The agent tool <c>get_voice</c> gives them.
    /// </summary>
    internal static IReadOnlyList<Diagnostic> ProblemsOf(EditSession session, Voice voice)
    {
        var checker = new Checker(session, onlyActiveMod: false, voice);
        return checker.Run()
            .Select(f => checker.IsBaseGame(f) ? EditSession.BaseGameWarning(f.Problem) : f.Problem)
            .ToList();
    }

    /// <summary>Each error of the voices, the banks and the sounds of W, also of the lower layer. The retail tests read
    /// it to prove that the checks report no error that the games do not have. It gives no warnings.</summary>
    internal static IReadOnlyList<Diagnostic> AllErrors(EditSession session) =>
        new Checker(session, onlyActiveMod: false).Run().Select(f => f.Problem)
            .Where(p => p.Severity == DiagnosticSeverity.Error).ToList();

    /// <summary>
    /// Why the game cannot play the bytes of a WAV file, or null when it can. The game reads a RIFF WAVE file with a
    /// <c>fmt</c> chunk and a <c>data</c> chunk. It plays PCM (format tag 0x1) and MP3 (0x55) at a sample rate of
    /// <see cref="MaxSampleRate"/> or less.
    /// </summary>
    internal static string? WavProblem(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav[8..12].SequenceEqual("WAVE"u8))
            return "The file is not a RIFF WAV file.";
        int? tag = null;
        uint rate = 0;
        var data = false;
        for (long at = 12; at + 8 <= wav.Length && (tag == null || !data);)
        {
            var id = wav.Slice((int)at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(wav[((int)at + 4)..]);
            var body = at + 8;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body + 16 > wav.Length)
                    return "The fmt chunk of the WAV file is too short.";
                tag = BinaryPrimitives.ReadUInt16LittleEndian(wav[(int)body..]);
                rate = BinaryPrimitives.ReadUInt32LittleEndian(wav[((int)body + 4)..]);
            }
            else if (id.SequenceEqual("data"u8))
                data = true;
            // A chunk with an odd size has one byte of padding.
            at = body + size + (size & 1);
        }
        if (tag is not { } format)
            return "The WAV file has no fmt chunk.";
        if (!data)
            return "The WAV file has no data chunk.";
        if (format != PcmTag && format != Mp3Tag)
            return $"The WAV file has the format tag 0x{format:X}. The game plays only PCM (0x1) and MP3 (0x55).";
        if (rate > MaxSampleRate)
            return $"The WAV file has the sample rate {rate.ToString("N0", CultureInfo.InvariantCulture)} Hz. " +
                   $"The game reads at most {MaxSampleRate.ToString("N0", CultureInfo.InvariantCulture)} Hz.";
        return null;
    }

    /// <summary>A problem and what it reads, for the base-game rule.</summary>
    /// <param name="Problem">The error or the warning.</param>
    /// <param name="Keys">The lines that the problem reads: each section and the name of its lines.</param>
    /// <param name="Files">The install paths of the banks and the WAV files that the problem reads, also of a file that
    /// W does not have.</param>
    private sealed record Finding(Diagnostic Problem, IReadOnlyList<(SectionRef Section, string Key)> Keys,
        IReadOnlyList<string> Files);

    /// <summary>The checks of one run.</summary>
    /// <param name="onlyActiveMod">True to check only what the active mod adds or changes.</param>
    /// <param name="only">The voice to check, or null to check all voices and the sounds files. With a voice, the run
    /// checks only the sections whose voice name has the FLHash of the voice, and it reads the bytes of its
    /// bank.</param>
    private sealed class Checker(EditSession session, bool onlyActiveMod, Voice? only = null)
    {
        private readonly HashSet<string> changed = session.ActiveChangedPaths().ToHashSet(VfsPath.Comparer);

        /// <summary>The <c>[Voice]</c> before each comm line, the key of its voice name, and the voice name.</summary>
        private readonly Dictionary<SectionRef, (SectionRef? Head, string HeadKey, string? Owner)> blocks = [];

        private readonly List<Finding> findings = [];

        /// <summary>With <c>only</c>: the <c>[Voice]</c> and <c>[Sound]</c> sections whose voice name has the FLHash of
        /// the voice.</summary>
        private readonly HashSet<SectionRef> ofVoice = [];

        public List<Finding> Run()
        {
            var voicesFiles = session.DataFiles.Paths(EditSession.VoicesRole).ToList();
            if (only != null || !onlyActiveMod || voicesFiles.Any(changed.Contains) ||
                session.ActiveModFiles().Any(ModAssetDocument.IsBankPath))
            {
                foreach (var path in voicesFiles)
                    ReadVoicesFile(path);
                var voices = session.Voices;
                foreach (var drop in voices.Drops)
                    Drop(voices, drop);
                IReadOnlyList<Voice> checkedVoices = only != null ? [only] : voices.Voices;
                foreach (var voice in checkedVoices)
                    Voice(voice);
                SharedLineNames(voices);
            }
            if (only != null)
                return findings;
            foreach (var path in session.DataFiles.Paths(EditSession.SoundsRole))
            {
                if (!onlyActiveMod || changed.Contains(path))
                    SoundsFile(path);
            }
            return findings;
        }

        /// <summary>True when the base game has the problem too (see the base-game rule of
        /// <see cref="VoiceChecks"/>).</summary>
        public bool IsBaseGame(Finding finding) =>
            finding.Keys.All(k => session.IsBaseGameKey(k.Section, k.Key)) &&
            finding.Files.All(p => !session.IsActiveModFile(p) && session.HasFile(p) == session.LowerLayerHas(p));

        /// <summary>True when the run checks the section: a section of the voice that it checks, else a section that the
        /// active mod adds or changes.</summary>
        private bool Changed(SectionRef section) =>
            only != null ? ofVoice.Contains(section)
            : !onlyActiveMod || changed.Contains(section.Path) && session.ChangeState(section) is { IsChanged: true };

        /// <summary>True when the run checks the bytes of a file: a file of the active mod, or each file when the run
        /// checks one voice.</summary>
        private bool Checks(string path) => only != null || !onlyActiveMod || session.IsActiveModFile(path);

        /// <summary>Keeps the block of each comm line, and checks the empty values of the file.</summary>
        private void ReadVoicesFile(string path)
        {
            if (session.Lists.TableOf(path) is not { } table)
                return;
            foreach (var block in session.VoiceFile(table).Blocks)
            {
                SectionRef? head = block.Index >= 0 ? table.Ref(block.Index) : null;
                foreach (var line in block.Lines)
                    blocks[line.Section] = (head, block.Extend != null ? "extend" : "nickname",
                        block.Extend ?? block.Nickname);
                if (only == null || FLHash.CreateID(block.Name) != FLHash.CreateID(only.Nickname))
                    continue;
                if (head is { } voiceSection)
                    ofVoice.Add(voiceSection);
                ofVoice.UnionWith(block.Lines.Select(l => l.Section));
            }
            if (onlyActiveMod && !changed.Contains(path))
                return;
            for (var i = 0; i < table.Working.Count; i++)
            {
                var section = table.Working[i];
                var key = Is(section.Name, "Voice") ? "script" :
                    Is(section.Name, "Sound") || Is(section.Name, "VoiceSound") ? "file" : null;
                var reference = table.Ref(i);
                if (key == null || !Changed(reference))
                    continue;
                for (var e = 0; e < section.Count; e++)
                {
                    var entry = section[e];
                    if (Is(entry.Name, key) && (entry.Count == 0 || Text(entry[0]) == null))
                        Add(reference, $"The line {entry.Name.Trim()} of {Name(section)} in {reference.Path} has no " +
                                       "value. The game reads a text from it and can close.", [(reference, key)], [],
                            key: key, entry: e);
                }
            }
        }

        /// <summary>The problems of a section that the game drops.</summary>
        private void Drop(VoiceIndex voices, VoiceDrop drop)
        {
            switch (drop.Kind)
            {
                case VoiceDropKind.RepeatedVoice when voices.Find(drop.Name) is { } first &&
                                                      (Changed(drop.Section) || Changed(first.Section)):
                    Add(Changed(drop.Section) ? drop.Section : first.Section,
                        $"The voice {drop.Name} is in {first.Section.Path} and in {drop.Section.Path}. The game keeps " +
                        "the first voice and drops each comm line of the second one. Give one voice another name.",
                        [(drop.Section, "nickname"), (first.Section, "nickname")], []);
                    break;
                case VoiceDropKind.UnknownExtend when Changed(drop.Section):
                    Add(drop.Section, $"The voice section in {drop.Section.Path} adds lines to the voice {drop.Name}, " +
                                      "but no earlier voices file has that voice. The game drops these comm lines.",
                        [(drop.Section, "extend")], []);
                    break;
                case VoiceDropKind.RepeatedLine:
                    RepeatedLine(voices, drop);
                    break;
            }
        }

        /// <summary>The problem of a comm line whose voice has an earlier line with the same name or FLHash.</summary>
        private void RepeatedLine(VoiceIndex voices, VoiceDrop drop)
        {
            if (!blocks.TryGetValue(drop.Section, out var block) || block.Owner is not { } owner ||
                voices.Find(owner) is not { } voice || voice.Line(drop.Name) is not { } first ||
                !Changed(drop.Section) && !Changed(first.Section))
                return;
            var message = string.Equals(first.Name, drop.Name, StringComparison.OrdinalIgnoreCase)
                ? $"The voice {voice.Nickname} has the comm line {drop.Name} two times. The game plays only the first " +
                  "one. Remove one line or rename it."
                : $"The comm lines {first.Name} and {drop.Name} of the voice {voice.Nickname} have the same hash. The " +
                  "game plays only the first one. Rename one of them.";
            Add(Changed(drop.Section) ? drop.Section : first.Section, message,
                [(drop.Section, "msg"), (first.Section, "msg"), .. Head(drop.Section), .. Head(first.Section)], []);
        }

        /// <summary>The problems of the audio of a voice: its bank, or the loose files of its lines.</summary>
        private void Voice(Voice voice)
        {
            var bankPath = voice.BankPath;
            var ownBank = bankPath != null && Checks(bankPath);
            var voiceChanged = Changed(voice.Section);
            var lines = voice.Lines.Where(l => voiceChanged || ownBank || Changed(l.Section)).ToList();
            if (lines.Count == 0 && !ownBank)
                return;
            var bankText = VoiceBankFormat.BankPath(voice.Nickname);
            if (voice.Bank is not { Exists: true } bank)
            {
                foreach (var line in lines)
                {
                    (SectionRef, string)[] keys =
                        [(line.Section, "msg"), (line.Section, "file"), .. Head(line.Section), (voice.Section, "nickname")];
                    if (line.File is { } file)
                    {
                        File($"The comm line {line.Name} of the voice {voice.Nickname}", $"the comm line {line.Name}",
                            line.Section, file, keys, [bankPath]);
                        if (session.DataPath(file) is { } path && session.HasFile(path))
                            Add(line.Section, $"The comm line {line.Name} of the voice {voice.Nickname} plays from the " +
                                              $"loose file {file}. The retail games play it, but OpenLancer plays only " +
                                              $"audio in {bankText}.", keys, [bankPath, path],
                                severity: DiagnosticSeverity.Warning);
                    }
                    else
                        Add(line.Section, $"The voice {voice.Nickname} has no file {bankText}, and its comm line " +
                                          $"{line.Name} names no audio file. The line is silent. The game waits 3 s " +
                                          "and then goes on.", keys, [bankPath]);
                }
                return;
            }
            if (bank.Problem is { } problem)
            {
                if (ownBank)
                    Add(voice.Section, Unplayable($"the voice {voice.Nickname}", bankText, problem),
                        [(voice.Section, "nickname")], [bank.Path]);
                else
                    foreach (var line in lines)
                        Add(line.Section, Unplayable($"the comm line {line.Name}", bankText, problem),
                            [(line.Section, "msg"), .. Head(line.Section)], [bank.Path]);
                return;
            }
            foreach (var line in lines.Where(l => !bank.HasLeaf(l.Hash)))
                Add(line.Section, $"The file {bankText} has no audio for the comm line {line.Name}. The line is silent. " +
                                  "The game waits 3 s and then goes on.", [(line.Section, "msg"), .. Head(line.Section)],
                    [bank.Path]);
            if (!ownBank)
                return;
            Leaves(voice, bank.Path, bankText);
            var named = voice.Lines.Select(l => l.Hash).ToHashSet();
            if (bank.Leaves.Any(l => VoiceBankFormat.LeafHash(l) is not { } hash || !named.Contains(hash)))
                Add(voice.Section, $"The file {bankText} has audio that no comm line of the voice {voice.Nickname} " +
                                   "names. The packages ship it anyway.", [(voice.Section, "nickname")], [bank.Path],
                    severity: DiagnosticSeverity.Warning);
        }

        /// <summary>The warnings of the comm lines that the run checks, when another voice has a line with the same
        /// FLHash. The game finds the line that a trigger waits for by its name only.</summary>
        private void SharedLineNames(VoiceIndex voices)
        {
            Dictionary<uint, List<Voice>>? byLine = null;
            foreach (var voice in voices.Voices)
            {
                foreach (var line in voice.Lines.Where(l => Changed(l.Section)))
                {
                    byLine ??= voices.Voices.SelectMany(v => v.Lines.Select(l => (l.Hash, Voice: v)))
                        .GroupBy(p => p.Hash).ToDictionary(g => g.Key, g => g.Select(p => p.Voice).Distinct().ToList());
                    if (byLine[line.Hash].FirstOrDefault(v => !ReferenceEquals(v, voice)) is not { } other)
                        continue;
                    Add(line.Section, $"The comm line {line.Name} is also a line of the voice {other.Nickname}. A " +
                                      $"trigger that waits for {line.Name} starts after either line.",
                        [(line.Section, "msg"), .. Head(line.Section)], [], severity: DiagnosticSeverity.Warning);
                }
            }
        }

        /// <summary>The problems of the leaves of a bank whose bytes the run checks.</summary>
        private void Leaves(Voice voice, string path, string bankText)
        {
            if (Bytes(path) is not { } bytes)
                return;
            using var stream = new MemoryStream(bytes, false);
            var leaves = VoiceBankFormat.ReadLeaves(stream, out var reason);
            if (leaves == null)
            {
                Add(voice.Section, Unplayable($"the voice {voice.Nickname}", bankText, reason!),
                    [(voice.Section, "nickname")], [path]);
                return;
            }
            foreach (var leaf in leaves)
            {
                if (WavProblem(leaf.Wav) is not { } problem)
                    continue;
                var hash = VoiceBankFormat.LeafHash(leaf.Name);
                var line = voice.Lines.FirstOrDefault(l => l.Hash == hash);
                var item = line != null ? $"the comm line {line.Name}" : $"the leaf {leaf.Name}";
                var target = line?.Section ?? voice.Section;
                Add(target, Unplayable(item, bankText, problem), [(target, line != null ? "msg" : "nickname")], [path]);
            }
        }

        /// <summary>The problems of each <c>[Sound]</c> of a sounds file.</summary>
        private void SoundsFile(string path)
        {
            if (session.Lists.TableOf(path) is not { } table)
                return;
            for (var i = 0; i < table.Working.Count; i++)
            {
                var section = table.Working[i];
                var reference = table.Ref(i);
                if (!Is(section.Name, "Sound") || !Changed(reference))
                    continue;
                var nickname = Last(section, "nickname") ?? "";
                for (var e = 0; e < section.Count; e++)
                {
                    var entry = section[e];
                    if (Is(entry.Name, "type") && entry.Count > 0 && Text(entry[0]) is { } type &&
                        !SoundTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
                        Add(reference, $"The sound {nickname} has the type {type}. The game knows only normal, " +
                                       "interface, voice, music and ambience.", [(reference, "type")], [], key: "type",
                            entry: e);
                }
                // The game keeps the last file line.
                if (Last(section, "file") is { } file)
                    File($"The sound {nickname}", $"the sound {nickname}", reference, file, [(reference, "file")], []);
            }
        }

        /// <summary>The problems of a file value: no layer has the file, or the game cannot play it.</summary>
        /// <param name="subject">The item at the start of a sentence.</param>
        /// <param name="item">The item inside a sentence.</param>
        private void File(string subject, string item, SectionRef target, string value,
            IReadOnlyList<(SectionRef, string)> keys, IReadOnlyList<string?> files)
        {
            var path = session.DataPath(value);
            if (path == null || !session.HasFile(path))
            {
                Add(target, $"{subject} names the file {value}, and no mod and no game folder has it. The game plays " +
                            "nothing for it.", keys, [.. files, path]);
                return;
            }
            if (Bytes(path) is { } bytes && WavProblem(bytes) is { } problem)
                Add(target, Unplayable(item, path, problem), keys, [.. files, path]);
        }

        /// <summary>The bytes of a file of W, or null when the file does not read. The bank of a voice tells its read
        /// problem in <see cref="VoiceBank.Problem"/>.</summary>
        private byte[]? Bytes(string path)
        {
            try
            {
                return session.AssetBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private void Add(SectionRef target, string message, IReadOnlyList<(SectionRef, string)> keys,
            IReadOnlyList<string?> files, string? key = null, int entry = -1,
            DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
            findings.Add(new Finding(
                new Diagnostic(severity, target.Path, message)
                {
                    Target = target, Key = key, EntryIndex = entry,
                },
                keys.Distinct().ToList(), files.OfType<string>().Distinct(VfsPath.Comparer).ToList()));

        /// <summary>The line of the voice name of the <c>[Voice]</c> before a comm line, or nothing for a line before
        /// the first <c>[Voice]</c>.</summary>
        private (SectionRef, string)[] Head(SectionRef line) =>
            blocks.TryGetValue(line, out var block) && block.Head is { } head ? [(head, block.HeadKey)] : [];
    }

    private static string Unplayable(string item, string file, string reason) =>
        $"The audio of {item} in {file} is not a sound that the game can play: {reason}";

    /// <summary>The section name and its nickname, extend or line name, for example <c>[Voice] act_vane</c>.</summary>
    private static string Name(Section section) =>
        (Last(section, "nickname") ?? Last(section, "extend") ?? Last(section, "msg")) is { } name
            ? $"[{section.Name}] {name}"
            : $"[{section.Name}]";

    /// <summary>Value 0 of the last line of a key, or null when that value is empty.</summary>
    private static string? Last(Section section, string key) =>
        section.LastOrDefault(e => Is(e.Name, key)) is { Count: > 0 } line ? Text(line[0]) : null;

    private static string? Text(ValueBase value) => value.ToString()?.Trim() is { Length: > 0 } text ? text : null;

    private static bool Is(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);
}
