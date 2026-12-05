using System;
using System.IO;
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
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Publishing;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The voice data of a mod from the audio files of the user to the files that the game reads. A host without a window
/// opens a test profile, as <c>oltool mcp serve</c> does. The wrappers of the Studio import two tone files of the import
/// folder into a new voice and a new sound, and the save writes the bank, the voices file, the sounds file and the
/// <c>[Data]</c> lines. The engine readers find the voice, its lines and the sound in the merged view of the profile. A
/// mission line that plays a line in the wrong voice then stops the save. The audio and the data are invented.
/// </summary>
public sealed class VoiceEndToEndTests
{
    private const string Script = @"DATA\MISSIONS\OL_TALK\ol_talk.ini";

    private const string ScriptText = """
        [Mission]

        [Trigger]
        nickname = ol_start
        InitState = ACTIVE
        Cnd_True = no_params
        Act_ChangeState = SUCCEED
        """;

    private static readonly string[] Lines = ["act_vane_01", "act_vane_02"];

    /// <summary>A second of a mono tone at 44,100 Hz, so the import must resample it.</summary>
    private static byte[] Tone(double hertz) =>
        AudioImportTests.Wav(44100, 1, 1, t => 0.5 * Math.Sin(2 * Math.PI * hertz * t));

    /// <summary>The files of a key of the <c>[Data]</c> section of the merged <c>freelancer.ini</c>, as the engine finds
    /// them below the data folder. The engine class of the file also loads the text DLLs. The test DLLs are not real,
    /// so the test reads the section itself.</summary>
    private static string[] DataLines(FileSystem view, string key) =>
    [
        .. IniFile.ParseFile(ModOverlay.FreelancerIniPath, view)
            .Where(s => s.Name.Equals("Data", StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => s).Where(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(e => @"DATA\" + e[0]),
    ];

    private static void Run(EditSession session, VoicePlan plan)
    {
        Assert.True(plan.CanRun, string.Join("\n", plan.Refusals.Select(r => r.Message)));
        session.Execute(plan.Command!);
    }

    [Fact]
    public void AVoiceAndASoundFromTheImportFolderReachTheGameFilesAndTheMissionChecks()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        ws.WriteBase(Script, ScriptText);
        var folder = new AudioFolder(ws.ProfilePath);
        Directory.CreateDirectory(folder.FullPath);
        File.WriteAllBytes(Path.Combine(folder.FullPath, "vane_01.wav"), Tone(440));
        File.WriteAllBytes(Path.Combine(folder.FullPath, "vane_02.wav"), Tone(660));
        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());
        var session = host.Session;

        // 1. The voice, two lines and a sound, then the save.
        Run(session, VoiceCommands.CreateVoice(session, "act_vane"));
        Run(session, VoiceCommands.AddLine(session, "act_vane", null, folder.Read("vane_01.wav"), "Dock now.",
            LineSource.Recorded));
        Run(session, VoiceCommands.AddLine(session, "act_vane", null, folder.Read("vane_02.wav"), "Follow me.",
            new LineSource("local Kokoro, am_adam")));
        Run(session, VoiceCommands.CreateSound(session, "act_hello", folder.Read("vane_01.wav"), "Hello.",
            LineSource.Recorded));
        var saved = session.Save();
        Assert.True(saved.Saved, string.Join("\n", saved.Problems));

        // 2. The files of the mod.
        var modFolder = ws.ModFolder("act");
        var files = Path.Combine(modFolder, Mod.FilesFolder);
        using (var stream = File.OpenRead(Path.Combine(files, VoiceBankFormat.BankPath("act_vane"))))
        {
            var leaves = VoiceBankFormat.ReadLeafNames(stream, out var reason);
            Assert.True(leaves != null, reason);
            Assert.Equal(Lines.Select(VoiceBankFormat.LeafName).Order(), leaves.Order());
        }
        var voicesText = File.ReadAllText(Path.Combine(files, ContentPaths.VoicesFile("act")));
        Assert.StartsWith("[Voice]\r\nnickname = act_vane\r\n", voicesText);
        Assert.All(Lines, line => Assert.Contains($"[Sound]\r\nmsg = {line}\r\n", voicesText));
        Assert.Contains("nickname = act_hello", File.ReadAllText(Path.Combine(files, ContentPaths.SoundsFile("act"))));
        Assert.True(File.Exists(Path.Combine(files, ContentPaths.SoundAudioFile("act", "act_hello"))));
        var patch = File.ReadAllText(FreelancerIniDataTests.PatchFile(ws));
        Assert.Contains(@"voices = MODS\act\AUDIO\voices.ini", patch);
        Assert.Contains(@"sounds = MODS\act\AUDIO\sounds.ini", patch);

        // 3. The engine readers on the merged view of the profile.
        var overlay = ws.Build([.. ModProfile.Load(ws.ProfilePath).Mods]);
        Assert.False(overlay.HasErrors, string.Join("\n", overlay.Diagnostics));
        var view = overlay.CreateFileSystem();
        var voices = new VoicesIni();
        foreach (var path in DataLines(view, "voices"))
            voices.AddVoicesIni(path, view);
        Assert.Equal(Lines, voices.Voices["act_vane"].Messages.Select(m => m.Message));
        Assert.True(voices.Voices.ContainsKey("pilot_f"));
        using (var stream = view.Open(VoiceBankFormat.BankPath("act_vane")))
        {
            var bank = new VoiceUtf("act_vane", stream);
            Assert.Equal(Lines.Select(FLHash.CreateID).Order(), bank.AudioFiles.Keys.Order());
        }
        var sounds = new AudioIni();
        foreach (var path in DataLines(view, "sounds"))
            sounds.AddIni(path, view);
        var sound = Assert.Single(sounds.Entries, e => e.Nickname == "act_hello");
        Assert.True(view.FileExists(@"DATA\" + sound.File));

        // 4. The publish checklist reads the saved source of the second line.
        var checklist = PublishChecklist.Of(ChecklistInput.Read(Mod.Load(modFolder), Path.Combine(ws.Root, "history"),
            [], [], out _));
        Assert.Contains(checklist.Recommended, i => i.Text == PublishChecklist.SpeechServiceItem);

        // 5. The station Li01_01 talks with the voice pilot_f, which does not have the new line.
        var added = session.Missions.Apply(new AddAction(new TriggerRef(Script, "ol_start"),
            LineSpec.Raw("Act_SendComm", "Li01_01", "Player", "act_vane_01")));
        Assert.Equal(EditStatus.Applied, added.Status);
        var refused = session.Save();
        Assert.False(refused.Saved);
        var error = Assert.Single(refused.Problems, p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal("V09", error.Rule);
        Assert.Equal("Li01_01 talks with the voice pilot_f, and that voice has no comm line act_vane_01. The game plays " +
                     "nothing and ends this line only when another comm line plays at that time. Else a trigger that " +
                     "waits for it never starts, and the conversation stops.", error.Message);
        Assert.Empty(refused.Written);
    }
}
