using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Editor.Cutscene;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Agent;

/// <summary>
/// The marks of the agent edits (section 8.5 of the MCP1 design, decision D718). The Scene draws a pulse ring around each
/// item of an agent entry for 4 seconds, and the Database draws it on the row of a voice or a comm line. The Hierarchy
/// shows the robot glyph on each row that an agent entry changed
/// since the last save, also on a row of a mission and on the row of a cutscene. The marks follow
/// <see cref="EditSession.Changed"/>: an undo of the entry removes them, a redo puts them back, and a save clears them.
/// The blue mark of an unsaved edit stays as it is.
/// </summary>
/// <param name="clock">The time now. The tests give a fake clock.</param>
internal sealed class AgentMarks(Func<DateTime> clock)
{
    /// <summary>How long the pulse of an agent edit runs.</summary>
    public static readonly TimeSpan PulseTime = TimeSpan.FromSeconds(4);

    /// <summary>How long one wave of a pulse ring runs.</summary>
    public static readonly TimeSpan WaveTime = TimeSpan.FromSeconds(1);

    /// <summary>The start of the pulse of each section.</summary>
    private readonly Dictionary<SectionRef, DateTime> pulses = [];

    private EditSession? session;

    /// <summary>Follows the changes of the session of the open profile. Call it in each frame before the agent calls run.
    /// A new session starts without pulses.</summary>
    public void Track(EditSession? edits)
    {
        if (ReferenceEquals(edits, session))
            return;
        if (session != null)
            session.Changed -= OnChanged;
        session = edits;
        pulses.Clear();
        if (session != null)
            session.Changed += OnChanged;
    }

    /// <summary>The sections whose pulse runs now, with the time since the start of each pulse. A pulse ends after
    /// <see cref="PulseTime"/>, at an undo of its entry and at a save.</summary>
    public IReadOnlyList<(SectionRef Section, TimeSpan Age)> Pulses()
    {
        if (pulses.Count == 0)
            return [];
        var now = clock();
        var marked = session?.AgentSections;
        foreach (var (section, start) in pulses.ToList())
        {
            if (now - start >= PulseTime || marked?.Contains(section) != true)
                pulses.Remove(section);
        }
        return pulses.Select(p => (p.Key, now - p.Value)).ToList();
    }

    /// <summary>The time since the start of the pulse of a section, or null when no pulse of the section runs. A pulse
    /// ends as <see cref="Pulses"/> tells.</summary>
    public TimeSpan? PulseAge(SectionRef section) =>
        pulses.TryGetValue(section, out var start) && clock() - start is var age && age < PulseTime && Marked(section)
            ? age
            : null;

    /// <summary>
    /// The look of a pulse ring at an age: the alpha of the ring, which falls from 1 to 0 over <see cref="PulseTime"/>,
    /// and the part of the wave that runs now, which goes from 0 to 1 in each <see cref="WaveTime"/>.
    /// </summary>
    public static (float Fade, float Wave) PulseAt(TimeSpan age)
    {
        var seconds = (float)age.TotalSeconds;
        var wave = (float)WaveTime.TotalSeconds;
        return (Math.Clamp(1 - seconds / (float)PulseTime.TotalSeconds, 0, 1), seconds % wave / wave);
    }

    /// <summary>True when an agent entry changed the section after the last save, so its Hierarchy row shows the robot
    /// glyph.</summary>
    public bool Marked(SectionRef section) => session?.AgentSections.Contains(section) == true;

    /// <summary>True when an agent entry changed the script of a cutscene after the last save, so the row of the
    /// cutscene in the Hierarchy shows the robot glyph. The history records a cutscene change by the path of its script,
    /// so the rows of the entities have no glyph.</summary>
    public bool Marked(CutsceneRoot cutscene) => session?.AgentCutscenes.Contains(cutscene.Path) == true;

    /// <summary>True when an agent entry changed the file or a hole zone of a nebula or an asteroid field after the last
    /// save. The delete of a section of the file counts too (see <see cref="VolumeCommands.AgentChangedFileOrHoles"/>).
    /// So the row of the nebula or the field shows the robot glyph.</summary>
    public bool Marked(VolumeMarkSources volume) =>
        session is { } edits && VolumeCommands.AgentChangedFileOrHoles(edits, volume);

    private void OnChanged(EditChange change)
    {
        if (change.Origin != EditOrigin.Agent)
            return;
        if (change.Undone)
        {
            foreach (var section in change.Sections)
                pulses.Remove(section);
            return;
        }
        var now = clock();
        foreach (var section in change.Sections)
            pulses[section] = now;
    }
}
