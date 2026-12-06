using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;

namespace OpenLancer.Studio.Commands;

/// <summary>
/// The hand edits of the base scene page (section F.1 of the dialogue design). Each one calls the plan of an agent
/// tool, so the page adds no new command, check or undo path. The rename and the delete call
/// <see cref="BaseScenePlans"/> directly.
/// </summary>
internal static class BaseSceneCommands
{
    /// <summary>Plans the row "Plays when the player enters": the <c>autoplay</c> line of the
    /// <c>[CharacterEncounter]</c>, through the plan of <c>set_fields</c>. On writes <c>autoplay = true</c>. Off removes
    /// the line, because the retail games play the scene when the key is there and do not read its value.</summary>
    /// <param name="encounter">The <c>[CharacterEncounter]</c> of a base scene file.</param>
    internal static EditPlan SetAutoplay(EditSession session, SectionRef encounter, bool autoplay)
    {
        var name = Path.GetFileNameWithoutExtension(encounter.Path);
        var label = autoplay ? $"Play {name} when the player enters" : $"Do not play {name} when the player enters";
        try
        {
            return FieldCommands.SetFields(session, encounter,
                [new KeyValuePair<string, JsonNode?>("autoplay", autoplay ? JsonValue.Create(true) : null)], label);
        }
        catch (EditException e)
        {
            return CommandPlan.Refused(label, e.Error.Message, encounter, e.Error.Detail);
        }
    }
}
