using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.Audio;
using LibreLancer.Data.Schema.Voices;
using LibreLancer.Utf.Audio;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Export;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Validation;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice content and the checks of the export tests of voices, sounds and base scenes (sections G.2, G.3 and H.2
/// of the dialogue design). The plans of the editor make a voice with two comm lines, a sound and a base scene with a
/// new character, and the save writes them. The checks then read the merged target build, the drop-in zip and the
/// FLMM script. The unit tests and the retail tests share this class. The audio is a made-up tone.
/// </summary>
internal static class VoiceExportKit
{
    /// <summary>The content of the mod and the install paths of its files.</summary>
    /// <param name="DataValues">The value of each new <c>[Data]</c> line by its key.</param>
    /// <param name="Costume">The costume of the new character.</param>
    /// <param name="NpcName">The name of the new character.</param>
    public sealed record Content(string Voice, IReadOnlyList<string> Lines, string Sound, string Bank, string VoicesFile,
        string SoundsFile, string SoundWav, string SceneFile, string NpcFile, string Npc, string Costume, string NpcName,
        IReadOnlyDictionary<string, string> DataValues)
    {
        /// <summary>The files that only the mod has.</summary>
        public string[] NewFiles => [VoicesFile, SoundsFile, Bank, SoundWav, SceneFile];
    }

    /// <summary>The name of the new character. It has no <c>)</c>, so the FLMM package takes it.</summary>
    public const string NpcName = "Vane";

    /// <summary>Makes the voice, the two comm lines, the sound and the base scene in the active mod, and saves
    /// them.</summary>
    /// <param name="scene">The base scene, with one character that has a costume and no NPC.</param>
    public static Content Make(EditSession session, BaseSceneSpec scene)
    {
        var id = session.ActiveMod!.Id;
        var voice = $"{id}_vane";
        string[] lines = [$"{voice}_01", $"{voice}_02"];
        var sound = $"{id}_hello";
        Run(session, VoiceCommands.CreateVoice(session, voice));
        Run(session, VoiceCommands.AddLine(session, voice, lines[0], AudioSource.Of("vane_01.wav", Tone(440)),
            "Dock now.", LineSource.Recorded));
        Run(session, VoiceCommands.AddLine(session, voice, lines[1], AudioSource.Of("vane_02.wav", Tone(660)),
            "Follow me.", LineSource.Recorded));
        Run(session, VoiceCommands.CreateSound(session, sound, AudioSource.Of("hello.wav", Tone(550)), "Hello.",
            LineSource.Recorded));
        var plan = BaseScenePlans.Create(session, scene);
        Run(session, plan);
        var npc = Assert.Single(plan.Npcs);
        session.Execute(ItemEdits.SetText(session, npc, "individual_name", NpcName));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));

        var voicesFile = ContentPaths.VoicesFile(id);
        var soundsFile = ContentPaths.SoundsFile(id);
        return new Content(voice, lines, sound, VoiceBankFormat.BankPath(voice), voicesFile, soundsFile,
            ContentPaths.SoundAudioFile(id, sound), plan.File!, npc.Path, npc.Id.Key!,
            Assert.Single(scene.Characters).Costume!, NpcName,
            new Dictionary<string, string>
            {
                ["voices"] = ContentPaths.DataValue(voicesFile)!,
                ["sounds"] = ContentPaths.DataValue(soundsFile)!,
            });
    }

    /// <summary>
    /// Checks the merged target build (section G.2). The voices file, the sounds file and the base scene file are new
    /// INI files of the mod. The bank and the WAV file are mod files. Each new <c>[Data]</c> line comes directly after
    /// the last line of its key. The merged <c>specific_npc.ini</c> keeps the characters of the game and adds the new
    /// character with the id of its name. The format checks, the target checks and the refused files rule of the export
    /// find no error.
    /// </summary>
    public static void AssertBuild(TargetFiles build, Content content)
    {
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(TargetChecks.Run(build), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(FormatChecks.Run(build), d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(PackageRules.RefusedFiles(Assert.Single(build.Mods)),
            d => d.Severity == DiagnosticSeverity.Error);
        foreach (var path in content.NewFiles)
        {
            var file = build.File(path);
            Assert.True(file != null, $"The build has no {path}.");
            var ini = path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ini ? TargetFileKind.Ini : TargetFileKind.ModFile, file.Kind);
            Assert.True(file.IsModFile, path);
            Assert.False(file.HasBase, path);
        }

        var npcFile = build.File(content.NpcFile)!;
        Assert.True(npcFile.HasBase);
        Assert.False(npcFile.IsModFile);
        var gameNpcs = npcFile.BaseDocument!.Sections.Count(s => Is(s.Name, "NPC"));
        var npcs = npcFile.Merged!.Sections.Where(s => Is(s.Name, "NPC")).ToList();
        Assert.Equal(gameNpcs + 1, npcs.Count);
        var npc = Assert.Single(npcs, s => s["nickname"]?[0].ToString() == content.Npc);
        Assert.Equal(content.Costume, npc["base_appr"]![0].ToString(), StringComparer.OrdinalIgnoreCase);
        // The text DLL of the mod comes after the DLLs of the game, so the id of the name is above 65,535.
        Assert.True(npc["individual_name"]![0].ToInt32() > ushort.MaxValue, npc["individual_name"]![0].ToString());

        var freelancer = build.File(ModOverlay.FreelancerIniPath)!;
        var data = DataEntries(IniDocument.Parse(freelancer.Path, freelancer.Bytes).Sections);
        Assert.Equal(DataEntries(freelancer.BaseDocument!.Sections).Count + content.DataValues.Count, data.Count);
        foreach (var (key, value) in content.DataValues)
        {
            var at = data.FindIndex(e => Is(e.Name, key) && Is(e[0].ToString()!, value));
            Assert.True(at > 0, $"The merged freelancer.ini has no line {key} = {value}.");
            Assert.True(Is(data[at - 1].Name, key), $"The line before {key} = {value} is a {data[at - 1].Name} line.");
            Assert.DoesNotContain(data.Skip(at + 1), e => Is(e.Name, key));
        }
    }

    /// <summary>
    /// Checks the drop-in zip (section G.3). It holds each new file, the merged <c>freelancer.ini</c> and the merged
    /// <c>specific_npc.ini</c> with the bytes of the build, and no file of the editor folder <c>audio/</c>. The check
    /// then extracts the zip into a folder, as a player does in the game folder. The engine readers read that folder
    /// over the files of the game: the voices file has the voice and its lines, the bank has a leaf for each line, and
    /// the sounds file has the sound with its WAV file.
    /// </summary>
    /// <param name="folder">A new folder for the files of the zip.</param>
    public static void AssertDropIn(byte[] package, TargetFiles build, Content content, string folder)
    {
        using (var zip = new ZipArchive(new MemoryStream(package)))
        {
            foreach (var path in content.NewFiles.Append(content.NpcFile).Append(ModOverlay.FreelancerIniPath))
                Assert.Equal(build.File(path)!.Bytes, Entry(zip, path));
            Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("lines.json", StringComparison.OrdinalIgnoreCase));
            zip.ExtractToDirectory(folder);
        }

        var view = new FileSystem(build.Base.OpenProvider(), new SysFolder(folder));
        var voices = new VoicesIni();
        foreach (var path in DataFiles(view, "voices"))
            voices.AddVoicesIni(path, view);
        Assert.Equal(content.Lines, voices.Voices[content.Voice].Messages.Select(m => m.Message));
        using (var stream = view.Open(content.Bank))
        {
            var bank = new VoiceUtf(content.Voice, stream);
            Assert.Equal(content.Lines.Select(FLHash.CreateID).Order(), bank.AudioFiles.Keys.Order());
        }
        var sounds = new AudioIni();
        foreach (var path in DataFiles(view, "sounds"))
            sounds.AddIni(path, view);
        var sound = Assert.Single(sounds.Entries, e => e.Nickname == content.Sound);
        Assert.True(VfsPath.Comparer.Equals(content.SoundWav, @"DATA\" + sound.File), sound.File);
        Assert.True(view.FileExists(content.SoundWav));
    }

    /// <summary>
    /// Checks the FLMM script (section G.3). The package copies each new file with the bytes of the build, because no
    /// new file holds mod text. It adds each new <c>[Data]</c> line after the last line of its key, and it adds the
    /// new <c>[NPC]</c> with the text macro of its name. The script has no refusal. When <c>specific_npc.ini</c> of
    /// the game is binary, the script warns that FLMM converts it to text.
    /// </summary>
    /// <param name="build">The target build that keeps the text placeholders.</param>
    public static void AssertFlmm(FlmmScript script, TargetFiles build, Content content)
    {
        Assert.DoesNotContain(script.Problems, p => p.Severity == DiagnosticSeverity.Error);
        if (build.File(content.NpcFile)!.BaseDocument!.IsBinary)
        {
            Assert.Contains(script.Problems, p => p.Severity == DiagnosticSeverity.Warning &&
                                                  p.Message.StartsWith($"{content.NpcFile} is a binary INI file.",
                                                      StringComparison.OrdinalIgnoreCase));
        }
        foreach (var path in content.NewFiles)
        {
            var (_, bytes) = Assert.Single(script.Files, f => VfsPath.Comparer.Equals(f.Path, path));
            Assert.Equal(build.File(path)!.Bytes, bytes);
        }
        Assert.DoesNotContain(script.Files, f => VfsPath.Comparer.Equals(f.Path, content.NpcFile) ||
                                                 VfsPath.Comparer.Equals(f.Path, ModOverlay.FreelancerIniPath));

        var game = IniDocument.TextEncoding.GetString(build.File(ModOverlay.FreelancerIniPath)!.BaseBytes!);
        foreach (var (key, value) in content.DataValues)
        {
            Assert.Contains($"<data file=\"{ModOverlay.FreelancerIniPath}\" method=\"sectionappend\">\r\n" +
                            $"<section>\r\n{LastDataLine(game, key)}\r\n</section>\r\n" +
                            $"<source>\r\n{key} = {value}\r\n</source>\r\n</data>\r\n", script.Xml,
                StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains($"<data file=\"{content.NpcFile}\" method=\"append\">\r\n<source>\r\n\r\n[NPC]\r\n" +
                        $"nickname = {content.Npc}\r\nbase_appr = {content.Costume}\r\n" +
                        $"individual_name = 0 ;GENERATESTRRES(\"{content.NpcName}\")\r\n</source>\r\n</data>\r\n",
            script.Xml, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Half a second of a mono tone at 44,100 Hz, so the import must resample it.</summary>
    private static byte[] Tone(double hertz)
    {
        const int rate = 44100;
        const int samples = rate / 2;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + samples * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples * 2);
        for (var i = 0; i < samples; i++)
            writer.Write((short)(0.5 * short.MaxValue * Math.Sin(2 * Math.PI * hertz * i / rate)));
        writer.Flush();
        return stream.ToArray();
    }

    private static void Run(EditSession session, EditPlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    /// <summary>The lines of the <c>[Data]</c> sections of <c>freelancer.ini</c>, in file order.</summary>
    private static List<Entry> DataEntries(IEnumerable<Section> sections) =>
        [.. sections.Where(s => Is(s.Name, "Data")).SelectMany(s => s)];

    /// <summary>The files of a key of the <c>[Data]</c> section of <c>freelancer.ini</c>, as the engine finds them below
    /// the data folder. The engine class of the file also loads the text DLLs, so the check reads the section
    /// itself.</summary>
    private static IEnumerable<string> DataFiles(FileSystem view, string key) =>
        DataEntries(IniFile.ParseFile(ModOverlay.FreelancerIniPath, view))
            .Where(e => Is(e.Name, key)).Select(e => @"DATA\" + e[0]);

    /// <summary>The raw text of the last line of a key in <c>[Data]</c> of the text of <c>freelancer.ini</c>.</summary>
    private static string LastDataLine(string text, string key)
    {
        string? section = null;
        string? last = null;
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('['))
                section = trimmed.TrimStart('[').Split(']')[0];
            else if (section != null && Is(section, "Data") && trimmed.Split('=')[0].Trim() is var name && Is(name, key))
                last = line;
        }
        Assert.True(last != null, $"[Data] of the game has no {key} line.");
        return last;
    }

    /// <summary>The bytes of the zip entry of an install path, in any letter case.</summary>
    private static byte[] Entry(ZipArchive zip, string path)
    {
        var entry = Assert.Single(zip.Entries,
            e => e.FullName.Equals(path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        using var bytes = new MemoryStream();
        using (var stream = entry.Open())
            stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
