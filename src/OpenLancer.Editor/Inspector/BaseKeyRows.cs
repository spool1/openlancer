using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The rows of the keys of a base: a plain label and a tooltip for each key (AGENTS.md UI rules 1 and 9). The keys are
/// the keys of the <c>[Base]</c> of <c>universe.ini</c>, of a base file and of <c>mBases.ini</c>. A base file has <c>[BaseInfo]</c> and <c>[Room]</c>. <c>mBases.ini</c> has <c>[MBase]</c> and its
/// children <c>[MVendor]</c>, <c>[BaseFaction]</c>, <c>[GF_NPC]</c> and <c>[MRoom]</c>. The base page and the page of a
/// part of a base show these rows. An advanced row shows in the closed section "Advanced" (UI rule 4).
/// </summary>
internal static class BaseKeyRows
{
    /// <summary>A row of a key: its section type, its INI key, its plain label and its tooltip.</summary>
    /// <param name="Advanced">True for a key that most bases do not need. It shows in the closed section
    /// "Advanced".</param>
    /// <param name="Values">The named whole-number values of a key whose line has more than one value, or null for a
    /// key with one field.</param>
    internal sealed record Row(string Type, string Key, string Label, string Help, bool Advanced = false,
        WholeValues? Values = null);

    /// <summary>The whole-number values of the line of a key, each with its plain name, and their range.</summary>
    /// <param name="Names">The plain name of each value, in the order of the line.</param>
    internal sealed record WholeValues(IReadOnlyList<string> Names, int Min, int Max);

    /// <summary>The highest number of mission offers that the fields of a job board take. A line with a higher number
    /// shows a text field for each value, so the page never hides a value.</summary>
    internal const int MaxOffers = 99;

    /// <summary>The fixture lines of an <c>[MRoom]</c>. The page shows them as a list widget (see
    /// <see cref="BaseSectionPage.FixtureSpec"/>).</summary>
    internal const string FixtureKey = "fixture";

    /// <summary>The crowd lines of a <c>[BaseFaction]</c>. The page shows them as a list widget of characters.</summary>
    internal const string NpcKey = "npc";

    /// <summary>The rows in the order of the page, for each section type.</summary>
    internal static readonly Row[] All =
    [
        new("Base", "nickname", "Nickname",
            "The nickname of the base. The base file, the bar data, the market lines and the dock objects name the base " +
            "by it."),
        new("Base", "strid_name", "Name",
            "The name of the base in the game. The object that the game links to the base shows the same name text."),
        new("Base", "system", "System", "The system of the base. The objects that dock with the base are in it."),
        new("Base", "file", "Base file",
            "The base file, relative to the DATA folder. It holds the start room and the rooms of the base."),
        new("Base", "bgcs_base_run_by", "Owner voice line",
            "The voice line of the owner of the base, which the bar characters speak.", true),
        new("Base", "terrain_tiny", "Terrain, tiny",
            "The solar archetype that the room scenes show for the template $terrain_tiny.", true),
        new("Base", "terrain_sml", "Terrain, small",
            "The solar archetype that the room scenes show for the template $terrain_sml.", true),
        new("Base", "terrain_mdm", "Terrain, medium",
            "The solar archetype that the room scenes show for the template $terrain_mdm.", true),
        new("Base", "terrain_lrg", "Terrain, large",
            "The solar archetype that the room scenes show for the template $terrain_lrg.", true),
        new("Base", "terrain_dyna_01", "Terrain, moving 1",
            "The solar archetype that the room scenes show for the template $terrain_dyna_01.", true),
        new("Base", "terrain_dyna_02", "Terrain, moving 2",
            "The solar archetype that the room scenes show for the template $terrain_dyna_02.", true),
        new("Base", "autosave_forbidden", "No autosave",
            "True stops the autosave of the game when the player docks at the base.", true),
        new("Base", "name", "Name text key",
            "A text name that the OpenLancer engine does not read. The game shows the text of the Name row.", true),

        new("BaseInfo", "nickname", "Base",
            "The nickname of the base of this base file. It must be the nickname of the [Base] in universe.ini."),
        new("BaseInfo", "start_room", "Start room", "The room where the player lands after a dock."),
        new("BaseInfo", "price_variance", "Price variance",
            "A factor for the change of the prices of the dealers of the base. The OpenLancer engine does not read it.",
            true),
        new("BaseInfo", "ship_repair_cost", "Ship repair cost",
            "The factor of the cost of a ship repair at the base. Without the line, the retail games use 0.33. The " +
            "OpenLancer engine does not read it.", true),

        new("Room", "nickname", "Room",
            "The nickname of the room, for example Deck or Bar. The doors, the characters and the start room name the " +
            "room by it."),
        new("Room", "file", "Room file",
            "The room file, relative to the DATA folder. It holds the scene, the doors and the dealers of the room."),

        new("MBase", "nickname", "Base",
            "The base of this bar data. It must be the nickname of a [Base] in universe.ini. The game drops bar data " +
            "of another nickname."),
        new("MBase", "local_faction", "Local faction",
            "The faction that runs the base. The bar data uses it for the base."),
        new("MBase", "diff", "Mission difficulty", "The difficulty level of the missions that the base offers."),
        new("MBase", "msg_id_prefix", "Voice line prefix",
            "The prefix of the voice lines that say the name of the base. Only the bases of the games have such voice " +
            "lines.", true),

        new("MVendor", "num_offers", "Mission offers",
            "The least and the most number of mission offers on the job board of the base.",
            Values: new(["Least", "Most"], 0, MaxOffers)),

        new("BaseFaction", "faction", "Faction", "A faction whose characters can show in the bar of the base."),
        new("BaseFaction", "weight", "Weight",
            "How often characters of this faction show in the bar, compared with the other factions of the base."),
        new("BaseFaction", NpcKey, "Crowd characters",
            "The characters of this faction that can show in the bar. Each entry names a character of this bar data."),
        new("BaseFaction", "mission_type", "Mission types",
            "The kinds of missions that the faction offers at the base, with the difficulty range and a weight.", true),
        new("BaseFaction", "offers_missions", "Offers missions flag",
            "An old flag of a faction that offers missions. The games do not need it.", true),

        new("GF_NPC", "nickname", "Nickname", "The nickname of the character. The fixtures and the crowd lines name it."),
        new("GF_NPC", "individual_name", "Name",
            "The name text of the character. A bartender or a dealer has three lines: the faction, the title and the " +
            "name of the person. A character of the crowd has two lines: the faction and the name."),
        new("GF_NPC", "head", "Head", "The head of the character, from the body parts."),
        new("GF_NPC", "body", "Body", "The body of the character, from the body parts."),
        new("GF_NPC", "lefthand", "Left hand", "The left hand of the character, from the body parts."),
        new("GF_NPC", "righthand", "Right hand", "The right hand of the character, from the body parts."),
        new("GF_NPC", "accessory", "Accessory", "An accessory of the character, for example a hat, from the body parts."),
        new("GF_NPC", "base_appr", "Costume",
            "A costume that gives the head, the body and the hands at once. A character with a costume needs no head " +
            "and no body."),
        new("GF_NPC", "affiliation", "Faction", "The faction of the character."),
        new("GF_NPC", "voice", "Voice", "The voice of the character in the bar."),
        new("GF_NPC", "room", "Room",
            "The room where a character of the crowd shows. A character with a fixture shows in the room of the " +
            "fixture."),
        new("GF_NPC", "know", "Knowledge",
            "What the character tells the player for money: a text, the price and the reputation that it needs.", true),
        new("GF_NPC", "knowdb", "Knowledge objects",
            "The objects that the knowledge line before it shows on the map.", true),
        new("GF_NPC", "rumor", "Rumor", "A rumor that the character tells, with the story range and the reputation.",
            true),
        new("GF_NPC", "rumor_type2", "Rumor of the second kind",
            "A rumor of the second kind, with the story range and the reputation.", true),
        new("GF_NPC", "rumorknowdb", "Rumor objects", "The objects that the rumor line before it shows on the map.",
            true),
        new("GF_NPC", "bribe", "Bribe", "A faction whose reputation the character makes better for money.", true),
        new("GF_NPC", "misn", "Mission offer", "A mission that the character offers, with its difficulty range.", true),

        new("MRoom", "nickname", "Room", "The room of the base that this part sets. It names a [Room] of the base file."),
        new("MRoom", "character_density", "Crowd density",
            "The number of characters of the crowd that the room shows."),
        new("MRoom", FixtureKey, "Fixed characters",
            "The characters at fixed places in the room, for example the bartender and the dealers. Each entry is a " +
            "fixture line with the character, the place, the idle script and the role."),
    ];

    /// <summary>The section types of a base file.</summary>
    internal static readonly string[] BaseFileTypes = ["BaseInfo", "Room"];

    /// <summary>The section types of <c>mBases.ini</c>.</summary>
    internal static readonly string[] MBasesTypes = ["MBase", "MVendor", "BaseFaction", "GF_NPC", "MRoom"];

    /// <summary>The roles of the fixtures of the retail games, in the order of the dropdown.</summary>
    internal static readonly string[] Roles = ["bartender", "trader", "Equipment", "ShipDealer"];

    /// <summary>The row of a key of a section type, or null when the table has none.</summary>
    internal static Row? Of(string type, string key) =>
        All.FirstOrDefault(r => r.Type.Equals(type, StringComparison.OrdinalIgnoreCase) &&
                                r.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The rows of a section type in the order of the page.</summary>
    internal static IReadOnlyList<Row> Of(string type) =>
        All.Where(r => r.Type.Equals(type, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>True for a section type that the table has rows for.</summary>
    internal static bool Knows(string type) => All.Any(r => r.Type.Equals(type, StringComparison.OrdinalIgnoreCase));
}
