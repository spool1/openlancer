# The cutscene editor

The editor opens each cutscene script (`.thn`) of the game data: the retail scripts and the scripts of the mods. It shows the entities and the events of a script on a timeline. It previews the script as the game plays it, and it shows each value in the Inspector. With an active mod, it also edits the script. A save writes the changes into the mod as a THN patch. The format of a THN patch is in [MOD_FORMAT.md](MOD_FORMAT.md), section "Cutscenes".

Without an active mod, the editor shows each cutscene and takes no edits. So you can study how the retail cutscenes work, and no mod changes.

This version has these limits:

- The preview plays the sounds of the open script in 2D only. It does not play the position of a sound, START_AUDIO_PROP_ANIM, or the sounds of the other scripts of a room.
- A new cutscene is a text file. Nobody checked a new cutscene in the retail games yet, so the editor marks it "not checked in the retail games".
- The editor cannot change a whole cutscene file of a mod into a patch.
- The validation reports only the errors that stop a cutscene, the templates that name no item and the clips that the game does not have. It does not report warnings, for example an event after the end of the script.
- A change of the active mod in the game data can break a cutscene that no mod changes. The save gate and the export find such a cutscene, but `oltool validate` does not check it.

## Browse and preview the retail cutscenes

1. Start `OpenLancer.Editor.exe` in the folder that you extracted from the release zip. The editor opens the profile that you opened last. The first time, it asks for your game, as [Getting started](GETTING_STARTED.md#start-the-editor-and-link-your-game) tells.
2. To open another profile, click File > Open profile, then click the profile. A profile without mods shows only the retail data.
3. Click Mod > None (read-only). The editor then shows all mods of the profile and takes no edits.
4. Click the Cutscenes tab at the bottom of the window. A scan reads each script one time. Until the scan ends, the toolbar of the tab shows "reading" and the count of the scripts that it read.
5. Type a part of the name or of the path in the filter field, for example `s002xe`. To show one category or group of scripts, select it in the group menu next to the filter, for example Main story or Mission 1.
6. Double-click a row. The script opens in the Cutscene tab, beside the Scene tab, and in the Timeline tab, beside the Cutscenes tab.
7. In the toolbar of the Timeline, click the play button after the label Preview. Or click in the Timeline and press Space.
8. To go to a time, drag on the ruler of the Timeline or on the scrub bar below the view. Or type the time in the time field at the right end of the scrub bar.
9. Click an event in the Timeline, or the name of an entity in the Timeline or in the Hierarchy. The Inspector shows its values. The event links in the Inspector page of an entity select its events.
10. To look through a camera from the free camera, select the CAMERA entity. Then click Align view to camera, the eye button of the Cutscene toolbar. The view changes to Free mode, with the pose and the field of view of the camera at the playhead.
11. To see the shot as the game shows it again, click Shot, the video camera button of the Cutscene toolbar.

The question mark button at the end of the Cutscene toolbar lists the keys of the preview and of Free mode.

## The Cutscenes tab

The Cutscenes tab is at the bottom, beside the Database, the Console and the Timeline. It lists each cutscene script (`.thn`) of the edit view: the base data, the mods before the active mod, and the active mod. It works also in a profile without an active mod.

| Column | Content |
|---|---|
| Name, Folder | The file name, and the folder group of the path: Bases, Story, GCS, Missions, Extras, Vendors or Intro, Mods for the new cutscenes under `DATA/MODS/`, and Other. The group menu uses the categories of the cutscene list (see "The cutscene list"), not the folder groups. |
| Duration, Entities, Events | The `duration` global and the number of entities and events. A scan reads each script once, a part in each frame, so the counts fill in during the first seconds. The tooltip of a script that the scan cannot read tells why. |
| Used by | The INI lines that name the script, for example `M000_s002xe_Li01_01_nrml.ini [CharacterEncounter] action`. The editor reads each value below `DATA`, with either separator and in any case, so `missions\\m01a\\x.thn` and `Missions/M01a/x.thn` name one script. The column reads the INI lines with the unsaved edits, so an unsaved line shows at once and its undo removes it. A click on the line shows its section in the Inspector. The tooltip and the menu of the row list all lines. |
| State | Retail (no mod changes the script), Changed by a lower mod (a mod before the active mod adds it, patches it or replaces it), Patched here (the active mod has a THN patch), Replaced here (the active mod has a whole file for a lower script) or New here (the active mod adds the script). A dot after the state marks unsaved edits. |

Filter the list by name or path, or by a category or group of the group menu. The group menu has "All cutscenes", then each category of the cutscene list with its groups below it, and the number of scripts of each. A new cutscene that is not saved is in Mod cutscenes. A click on a column header sorts the list. The commands are in the toolbar and in the menu of a row:

- **New cutscene** (the plus button of the toolbar) makes a new script in the active mod (see "Make a new cutscene").
- **Open** (or a double-click) opens the script in the Cutscene tab and in the Timeline. One cutscene is open at a time.
- **Revert** puts back the script as the mods before the active mod leave it. The next save then deletes the patch of the active mod. Revert is one entry of the edit history. It is not available for a whole file of the active mod, and not when the active mod does not change the script.
- **Rename** (F2) and **Delete** (the Delete key) are only in the menu of a row with the state New here. They act on a new cutscene of the active mod, as `rename_item` and `delete_items` do (see "Rename and delete a cutscene file" in [MCP.md](MCP.md)). As in the Unity Project window, the keys act on the selected row while the list has the focus.
  - **Rename** opens the field "New name" with the file name. Type the new name without `.thn`, and push Enter. The script moves to the new name in its folder. Each line of the active mod that names the script gets the new path, for example an `Act_CallThorn` line or a room line. When the Cutscene tab shows the script, it opens the script at the new path.
  - **Delete** removes the script and its row at once. The next save deletes its file. Each line that names the script keeps the path and shows "Missing". The save stops at such a line of the active mod.
  - A line of a lower mod, and a line that the editor cannot change, keep the old path after a rename and show "Missing". When an edit leaves a line with "Missing", a dialog lists these lines first. Then click **Rename** or **Delete**, or **Cancel**. When the new name is not valid or a cutscene has the path, the dialog tells why.
  - One undo takes back the file and the lines.
- **Copy path** copies the install path, for example `DATA\Scripts\Story\s002xe_nrml_sinclair_li_01_Cityscape_01.thn`.
- **Copy INI value** copies the path below `DATA`, for example `Scripts\Story\s002xe_nrml_sinclair_li_01_Cityscape_01.thn`. An INI line, for example `start_script`, names a cutscene in this form.

A new cutscene shows in the list at once, with the state New here and a dot, also before its save. After the save, its row comes from the game data, as the other rows do.

## Make a new cutscene

1. Click Mod, then click the mod that gets the cutscene. The mod must not be in the OpenLancer repo.
2. In the toolbar of the Cutscenes tab, click **New cutscene**.
3. Type a name. Use only letters, digits, `_` and `-`. The popup shows the install path, for example `DATA\MODS\my-mod\CUTSCENES\bar_shot.thn`.
4. In **Kind**, pick **Room** for a room or a base scene, or **Space** for a mission line in space.
5. Click **Create**, or press Enter. When Create is off, its tooltip tells why.

The new script is 10 s long. It has a SCENE, a MONITOR and a CAMERA at the origin, and a cut to the camera at 0. A Room script has the median lens of the retail cameras of the bases.

The new script opens in the Cutscene tab in the context Script only, because no INI line names it yet. New cutscene is one entry of the edit history. An undo takes the cutscene back and closes it. A save writes the script as a whole Lua text file into the `files` folder of the mod. A save after the undo deletes that file.

A Space script has the lens of the game in space: `fovh` 35, `nearplane` 3 and `farplane` 250,000. It also has the marker `Mk_main_object` at the origin. In space, the game moves that marker with the anchor of the mission line. A camera that you add to a space cutscene gets the same lens.

For Space, the popup shows the length of the INI value. A mission line holds at most 47 characters of it, so the popup shows a warning for a longer value. Use a shorter name, or give the mod a shorter id.

In space, the game shows only the view of the MONITOR. A SET_CAMERA moves the MONITOR to a camera. When a script has more than one MONITOR, the retail games use the last one. Without a MONITOR, a CAMERA and a cut at 0 s, the view in space is not defined. A script with exactly one MONITOR, one CAMERA and no SET_CAMERA gets the cut at 0 s from the game.

Only the entity with the user property `main_object` follows the anchor of the mission line. The other entities stay at their positions in the system, unless an event attaches them to that entity or moves them. The game makes no ship, effect, character, light or sound of a space cutscene. It shows the mission objects in their place. Play a voice line with a mission comm line. The agent tool `get_cutscene` gives the problems of a space cutscene (see [MCP.md](MCP.md)).

F5 plays a space cutscene as the retail games do. OpenLancer also makes no ship, effect, character, light or sound of the script in space. The view uses the lens of the space camera of the game: `fovh` 35 and the planes 3 and 250,000. The game takes only the position and the rotation of the camera. So a camera with another lens shows the same view width.

The player ship takes no damage from the start of the line until `Act_RevertCam`. At the end of the script, the view comes back to the player ship. The player cannot fly the ship until `Act_RevertCam`. A line without an anchor, or with the anchor `Player`, plays on the player ship. When the anchor is not in space when the trigger runs, the game plays no cutscene. OpenLancer then writes a warning that names the anchor into the game log (see "Space cutscenes" in [PLAY.md](PLAY.md)).

To play the cutscene in a room, give a room line its INI value: copy it with **Copy INI value**, or pick the cutscene in the picker of the line (see "Data lists and pickers" in [MOD_FORMAT.md](MOD_FORMAT.md)). After the save and the reload of the game data, the context list of the Cutscene tab has the room.

To play a space cutscene, give an `Act_CallThorn` line of a mission trigger its INI value. The line can name the script before the save, because the mission checks find the new file at once. After an undo of New cutscene, the line names a file that does not exist, and the check of the line gives an error. The built-in prefab "Play space cutscene with lines" adds the line, the comm lines and the end of the camera (see "Behavior prefabs" in [MISSIONS.md](MISSIONS.md)). The agent tool `mission_add_space_cutscene` places it, and the prompt `space_cutscene` gives an agent all steps (see [MCP.md](MCP.md)).

The mission checks also check the script on each line that plays it, when the active mod adds or changes the script. A script without a MONITOR, a CAMERA or a cut at 0 s gives an error on the line. The save gate then stops such a line of the mod, and the agent tools refuse it. A line of the base game gets a warning. Two or more MONITOR entities give a warning on the line. When only mission lines play the script, its SOUND, PSYS and DEFORMABLE entities also give a warning. An edit of the script runs these checks again, also before the save.

The save gate also checks each space script that the active mod adds or changes, also before a mission line names it. A script with an entity that has the user property `main_object` plays in space, and so does a script that an `Act_CallThorn` line names. The gate uses the same rules and texts as the mission checks. A script without a MONITOR, a CAMERA or a cut at 0 s stops the save. The other two rules give warnings, and the save continues. A script of the lower layer gets no result. When the lower script has the same problem in space, the problem is a warning of the base game. The Problems section of the cutscene page shows these problems.

Each line also gets warnings about its place in the mission, also for a script of the base game. An anchor other than `Player` needs a `main_object` entity in the script. A spawn line in a trigger that can run before the line must spawn the anchor. The view comes back by itself at the end of the script. So a trigger that ends the camera after a delay must wait the length of the script times 1.15, rounded up. "Edit a mission" in [MISSIONS.md](MISSIONS.md) tells about these warnings.

The Console and the engine log get one line for each open, with the counts of the Timeline, for example "2 monitor lanes, 35 cuts (13 on the main monitor)", and the cameras that only an ignored monitor uses.

## The Cutscene tab

The Cutscene tab is beside the Scene tab. It previews the open cutscene script, also in a profile without an active mod. The cutscene list of its toolbar opens a script too (see "The cutscene list"). The preview reads the script with the unsaved edits of the session.

The context list sets how the preview plays the script. The editor suggests the context in which the game plays it:

| Context | Scripts | What the preview builds |
|---|---|---|
| Room | the set, scene, cart, start, landing and launching scripts of a room, the story cutscenes of `[CharacterEncounter]` at its `location`, and the mission ambients of `Act_AddAmbient` | The room as the game builds it: the set script, then the scene scripts of the room, then the script. Each script plays one time. When the script is the set script, a scene script or an ambient, the room plays without a cutscene: the view looks through the `[Camera]` of the room, and the player ship is on the `[PlayerShipPlacement]` marker. Else the script plays as the cutscene, with the fixtures of the room that play its characters. |
| Fidget | the scripts of `[MRoom] fixture`, `[Char] fidget` and the fidget segment of `[GenericScripts]` | A stand-in character at the spot of the fixture plays the `START_MOTION` events of the script, as the game plays a fidget. Without a room, the stand-in stands at the origin. |
| Space | the scripts of `Act_CallThorn` | The script in the star system of its mission line, with the starsphere, the planets, the stations and the lights of the system. The `system` key of the trigger of the line gives the system. Else a condition of the trigger that names a system, a base or a system object gives it. Else the triggers that start the trigger give it. Each system is one row under "In space". The row uses the first line of that system that gives a start, and the tooltip of the row names its trigger. The game makes none of the script objects in space and shows the mission objects in their place. The preview shows the script objects as stand-ins, and the **Script objects** toggle hides them. The preview also shows the ships and the solars of the mission at their start poses, and the **Mission objects** toggle hides them. A ship or a solar shows when the mission data gives its start and an archetype of the saved game data. An object whose model does not load does not show. The ships of a formation show, because a formation has no model of its own. While the mission objects show, a banner tells that they stand still. In the game, they fly their orders. The two toggles show only while the view shows the system. A `main_object` marker at the origin stands at the start of the anchor in the mission data. The static objects near it follow it. A line of the trigger, or of a trigger that starts it, that moves or spawns the anchor gives the start. Else the first line of the mission file that spawns it gives the start. Else its `[MsnShip]`, `[MsnSolar]` or `[MsnFormation]` gives it. A ship of a formation starts at the spawn position of the formation. Shot mode uses the lens of the space camera of the game: `fovh` 35 and the planes 3 and 250,000. The game takes only the pose of the CAMERA entity in space. When no rule finds a system, the preview plays the script alone, and a banner tells how to fix the mission line. The Console tells when the system loads. The rows and the start read the mission lines, the systems and the system objects with the unsaved edits. So an unsaved `Act_CallThorn` line gives its row at once, and its undo removes the row. The mission objects of the view also show the unsaved edits of the mission lines. A script that no mission line names has no Space row. The view shows the saved system. A banner tells when the system has unsaved edits. A new system that is not saved yet gives a row too. Its preview plays the script alone, and a banner tells you to save to see the system. |
| Script only | each script | The script alone, with the player ship of the Play package. A script with `$terrain_*` templates needs a room, because only the context of a room fills them in. A banner then names the room. |

The player ship is the ship of the Play package of the profile (see [PLAY.md](PLAY.md)).

The view has two modes, the two camera buttons of the toolbar:

- **Shot** shows the active THN camera with the letterbox of the game: the viewport is 1/1.39 of the height of the screen rectangle while a cutscene plays, and the whole screen rectangle when a room plays without a cutscene. The aspect list sets the ratio of the screen rectangle: the ratio of the panel, 4:3 or 16:9.
- **Free** shows the scene through the fly camera of the editor, in the whole panel. The controls are the controls of the Scene, at the scale of a room: 5 m/s at the start and a near plane of 0.05 m. In a space context, the starsphere of the system draws behind all objects with a sky camera at the pose of the fly camera, as in the Scene. Over the scene, a glyph marks each entity of the script, a frustum shows each camera (the active camera of the shot in yellow), and a line shows each motion path. A click selects the entity of a glyph, and a click on empty space selects the cutscene. `F` frames the selected entity. The Names button shows the names of all entities. A script without a camera opens in Free mode.

**Align view to camera** (the eye button) puts the free camera at the pose and the field of view of the selected camera, or of the active camera when no camera is selected, at the playhead. Then Free mode shows what the camera shows, across the width of the view. The frustum of that camera then shows the frame of the shot. In the star system of a space script, the free camera gets the field of view of the space camera of the game. The frustum of each camera gets it too. That field of view is `fovh` 35, half of the horizontal angle in degrees.

**Set camera from view** (the camera button beside it) writes the pose of the free camera into the start pose of the selected CAMERA (`spatialprops.pos` and `orient`), in one edit. Select a CAMERA entity and use Free mode first. Align view to camera and Set camera from view are the two camera commands of Unity.

In Free mode, the **gizmo** moves and turns the item of the selection, with the tools, the Local and World switch and the snap of the Scene gizmo. The move step of the snap is in meters (0.01 m to 10 m). A cutscene entity has no size, so the scale tool is off. Each drag is one edit, and the drag ends when you release the mouse button.

| Selection | What the gizmo changes |
|---|---|
| An entity | Its start pose: `spatialprops.pos` and `spatialprops.orient`. A MONITOR has no place in the scene. The engine does not make an entity with the REFERENCE flag: it uses the object with the same name that another script of the scene makes, for example the set script of the room. So the gizmo and Set camera from view do not change such an entity, and its Transform rows say why. |
| A START_SPATIAL_PROP_ANIM with one target | The target pose of the event: `spatialprops.pos` and `q_orient` of its props. A rotate always writes `q_orient`, because the engine cannot load the `orient` key of this event. |
| A START_SPATIAL_PROP_ANIM with a second target | The start pose of the entity of the second target. The engine moves the entity to the pose of that target in each frame, so the values of the event only choose which parts move. |
| A MOTION_PATH with a key selected in the Inspector | The key, in the frame of the path entity. The edit writes `path_data` again. |

Events can move an entity later, so the gizmo edits the start pose that W gives, not the pose of the shown frame. While the playhead is not at 0, a ring labeled "start pose" marks that pose, and a line joins it to the entity in the shown frame. The ring follows each frame of a drag.

The play button below the view plays and pauses the preview. The Preview controls are in the toolbar of the Timeline. They have circle icons, so they do not look like Play of the game: play, pause, stop, one frame back and forward, loop, pre-roll and the speed (0.25x to 2x). The loop plays the whole script, or the loop range of the ruler of the Timeline. With a loop range, a play from a playhead outside the range starts at the start of the range. The keys work while the Cutscene or the Timeline panel has the focus: Space plays or pauses, Home and End go to the start and the end, Left and Right go one frame (1/60 s), and Shift with Left or Right goes one second. F5 and Shift+F5 stay Play and Stop of the game. The preview runs while the Cutscene tab or the Timeline shows.

The preview steps at exactly 1/60 s, so a play to a time and a jump to that time give the same picture. A jump forward is fast. A jump back builds the scene again and runs it to the playhead. Until then, the view keeps the last frame, and the scrub bar shows the progress. A play from a scrubbed time starts with a pre-roll of 3 s at four times the speed, so that the particle effects that started before the playhead show as in the game. A jump to the start of the loop range starts with a pre-roll too. The scrub bar shows the first 600 s of a long script. The time field takes any time.

A play waits while the scene builds again or runs to the playhead, for example at the start of a pre-roll or of a loop. Then the play goes on from the frame that the view shows.

The preview plays the START_SOUND events of the open script in 2D, as the Unity Game view plays audio. The **Sound** toggle after the speed list turns the sound on and off, as Mute Audio of Unity does. The editor keeps the toggle in its settings, and it is on by default. The sound plays only while the preview plays forward: not during a pre-roll, a catch-up or a drag of the playhead. A play from the middle of a sound starts the sound at that time, also after a pause. The pitch follows the speed, so the sound stays in time with the picture.

A START_SOUND without `props.duration` plays nothing, as in the game. A voice line (`VoiceProfile_<line>` with a `userprops.speaker`) plays with the voice of the speaker in the scene. When the scene gives the speaker no voice, the preview takes the first voice of the game data that has the line, then `trent_voice` for the player, then `rvp146`. The Console tells which voice the preview took, and it names each sound that the game data does not have, one time.

A sound of the mod that the loaded game data does not have yet plays from its file in the mod, also before the save. An example is a new sound that the agent made with `sound_create`. The Console tells it one time. After the save and the reload of the game data, the sound plays from the game data, as the other sounds do.

When the script has no camera, the view shows only "This script has no camera". A problem of a build shows as a banner with the message of the engine, and the view keeps the last frame. A script with a path text that is not only a path does not go to the engine. Its build stops with a Console error that names the entity.

The readout button shows the build time, the step time and the steps of each frame. The bench of the preview is in [For developers](#for-developers).

### The cutscene list

The cutscene list at the left of the Cutscene toolbar puts each script in one category and one group. The categories and groups come from the paths and from the INI files of the game data:

| Category | Scripts | Groups |
|---|---|---|
| Intro scenes | The scenes behind the main menu: `DATA\SCRIPTS\INTRO` and the scene scripts of the start rooms of the intro bases. | None. |
| Main story | `DATA\SCRIPTS\STORY` and the folders of the story missions. | One group for each story mission, in story order. A script goes to the first mission whose folder has an INI file that names it, else to the mission of its folder. The rows follow the triggers of the mission file, so Mission 1 starts with the game opening. |
| Bases and rooms | `DATA\SCRIPTS\BASES`. | The region of the bases that play the script, for example Liberty. A tie goes to the region whose prefix starts the file name. Also "Three or more regions" and "Not used by a room". |
| Bar conversations | `DATA\SCRIPTS\GCS`. | The gender and the posture of `genericscripts.ini`, for example "Male, sitting", and "Not in the conversation list". |
| Characters | `DATA\SCRIPTS\EXTRAS` and `DATA\SCRIPTS\VENDORS`. | Generic fidgets and Vendor fidgets. |
| Random missions | `DATA\RANDOMMISSIONS`. | None. |
| Mod cutscenes | The new cutscenes of the mods in `DATA\MODS`, also the new cutscenes that are not saved. | One group for each mod. |
| Other | All other scripts. | The first folder below `DATA`. |

1. Click the cutscene list. The list opens with the open cutscene highlighted in its open group. The first time, Intro scenes, Main story and Mission 1 are open.
2. To open or close a category or a group, click its header. Each header shows the number of its scripts.
3. To read what a category holds, put the mouse on its header or on its info icon.
4. To find a script, type in the filter field. The filter searches all categories. It matches the file name, the path, the bases and the systems that play the script. It also matches the labels and the details of its category and group, for example `liberty`, `opening` or `menu`. The headers then show the number of matches and the total, for example "3 / 205".
5. To move the highlight, press Up or Down.
6. To open the highlighted script, or to open or close the highlighted header, press Enter.
7. To close the list, press Escape.

The filter looks for each word of the text by itself. So `mission 3` also finds the rows of other missions that have a 3 in their path.

A row with a dim glyph and the dim detail "not used" is a script that no INI line names. A row with the detail "new" is a new cutscene that is not saved. A saved space cutscene of a mod that no INI line names shows "in space" in place of "not used". A click on the open cutscene only closes the list, so the preview keeps its context and its playhead.

## The Timeline tab

The Timeline tab shows the events of the open cutscene on the time of the script. With an active mod, it also edits them. When the cutscene takes no edits, for example without an active mod, the toolbar of the Timeline shows "Read-only", and its tooltip tells why.

- The **ruler** shows the seconds and the end of the script. A drag on the ruler moves the playhead. A drag back builds the scene again when you release the mouse button. A thin bar shows the progress of the build. `Shift` and a drag on the ruler set the **loop range** and turn the loop on. Then the loop plays only that range. `Shift` and a click on the ruler clear the range.
- The **Cameras** group has one lane for each MONITOR. The engine sorts the monitors by `userprops.Priority` and uses only the first one. The lane of that monitor is the main lane: each cut is a diamond, and each shot is a segment with the name of its camera. The other lanes are grey, because the engine ignores their cuts. A camera that only an ignored monitor cuts to has an information mark, unless another event names it. For example, in s002xe a START_SPATIAL_PROP_ANIM moves `Cam_02_Intro_Trent_A` to the pose of `Cam_02_Intro_Trent_B`, so the pose of `Cam_02_Intro_Trent_B` matters, and it has no mark.
- Each **entity** has one row, in the group of its type: Cameras, Characters, Props, Lights, Effects, Sounds, Markers, Paths, Scene and Other. An event is on the row of its first target. An event whose first target names no entity of the script is in the group "Not in this script". The filter button hides the rows without events. A click on a group header opens or closes it.
- An event with a length is a **bar**, with its type and its second target. The points of its `param_curve` are ticks at the bottom of the bar. An event without a length is a **diamond**. A SET_CAMERA event has no length, so it is a diamond also when the data stores a length for it. The tooltip of an event gives its times, its targets and its notes.
- When bars of one row overlap, the row gets **sub-rows**, so no bar hides another bar. A bar takes the first sub-row where no bar overlaps it. Bars that only touch share a sub-row. An edit, an undo or a redo moves only the bars that it changes. During a drag, each bar stays in its sub-row. When you release the mouse button, the bars pack again. The diamonds stay on the first sub-row. Diamonds that overlap at the zoom of the view show as one diamond with a count. Its tooltip lists all of them, a click selects the last one in the file, and a box selects all of them.
- An event that starts **after the end** of the script has the warning color. Its tooltip gives the gap and whether a steady 60 frames per second runs it: the game runs an event only when its last frame passes the time of the event. The preview stops at the end, so it does not run such an event.
- An event that the game does not run in the context of the preview is **grey**: the events of a set script, the events of a fidget other than START_MOTION, and the cuts of an ignored monitor.

A click on an event selects it, and a double-click also moves the playhead to it. `Shift` and a click add an event to the selection or remove it. A drag on empty track space selects the events in the box. A click on a row selects its entity. `F` shows the selection on the timeline. `Ctrl` with the wheel zooms, and `Shift` with the wheel or the middle mouse button moves in time. The timeline shows at most 600 s at once.

The edits of the Timeline:

- A **drag of a bar or a diamond** moves the selected events in time. A drag of the **start of a bar** moves its time and keeps its end. A drag of the **end of a bar** changes its length (`props.duration`). A drag of the **end handle** of the ruler changes the `duration` of the script. Each change is a whole number of milliseconds, the grid of all retail times. With `Ctrl`, a moved edge snaps to the playhead and to the start and the end of the other events. `Esc` cancels a drag. Each drag is one edit, and it ends when you release the mouse button.
- `Delete` deletes the selected events. `Ctrl+C` copies them. `Ctrl+V` pastes them at the playhead: the earliest event starts at the playhead, and the others keep their offset. When an entity is selected, the events of the row of the copy move to that entity. The pasted times are on the 1 ms grid. `Ctrl+D` adds a copy of the selected events right after them, as Duplicate of Unity does: the earliest copy starts at the end of the event that ends last, and the copies keep their offsets. Events without a length move their copies one frame (17 ms) later. The copies take the selection, so that a drag moves them.
- The menu of a row (a right click) has **Add event** with the event types whose first target fits the entity, at the time of the click. A new event has the usual props of its type, for example START_MOTION with `animation`, `duration` and `time_scale = 1`. A new animation of props, for example START_SPATIAL_PROP_ANIM or START_CAMERA_PROP_ANIM, has an empty record of its props. The engine changes only the values that such an event has, so the new animation changes nothing until you set a value. An event that needs a second target gets the first entity that fits it, for example the first CAMERA for a SET_CAMERA on a monitor lane. The second target is never the entity of the row, an entity that a later entity with the same name hides, a MONITOR or the SCENE entity. Retail uses a MONITOR and the SCENE entity only as the first target of SET_CAMERA and START_FOG_PROP_ANIM. The menu also has **Paste here** and **Delete entity...**. When events name the entity, a dialog lists them and offers **Delete with events** or **Cancel**.
- The menu of an event has Copy, Duplicate, Delete and **Move before**. The engine runs the events of one time in the order of the file. Move before puts the event before another event of the same time. In a patch, the events after it become a delete and a new event, so Move before is off, with the reason, when such an event has a key that repeats in the lower cutscene.

While the Cutscene tab shows, the Hierarchy shows the open cutscene: the cutscene row, then the entities in the groups of the Timeline. A `t:` word of the search selects a type, for example `t:camera`. A double-click on an entity frames it in Free mode. The Scene tab and the Cutscene tab each keep their own selection.

## The Inspector of a cutscene

The Inspector shows the selected entity or event, the selected events, or the cutscene page when the cutscene is selected: the state, the duration, the counts, the monitors, the lines that use the script and the scripts of the preview. With an active mod, its rows edit W, and each edit is one entry of the edit history. A blue label and a bar mark a value that differs from the lower cutscene. The menu of a label has **Revert to the lower cutscene**, **Remove** and **Copy value**. The tooltip of a label names the engine lines that read the key.

- An entity shows the rows of its type, in the groups of its records: Transform, Camera, Light, Sound, Character, Path, Effect and User props. An event shows its time, length, type and targets, then the rows of its type. The time and the length change as a drag on the Timeline changes them: on the 1 ms grid, and not below 0. A key that the editor does not know shows in **Other keys** as Lua text, and the evaluator reads a new text. The text holds one value: a number, a text, a THN name, or a table of them. A statement, a call or an operator shows the reason and changes nothing, and the evaluator does not run it. A text that the Lua 3.2 compiler cannot read to its end, a line that starts with `$` and tables in more than 32 levels do the same. A THN file is ASCII, so a text with a character outside ASCII shows the reason and changes nothing. An escape such as `\200` that gives such a character does the same. A key that the engine does not read has a note, for example `No_Fog`. The engine reads the `userprops` keys without letter case, so a row edits the spelling that the entity has.
- A number shows the shortest text that gives the same float. A text that is not a number, or a number that is not finite, keeps the last valid value and shows the error. A position has an X, a Y and a Z field. A rotation matrix (`orient`) shows as Euler angles in degrees.
- A drag on the X, Y or Z label of a vector or of an `orient` row changes that value, as in the rows of a star system (see "Edits in the Inspector" in [MOD_FORMAT.md](MOD_FORMAT.md)). The step for each point comes from the largest value of the vector: `pos = { 12.5, 3.2, -40 }` gives 0.1. The `atten` of a light takes the step from the dragged value, and an angle of `orient` has steps of 0.5 degree. `Shift` gives steps of 0.1 times the step, and `Ctrl` gives steps of 10 times the step. One drag is one entry of the edit history, and `Esc` or the right mouse button cancels it. The point of a key of a motion path has the drag too. A quaternion (`q_orient`, the orientation of a path key) and the points of a curve have no label drag. A row needs a value of three numbers for a drag.
- Seven color rows have a swatch at the right of their fields. A click on it opens the color picker. The `diffuse` and `ambient` of a LIGHT and of a START_LIGHT_PROP_ANIM keep numbers from 0 to 1 with 3 decimals, because the engine applies them as they are. The `ambient` and the `fogcolor` of a SCENE, and the `fogcolor` of a START_FOG_PROP_ANIM, keep whole numbers from 0 to 255, because the engine divides them by 255. The engine does not read the `fogcolor` of a SCENE, so a pick there does not change the preview. One opening of the picker is one entry of the edit history. A click outside the picker keeps the color, and `Esc` puts back the color of the opening. A channel that you do not change keeps its value, for example `0.784314`.
- **Flags** of an entity are checkboxes: REFERENCE, LIT_DYNAMIC, LIT_AMBIENT and HIDDEN, and SPATIAL in place of LIT_DYNAMIC on a SOUND. A stored number stays a number, one flag from a name or from no key is the name of the flag, and else the value is the number that the engine reads. The flags of ATTACH_ENTITY, START_PATH_ANIMATION and START_SOUND, and the `event_flags` of START_MOTION and START_IK, are checkboxes with the same rules. An ATTACH_ENTITY without `flags` runs with POSITION and ORIENTATION, so its checkboxes show these two, and a click adds a bit to them or removes one. A THN name, for example `target_type`, is a list. A target of an event is a list of the entities that fit its role, with a button that selects the entity.
- The **template** of an entity has a picker of the data lists. A key of an INI section with a list has the same picker (see "Data lists and pickers" in [MOD_FORMAT.md](MOD_FORMAT.md)). The label of the row names the kind of the item. A DEFORMABLE has **Costume**, a PSYS has **Effect** and a SOUND has **Sound**. A COMPOUND has the kind of its category, for example **Ship**, **Solar archetype** or **Prop**.
- The list of a template has the items of the edit view with the unsaved edits. So a new ship of the active mod is in the list at once. The list of an effect has the effects and the visual effects, and the list of an asteroid has the asteroids and the mines. One opening of the list is one entry of the edit history. A new DEFORMABLE without a template shows "None (Costume)" with the text of the save gate, so you can pick a costume at once. A COMPOUND, a PSYS or a SOUND without a template also shows "None" with the kind, for example "None (Effect)".
- A template that the list does not have shows "Missing" with the kind and the name, for example "Missing (Costume): ghost". The game finds an item by the template as it is, so a name with a space before or after it is missing too. The text below the field is the text of the save gate without the element. When the save gate blocks the value, the field and the text have the error color, and the field has a red frame. A template that the lower cutscene has with the same problem has the warning color.
- A missing name that the save gate does not check also has the warning color, and the text below the field tells why. The game does not build such an entity from its template in this script. Examples are a REFERENCE entity and a COMPOUND in a script that the game plays only in space.
- In a space cutscene, a COMPOUND, a DEFORMABLE, a LIGHT, a PSYS and a SOUND have the note "Stand-in". In space, the game makes no object of such an entity, so it does not show or play it. Only the editor preview uses it. The **Camera** rows of a CAMERA and of a START_CAMERA_PROP_ANIM are in the closed section **Advanced**, with a note. The game does not use these values in space, because it uses the lens of its space camera. The notes are information. They do not stop the save.
- A SOUND can name a voice line. A DEFORMABLE with `userprops.Actor` loads its costume only when no room NPC or RTC character plays the actor. So a name outside these lists shows "Not listed" with a note, and it does not stop the save.
- Some templates name no item of a list, so their rows keep the text field, and the note of the row tells why. These are `PlayerShip` on a COMPOUND, `PlayerShipEngines` on a PSYS, and a template that the room fills in, for example `$terrain_dyna_01`. A template of a COMPOUND without a `userprops.category` that the engine knows also keeps the text field. The tooltip of the label names the engine lines that read and use the template.
- START_CAMERA_PROP_ANIM reads its keys by place, not by name. So the rows say what each key sets: `aspect` sets the near plane, `near` the far plane, and `far` the aspect. When the second target of the event is a CAMERA, the engine takes the end values from that camera, and a note says so. A START_SPATIAL_PROP_ANIM with a second target has a note and a link that selects that target. The engine cannot load the `orient` key of a START_SPATIAL_PROP_ANIM, so a script with it does not play. Its row says so. Use `q_orient`.
- The **curve** of an event shows as a graph of its value over the length of the event, as the engine computes it. A drag of a point of the graph is one edit. The time of a point stays between the times of its neighbors. A row for each point edits its time, value and slopes.
- The **path keys** of a MOTION_PATH show as a row for each key, with its point and its orientation. An edit writes the whole `path_data` again. A path that no edit changed keeps its text. A path text that the editor cannot read shows as a text with the reason. A path text holds `OPEN` or `CLOSED`, numbers and tables of numbers, with a comma between two items. A number can have a minus sign. The editor does not run another text, for example a text with a text in quotes, a table in a table, a field or a comment. The engine reads `pathprops.path_data` of an entity of each type. So a new path text in **Other keys** of another entity type needs the same rule. This rule applies also to a whole `pathprops` table, with or without list items, because the engine reads `path_data` from both. **Select for the gizmo** gives a key to the gizmo of the Cutscene view.
- A new **name** renames the entity, the targets of the events that name it and the `userprops.speaker` values that name it, in this file. When other data uses the name, a dialog lists the uses first and offers **Rename in this file** or **Cancel**: the `[Camera]`, `[CharacterPlacement]`, `[PlayerShipPlacement]` and `[ForSaleShipPlacement]` names of the rooms whose set or scene script is this file, the `[MRoom] fixture` spots of those rooms, and the REFERENCE entities with the name in the other scripts of those rooms. A rename never changes other files.
- Two or more selected events show "N events selected", a time shift and **Delete the events**.
- A SOUND entity has the row **Preview**. Play plays the sound of its template once from its start, in 2D, with the voice rule of the preview. A new sound of the mod plays from its file before the save. Stop stops it.
- The Used by rows show the lines that name the script. The Used by column of the Cutscenes tab and the tooltip of a script in the cutscene list show the same lines. They read the INI lines with the unsaved edits, so an unsaved line shows at once.
- The cutscene page has the section **Problems** when the script has problems that the lower cutscene does not have. It also has the section for space warnings of the base game. Errors stop Save and Play, and the tooltip of a warning tells that the save continues. A click on a problem selects its element. A problem of the space checks is about the whole script, so a click on it selects the script. The state of a new cutscene says "not checked in the retail games". The section shows four kinds of problems, and the label of a row tells the kind:
  - **Crash**: an error crashes the game when it plays the script, for example a LIGHT without `spatialprops.pos`. A template that names no costume, solar archetype, ship, room or cart is such an error too. A solar archetype, a ship, an equipment or an asteroid without a model file is also an error. An equipment of a section type that the game makes without a model is an error too, for example a `[Light]` or a `[Commodity]`. A START_MOTION event on a character without the key `animation` is also an error. The tooltip of an error starts with "The game crashes when it plays this cutscene."
  - **Name problem**: a template names no item, and the game does not crash. Such templates are a prop, an equipment or an asteroid of a COMPOUND, and an effect of a PSYS. The text tells what the scene does without the item, for example "The scene shows the entity without a model." A clip of a character that the game does not have is also a name problem (see "The animation of a character").
  - **Space view**: a space script of the active mod has no MONITOR, no CAMERA or no cut at 0 s. In space, the view of the game is then not defined. This error stops Save and Play.
  - **Space warning**: a space script of the active mod has a problem that does not stop the save. It has more than one MONITOR, or it plays only in space and has SOUND, PSYS or DEFORMABLE entities. A problem that the lower script has too is also a space warning.

  The check reads the data lists of the edit view with the unsaved edits. So a new ship of the active mod is known before the save. When the lists have the name but the game cannot use the item, the text tells why. An example is a costume whose body names no body part.

  A template that the lower cutscene has with the same problem in the lower game data stays out of the section. This is also true after a rename of its entity. The problem stays when a change of the active mod in the game data deletes, renames or breaks the item of the template.

  A change of the active mod in the game data can delete, rename or break an item that a cutscene names. The save gate then checks that cutscene, also when the active mod does not change it. Examples are a retail cutscene, a cutscene of a lower mod and a cutscene that no INI line names. When the game plays such a cutscene, it crashes, or the scene does not show the item or play the clip.

  The editor and the agent tools can make such a change only to a ship or an equipment. An example is an INI edit that removes the `DA_archetype` line of a ship. The other items change only through a file of the mod that you write outside the editor. Examples are a costume, a room of petalDB and a clip.

  To find such a cutscene, the gate reads an index of the templates and the clips that each cutscene uses. The editor builds the index in the background when it opens the profile, and again after each save that changes a file. With the retail data, the build takes about 2 seconds. When the index is not complete at a save or at Play, the editor waits for it. The status bar first shows "The editor checks the cutscenes that use the changed items." The export of the mod runs the same gate, so it refuses such a change too.

  The Problems section of such a cutscene shows the problems. Until you edit the cutscene, a note tells the cause. To correct a problem, undo that change, or pick another item or clip in the cutscene. The save then writes the new item into a THN patch of the active mod.

  The save gate does not check a cutscene that the editor cannot change. An example is a cutscene that has a whole file and a THN patch in the active mod. The Problems section of such a cutscene still shows its problems. The tooltip of each problem then tells that the save gate does not check the cutscene, and gives the reason.

  The check skips a template that the room fills in, for example `$terrain_dyna_01`, a DEFORMABLE with `userprops.Actor`, and a SOUND. It also skips the COMPOUNDs of a script that only `Act_CallThorn` lines name. It reads these lines with the unsaved edits, so you can save a new trigger line and the cutscene in one save.

### The completeness panel of a space cutscene

The cutscene page of a space cutscene starts with a completeness panel, for example "4 of 6 steps complete". A room cutscene has no panel. The steps are:

| Step | Done when |
|---|---|
| A MONITOR and a camera | The script has a MONITOR and a CAMERA. In space, the game shows the view of the MONITOR. |
| A cut at 0 s | A SET_CAMERA starts at 0 s. A script with exactly one MONITOR, one CAMERA and no SET_CAMERA also passes, because the game adds that cut when it loads the script. |
| An anchor marker | An entity has the user property `main_object`. The game puts it at the pose of the anchor of the mission line. |
| A trigger plays it | An `Act_CallThorn` line of a mission trigger names the script, and the trigger can start. The trigger starts active, or another trigger starts it. The prefab `spaceCutscene` adds a trigger that nothing starts yet. |
| The camera comes back | After each `Act_CallThorn` line, an `Act_RevertCam` line follows in the same trigger or in a trigger that can run after it. The mission check of the end of the camera uses the same rule. |
| Comm lines (optional) | An `Act_SendComm`, `Act_EtherComm` or `Act_StartDialog` line plays after the cutscene line in its trigger, or in a trigger that its trigger starts. |

A missing step shows what is missing, why the game needs it, and **Go to**. A step of the script selects the element or the cutscene and shows the Hierarchy and the Timeline. A mission step opens the trigger in the Mission tab. The panel has no Fix button. An agent makes a missing step with the tool that `get_cutscene` names (see "The cutscene tools" in [MCP.md](MCP.md)).

The panel reads the unsaved edits, so a new mission line or trigger counts at once. A missing optional step counts as done and does not show. The first two steps are errors of the space checks, so the panel then opens the list of the missing steps.

### The animation of a character

When the first target of a START_MOTION event is a character (a DEFORMABLE entity), the `animation` row has a list of the animation clips. The clips are the scripts of the `.anm` files that the `[Animations]` lines of bodyparts.ini name. For a name that two files have, the list has the clip of the last file. The game also plays the clip of the last file. The list is the data list `animation` of the edit view with the unsaved INI edits. So the row and the save gate read the same clips.

A COMPOUND plays the scripts of its own model, so the row of a COMPOUND keeps its text field. A target that names no entity of the script also keeps the text field. When the game data has no bodyparts.ini or no clip, the row keeps its text field, and the note of the row gives the reason. When the list cannot read an `.anm` file, the side pane names the file and the problem. When the list has no clip, the note of the row names each file that does not read.

The list shows the clips of the skeletons of the costume of the target first, under "Skeletons of" and the name of the target. The other clips follow under "Other skeletons". The skeletons come from the `[PetalAnimations]` and `[Skeleton]` sections of bodyparts.ini. A clip name that two files have belongs to the skeletons of both files. The costume comes from the costume list of the edit view with the unsaved edits. So a costume that a file of the active mod adds orders the list too.

The search finds a clip by its name or by its label. **Body part** shows only the clips of the body, the head or the hand skeletons. Its value "Other" shows the clips of the files that no skeleton lists.

A label, for example "Walk", comes from a word in the clip name. A word counts only at the start of a part of the name in capitals, so a label can be missing or wrong. Look at each clip in the clip preview before you use it.

The clip preview at the right of the list plays a clip in a loop. It plays the last clip that the mouse was on, or the clip that Up or Down selected. The character is a copy of a character of the cutscene preview, so the clip preview needs the cutscene preview. **Preview on** selects the character. At first, it selects the target of the event. A head or a hand clip plays over a standing idle of the body, so the body does not keep its bind pose.

The clip preview plays the clips of the game data of the last save. For a clip that only an unsaved INI edit gives, the pane tells you to save first. When an animation file of that data does not read, the pane gives the error and plays no clip.

The clip preview has the controls of the Unity animation preview. A drag with the left or the middle mouse button pans the view. A drag with the right mouse button, or Alt with a left drag, orbits the view. The wheel, or Alt with a right drag, zooms. Shift makes the orbit and the zoom faster. F puts back the pan and the zoom, and **Reset view** also puts back the orbit.

To change the animation of a character:

1. Select the START_MOTION event.
2. Click the `animation` field. The list opens, and the search field is active.
3. To see a clip in the clip preview, put the mouse on it.
4. Click a clip, or press Up or Down. The event gets the clip at once, and the cutscene preview shows it.
5. To keep the clip, press Enter or click outside the list. To put back the clip of the opening, press Esc.

One opening of the list is one entry of the edit history. A click on the current clip makes no change. While **Body part** or **Preview on** is open, Esc closes only that dropdown. **Preview** plays the cutscene preview from the time of the event. It also works when the row is read-only.

When the event names a clip that the game does not have, the field shows "Missing (Animation)" and the clip. When the event has no clip, the field shows "Not set". The text below the field tells the problem, for example `The game has no animation "Sc_wave". The character does not move.` or `The event has no clip. The character does not move.` When the save gate blocks the clip, the field and the text have the error color, and the field has a red frame. Else they have the warning color, for example for a clip that the lower cutscene has with the same problem.

The save gate checks the clip of each START_MOTION event on a character with the same rule and the same text. A clip of the active mod that the game does not have stops Save and Play. No clip has an empty name, so a new START_MOTION event on a character stops the save until you pick a clip. The Problems section shows the problem, and a click on it selects the event. An event without the key `animation` crashes the game, so the gate gives it as an error.

A clip that the lower cutscene has with the same problem in the lower game data stays out of the gate. A clip that the active mod removes stops the save. One example is an `.anm` file of the active mod without the clip. Another example is a bodyparts.ini of the active mod without the `[Animations]` line of the file of the clip. The gate checks each cutscene of the game data and the mods that plays such a clip. This is also true for a retail cutscene that the active mod does not change. A clip on a COMPOUND, and a clip on a target that names no entity of the script, get no check.

The gate reads the clips from the data list `animation`. The list has the clips of the `.anm` files that the `[Animations]` lines of bodyparts.ini name, with the files of the mods. The editor cannot add or change an `[Animations]` line yet. A file that does not exist adds no clip, as in the game. `oltool validate` reports a clip problem as an error. `list_values` with the list `animation` gives the clips to an agent (see [MCP.md](MCP.md)).

When the editor cannot read an `.anm` file of the active mod, the save gives a warning and continues. If the game cannot read the file either, the game closes during its load.

## Edit a cutscene

1. Click Mod, then click the mod that gets the edits. The editor writes only into this mod.
2. Open the cutscene in the Cutscenes tab.
3. Change the cutscene: drag an event on the Timeline, type a new value in the Inspector, or move an entity with the gizmo in Free mode. Each change is one entry of the edit history.
4. Press Ctrl+S. The Console shows the save, for example "Saved mod 'my-mod' (save 1): 1 file written, 0 files deleted." and "Wrote patches\DATA\Scripts\Story\s002xe_nrml_sinclair_li_01_Cityscape_01.thn".
   - If an edit gives an error that crashes the game, the save writes nothing. The Console line starts with "The game crashes when it plays this cutscene." and names the element and the key. Click the line to select the element. Correct the value or undo the edit, then save again.
   - If a template names no item of the game data, the save also writes nothing. The Console line names the element and the template, and tells what the scene does without the item. This is also true when a change of the active mod in the game data deletes, renames or breaks the item. Pick an item of the list or undo the edit, then save again.
   - If a character gets a clip that the game does not have, or no clip, the save also writes nothing. The Console line names the event and the clip. Pick a clip of the list or undo the edit, then save again.
   - If a change of the active mod in the game data breaks another cutscene, the save also writes nothing. For example, an INI edit removes the `DA_archetype` line of a ship that a retail cutscene names, and you did not change that cutscene. The Console line has that cutscene as its source, and names the element and the item. Undo the change, or click the line and pick another item in that cutscene. Then save again.
5. Wait for the validation. The Console shows "Validation OK for save 1: no errors, 0 warnings that the mod adds.", or the errors of the save.

The patch holds only the values that the edits change. A save keeps the bytes of a patch that the edits do not change, and it deletes a patch that changes nothing after the edits. "What stays in a patch file" in [MOD_FORMAT.md](MOD_FORMAT.md) gives the rules. The game plays the patched cutscene after `oltool deploy`. Play shows it without a deploy (see [PLAY.md](PLAY.md)).

In the editor, only the agent tool `rename_item` renames a ship or equipment that the active mod adds. Such a rename also changes each COMPOUND template that names the item. One undo puts back both. This is also true for a retail cutscene, which gets a THN patch at the save. A cutscene that the editor cannot change keeps the old name, and the rename warns first. "New items, renames and text" in [MOD_FORMAT.md](MOD_FORMAT.md) gives the rules. A rename of a sound of the active mod changes each SOUND template that names the sound in the same way. See "Rename of voices, comm lines and sounds" in [MOD_FORMAT.md](MOD_FORMAT.md).

An agent of the agent server edits a cutscene with the same commands. `cutscene_create` makes a script as **New cutscene** does. `cutscene_add_entity` and `cutscene_add_event` add entities and events, and the target of each event must fit its type. `cutscene_move_events`, `cutscene_set_duration` and `cutscene_set_flags` do the drags of the Timeline and the fields of the Inspector. `set_fields`, `rename_item`, `delete_items` and `duplicate_items` change the entities and the events too. Each agent edit is one entry of the history with "Agent: " before its label.

`cutscene_add_shot` adds a camera shot to a space cutscene: a camera with the space lens, the events that move it, and a cut to it. The new camera, its path or marker and its events show as usual rows of the Hierarchy and the Timeline. Select a row to see and change it in the Inspector, as for each other entity and event.

An event reference has the index of the event, so the agent gives the type and the time that it read as a guard. [MCP.md](MCP.md) tells about the tools.

## Keys

| Key | Where | Effect |
|---|---|---|
| Space | Timeline or Cutscene tab | Play or pause the preview. |
| Home, End | Timeline or Cutscene tab | Go to the start or the end of the script. |
| Left, Right | Timeline or Cutscene tab | Go one frame (1/60 s) back or forward. |
| Shift+Left, Shift+Right | Timeline or Cutscene tab | Go one second back or forward. |
| F | Timeline | Show the selected events. |
| F | Cutscene tab, Free mode | Frame the selected entity. |
| Delete, Ctrl+C, Ctrl+V, Ctrl+D | Timeline | Delete, copy, paste at the playhead, and duplicate the selected events. |
| F2, Delete | Cutscenes tab | Rename or delete the selected new cutscene of the active mod. |
| Ctrl+wheel, Shift+wheel | Timeline | Zoom, and move in time. |
| Esc | During a drag on the Timeline or of the gizmo | Cancel the drag. |
| Drag a label, with Shift or Ctrl | X, Y or Z label of a row of the Inspector | Change the value: normal, fine or large steps. Esc or the right mouse button cancels the drag. |
| Esc | Color picker of the Inspector | Put back the color of the opening of the picker. |
| Up, Down, Enter, Esc | Clip list of the `animation` row | Set the previous or the next clip, keep the clip and close the list, or put back the clip of the opening. |
| Drag, middle drag | Clip preview | Pan the view. |
| Right drag, Alt+drag | Clip preview | Orbit the view. |
| Wheel, Alt+right drag | Clip preview | Zoom the view. |
| Shift | Clip preview, during an orbit or a zoom | Orbit 3 times faster, or zoom 4 times faster. |
| F | Clip preview, when the mouse is on it and no text field is active | Put back the pan and the zoom. The orbit stays. |
| Right mouse button with W, A, S, D, Q and E | Cutscene tab, Free mode | Fly the free camera. |
| W, E, X | Cutscene tab, Free mode | Select the move or the rotate tool of the gizmo, and change between Local and World axes. |
| Ctrl+Z, Ctrl+Y, Ctrl+S | Each panel | Undo, redo and save. |
| F5, Shift+F5 | Each panel | Play and Stop of the game, not of the preview. |

The keys of the preview work only while the Timeline or the Cutscene tab has the focus and no text field is active.

## How the preview differs from the game

| Preview | Game |
|---|---|
| Steps at exactly 1/60 s. So a play to a time and a jump to that time give the same picture. | Steps with the time of each frame. So two plays in the game can differ a little. |
| Plays the sounds and the voice lines of the open script in 2D. A voice line without a voice in the scene takes the first voice of the game data that has the line. | Plays the sounds at their positions, with the sounds of the other scripts of the room. A voice line takes the voice of the NPC that the game binds to the speaker. |
| Plays a new sound of the mod before the save, from its file in the mod. | Plays only the sounds of the saved mod. |
| Shows no patrons in a room. | Puts random patrons into a room. |
| Builds a room without the ambient scripts of a mission (`Act_AddAmbient`), unless the open script is one of them. | Adds the ambient scripts of the active mission to the room. |
| Plays the script of a mission trigger (`Act_CallThorn`) in the saved star system of the mission line, and makes its entities as stand-ins for the mission objects. The anchor and the other mission objects stand still at their starts in the mission data. Banners tell the differences. | Plays the script in space with the objects of the mission. The anchor and the other mission objects move with their mission orders. |
| After a jump, a particle effect that started before the playhead shows its first state, and the tag "Effects start at the playhead" shows. A play with pre-roll shows the effect as the game shows it. | Shows each effect at its age. |
| Stops at the end of the script, so it does not run an event after the end. | Runs such an event only when the time of its last frame passes the time of the event. |
| Plays the goods cart scripts and the GCS scripts other than the fidgets. | Does not play them. So the game cannot show an edit of such a script. |

## For developers

To build the editor from the source code and start it, run `start.bat` in the folder of the repository. "Set up > Developers" in [README.md](../README.md#developers) gives the steps before the first build.

The editor option `--bench-cutscene <install path>...` opens the profile of the command line without an active mod. It previews each script to its end (at most 600 s), and then jumps back to the middle of that time. The first build loads the models, and the build of the jump back finds them loaded, as each jump back and each edit does. The bench writes the times of both builds and catch-ups and the active camera to the log, and closes. A wrong command line of the bench gives the exit code 2, and a script that fails gives the exit code 1. The bench does not change the editor settings.

The bench starts a new engine log of the editor, `%LOCALAPPDATA%\OpenLancer\logs\OpenLancer.Editor.log.txt`, as each start of the editor does. The log of the last session moves to `OpenLancer.Editor.log.previous.txt`. While another editor runs, the bench writes `OpenLancer.Editor.log.0.txt`, and the log of the other editor stays.

A wrong command line of a normal start, for example two profile files, opens the editor without a profile. The Welcome screen shows the problem.
