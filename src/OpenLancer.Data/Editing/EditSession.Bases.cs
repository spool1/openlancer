using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing.Bases;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private BaseFiles? bases;
    private BaseChecks.State? baseChecks;
    private (int Revision, IReadOnlyDictionary<string, MBaseBlock> Blocks)? mbaseBlocks;

    /// <summary>The base files and the room files of the edit view, from the bases of <c>universe.ini</c> (decision
    /// D135 of the M8b design), and the place of <c>mBases.ini</c>.</summary>
    internal BaseFiles Bases => bases ??= new BaseFiles(this, () => FreelancerIni);

    /// <summary>True when a <c>[Room]</c> of a base file of the edit view names the file. The editor knows the schema of
    /// a room file, so the Inspector edits its <c>[Room_Info]</c>, <c>[CharacterPlacement]</c> and
    /// <c>[PlayerShipPlacement]</c>.</summary>
    public bool IsRoomFile(string path) => Bases.IsRoomFile(path);

    /// <summary>True when a <c>[Base]</c> of W of <c>universe.ini</c> names the file. The editor knows the schema of a
    /// base file, so the Inspector edits its <c>[BaseInfo]</c> and its <c>[Room]</c> sections.</summary>
    public bool IsBaseFile(string path) => Bases.IsBaseFile(path);

    /// <summary>True for <c>mBases.ini</c>, the bar and mission data of the bases. The editor knows its schema, so the
    /// Inspector edits its <c>[MBase]</c> sections and their children.</summary>
    public bool IsMBasesFile(string path) => Bases.IsMBasesFile(path);

    /// <summary>True for <c>specific_npc.ini</c>, the characters of the story. The editor knows its schema, so the
    /// Inspector edits its <c>[NPC]</c> sections.</summary>
    public bool IsSpecificNpcFile(string path) => Bases.IsSpecificNpcFile(path);

    /// <summary>True for a base scene file: an INI file below <c>DATA\MISSIONS</c> whose first section in W is
    /// <c>[CharacterEncounter]</c>. The editor knows its schema, so the Inspector edits its sections.</summary>
    public bool IsBaseSceneFile(string path) => Bases.IsBaseSceneFile(path);

    /// <summary>True for <c>news.ini</c>, the news items of the bases.</summary>
    public bool IsNewsFile(string path) => Bases.IsNewsFile(path);

    /// <summary>
    /// The parts of a base as W gives them now: its <c>[Base]</c> entry, its base file, its rooms, its bar data, its
    /// market lines and the objects that dock with it. Null when no <c>[Base]</c> of W of <c>universe.ini</c> has the
    /// nickname.
    /// </summary>
    public BaseView? Base(string nickname) => BaseView.Of(this, nickname);

    /// <summary>True for a <c>[Base]</c> section of <c>universe.ini</c>: the entry of a base. The base plans delete and
    /// rename it (see <see cref="BasePlans"/>).</summary>
    public bool IsBaseSection(SectionRef section) =>
        UniversePath is { } universe && IO.VfsPath.Comparer.Equals(section.Path, universe) &&
        section.Id.Type.Equals("Base", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The first <c>[Base]</c> of W of <c>universe.ini</c> for each nickname, in file order, without the intro bases of
    /// the main menu. An unsaved new base counts. The tool <c>list_bases</c>, the Bases group of the Hierarchy and the
    /// Bases table of the Database show these bases.
    /// </summary>
    public IReadOnlyList<SectionRef> BaseSections()
    {
        if (UniversePath is not { } universe)
            return [];
        var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        return Sections(universe)
            .Where(s => s.Id.Type.Equals("Base", System.StringComparison.OrdinalIgnoreCase) && s.Id.Key is { } key &&
                        seen.Add(key) && !key.StartsWith(BaseTemplate.IntroPrefix, System.StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>True for a <c>[GF_NPC]</c> section of <c>mBases.ini</c>: a character of the bar data of a base.</summary>
    public bool IsCharacterSection(SectionRef section) =>
        section.Id.Type.Equals("GF_NPC", System.StringComparison.OrdinalIgnoreCase) && IsMBasesFile(section.Path);

    /// <summary>True when a <c>[Base]</c> of W of <c>universe.ini</c> has the nickname, in any letter case. An unsaved
    /// new base counts, so a check can tell a base that the game data gets only after the save.</summary>
    public bool HasBase(string nickname) => Bases.Has(nickname);

    /// <summary>The bar data of each base at the current state of W, by the nickname of the base without letter case
    /// (see <see cref="BaseView.ReadMBaseBlocks"/>). A change of W starts a new state, so the session reads
    /// <c>mBases.ini</c> once for each state, and a list of many bases does not read it again for each base.</summary>
    internal IReadOnlyDictionary<string, MBaseBlock> MBaseBlocks =>
        mbaseBlocks is { } known && known.Revision == CacheRevision
            ? known.Blocks
            : (mbaseBlocks = (CacheRevision, BaseView.ReadMBaseBlocks(this))).Value.Blocks;

    /// <summary>The checks of the bases at the current state of W. A change of W starts a new state, so the checks of a
    /// base run once for each state.</summary>
    internal BaseChecks.State BaseCheckState =>
        baseChecks is { } known && known.Revision == CacheRevision
            ? known
            : baseChecks = new BaseChecks.State(this, CacheRevision);
}
