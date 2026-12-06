using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Thn;

namespace OpenLancer.Studio.Commands;

/// <summary>A character of a base scene: a <c>[Char]</c> of its file.</summary>
/// <param name="Section">The <c>[Char]</c>.</param>
/// <param name="Actor">The value of the <c>actor</c> line, or null.</param>
/// <param name="Npc">The value of the <c>npc</c> line, or null.</param>
/// <param name="NpcSection">The <c>[NPC]</c> of <c>specific_npc.ini</c> that the <c>npc</c> line names, else the one
/// with the name of the actor, or null.</param>
/// <param name="Costume">The <c>base_appr</c> value of that <c>[NPC]</c>, or null.</param>
/// <param name="Spot">The value of the <c>spot</c> line, or null. A character without a spot takes the next spot of
/// the reserve.</param>
/// <param name="Fidget">The install path of the cutscene of the <c>fidget</c> line, or null.</param>
internal sealed record BaseSceneCharacterView(SectionRef Section, string? Actor, string? Npc, SectionRef? NpcSection,
    string? Costume, string? Spot, string? Fidget);

/// <summary>The facts of a base scene file of W (section C.11 of the dialogue design).</summary>
/// <param name="File">The install path of the file, in the letter case that the session stores.</param>
/// <param name="Value">The path of the file relative to the data folder: the value of an <c>Act_AddRTC</c> line that
/// names it.</param>
/// <param name="Encounter">The <c>[CharacterEncounter]</c> of the file.</param>
/// <param name="Base">The base of the <c>Location</c> line, or null.</param>
/// <param name="Room">The room of the <c>Location</c> line, or null.</param>
/// <param name="Cutscene">The install path of the cutscene of the <c>action</c> line, or null.</param>
/// <param name="Autoplay">True when the scene plays when the player enters the room: the
/// <c>[CharacterEncounter]</c> has an <c>autoplay</c> line. The retail games read only the key, so a line with the
/// value false plays the scene too.</param>
/// <param name="Reserve">The spots of the <c>[Reserve]</c> sections, in file order.</param>
/// <param name="RoomSpots">The spots of the room (see <see cref="Data.Editing.Bases.RoomSpots"/>), or null when the
/// game has no such base and room, or the room has no set script.</param>
/// <param name="Characters">The characters, in file order.</param>
internal sealed record BaseSceneView(string File, string Value, SectionRef Encounter, string? Base, string? Room,
    string? Cutscene, bool Autoplay, IReadOnlyList<string> Reserve, IReadOnlyList<string>? RoomSpots,
    IReadOnlyList<BaseSceneCharacterView> Characters);

/// <summary>The read side of the base scenes for the agent tools and the editor: the facts of one base scene file of
/// W.</summary>
internal static partial class BaseSceneViews
{
    /// <summary>The facts of a base scene file of W, or null for another file.</summary>
    /// <param name="path">The install path of the file.</param>
    public static BaseSceneView? Of(EditSession session, string path)
    {
        if (ItemRefs.BaseSceneEncounter(session, path) is not { } encounter ||
            ContentPaths.DataValue(encounter.Path) is not { } value)
            return null;
        var document = session.OpenDocument(encounter.Path)!;
        var sections = document.Working;
        var location = sections[0].LastOrDefault(e => Is(e.Name, "Location"));
        var (baseName, room) = (Value(location, 0), Value(location, 1));
        var roomFile = baseName != null && room != null
            ? session.Bases.RoomsOf(baseName).FirstOrDefault(r => Is(r.Nickname, room))
            : null;
        var npcs = Npcs(session);
        var characters = new List<BaseSceneCharacterView>();
        for (var i = 0; i < sections.Count; i++)
        {
            if (!Is(sections[i].Name, "Char"))
                continue;
            var npc = Last(sections[i], "npc");
            var actor = Last(sections[i], "actor");
            (SectionRef Section, string? Costume)? found = (npc ?? actor) is { } name && npcs.TryGetValue(name, out var npcView)
                ? npcView
                : null;
            characters.Add(new BaseSceneCharacterView(new SectionRef(document.Path, document.IdentityAt(i)), actor, npc,
                found?.Section, found?.Costume, Last(sections[i], "spot"),
                Last(sections[i], "fidget") is { } fidget ? ThnReferences.PathOf(fidget) : null));
        }
        return new BaseSceneView(document.Path, value, encounter, baseName, room,
            Last(sections[0], "action") is { } action ? ThnReferences.PathOf(action) : null,
            sections[0].Any(e => Is(e.Name, "autoplay")),
            sections.Where(s => Is(s.Name, "Reserve"))
                .SelectMany(s => s.Where(e => Is(e.Name, "spot")).Select(e => Value(e, 0)).OfType<string>()).ToList(),
            roomFile == null ? null : RoomSpots.Of(session, RoomSpots.SetScriptOf(session, roomFile.File)),
            characters);
    }

    /// <summary>The <c>[NPC]</c> sections of <c>specific_npc.ini</c> in W with their costume, by nickname without
    /// letter case. The first section of a nickname counts.</summary>
    private static Dictionary<string, (SectionRef Section, string? Costume)> Npcs(EditSession session)
    {
        var npcs = new Dictionary<string, (SectionRef, string?)>(StringComparer.OrdinalIgnoreCase);
        if (session.Bases.SpecificNpcPath is not { } file || session.OpenDocument(file) is not { State.Exists: true } document)
            return npcs;
        for (var i = 0; i < document.Working.Count; i++)
        {
            var section = document.Working[i];
            if (Is(section.Name, "NPC") && Last(section, "nickname") is { } nickname)
                npcs.TryAdd(nickname, (new SectionRef(document.Path, document.IdentityAt(i)), Last(section, "base_appr")));
        }
        return npcs;
    }

    private static string? Last(Section section, string key) => BaseTemplate.Last(section, key);

    private static string? Value(Entry? entry, int index) =>
        entry != null && entry.Count > index && entry[index].ToString()?.Trim() is { Length: > 0 } text ? text : null;

    private static bool Is(string a, string b) => SceneSections.Is(a, b);
}
