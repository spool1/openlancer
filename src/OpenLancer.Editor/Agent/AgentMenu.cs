using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImGuiNET;
using LibreLancer.ImUI;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Games;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Editor.Agent;

/// <summary>
/// The menu "Agent" of the editor (decision D742) and its dialogs. The menu starts and stops the agent server and pauses
/// the agent edits (decision D734). The dialogs are the data notice at the first start (decision D735) and the Connect
/// dialog with the text of <c>.mcp.json</c>. The class also draws the agent settings and the segment of the status bar
/// (section 10 of the MCP1 design). A click on the segment opens the same menu, so Pause is also in the status bar.
/// </summary>
internal sealed class AgentMenu(EditorWindow window, AgentController controller)
{
    /// <summary>The id of the popup that a click on the status bar segment opens.</summary>
    private const string PopupId = "##agent-menu";

    private readonly ConnectDialog connect = new();

    /// <summary>The typed values of the settings fields that are outside their range, by field label. The setting keeps
    /// its value, and the field shows the typed value with the reason (UI rule 2).</summary>
    private readonly Dictionary<string, int> drafts = [];

    private bool openPopup;

    /// <summary>True while a dialog of the menu is open.</summary>
    public bool DialogOpen => connect.IsOpen;

    /// <summary>The items of the menu "Agent" of the menu bar.</summary>
    public void Menu()
    {
        var settings = window.Settings.Agent;
        var running = controller.State is AgentServerState.On or AgentServerState.Starting;
        if (MenuItems.Item(EditorIcons.Play, "Start agent server", running ? "The agent server runs." : null, StartTip))
            Start();
        if (MenuItems.Item(EditorIcons.Stop, "Stop agent server", running ? null : "The agent server does not run.",
                "Stops the agent server at once."))
            controller.Stop();
        ImGui.Separator();
        var paused = controller.Paused;
        if (Theme.IconMenuItem(paused ? EditorIcons.Play : EditorIcons.Pause, PauseLabel(paused), true))
            controller.Paused = !paused;
        ImGui.SetItemTooltip(PauseTip(paused));
        var follow = window.AgentFollow.On;
        // ImGui draws the check mark of the setting at the right, so the icon must not look like a check mark.
        if (ImGui.MenuItem($"{EditorIcons.Video}   {AgentFollow.Label}", "", ref follow))
        {
            window.AgentFollow.Set(follow);
            window.Settings.Save();
        }
        ImGui.SetItemTooltip(AgentFollow.Tip);
        ImGui.Separator();
        if (Theme.IconMenuItem(EditorIcons.Link, "Connect an agent...", true))
            connect.Show(running ? controller.Port : settings.Port);
        ImGui.SetItemTooltip("Shows the text for the file .mcp.json of an agent project.");
        if (Theme.IconMenuItem(EditorIcons.Terminal, "Show agent messages", true))
            window.ShowConsoleSearch(AgentController.Source);
        ImGui.SetItemTooltip("Shows the messages of the agent server in the Console.");
        var startWithEditor = settings.StartWithEditor;
        // ImGui draws the check mark of the setting at the right, so the icon must not look like a check mark.
        if (ImGui.MenuItem($"{EditorIcons.PlayCircle}   Start the agent server with the editor", "", ref startWithEditor))
        {
            settings.StartWithEditor = startWithEditor;
            window.Settings.Save();
        }
        ImGui.SetItemTooltip("Starts the agent server when the editor starts.");
        ImGui.Separator();
        if (Theme.BeginIconMenu(EditorIcons.Cog, "Agent settings"))
        {
            Settings(running);
            ImGui.EndMenu();
        }
    }

    /// <summary>The tooltip of "Start agent server" (section 10 of the MCP1 design).</summary>
    internal const string StartTip =
        "Lets an agent program on this computer read and edit the active mod. Each agent edit is one Undo step.";

    /// <summary>The menu item of Pause (decision D734): "Pause agent edits", or "Resume agent edits" while the user
    /// pauses them.</summary>
    internal static string PauseLabel(bool paused) => paused ? "Resume agent edits" : "Pause agent edits";

    /// <summary>The tooltip of the menu item of Pause.</summary>
    internal static string PauseTip(bool paused) => paused
        ? "Lets the agent edit the data again."
        : "Stops all agent edits until you resume them. The agent can still read the data and stop each game of Play.";

    /// <summary>The segment text of the status bar.</summary>
    public string StatusText => controller.StatusText;

    /// <summary>Opens the menu as a popup at the mouse, for a click on the status bar segment.</summary>
    public void OpenPopup() => openPopup = true;

    /// <summary>Draws the popup of the status bar and the dialogs. Call it each frame.</summary>
    public void Draw()
    {
        if (openPopup)
        {
            ImGui.OpenPopup(PopupId);
            openPopup = false;
        }
        if (ImGui.BeginPopup(PopupId))
        {
            Menu();
            ImGui.EndPopup();
        }
        connect.Draw();
    }

    /// <summary>Starts the server. At the first start, the data notice asks first.</summary>
    public void Start()
    {
        var settings = window.Settings.Agent;
        if (settings.NoticeShown)
        {
            controller.Start();
            return;
        }
        window.Choice.Show("Start the agent server", DataNotice,
            [
                new Choice("Start server", () =>
                {
                    settings.NoticeShown = true;
                    window.Settings.Save();
                    controller.Start();
                }),
                new Choice("Cancel", () => { }),
            ]);
    }

    /// <summary>The data notice of the first start of the server. It tells the same as "Data that goes to the agent" in
    /// docs/MCP.md.</summary>
    internal const string DataNotice =
        "The agent reads the game data and the mod data of this profile. It also reads the Console messages, and it " +
        "gets images of the editor panels and of the game of Play. The agent program can send this data to its model " +
        "service. The server accepts connections from this computer only.";

    /// <summary>The agent settings: the port, the setting of agent Play (user decision of 2026-10-20 of the M6c design),
    /// the audio import folder (section E.1 of the dialogue design), the tool groups and the limits (section 10 of the
    /// MCP1 design).</summary>
    private void Settings(bool running)
    {
        var settings = window.Settings.Agent;
        ImGui.BeginDisabled(running);
        if (RangeField("Agent server port", running
                ? "Stop the agent server to change its port."
                : "The port of the agent server on this computer. Use the same port in .mcp.json.",
                settings.Port, (1, 65535), v => settings.Port = v))
        {
            window.Settings.Save();
        }
        ImGui.EndDisabled();

        // The setting has an effect only when an agent tool can start Play (UI rule 4).
        if (AgentCanPlay)
        {
            var autoSave = settings.AutoSavePlay;
            if (ImGui.Checkbox(AutoSavePlayLabel, ref autoSave))
            {
                settings.AutoSavePlay = autoSave;
                window.Settings.Save();
            }
            ImGui.SetItemTooltip(AutoSavePlayTip);
        }

        AudioFolderField(settings);

        ImGui.SeparatorText("Agent tool groups");
        ImGui.SetItemTooltip("The agent can use the tools of the selected groups. A tool of a cleared group tells the agent " +
                             "that you cleared the group.");
        var hidden = settings.HiddenToolGroups;
        foreach (var group in AgentTools.All.Select(t => t.Group).Distinct().Where(g => g != ToolGroup.Studio))
        {
            var shown = !hidden.Contains(group);
            if (ImGui.Checkbox(group.ToString(), ref shown))
            {
                settings.SetHidden(group, !shown);
                window.Settings.Save();
            }
            ImGui.SetItemTooltip(GroupTip(group));
        }

        if (ImGui.CollapsingHeader("Advanced"))
            Limits(settings);
    }

    /// <summary>The label of the setting of the audio import folder.</summary>
    internal const string AudioFolderLabel = "Audio import folder";

    internal static readonly string AudioFolderTip =
        "The agent tools read audio files only from this folder, for example the voice files of new comm lines. " +
        $"The default folder is {AudioFolder.DefaultFolder} next to the profile file. A change applies at the next call.";

    /// <summary>The field of the audio import folder: its path, a folder picker and a reset to the default
    /// folder.</summary>
    private void AudioFolderField(AgentSettings settings)
    {
        ImGui.SeparatorText(AudioFolderLabel);
        ImGui.SetItemTooltip(AudioFolderTip);
        ImGui.Text(AudioFolderText(settings, window.Session?.Edits?.Profile.FilePath));
        ImGui.SetItemTooltip(AudioFolderTip);
        if (ImGui.Button("Select folder..."))
        {
            FolderActions.Choose(window, AgentController.Source, folder =>
            {
                window.Settings.Agent.AudioFolder = Path.GetFullPath(folder);
                window.Settings.Save();
            });
        }
        ImGui.SetItemTooltip("Select the folder of the audio files for the agent tools.");
        ImGui.SameLine();
        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(settings.AudioFolder));
        if (ImGui.Button("Use the default folder"))
        {
            settings.AudioFolder = null;
            window.Settings.Save();
        }
        ImGui.EndDisabled();
        ImGui.SetItemTooltip($"Use the folder {AudioFolder.DefaultFolder} next to the profile file.");
    }

    /// <summary>The text of the field of the audio import folder: the absolute path for the open profile. Without a
    /// profile, the setting, or the default folder next to the profile file.</summary>
    /// <param name="profilePath">The path of the open profile file, or null while no profile is open.</param>
    internal static string AudioFolderText(AgentSettings settings, string? profilePath) =>
        profilePath != null ? settings.ImportFolder(profilePath).FullPath
        : string.IsNullOrWhiteSpace(settings.AudioFolder) ? $"{AudioFolder.DefaultFolder} next to the profile file"
        : settings.AudioFolder;

    /// <summary>The agent tools that start Play: <c>play</c> of MCP1-2 and <c>mission_play</c> of MCP1-3.</summary>
    internal static readonly IReadOnlyList<string> PlayTools = ["play", "mission_play"];

    /// <summary>True when the tool list of this build has a tool that starts Play. The setting of agent Play shows only
    /// then, because it has no effect without such a tool.</summary>
    internal static bool AgentCanPlay => PlayTools.Any(name => AgentTools.Find(name) != null);

    /// <summary>The label of the setting of the agent play rule (user decision of 2026-10-20 of the M6c design).</summary>
    internal const string AutoSavePlayLabel = "Auto-save and continue when an MCP agent starts Play";

    internal const string AutoSavePlayTip =
        "When an agent starts Play and the active mod has unsaved edits, the editor saves them and plays. Off: the editor " +
        "asks you first, and Cancel gives the agent an error. Your own F5 and Ctrl+F5 always save first.";

    /// <summary>The tooltip of the check box of a tool group.</summary>
    internal static string GroupTip(ToolGroup group) => group switch
    {
        ToolGroup.Scene => "The tools of the star systems, their items and their bases, the assets and the prop groups.",
        ToolGroup.Missions => "The tools of the mission scripts.",
        ToolGroup.Cutscenes => "The tools of the cutscene scripts.",
        ToolGroup.Play => "The tools that start and stop a play in OpenLancer, and the image of the running game.",
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, null),
    };

    /// <summary>The tooltip of the wait limit. The game data load holds the calls too.</summary>
    internal const string WaitTip =
        "How long a call waits while you edit a field or a dialog is open, and while the editor loads the game data.";

    /// <summary>The tooltip of the time limit of the second part of a call. An image of the game gets the most delay
    /// of play_capture on top.</summary>
    internal static readonly string TailTip =
        "How long a check of a retail target or an image can take. An image of the game can take " +
        $"{Studio.Agent.PlayTools.MaxCaptureDelay} s more for its delay. A longer call gives the agent an error.";

    /// <summary>The tooltip of the size limit of the images.</summary>
    internal const string RenderPixelsTip =
        "The most pixels on each side of an image of a system, of a cutscene or of the game. A larger panel capture " +
        "or image of the game becomes smaller. A large image takes more time in a frame of the editor.";

    /// <summary>The fields of the limits of one agent call (decision D724).</summary>
    private void Limits(AgentSettings settings)
    {
        ImGui.TextDisabled("Agent limits");
        ImGui.SetItemTooltip("The largest work that one agent call can do.");
        var limits = settings.Limits;
        var changed = false;
        changed |= RangeField("Rows of a page without a limit",
            "The rows of a list result when the agent gives no limit. A larger list gives more pages.", limits.ListRows,
            (1, limits.MaxListRows), v => limits = limits with { ListRows = v });
        changed |= RangeField("Largest page limit",
            "The largest limit that the agent can ask for in one list result. It is also the most items that one image " +
            "frames and the most rows of the visible items of an image.",
            limits.MaxListRows, AgentLimits.MaxListRowsRange, v => limits = limits with { MaxListRows = v });
        changed |= RangeField("Size of a result (KB)",
            "The most text of one result. A larger result asks the agent for pages.", limits.ResultKilobytes,
            AgentLimits.ResultKilobytesRange, v => limits = limits with { ResultKilobytes = v });
        changed |= RangeField("Calls each second", "The most calls that the server takes in one second.",
            limits.CallsPerSecond, AgentLimits.CallsPerSecondRange, v => limits = limits with { CallsPerSecond = v });
        changed |= RangeField("Wait for the editor (s)", WaitTip, limits.WaitSeconds, AgentLimits.WaitSecondsRange,
            v => limits = limits with { WaitSeconds = v });
        changed |= RangeField("Time of a check or an image (s)", TailTip, limits.TailSeconds,
            AgentLimits.TailSecondsRange, v => limits = limits with { TailSeconds = v });
        changed |= RangeField("Size of a request (MB)",
            "The largest request. The change applies at the next start of the server.", limits.RequestMegabytes,
            AgentLimits.RequestMegabytesRange, v => limits = limits with { RequestMegabytes = v });
        changed |= RangeField("Largest side of an image (pixels)", RenderPixelsTip, limits.RenderPixels,
            AgentLimits.RenderPixelsRange, v => limits = limits with { RenderPixels = v });
        changed |= RangeField("Items of one edit",
            "The most items that one agent call deletes, copies, moves or saves into a prop group. A larger change is " +
            "not one gesture.", limits.EditItems, AgentLimits.EditItemsRange, v => limits = limits with { EditItems = v });
        changed |= RangeField("Sections of one edit",
            "The most sections that one agent edit changes, adds or removes. A larger edit changes nothing and gives the " +
            "agent an error.", limits.EditSections, AgentLimits.EditSectionsRange, v => limits = limits with { EditSections = v });
        changed |= RangeField("Steps of one batch",
            "The most steps of one agent batch. The editor runs a batch in one frame.", limits.BatchSteps,
            AgentLimits.BatchStepsRange, v => limits = limits with { BatchSteps = v });
        changed |= RangeField("Legs of one route",
            "The most legs of one patrol or trade route that the agent places. Each leg is one zone.", limits.RouteLegs,
            AgentLimits.RouteLegsRange, v => limits = limits with { RouteLegs = v });
        changed |= RangeField("Time of an export (min)",
            "How long an export of the agent can take. A longer export gives the agent an error. A write of the packages " +
            "that started goes on to its end.", limits.ExportMinutes, AgentLimits.ExportMinutesRange,
            v => limits = limits with { ExportMinutes = v });
        changed |= RangeField("Audio of one call (s)",
            "The most seconds of new audio that one agent call imports, in all steps of a batch. The editor keeps the " +
            "new audio in memory until you save. A larger call changes nothing and gives the agent an error.",
            limits.AudioSeconds, AgentLimits.AudioSecondsRange, v => limits = limits with { AudioSeconds = v });
        changed |= RangeField("Length of one audio file (s)",
            "The most seconds of one audio file that the agent imports as a comm line or a sound. The import removes " +
            "the silence at the start and the end first. A longer file gives the agent an error.", limits.LineSeconds,
            AgentLimits.LineSecondsRange, v => limits = limits with { LineSeconds = v });
        if (changed)
        {
            settings.Limits = limits.Clamped();
            window.Settings.Save();
        }
    }

    /// <summary>
    /// A whole-number field of the agent settings with its range. A typed value in the range changes the setting. A
    /// typed value outside the range stays in the field, and the field shows the reason in red. The setting then keeps
    /// its value (UI rule 2).
    /// </summary>
    /// <returns>True when the setting changed.</returns>
    private bool RangeField(string label, string tooltip, int value, (int Min, int Max) range, Action<int> set)
    {
        var shown = drafts.TryGetValue(label, out var draft) ? draft : value;
        ImGui.SetNextItemWidth(MathF.Truncate(120 * ImGuiHelper.Scale));
        var typed = ImGui.InputInt(label, ref shown, 0);
        var rangeText = $"Use a value from {range.Min} to {range.Max}.";
        ImGui.SetItemTooltip($"{tooltip} {rangeText}");
        var changed = false;
        if (typed)
        {
            if (shown >= range.Min && shown <= range.Max)
            {
                drafts.Remove(label);
                set(shown);
                changed = true;
            }
            else
            {
                drafts[label] = shown;
            }
        }
        if (drafts.ContainsKey(label))
            ImGui.TextColored(EditorTheme.Error, $"{EditorIcons.ExclamationTriangle}  {rangeText} The setting keeps {value}.");
        return changed;
    }

    /// <summary>The text of <c>.mcp.json</c> for Claude Code: the HTTP server and the token helper.</summary>
    internal static string McpJson(int serverPort, string oltool) => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            ["openlancer"] = new JsonObject
            {
                ["type"] = "http",
                ["url"] = $"http://127.0.0.1:{serverPort}{AgentServer.Endpoint}",
                ["headersHelper"] = $"\"{oltool}\" mcp token",
            },
        },
    }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    /// <summary>The Connect dialog: the text of <c>.mcp.json</c> with the real port and the real folder of oltool, and
    /// a Copy button (section 6.3 of the MCP1 design).</summary>
    private sealed class ConnectDialog : ModalDialog
    {
        private string text = "";
        private int port;

        protected override string Title => "Connect an agent";

        public void Show(int serverPort)
        {
            port = serverPort;
            text = McpJson(serverPort, ProgramPaths.Oltool);
            Open();
        }

        protected override void Body()
        {
            ImGui.TextWrapped("Add this text to the file .mcp.json in the folder of your agent project. Then start the agent " +
                              "program in that folder.");
            ImGui.Text($"Server address: http://127.0.0.1:{port}{AgentServer.Endpoint}");
            var size = new Vector2(MathF.Truncate(460 * ImGuiHelper.Scale), ImGui.GetTextLineHeight() * 10);
            ImGui.InputTextMultiline("##mcp-json", ref text, 4096, size, ImGuiInputTextFlags.ReadOnly);
            if (Button("Copy", primary: true))
                ImGui.SetClipboardText(text);
            ImGui.SameLine();
            if (Button("Close"))
                Close();
        }
    }
}
