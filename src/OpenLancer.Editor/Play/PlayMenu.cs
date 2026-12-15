using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using LibreLancer.Data.GameData.World;
using LibreLancer.Data.Schema.MissionLists;
using LibreLancer.ImUI;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Editor.Logs;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Ui;
using OpenLancer.Runtime.Play;

namespace OpenLancer.Editor.Play;

/// <summary>A system and its bases, for the Play at base list.</summary>
internal sealed record BaseGroup(StarSystem System, IReadOnlyList<Base> Bases);

/// <summary>
/// The Play controls of the main menu bar (section 11.1 of the M4 design): the Play menu, and three buttons in the
/// middle of the bar, as Unity has them. The buttons are Play, a down arrow that opens the Play menu, and Stop.
/// </summary>
/// <remarks>
/// A Play control only asks <see cref="PlayController"/> for a play. The request runs after the layout of the frame,
/// and it waits for the end of an open field edit or drag (section 9.1). So a click on Play while a field of the Inspector
/// is open ends the field, and the save has its edit.
/// </remarks>
internal sealed class PlayMenu(EditorWindow window)
{
    private const string MenuPopup = "##play-menu";

    // The Play at base list, made when the list opens.
    private IReadOnlyList<BaseGroup> bases = [];

    // The note of new bases of the edit view that the game data does not have yet, or null (see PlayChecks.NewBases).
    private string? newBases;

    /// <summary>
    /// The bases by system, in the order of the systems of the game data, with the open system first. A base without a
    /// system of the game data is not in the list, because the play starts in the system of the base.
    /// </summary>
    /// <param name="open">The nickname of the open system, or null.</param>
    internal static IReadOnlyList<BaseGroup> BaseGroups(IEnumerable<StarSystem> systems, IEnumerable<Base> bases,
        string? open)
    {
        var bySystem = bases.Where(b => b.System != null).ToLookup(b => b.System!, StringComparer.OrdinalIgnoreCase);
        var groups = systems.Select(s => new BaseGroup(s, bySystem[s.Nickname].ToList())).Where(g => g.Bases.Count > 0)
            .ToList();
        var first = groups.FindIndex(g => g.System.Nickname.Equals(open, StringComparison.OrdinalIgnoreCase));
        if (first > 0)
        {
            var group = groups[first];
            groups.RemoveAt(first);
            groups.Insert(0, group);
        }

        return groups;
    }

    /// <summary>Plays from the Scene camera: the Play button, F5 and Play from camera. A running game closes first
    /// (section 9.9). The request keeps the camera. The start check of section 9.5 runs when the game starts (see
    /// <see cref="SpawnPoint.FromCamera"/>).</summary>
    public void PlayFromCamera()
    {
        if (CameraBlock() is { } reason)
        {
            Log(ConsoleSeverity.Warning, $"Play from camera is not available: {reason}");
            return;
        }

        Request(CameraStart(window.Scene.System!));
    }

    /// <summary>
    /// F5 and the Play button (decision D744 of the M6c design): in the Mission tab with an open mission, a mission play
    /// from the play start of the mission. Else Play from camera, as milestone M4 defines it.
    /// </summary>
    public void PlayF5()
    {
        if (OpenMission is { } script)
        {
            window.Missions.Plays.PlayFromPlayStart(script);
            return;
        }

        PlayFromCamera();
    }

    /// <summary>The script of the open mission while the Mission tab shows it, else null. F5 then plays the
    /// mission.</summary>
    private string? OpenMission =>
        window.CenterMode == CenterMode.Mission && window.Missions.OpenPrefab == null ? window.Missions.OpenPath : null;

    /// <summary>Stops the game, or ends it at once when Stop is Force stop: the Stop button, Shift+F5 and Stop. The game
    /// of Play in OpenLancer stops first. Else the game of the play copy stops (milestone M11). It is the stop request of
    /// the shared command layer (<see cref="PlayRequests.Stop"/>).</summary>
    public void Stop() => PlayRequests.Stop(window.Play, window.GamePlay);

    /// <summary>True while a game runs that Stop stops.</summary>
    private bool CanStop => window.Play.Status != PlayStatus.Idle || window.GamePlay.GameRuns;

    /// <summary>True when Stop ends the game that it stops at once.</summary>
    private bool ForceStop => window.Play.Status != PlayStatus.Idle ? window.Play.ForceStop : window.GamePlay.ForceStop;

    /// <summary>The items of the Play menu, in the menu bar and in the popup of the arrow button.</summary>
    public void Menu()
    {
        var play = window.Play;
        var block = CameraBlock();
        // F5 runs one of the two items: the mission play in the Mission tab with an open mission, else this one.
        var playKey = OpenMission == null ? EditorKeys.Play.Chord.Text : "";
        if (MenuItems.Item(EditorIcons.Play, "Play from camera", block, PlayTooltip(null), playKey))
        {
            PlayFromCamera();
        }

        BaseMenu();
        MissionMenu();
        ImGui.Separator();
        ShipItems();
        ImGui.Separator();
        GameItems();
        ImGui.Separator();
        if (MenuItems.Item(EditorIcons.SyncAlt, "Reload game", play.ReloadBlock,
                "The running game loads the mod files again and continues at the same place. Use it after a change " +
                "outside the editor. A save reloads the game itself when its validation passes."))
        {
            play.Reload();
        }

        if (MenuItems.Item(EditorIcons.Stop, StopLabel(ForceStop), CanStop ? null : NoGameRuns, StopTooltip(),
                EditorKeys.Stop.Chord.Text))
        {
            Stop();
        }
    }

    /// <summary>Draws the Play, menu and Stop buttons in the middle of the main menu bar. Call it in the menu bar after
    /// the menus, while the menu colors are pushed, so that the Play menu of the arrow button gets them.</summary>
    public void Buttons()
    {
        var play = window.Play;
        var scale = ImGuiHelper.Scale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var width = 3 * ToolbarItems.IconWidth + 2 * spacing;
        // In the middle of the window, or after the menus when the window is too narrow for that.
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), MathF.Truncate((ImGui.GetWindowWidth() - width) / 2)));
        EditorTheme.PushFlatButtonColors();

        // The Play button shows pressed while a game runs. A click then closes the game and plays again. In the Mission
        // tab, it plays the open mission from its play start, as F5 does.
        var running = play.Status != PlayStatus.Idle;
        var mission = OpenMission;
        var block = mission == null ? CameraBlock() : null;
        var tooltip = mission == null
            ? PlayTooltip(block)
            : $"Play the mission from its play start (F5): {window.Missions.Plays.StartNameOf(mission)}.";
        if (ToolbarItems.Toggle("play", EditorIcons.Play, tooltip, running, block == null) != running)
        {
            PlayF5();
        }

        ImGui.SameLine();
        if (ToolbarItems.Button("play-menu", EditorIcons.CaretDown, "Play menu"))
        {
            ImGui.OpenPopup(MenuPopup);
        }

        // The menu opens below the button.
        ImGui.SetNextWindowPos(new Vector2(ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().Y + 2 * scale),
            ImGuiCond.Appearing);
        if (ImGui.BeginPopup(MenuPopup))
        {
            Menu();
            ImGui.EndPopup();
        }

        ImGui.SameLine();
        if (ToolbarItems.Button("stop", EditorIcons.Stop, StopTooltip(), CanStop))
        {
            Stop();
        }

        EditorTheme.PopFlatButtonColors();
    }

    /// <summary>
    /// The submenu "Play mission" while a mission is open (section 5.2 of the M6c design): the play start, the link, the
    /// mission start, one item for each checkpoint, and "Restart the mission" while a mission play runs. Only the Play
    /// button of a node, "Play from here" and "Set as play start" change the play start. The item of the play start shows
    /// F5 while F5 runs it. The mission start and the checkpoints start at their suggested places, because the start place
    /// of the play start is for its own start. The link comes before the mission start, because the start rule of the
    /// link starts the mission (section 5.2 of the mission list design).
    /// </summary>
    private void MissionMenu()
    {
        var plays = window.Missions.Plays;
        var script = window.Missions.OpenPath;
        var analysis = script == null ? null : window.Missions.Analysis(script);
        if (!MenuItems.BeginMenu($"{EditorIcons.Play}   Play mission",
                analysis == null ? NoMission : MenuItems.NoGameData(window.Session),
                "Play a mission in OpenLancer."))
        {
            return;
        }

        if (ImGui.MenuItem($"From the play start ({plays.StartNameOf(script!)})",
                OpenMission == script ? EditorKeys.Play.Chord.Text : ""))
        {
            plays.PlayFromPlayStart(script!);
        }

        ImGui.SetItemTooltip("Play the mission from its play start in OpenLancer.");
        var (linkBlock, linkTip) = LinkItem(script!, analysis!.Script.Host);
        if (MenuItems.Item("From the link", linkBlock, linkTip))
        {
            plays.PlayFromLink(script!);
        }

        if (ImGui.MenuItem("From the mission start"))
        {
            plays.Request(new MissionPlayRequest(script!, MissionStartPoint.MissionStart));
        }

        ImGui.SetItemTooltip(MissionStartTip);
        foreach (var checkpoint in DryRun.Checkpoints(analysis.Index))
        {
            if (ImGui.MenuItem($"From checkpoint {RunOverlay.TriggerName(analysis, checkpoint.Nickname)}"))
            {
                plays.Request(new MissionPlayRequest(script!, MissionStartPoint.At(checkpoint.Nickname)));
            }

            ImGui.SetItemTooltip(CheckpointTip);
        }

        // While Restart cannot run, the item shows only while a mission play runs.
        var restart = window.Play.RestartBlock;
        if ((restart == null || window.Play.Mission != null) &&
            MenuItems.Item("Restart the mission", restart, RestartTip))
        {
            window.Play.RestartMission();
        }

        ImGui.EndMenu();
    }

    // The tooltips of the submenu "Play mission" (section 8.4 of the M6c design).
    internal const string MissionStartTip = "Play the mission from the start triggers in OpenLancer, at the suggested " +
                                            "start place. The play start does not change.";

    internal const string CheckpointTip = "Play the mission from this checkpoint in OpenLancer, as a load of a saved game " +
                                          "does, at the suggested start place. The play start does not change.";

    internal const string RestartTip = "Start the mission play again from its start, with the saved files. Unsaved " +
                                       "edits do not go to the game.";

    /// <summary>The tooltip of "From the link" for a link with the start "launch".</summary>
    internal const string LaunchLinkTip = "Play the mission in OpenLancer as the game starts it from its link. The play " +
                                          "starts docked at the base of the link. Launch, and the mission starts after " +
                                          "the delay of the link. The play start does not change.";

    /// <summary>The tooltip of "From the link" for a link with the start "jobboard".</summary>
    internal const string JobBoardLinkTip = "Play the mission in OpenLancer as the game starts it from its link. The " +
                                            "play starts docked at the base of the link. Accept the offer of the link on " +
                                            "the job board to start the mission. The play start does not change.";

    /// <summary>The state of "From the link" for a script and its host: the reason of the start plan when the item is off
    /// (the script of a story slot, a script without a link, or a link that names another script), else the tooltip of
    /// the start rule of the link.</summary>
    internal static (string? Reason, string? Tooltip) LinkItem(string script, StartHost host) =>
        StartPlan.MakeFromLink(script, host) is { CanStart: false, Reason: var reason }
            ? (reason, null)
            : (null, host.Link!.Start == MissionStart.JobBoard ? JobBoardLinkTip : LaunchLinkTip);

    /// <summary>The reason of the submenus "Play mission" and "Play mission in the game" while no mission is
    /// open.</summary>
    internal const string NoMission = "Open a mission in the Mission tab.";

    // The parts of the tooltips of "From the link in <game>" (section 6.6 of the mission list design).
    private const string GameLinkInstall = "Save the active mod, install the mods of the profile into the play copy, and " +
                                           "start its game. Only the mission list of the play copy gets test = true " +
                                           "for this link. The mod does not change. Load a saved game in a story " +
                                           "window, when no mission runs. ";

    private const string GameLinkLater = " A play from a trigger in the game comes with a later version.";

    /// <summary>The tooltip of "From the link in &lt;game&gt;" for a link with the start "launch".</summary>
    internal const string GameLaunchLinkTip = GameLinkInstall + "Then launch from the base of the link. The mission " +
                                              "starts after the delay of the link." + GameLinkLater;

    /// <summary>The tooltip of "From the link in &lt;game&gt;" for a link with the start "jobboard".</summary>
    internal const string GameJobBoardLinkTip = GameLinkInstall + "Then accept the offer of the link on the job board " +
                                                "of its base." + GameLinkLater;

    /// <summary>The tooltip of the submenu "Play mission in the game".</summary>
    internal const string GameMissionTip = "Play the open mission in the play copy of a linked game.";

    /// <summary>The state of "From the link in &lt;game&gt;": the reason of <see cref="LinkItem"/> when the script has no
    /// link of its own, else the reason of Play in the game (no profile or busy), else the tooltip of the start rule of
    /// the link, with the note of the game as <see cref="GameTooltip"/> has it.</summary>
    /// <param name="block">Why Play in the game cannot start now, or null.</param>
    /// <param name="note">The note of the game (see <see cref="PlayTarget.Note"/>), or null.</param>
    internal static (string? Reason, string? Tooltip) GameLinkItem(string script, StartHost host, string? block,
        string? note = null) =>
        LinkItem(script, host) is { Reason: { } reason } ? (reason, null)
        : block != null ? (block, null)
        : (null, (host.Link!.Start == MissionStart.JobBoard ? GameJobBoardLinkTip : GameLaunchLinkTip) +
                 (note is { } text ? $"\n\n{text}" : ""));

    /// <summary>The reason of Stop while no game runs.</summary>
    internal const string NoGameRuns = "No game runs.";

    /// <summary>Why Play from camera cannot run now, or null when it can: the checks that the agent tool play shares
    /// (<see cref="PlayChecks.CameraBlock"/>).</summary>
    private string? CameraBlock() =>
        window.PlayCameraBlock(window.Scene.System is { } open ? CameraStart(open) : null);

    /// <summary>The start of Play from camera in the open system.</summary>
    private PlayStart.InSpace CameraStart(StarSystem open) =>
        new(open.Nickname, window.Scene.CameraPosition, window.Scene.CameraOrientation);

    private string PlayTooltip(string? block) =>
        block ?? (window.Play.Status != PlayStatus.Idle
            ? "Close the game and play again at the camera (F5)"
            : "Play from camera (F5): save the active mod, then fly where the Scene camera is");

    private string StopTooltip() => StopTip(ForceStop);

    /// <summary>The label of Stop: "Force stop" while Stop ends the game process at once, else "Stop". The Play menu and
    /// the banner of a mission play use it.</summary>
    internal static string StopLabel(bool force) => force ? "Force stop" : "Stop";

    /// <summary>The tooltip of Stop.</summary>
    internal static string StopTip(bool force) => force
        ? "Force stop (Shift+F5): the game does not respond, so this ends its process"
        : "Stop the game (Shift+F5)";

    /// <summary>The tooltip of a Play in the game item, with the note of the game (see <see cref="PlayTarget.Note"/>).</summary>
    internal static string GameTooltip(PlayTarget target) =>
        $"Save the active mod, install the mods of the profile into the play copy of {target.Root}, and start its " +
        "game. Your game folder does not change." + (target.Note is { } note ? $"\n\n{note}" : "");

    /// <summary>
    /// The items of Play in the game (section 8.8 of the M11 design, decision D324). Each play target has an item. Host
    /// test server has an item for each play target with FLServer.exe. Join test server and Stop test server follow.
    /// </summary>
    private void GameItems()
    {
        var games = window.GamePlay;
        var targets = games.Targets;
        var last = games.LastTarget;
        var block = window.Session == null ? MenuItems.NoProfile
            : games.Busy ? GamePlay.BusyReason
            : null;
        if (targets.Count == 0)
        {
            MenuItems.Item(EditorIcons.Rocket, "Play in the game", GamePlay.NoTarget,
                shortcut: EditorKeys.PlayInGame.Chord.Text);
        }

        foreach (var target in targets)
        {
            if (MenuItems.Item(EditorIcons.Rocket, $"Play in {target.Name}##{target.Root}", block,
                    GameTooltip(target), target == last ? EditorKeys.PlayInGame.Chord.Text : ""))
            {
                games.Play(target);
            }
        }

        GameMissionMenu(targets, block);

        var servers = targets.Where(t => t.HasServer).ToList();
        if (MenuItems.BeginMenu($"{EditorIcons.SatelliteDish}   Host test server",
                servers.Count == 0 ? "Link a game folder with its FLServer.exe in File > Game link." : block,
                "Start FLServer of a play copy with the mods of the profile. Then join it from the game."))
        {
            foreach (var target in servers)
            {
                if (ImGui.MenuItem($"{target.Name}##{target.Root}"))
                {
                    games.HostServer(target);
                }

                ImGui.SetItemTooltip($"Install the mods into the play copy of {target.Root}, and start its FLServer.");
            }

            ImGui.EndMenu();
        }

        if (MenuItems.Item(EditorIcons.SatelliteDish, "Join test server", games.JoinBlock,
                "Start the game of the play copy of the test server. Join the server in its multiplayer menu."))
        {
            games.JoinServer();
        }

        if (MenuItems.Item(EditorIcons.Stop, games.ServerForceStop ? "Force stop test server" : "Stop test server",
                games.ServerRuns ? null : "No test server runs.",
                games.ServerForceStop
                    ? "FLServer saves its characters, which can take up to 60 seconds. Force stop ends it at once."
                    : "Close FLServer. It saves its characters first."))
        {
            games.StopServer();
        }
    }

    /// <summary>
    /// The submenu "Play mission in the game" while a mission is open (section 6.6 of the mission list design): "From the
    /// link in &lt;game&gt;" for each play target. Its install gives the link <c>test = true</c> only in the mission list
    /// of the play copy. A play from a trigger in the game comes with a later version.
    /// </summary>
    /// <param name="block">Why Play in the game cannot start now, or null.</param>
    private void GameMissionMenu(IReadOnlyList<PlayTarget> targets, string? block)
    {
        var script = window.Missions.OpenPath;
        var analysis = script == null ? null : window.Missions.Analysis(script);
        if (!MenuItems.BeginMenu($"{EditorIcons.Rocket}   Play mission in the game",
                analysis == null ? NoMission : targets.Count == 0 ? GamePlay.NoTarget : null, GameMissionTip))
        {
            return;
        }

        foreach (var target in targets)
        {
            var (reason, tooltip) = GameLinkItem(script!, analysis!.Script.Host, block, target.Note);
            if (MenuItems.Item($"From the link in {target.Name}##link-{target.Root}", reason, tooltip))
            {
                window.GamePlay.PlayFromLink(target, script!);
            }
        }

        ImGui.EndMenu();
    }

    /// <summary>The Play at base list: the bases of the open system first, then the other bases by system (section
    /// 9.7).</summary>
    private void BaseMenu()
    {
        var data = window.Session?.GameData;
        if (!MenuItems.BeginMenu($"{EditorIcons.Building}   Play at base", MenuItems.NoGameData(window.Session)))
        {
            return;
        }

        var open = window.Scene.System?.Nickname;
        if (ImGui.IsWindowAppearing())
        {
            var items = data!.Items;
            bases = BaseGroups(items.Systems, items.Bases, open);
            newBases = PlayChecks.NewBases(
                window.Session?.Edits.Lists.List("base")?.Entries.Select(e => e.Value) ?? [],
                b => items.Bases.Get(b) != null);
        }

        for (var i = 0; i < bases.Count; i++)
        {
            var group = bases[i];
            if (i == 0 && group.System.Nickname.Equals(open, StringComparison.OrdinalIgnoreCase))
            {
                ImGui.TextDisabled(Named(group.System));
                BaseItems(group);
                ImGui.Separator();
            }
            else if (ImGui.BeginMenu($"{Named(group.System)}##{group.System.Nickname}"))
            {
                BaseItems(group);
                ImGui.EndMenu();
            }
        }

        if (bases.Count == 0)
        {
            MenuItems.Note("The game data has no bases");
        }

        if (newBases != null)
        {
            MenuItems.Note(newBases);
        }

        ImGui.EndMenu();
    }

    private void BaseItems(BaseGroup group)
    {
        foreach (var dock in group.Bases)
        {
            var name = window.Session?.ItemName(dock) is { Length: > 0 } text ? text : dock.Nickname;
            if (ImGui.MenuItem($"{name}##{dock.Nickname}", dock.Nickname))
            {
                Request(new PlayStart.AtBase(dock.Nickname));
            }
        }
    }

    /// <summary>The ship line and Use the default ship (section 11.2, decision D15).</summary>
    private void ShipItems()
    {
        var session = window.Session;
        var package = session == null ? null : window.Settings.PlayPackageOf(session.Profile.FilePath);
        var (text, tooltip) = PlayShips.ShipText(session, package);
        MenuItems.Note($"{EditorIcons.SpaceShuttle}   Ship: {text}", tooltip);
        if (MenuItems.Item(EditorIcons.Undo, "Use the default ship",
                package == null ? "Play uses the default ship already." : null))
        {
            window.UseForPlay(null);
        }
    }

    /// <summary>"New York (Li01)", or only the nickname when the system has no name.</summary>
    private string Named(StarSystem system) =>
        window.Session?.ItemName(system) is { Length: > 0 } name ? $"{name} ({system.Nickname})" : system.Nickname;

    /// <summary>Asks for a play after the checks that the agent tool play shares (<see cref="PlayChecks"/>).</summary>
    private void Request(PlayStart start)
    {
        if (window.PlayStartBlock(start) is { } block)
        {
            Log(ConsoleSeverity.Warning, $"Play is not available: {block.Reason}");
            return;
        }

        window.Play.Request(start, window.PlayPackage);
    }

    private void Log(ConsoleSeverity severity, string message) =>
        window.Log.Add(severity, PlayController.Source, message);
}
