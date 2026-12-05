using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ImGuiNET;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Editor.Ui;

namespace OpenLancer.Editor.Inspector;

/// <summary>The parts that the voice page, the comm line page and the sound page share: the Play button and the
/// section "Used by" of the lines that name an item.</summary>
internal static class AudioPageParts
{
    /// <summary>The most rows of each kind that a section "Used by" shows.</summary>
    internal const int MaxUseRows = 100;

    /// <summary>The tooltip of the Play button of an item that does not play now: what Play plays.</summary>
    /// <param name="noun">The item in the text, for example "line" or "sound".</param>
    internal static string PlayTip(LinePlaySource source, string noun) => source switch
    {
        LinePlaySource.None => $"The {noun} has no audio that the game can play.",
        LinePlaySource.Staged => $"Play the {noun} from memory. The game plays it after the save.",
        LinePlaySource.LooseFile => $"Play the loose file of the {noun}, as the retail games play it.",
        _ => $"Play the {noun} as the game plays it.",
    };

    /// <summary>The Play button of a comm line or a sound. While the item plays, the button shows Stop.</summary>
    /// <param name="item">The item, for <see cref="EditorAudio.IsPlaying"/>.</param>
    /// <param name="source">What Play plays. <see cref="LinePlaySource.None"/> disables Play.</param>
    /// <param name="noun">The item in the tooltip, for example "line" or "sound".</param>
    /// <param name="play">Starts the audio of the item.</param>
    internal static void PlayButton(EditorAudio audio, object item, LinePlaySource source, string noun, Action play)
    {
        var playing = audio.IsPlaying(item);
        ImGui.BeginDisabled(source == LinePlaySource.None && !playing);
        if (ImGui.SmallButton(playing ? $"{EditorIcons.Stop}##play" : $"{EditorIcons.Play}##play"))
        {
            if (playing)
            {
                audio.Stop();
            }
            else
            {
                play();
            }
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(playing ? $"Stop the {noun}." : PlayTip(source, noun));
        }
    }

    /// <summary>The section "Used by": the lines of the INI files and of the mission scripts that name an item. A row of
    /// an INI line selects its section. A row of a mission line opens the mission at the line in the Mission tab. The
    /// section does not show when no line names the item.</summary>
    /// <param name="key">The key of the section in the grid.</param>
    internal static void UsedBy(EditorWindow window, PropertyGrid grid, string key, IReadOnlyList<ListReference> iniUsers,
        IReadOnlyList<MissionNameUse> missionUsers)
    {
        var count = iniUsers.Count + missionUsers.Count;
        if (count == 0)
        {
            return;
        }

        using (grid.Bind(null))
        {
            if (!grid.BeginSection(key, EditorIcons.Link, $"Used by ({count.ToString(CultureInfo.InvariantCulture)})"))
            {
                return;
            }

            foreach (var use in iniUsers.Take(MaxUseRows))
            {
                grid.Reference(use.Key, ObjectKinds.OfSection(use.Section.Id.Type),
                    use.Section.Id.Key ?? $"[{use.Section.Id.Type}]", Path.GetFileName(use.Section.Path), use.Section);
            }

            foreach (var use in missionUsers.Take(MaxUseRows))
            {
                if (grid.Link(Path.GetFileName(use.Script), $"{use.Section.Id.Key ?? use.Section.Id.Type}: {use.Key}",
                        "Open the mission at this line in the Mission tab."))
                {
                    window.Missions.GoTo(use.Section, use.Row);
                }
            }

            var more = Math.Max(0, iniUsers.Count - MaxUseRows) + Math.Max(0, missionUsers.Count - MaxUseRows);
            if (more > 0)
            {
                grid.Text("More", $"{more.ToString(CultureInfo.InvariantCulture)} more lines");
            }

            grid.EndSection();
        }
    }
}
