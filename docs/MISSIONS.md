# The mission studio

The editor shows each mission script of the game data and of the mods. It shows a mission as a graph of triggers beside the Scene, with named fields in the Inspector and the checks of the script. With an active mod, it also edits the mission. A save writes the changes into the mod as a patch of the script. The format of a mission patch is in [MOD_FORMAT.md](MOD_FORMAT.md), section "Mission files".

Without an active mod, the studio shows each mission and takes no edits. So you can study how the retail missions work, and no mod changes.

This version has these limits:

- The graph of prefab mode shows a slot of a field as its label in brackets, for example "[Enemy formation]", not as a chip.
- In prefab mode, the Raw INI view does not show, and the INI block of a page is read-only. The Prefab page shows the text of the prefab file.
- The Scene part does not drag mission items yet. Use "Pick in Scene" to set a position.
- The editor writes the lines of a mission. OpenLancer does not run each line yet. The column OpenLancer of the Missions tab tells what it runs.
- Prefab mode has no dry run and no play from a trigger.
- A play from a trigger runs only in OpenLancer. In the linked game, Play > Play mission in the game > From the link starts a new mission only at the start rule of its link (see "New missions" in [PLAY.md](PLAY.md#new-missions)). A play from a trigger in the linked game comes with a later version.
- A new mission outside the story slots has more limits. [Known limits of new missions](#known-limits-of-new-missions) lists them.
- The graph shows the chips of the dry run only at full detail. Zoom in to see them.

## Open a mission

1. Start `OpenLancer.Editor.exe` in the folder that you extracted from the release zip. The editor opens the profile that you opened last. The first time, it asks for your game, as [Getting started](GETTING_STARTED.md#start-the-editor-and-link-your-game) tells.
2. To open another profile, click File > Open profile, then click the profile.
3. Click the Missions tab at the bottom of the window. The 14 story missions come first, in the order of the game. The other scripts of the game data and the mods follow.
4. Type a name, a nickname or a value in the search field. For example, type `m04` or a trigger name.
5. Double-click a row. The mission opens in the Mission tab, beside the Scene tab. One mission is open at a time.

## The Missions tab

Each row is one mission script.

| Column | Content |
|---|---|
| Slot | The story slot. The game code has 14 slots in a fixed order. |
| Mission script | The file that the game loads for the slot. |
| Link | How the game starts the script. A slot script shows its slot, for example "Story slot M02". A new mission shows the story windows and the start of its link. An example is "After Mission 3 or later: At a launch from Planet Manhattan, after 3 s". A script that no mission list links shows "Not linked". The game never starts such a script. A link whose "Missions done first" names a mission without a link also shows "Missing", for example "(Missing: mymod_rescue)". The tooltip gives each part of the link. |
| Start stage, Accept stage | The story stages when the mission starts, and after the player accepts it. |
| Next mission | The time when the next mission starts after a success. The game code sets it. A mod cannot change it. |
| State | Base game, Changed (a patch of a mod changes the script), Replaced (a mod has its own file) or Missing. |
| Triggers, Errors, Warnings | The counts of the script. The number in brackets counts the hidden base-game messages. |
| OpenLancer | What the OpenLancer engine runs of the script. The retail game runs all lines. |

The toggle "Story order" shows the rows in the order of the story. A story window is a time when no story mission runs and the story waits for the worth of the player. The row of a window comes between two story missions, for example "Free time after Mission 1 (stage 5)". Mission 7 and Missions 10 to 13 start at once after the mission before them, so no window comes before them. "After the story (stage 42)" comes after Mission 13.

Below each window are the new missions whose first window it is. A mission that waits for other missions of its window comes after them. The group "Not linked" comes last. The search and the filters work in both orders. [Mission lists](MOD_FORMAT.md#mission-lists) in MOD_FORMAT.md tells the windows and the parts of a link.

Open a row to see the triggers and the bundle of the mission. The bundle row "Voice lines" gives three counts. They are the comm lines of the script, the lines that no voices file has, and the lines that the game plays without audio. Double-click it to show the list on the Mission page.

The toggle "base-game messages" shows the problems that the base game has too. They are hidden by default, because a mod does not cause them. The Console and all mission views use the same toggle.

### The Mission link page

The Mission link page of the Inspector shows the link of a mission script to the story. A link is one section of the mission list of the mod. [Mission lists](MOD_FORMAT.md#mission-lists) in MOD_FORMAT.md tells the format. The info icon of the page tells what a link is and what it writes.

Two ways show the page:

- Right-click a row of the Missions tab, then click "Link to the story...". On the row of a story slot, the item is off, and its tooltip gives the reason. The item is also off for a script that the editor did not read.
- Click the toolbar chip "Link: {state}" of the Mission tab. It comes after the chip of the play start.

The chip names the windows of the link, for example "Link: After Mission 3 or later", or "Link: Not linked". Its tooltip gives each part of the link, as the column Link does. When the link checks find errors, a warning chip follows it. The script of a story slot has no chip, because it cannot have a link.

| Field | What it does |
|---|---|
| Script | The mission script of the link. You cannot change this field. |
| Nickname | The name of the link. The editor makes it at the first change. The editor does not change a good nickname later, because saves name the mission by it. |
| First window, Last window | The story windows in which the game can start the mission. When you pick no last window, it is After the story. |
| Start | "At a launch from a base" or "On the job board of a base". |
| Base | The base of the start. Pick a base of the loaded data. |
| Delay | For a launch start: the seconds from the launch to the start of the mission, from 0 to 60. An empty field gives 3 seconds. |
| Worth at least | The worth in credits that the player needs. An empty field gives no rule. |
| Missions done first | One row for each new mission that must have a success first. Each row has a picker of the new missions with a link, and a Remove button. Add adds a row. The order of the rows has no effect. |
| Offer title, Offer text, Briefing | For a start on the job board: the texts of the offer. Type plain text. The editor writes it into the texts of the mod. A line break in the briefing starts a new paragraph. Each change of the page writes these texts. So an offer line with a text id of the game gets a copy of the text in the mod. A briefing with formatting becomes plain text. |
| Offer icon | For a start on the job board: one of the six icons of the job board. |
| Shown reward | For a start on the job board: the reward that the offer shows. The script pays its own reward. |

A field that has no effect for the start does not show. The delay shows only for a launch start, and the offer fields show only for a start on the job board.

Each change of a field writes the link, and each change is one Undo step. The game does not start a link without a first window, a start and a base. A start on the job board also needs the offer title, the offer text, the briefing and the offer icon. Until these fields have values, a change writes nothing. The fields keep your values, and the reason shows at its field. Click Discard to show the values of the link again. An Undo, a Redo or a change from an agent also shows the values of the link again. "Remove link" removes the link from the list. The script stays.

The problems of the link checks show at their fields, and the problems of the script rules show at the field Script. A problem of a field that does not show for the start shows at the top of the page. A row of "Missions done first" whose mission has no link shows "Missing", for example after a remove of the link of that mission. As in Unity, a change of another field keeps that row at its place. Only the trash button of the row or the fix of the mission checks removes it. Pick a mission in the row to put that mission in its place. The closed section Advanced shows the section of the link as read-only raw INI with the marks of the checks. To change the list by hand, edit the list file in a text editor.

The page is read-only for the script of a story slot and for a script that is not a whole file of the active mod. It is also read-only for a link in the list of another mod. The note at the top tells why.

## The Mission tab

The Mission tab shows the open mission as a graph. The Scene part is at its right, and a splitter is between them. The toolbar has the mission menu, the switch between Graph and Raw INI, the toggle "Dry run", the chip "Play start" and the chip "Link". It also has the lens, "Show lines", "Frame all", the search, the menu Systems, the toggle Library, "Add..." and the toggle Scene.

### The graph

- Each node is one trigger. Its header has the glyph of its event, its name, and the chips "Start" and "Repeats". When the name or a chip does not fit, hover the name to read all of the header. Its body shows the event and the actions as a summary. With "Show lines", it shows each line by its plain name and its values, for example "After a delay: 5" or "Repeats: true". A line that names a comm line also shows the first 60 characters of the transcript and the length of the audio. They come right after the name of the comm line. Hover the line to read all of the transcript.
- The pins at the left take a start, a stop, a load from a checkpoint and a watch. The pins at the right give them. The "+" pin in the header starts or stops another trigger. The green Play button of a node plays the mission from its trigger (see "Set the play start and play").
- A frame groups triggers: an act, the frame "Not started by the mission", or a behavior prefab. Click the arrow of a frame to collapse it into one node.
- The marks at the right of a header show errors, warnings, the muted base-game messages, "Never starts" and "Watched state". Hover a mark to read the reasons.

A lens shows one part of the mission. A lens does not change data.

| Lens | Shows |
|---|---|
| Beats | Each behavior prefab as one box. This is the default lens. |
| Logic | All triggers, with all frames open. |
| Battle | Spawns, orders, sides and combat conditions. Other triggers fade. |
| Conversation | Comm lines, conversations and the triggers that wait for them. |
| Cutscene | Space cutscenes, cameras and base scenes, in the order of the mission. |
| Objectives | Objectives, titles, offers and log texts, in the order of the mission. |

The keys work while the graph has the focus:

| Key | Action |
|---|---|
| F | Frame the selection. |
| A or Home | Frame the whole graph. |
| Ctrl+F | Go to the search. Enter frames the next result, and Shift+Enter the one before. |
| F3, Shift+F3 | Go to the next or the previous item that the selection uses. |
| Space | Open quick add. |
| F2 | Rename the selected trigger. |
| Ctrl+D | Duplicate the selected triggers and prefab instances. |
| Delete | Delete the selected triggers, links, acts and prefab instances. |
| Ctrl+C, Ctrl+V | Copy and paste triggers as INI text. |
| Esc | End the path view or the neighbor view. In prefab mode, go back to the mission. |

### The Scene part

The Scene part shows the system of the mission. The toggle "Mission items" of its toolbar shows the ships, points, volumes and paths of the mission in the color of the mission items. Select a trigger, and the Scene shows what it uses. Select an item in the Scene, and the graph outlines the triggers that use it. Double-click a node to frame its items in the Scene. The menu "Mission systems" opens another system of the mission.

When the Mission tab is narrow, the Scene part closes. The toggle Scene of the toolbar opens it again.

### The Raw INI view

The switch Raw INI shows the whole script as text, with the colors of the INI keys and the marks of the checks. A cursor in a section selects its item. With an active mod, you can edit the text. The editor checks the text when you leave the field. A problem keeps nothing: the Console holds the problem and your text, so you can copy it again.

A raw edit has these rules:

- A change of the first nickname of a section stops the edit. Use Rename (F2), so that the lines that name the item change too.
- When another edit changed a section while you typed, the edit stops with "The section changed while you typed." Copy your text, and edit again.
- The editor does not keep a comment inside a mission section.
- A moved ship or formation section moves, because its place has an effect in the game. Another section keeps its place, and a note tells you.
- A line of a member of a linked prefab instance shows dim and takes no edit (see "Behavior prefabs").

## The dry run

The dry run runs the trigger rules of the retail game on the graph of the open mission, step by step. It has no game world. You decide what happens in the world. The graph then shows which triggers wait, run and stop, in the order of the retail game. The dry run changes no file, and it works without an active mod.

### Start a dry run

1. Open a mission.
2. In the toolbar of the Mission tab, click the toggle "Dry run". It has a flask glyph, so it does not look like Play. The Run panel opens at the right of the graph.
3. Click "Start mission". The start triggers start.
4. Click "Heartbeat". The triggers that the start triggers start become active at the first heartbeat.
5. In the group "Waiting events", click "Happens" on the event that happens in your test.
6. To remove the last step, click "Back".

### Start a dry run at a checkpoint

1. In the Run panel, click "Load checkpoint". A menu with the checkpoints of the script opens.
2. Click a checkpoint. The steps before it go, and its restore trigger starts, as a load of a saved game does.

### Start a dry run at a trigger

1. Right-click a trigger in the graph.
2. Click "Dry run from here". The dry run turns on, and the steps before go.
3. Look at the graph. The triggers that wait at that trigger are active, as in a play from that trigger (see "Play from a trigger").

### The Run panel

| Item | What it does |
|---|---|
| Start mission | Starts a new run: the start triggers of the mission start. |
| Load checkpoint | Starts a new run: the restore trigger of a checkpoint starts, as a load of a saved game does. |
| Run trigger | Runs the selected trigger now, as if its condition is met. Only a trigger that waits can run. The node menu item "Run this trigger (dry run)" does the same. |
| Heartbeat | Advances the time by 1/30 s. The game tests timers and some conditions at each heartbeat. |
| Next timer | Advances the time until the next timer runs, at most 10 minutes. |
| Back, Reset | Back removes the last step. Reset removes all steps. |
| Timer ranges | Shortest or Longest: the time of a timer with a range. The game picks a time in the range when the mission loads. |
| Follow | The graph frames the trigger of each new change. |
| Player system, Player is in space | The facts about the player. Cnd_SystemEnter is true at once in the system of the player. A timer with RUN_IN_SPACE_ONLY counts only in space. |
| Waiting events | One row for each condition line that the active triggers wait for. "Happens" makes the event happen. "Is true" sets a fact that the game tests at each heartbeat. A fact stays true until you clear it. A fact that is true while no active trigger tests it stays in the list with a note, so you can clear it. The count of the group does not count it. |
| Run log | One row for each step and each change. Click a change to select its trigger. A trigger of a prefab instance shows the name of the prefab first, for example "Spawn wave: tr_wave2". |

A row of "Waiting events" that the run made likely comes first, with "Sent at step {n}" or "Spawned at step {n}". An example is a comm line that the run sent. A condition that counts shows its count, for example "(1 of 3)".

### The run states in the graph

Each state has a chip above the node, with a glyph and a word.

| Chip | Meaning |
|---|---|
| Waits | The trigger is active. It waits for its condition. Its outline has the run color. |
| Ran, Ran {n} times | The trigger ran in the last step. Its outline and its start links flash. |
| Has run | The trigger ran before. It is not active now. |
| Stopped | Another trigger stopped this trigger. |
| Starts next ({k}) | The game starts this trigger at the next event or heartbeat. The number gives the order. |
| {n} wait | A collapsed frame has {n} triggers that wait. |

The Trigger page of the Inspector gets the section "Run" while the graph shows a dry run that started. It shows the state of the trigger, the step of its last start, its runs, and its last change with its cause.

### Rules of the dry run

- The dry run uses the order of the retail game. A trigger that another trigger starts becomes active after the actions of the pass, smallest game id first. The OpenLancer game runs the triggers with its own rules. In some cases they differ.
- When a trigger starts, the game tests its condition once. The dry run does this test for Cnd_True, Cnd_Timer, Cnd_WatchTrigger and Cnd_SystemEnter. It tests a fact of the world, for example Cnd_InSpace, at the next heartbeat. The game tests some of these facts at once, so the trigger can run one heartbeat earlier in the game.
- Start mission and Load checkpoint start a new run. The steps before them go. The facts and the facts about the player stay.
- A step of many heartbeats gives one row to a change that repeats, with a count. The row has the place of the last time of the change, so the last row of a trigger tells its state.
- After the mission ends or the run stops, a step does nothing. "Run trigger", "Heartbeat", "Next timer" and "Happens" are off. Click "Start mission" or "Load checkpoint" to start a new run.
- The dry run follows each change of the script, also Undo and Redo. A rename moves the steps to the new name. A step whose trigger the script does not have now shows "Missing: {name}".
- One event of the game can match two lines, for example Cnd_BaseEnter of a base and Cnd_BaseEnter ANY. The dry run lists them as two events.
- A chain of starts that does not end stops the run with a message. A trigger without a condition stops the run too, as it stops the game.
- An agent can run the same dry run with the agent tool `mission_dry_run`. The same inputs give the same steps as in the Run panel.

## Play from a trigger

Play from a trigger starts the mission in the OpenLancer game at a point of the script. So you do not fly the whole mission to test one part. Each mission has one play start. It is the mission start until you set another start.

| Start | Which triggers | What the game gets |
|---|---|---|
| Mission start | The start triggers | The mission starts as a new mission. Exact. |
| Checkpoint {trigger} | The restore trigger of an `Act_Save` line | The triggers of a saved game at that checkpoint. Exact for the triggers. A saved game also keeps the objective, the dock and lane rules, the reputations and other state from before the save. This version does not restore that state, and the Play start page shows this limit. |
| {trigger} (approximate) | Each other trigger | The triggers that wait at that point, and two setup triggers that rebuild the state of the path. The setup makes only the objects of the start system. The ships that travel with the player start next to the player. Some state can differ, for example damage or the cargo of a ship. |

### Set the play start and play

1. Open a mission.
2. Click the green Play button in the header of a trigger node. Play saves the edits of the active mod first, as F5 does. The trigger becomes the play start, and the game starts. You can also right-click the trigger and click "Play from here".
3. To set the play start without a play, right-click the trigger and click "Set as play start". Click it again to make the mission start the play start again.
4. Press F5 in the Mission tab to play from the play start again.

The Play button of a node shows only when a play can start at its trigger now. The button uses the start place that you pick on the Play start page. Its tooltip names the start and the start place with the texts of the Play start page. For the start place "Suggested", the tooltip also gives the source of the place. A click on the button does not select or move the node. While a mission play runs, a click starts the game again at that trigger.

When a trigger cannot start, its node has no Play button, and "Play from here" in its node menu is off. The tooltip of the item gives the reason. Examples are a path that another trigger stops, and a start place that the game data does not have. A script without a story slot plays as a new mission, so its triggers also have Play buttons ("Play a mission" in [PLAY.md](PLAY.md) tells how). Prefab mode shows no Play buttons.

When the start place cannot work for any trigger, no node shows a Play button. Examples are a base that the game data does not have, and the Scene camera without an open system. A warning chip then follows the toolbar chip "Play start", and its tooltip gives the reason.

After an edit, the editor finds again which triggers can start. It does this in the background. The buttons do not run the mission checks of the setup triggers. Play runs them when it starts. When a check fails, the play does not start, and the Console gives the reason.

The trigger of the play start has the chip "Play start". The toolbar chip "Play start: {start}" names the start. A click on it shows the Play start page in the Inspector, and the graph selects and frames the trigger of the play start.

The play start is a setting of the editor for each profile and script. It is not data of the mod, so a change of it has no Undo entry, and the mod does not change. When you rename the trigger, the play start follows the rename, also its Undo and its Redo. The start of a running mission play follows the rename too. When the script does not have the trigger any more, F5 plays the mission start. The play start then becomes the mission start, and the Console tells it.

The Play menu has the submenu "Play mission". It is available while a mission is open in the Mission tab. Its items are "From the play start", "From the link", "From the mission start" and one item for each checkpoint. The item of the play start shows F5 while F5 runs it. The mission start and the checkpoints start at their suggested start places. While a mission play runs, the submenu also has "Restart the mission". Only the Play button of a node, "Play from here" and "Set as play start" change the play start.

"From the link" plays a script that has a link of a mission list, as the game starts it. The play starts docked at the base of the link, and no mission runs. Then launch from the base, or open its job board and accept the offer of the link. The start rule of the link then starts the mission. For the script of a story slot and for a script without a link, the item is off, and its tooltip gives the reason. "Play a mission" in [PLAY.md](PLAY.md) tells the rules of this start.

In the Scene and Cutscene tabs, and in the Mission tab without an open mission, F5 stays Play from camera.

### The Play start page

| Field | What it shows |
|---|---|
| Start | The point where Play starts the mission. Pick the mission start, a checkpoint or the trigger of the play start. |
| Story slot or New mission | The story slot of the mission, or the nickname of a new mission outside the story slots. The start save names it. |
| Link windows, Link start rule, Link base | For a new mission with a link: the story windows, the start rule and the base of the link. For example "After Mission 3 or later", "At a launch, after 3 s" and "Planet Manhattan (li01_01_base)". The Mission link page changes them. |
| Story stage | The story stage in the start save. After the accept, it is the accept stage of the slot. A new mission does not change the stage. It plays at the stage of the first window of its link, or after the story when it has no link. |
| Mission accepted | Yes when the start comes after the player accepts the mission. |
| Start place | Where the player starts: the suggestion, a base that you pick, or the Scene camera. The suggestion is where the player is at this trigger in the game (see below). A base or a system that the game data does not have shows its reason under the field. The Scene camera without an open system, and a suggested Scene camera in a system that the Scene does not show, also show their reason. |
| Source of the place | The line of the script that gives the suggested place, for example "'Set player start' of key_save_x". The text names the line by the name that the graph shows, in quotes, and the trigger by its nickname. When another line gives the system or the point, the text names that line too. Click "Select {trigger}" to select the trigger of the line in the graph. For a new mission with a link, the source can be the base of the link in the mission list. The row shows only for the suggested place. |
| Ship | The ship and the loadout of the player in this mission play. The first item is the ship of the profile, which the Play menu shows. When you pick nothing, the field uses this item. The other items are the ship packages of the data, by the names of their ships. Pick a package to fly another ship in this mission only. "The Ship field" below tells more. |
| Triggers that wait at the start | The triggers that are active when the play starts. Click a row to select the trigger. |
| Objects that the setup leaves out ({n}) | A closed list of an approximate start. At this trigger, these objects are in another system, or a trigger that runs at the start makes them again. So the setup does not make them. The list also has the fuse lines that the setup removes. Click a row to select the trigger of its spawn line. |
| Ships that start next to the player ({n}) | A closed list of an approximate start. These ships travel with the player at this trigger, and each row tells why. The setup puts them next to the player. Click a row to select the trigger of its spawn line. |
| Advanced > Setup lines | The setup triggers of an approximate start, as read-only raw INI with colors. They are in the test layer of the play, not in the mod. |
| Play from the play start | Plays the mission from this start in OpenLancer, as F5 in the Mission tab does. The button is off while the start, its start place or its ship cannot start, and its tooltip gives the reason. |

A warning shows when no start trigger and no checkpoint leads to the trigger. The play then starts only this trigger. When the start cannot start, the page shows the reason, for example for a path that passes a trigger without a condition.

#### The Ship field

The first item names the ship of the profile. Without a ship package of the profile, the item names the default ship, for example "Ship of the profile: Starflier (the default ship)". The default ship is the ship of a new character, with the loadout of a new character. When two packages have the same ship name, their items also show the package nicknames.

A ship package gives only the equipment of the package. The retail ship packages have no guns, nanobots or shield batteries. In vanilla, only the default ship has guns, nanobots and shield batteries. The tooltip of each package item tells this.

The list leaves out a package without a ship, and a nickname that two goods share. Play cannot give the player such a ship. A value that the data does not have shows "(not in the data)". A value that the list leaves out shows "(cannot play)". The reason of such a value shows under the field and in the tooltip of the field, and the Play button is off.

#### The combat warning

A warning shows under the Ship field for a combat start. With the default ship, it tells that enemy ships can destroy the ship fast. With a ship package, it tells what a ship package gives. In vanilla, a package ship cannot fight back. Both warnings give a step that works with each ship: type `/godmode` in the chat of the game. [PLAY.md](PLAY.md) tells about the chat commands of a play.

A combat start is a start in space where the setup makes the world of the start system with a fight:

- The world has a ship that the path makes hostile to the player.
- Or a trigger that waits at the start watches a fight on an object of that world. Examples are a ship that the player must destroy and a station that must not take damage. A ship that flies with the player does not count, and a ship that the path makes friendly does not count. So a trigger that waits for the death of the escort of the player does not make a combat start.

The rule does not check the distance between such an object and the start point. So a start can be a combat start when the fight is far away. A formation that the path destroys only in part still counts with the ships that live.

A base start is never a combat start, because the player is docked. A mission start and a checkpoint start make no objects before their triggers run, so they are never combat starts. At the Scene camera, the page does not know the start system before the play, so it gives no warning.

A checkpoint start, and a start whose path starts at a checkpoint, show the limit of this version as a warning. The warning starts with "This version restores only the triggers of checkpoint '{trigger}'." A saved game also keeps the objective, the dock and lane rules, the reputations and other state from before the save. This version does not restore that state. So after such a start, that state can differ from a saved game of the retail game.

Three warnings are about the start place. They follow the place that you pick:

- A trigger that waits for the end of the launch does not run after a start in space or at the Scene camera, so the page names it. Pick a base to run it.
- A trigger that waits for the player to enter space in another system runs in OpenLancer, but not in the linked game.
- A trigger that waits for a jump into the system of the start does not run in OpenLancer until the next jump into that system. The path to the trigger already made that jump.

Six warnings are about the world of the setup (see "How the setup builds the world"):

- A trigger that waits for an object that the setup leaves out does not run in the play.
- A trigger that waits for ships to arrive with the player in the start system does not run in the play. The setup makes these ships in the start system, so they do not arrive.
- A trigger that waits for a label with left-out ships can run before it runs in the game.
- A start at the Scene camera makes the world of the camera system when the play starts. Until then, the page shows each world line of the path.
- For a base start without a known dock, the ships that travel with the player keep the points of their lines.
- A trigger that waits at the start and spawns objects can name another system in its system key. The game does not read that key, so the trigger spawns its objects in the start system.

### How the editor suggests the start place

The suggestion is where the player is at the trigger in the game. The editor reads the path to the trigger from the newest trigger back. The newest line that tells where the player is gives the kind of the start:

- A bar visit, a base entry or a forced landing docks the player at that base.
- A launch, a jump, a line that moves the player, or a condition about the player in space puts the player in space.
- A trigger that waits at a base for the launch, or for the end of the launch, starts docked at the base of the launch. The launch then runs it.
- A trigger that waits for a jump starts before the jump, so the jump runs it.
- A trigger that waits for the player at a place in space, for example near a point or in a zone, starts where the player is before that place. The trigger runs when the player gets there. To start inside the place, open its system in the Scene and move the camera into it. Then pick the Scene camera as the start place.

When the path already made the jump that the trigger waits for, the start is after that jump. The path then ran the triggers after the jump, so the world of the play is in the new system.

The point of a start in space comes from a line that moves the player or from a checkpoint. A debug trigger of the script that moves the player to the same step can also give it. Else it comes from a condition that waits for the player near a point or near an object of the game data. The system comes from the same lines, the base of the launch or a system hint.

When no line gives a point, these rules give it:

1. After a jump, the start is 1,000 units from the jump gate or hole that leads back to the system before the jump. The game puts the player there after a jump.
2. Else the start is 1,000 units from a ship that the path spawns in that system. A ship that the path makes hostile to the player does not count.
3. Else, after a launch, the start is docked at the base of the launch.
4. Else the start is at the Scene camera in that system. Open that system in the Scene, or pick a base.

When no line of the path gives a place, the start is at the Scene camera in the system that the Scene shows. For a new mission with a link, the start is then docked at the base of the link (see [Play a new mission](#play-a-new-mission)).

The section "Play a mission" of [PLAY.md](PLAY.md) tells what Play does with the start. It tells about the save, the start save, the test layer and the restart after a save.

### How the setup builds the world

An approximate start has two setup triggers. The first runs at the load. It sets the state of the path, for example the objective, the reputations and the locks. The second makes the world at the launch of the player. The game also sends the launch when a start in space spawns the player, before the entry to space.

After the world lines, the second trigger starts the triggers that wait at the start. So their lines find the ships of the world. A trigger that waits for the launch or for the entry to space still runs at the spawn. For a base start, only a waiting trigger that runs at once with lines on ships starts at the launch. The other triggers start at the load, so a trigger of the base or of a room runs while the player is docked.

#### The rules of the replay

The editor replays the path without a game world and without time. So a trigger that waits for an event of the world or for a time stays active in the replay. This is also true when the game ran it long before the trigger of the play start. The editor runs such a trigger when the path shows its event or its time. Before each trigger of the path, the editor uses the rules below in this order. Then the trigger of the path runs, and the space test runs again.

1. **Timers.** The game counts all timers on the same heartbeats.
   - A waiting timer runs when the path shows that at least its time passed since the time when the timer started. A timer comes at least its shortest time after the time when it started. A trigger of the path comes after each run with a known time since the trigger of the path before it.
   - A waiting timer runs when its longest time is at or below the least time of the next trigger of the path. A tie runs the timer too, because one heartbeat runs both timers. When the path shows no time, no timer runs.
   - When the player jumps, the game brings each ship with Arrives by jump (jumper) on into the new system 3 s after the player. So a trigger of the path that waits only for such ships comes at least 3 s after the jump. Its event is Ships enter a system (Cnd_NPCSystemEnter).
   - The editor runs the timers in the order of their starts, then in the order of their times. A waiting trigger that can stop the timer does not keep it waiting. A timer that counts only in space (RUN_IN_SPACE_ONLY) does not run when the path docks the player after its start.
   - The path can show that the time of a timer passed only at a trigger after the one where the game ran the timer. So the editor makes two passes over the path. The first pass finds the timers that ran. The second pass runs each of these timers at its early step: before the first trigger of the path after its start. So the lines of the later triggers of the path come after the lines of the timer, as in the game.
   - The second pass does not keep a timer waiting after the step where the first pass ran it. When it cannot run a timer at a step, it tries the timer again the next time that the timer rule runs. It knows a timer by its name and by the run that started it: the trigger of that run, and the number of the run. So when a trigger starts a timer again, the timer waits until the path shows its new time.
   - The second pass keeps a timer waiting before a trigger of the path that the editor knows comes first. The editor knows this only when three things are true. First, a trigger of the path started the timer, or the timer started together with the first trigger of the path. Second, only timers and Cnd_True triggers of the path come after that start. Third, the longest times of these timers add up to less than the shortest time of the timer. A trigger that another rule runs does not show when the time of its timers starts, because the game can run it earlier.
2. **Objectives.** A trigger of the path can complete an objective that no earlier line made active. Then the trigger that makes the objective active ran before. The editor runs it, with the triggers that start it, for example a timer. The editor does the same for each trigger that another rule runs, for example a trigger on the way to the exit from a system. It does not do it again for the triggers that this rule runs.
3. **The space test.** When the path shows the player in space, each trigger that waits for In space (Cnd_InSpace) = true runs. When the path shows the player docked, each trigger that waits for In space (Cnd_InSpace) = false runs. The path can show a dock or a launch before the first line that tells where the player is. Then a dock shows that the player was in space before it, and a launch shows that the player was docked.
4. **Systems.** A jump, a launch or a dock can show the player in a new system.
   - Each trigger that waits for the exit from the old system (Cnd_SystemExit) then runs, and after it each trigger that waits for the entry (Cnd_SystemEnter). A waiting trigger that starts a trigger of the exit runs before it, for example a trigger near the jump gate. So a trigger of the exit can stop a distance check on a point of the old system before the check fails the mission.
   - The distance checks of the jump places (see rule 8) run in this rule too. The checks at the jump gate or hole of the old system run before the exit. The checks at the jump gate or hole of the new system run after the entry.
   - The system key of a trigger does not show a new system. The condition of the trigger of the play start does not show one either, because the replay only starts that trigger. A trigger that waits for the end of the jump (Cnd_JumpInComplete) still waits, because it can start a scene.
5. **The launch.** A launch of the path runs each trigger that waits for that launch. Examples are On launch (Cnd_PlayerLaunch), and On enter space (Cnd_SpaceEnter) without a system or with the system of the launch.
6. **Events.** The game gives one event to each trigger that waits for it. So a trigger of the path that waits for an event shows that the event came. Each waiting trigger of the same event then runs. The events are a base entry, a room entry, a lane entry or exit, a space exit and the end of a comm line.
   - A base entry of the path must name a base. It runs each trigger that waits for that base or for any base. A space exit runs each trigger that waits for the exit from the same system or from any system. A room entry needs the same room and base. A lane entry needs the same ship and the same two rings.
   - A lane exit needs the same ship. The first ring of the waiting trigger can be ANY, and its second ring can be empty. Each other ring must be the same ring as on the path. The end of a comm line needs the same line. When the waiting trigger names a sender, the trigger of the path must name the same sender.
   - A dock removes the ship of the player from space before the base entry. So a base entry of the path also shows a space exit from the system of the base. Each trigger that waits for that exit, or for an exit from any system, runs first. When the replay already shows the player docked, no exit comes.
   - The waiting trigger must start before the event. It must start together with the first trigger of the path, or in an earlier trigger of the path. A trigger that another rule starts still waits, because the path does not show when that rule ran in the game.
   - A trigger that this rule runs at a base entry, a room entry or the space exit of a dock can start a base scene. The game plays the scene at the base, and the player acts again only after the scene. So when a later trigger of the path follows, each trigger that waits for the end of the scene runs too. These triggers run after all the triggers of the event. Then the start save does not play the scene again. Right after the dock, the scene can still play, so the start save keeps it.
   - The trigger of the play start only starts in the replay, so its condition shows no event. A trigger that waits for the same event still waits. Only the triggers of the path show events, not the triggers that the other rules run.
7. **Spawns.** A trigger of the path can wait for destroyed objects with On destroyed (Cnd_Destroyed), or for a picked-up loot with On loot pick-up (Cnd_LootAcquired). The game counts only the objects that the mission made. So the mission made these objects before that trigger.
   - The count of the condition tells how many objects it needs. A count below 1 or no count needs one object. The trigger never needs more objects than its target has.
   - When the replay made fewer objects, and only one waiting trigger spawns a missing object, the editor runs that trigger first.
8. **Distance checks.** The game tests a distance check of the player at each heartbeat. So a waiting distance check ran when the path shows the player on its true side.
   - The check can wait for the player near a point with Near a point (Cnd_DistVec). It can also wait for the player near an object of the system files with Near a ship (Cnd_DistShip). A check with a hold time does not count, because one place does not show how long the player stayed. The game tests a point in each system, but an object only in its own system.
   - A trigger of the path shows a place of the player. A base entry, a launch from a base or a room entry shows the dock object of the base, with a slack of 3,000 units. A lane entry or a lane exit of the player shows the ring, with 1,000 units. A trigger of the path can wait for the player inside the sphere of a point or within the range of an object. Then it shows that point or object, with its radius.
   - An entry into a system from a named system shows the jump gate or hole that leads back, with 1,000 units. The editor knows this place only when the system has one such jump gate or hole.
   - Before the exit of a jump, the player was at the jump gate or hole that leads to the new system. This place has a slack of 1,000 units. When the old system has only one of these, the player jumped through it, also when a dock rule blocks it now. When the old system has more, the dock rules of the replay must allow exactly one of them. The dock rules of the replay are the newest Allow docking (Act_PlayerCanDock) line with its exceptions. The Lock or unlock dock (Act_LockDock) lines for the player are dock rules too.
   - After the entry of a jump, the player was at the jump gate or hole that leads back, with 1,000 units. The editor knows this place only when the new system has one such jump gate or hole.
   - The editor runs a distance check only when each point within the slack of the place is on the true side of the check. A point at exactly the radius of the check is on neither side. A waiting trigger that can stop the check does not keep it waiting. When no trigger of the path shows such a place, the check waits.
9. **Timers again.** The timer rule runs again after the other rules. Their runs can show more time, for example a timer that the objective rule runs.

After the last trigger of the path, the editor looks for fail guards. A fail guard is a waiting timer that fails the mission. It can also start a trigger that fails the mission, in a chain of at most 2 starts. A repeatable timer is not a fail guard.

When a fail guard started before the last jump of the path, the editor stops it without its actions. This is not a rule of the game. The player left the system of the guard, and the mission went on, so the guard did not fail the mission.

A run of a rule must not stop or run a later trigger of the path. It must also not end the mission or start the trigger of the play start. Else the editor does not do it, and the trigger waits at the start. A repeatable trigger never runs by these rules.

The setup keeps the last objective line of the replay. A log line (Act_NNIds) after it does not remove it.

#### Known limits of the replay

The rules give a timer a time only from other timers and from the arrival of jumpers. These timers are the timers of the path and the timers that a rule runs. The trigger data gives no time for a flight, a fight or a scene. So in these cases an old timer can still wait at the start, and it runs in the play:

- An old timer whose time no timer of the path shows still runs in the play, also when the game ran it long before. For example, an old timer can set an old objective right after a jump. The fail guard rule stops such a timer only when it leads to a mission fail and started before the last jump.
- A comm timer can start at a launch. In the game, it runs during the flight after the launch. The game data gives no time for that flight, so the timer can still wait when the play starts at a later trigger. The play then sends the old comm line again. At the end of the line, an old trigger can give the player an old order list.

The replay has no game world. So it does not know where a ship flew before the trigger of the play start. A ship can then act differently in the play than in the game:

- A trigger of the path gave the ship orders. In the game, the ship flew these orders before the trigger of the play start. In the play, the ship starts at the place of the setup. That place can be far from the place where its orders took it.
- A trigger that waits at the start tests the place of a ship. Examples are a distance check and In a zone (Cnd_InZone). In the game, the ship got to that place soon after the trigger of the play start. In the play, the ship can start away from that place and never get there.

M04 shows this at the trigger `juni_mactan_tether`, in both games. The start place of the player is about 24 km from the base where the player launches in the game. The setup also puts the escort `Juni_mactan` next to the player. In the play, she keeps her undock flight, so she flies back toward the dock.

Two waiting triggers test if she is near an exit of the dock. In the game, they give her the order to follow the player. In the play, she does not get near an exit, so she gets no follow order. She flies away from the player, and the mission fails after about one minute.

To test such a part, start the play at an earlier trigger. Use a trigger before the trigger that gave the orders or that started the waiting trigger. You can also start at the mission start.

#### The world of the start system

The setup trigger of the world rebuilds the world of the path. In the game, the objects of an earlier system stay in that system when the player jumps. So the setup makes only the objects of the start system. That is the system of the start place. For a base start, it is the system of the base. For a start at the Scene camera, it is the system of the camera when the play starts.

The editor follows each object along the path:

- A ship or a formation goes to the system of its record. A record without a system puts it in the system of the player at its spawn line.
- A solar and a loot always go to the system of the player.
- A line that moves a ship puts it in the system of the player.
- When the player jumps, each ship with Arrives by jump (jumper) on goes with the player, also from another system. The value at the time of the jump counts.
- Such a ship loses its orders when it arrives, as in the game. So the setup removes each order line that such ships got before the jump. Only a jump that a condition of the path shows counts, not a system key.
- In the game, the arrival of such a ship then runs each trigger that waits for it with Ships enter a system (Cnd_NPCSystemEnter). Such a trigger can give the ship new orders. The play makes the ship in the start system, so a trigger that waits at the start for its arrival does not run. The setup gives the orders of that trigger to each ship that came with the player and got no orders after the arrival. These lines come after the other world lines.
- An object whose system no line tells stays in the setup.

The setup leaves out each object that is in another system at the trigger. It also removes each line that names such an object, for example orders, attitudes, marks and fuses. A label with a member in the start system keeps its lines. A line on an object that no line of the setup makes goes too, because it fails in the game.

A label can have the name of a mission solar or loot. Then the setup reads that name as the object in each world line. This is correct for a spawn line and for a line that names the object, for example Act_SetVibe. A line that reads the label, for example Act_SetVibeLbl, then also stands only for the object. So such a line goes when the setup does not make the object, also when it makes other members of the label. This is a limit of this version.

An object that the path destroys before the trigger of the play start does not exist at the start. So its spawn line and its destroy line go. Each move of the object before the destroy goes too, because a move makes a ship that does not exist. When the path spawns an object two times, only the last spawn line stays. The lines between the two spawn lines that name the object go too.

A later spawn line can make ships of an older formation again, also when the formation lost a ship before. The new object takes these ships. When the older formation has no live ship left, it does not exist at the start. Destroy lines can name its other ships before or after the take. Then its spawn line goes, with the lines between that name it or the taken ships. The lines on its destroyed ships go too.

When the older formation keeps a live ship in the start system, its spawn line stays. That line makes all the ships of the formation. So the play can make a taken ship two times. This is a limit of this version.

A trigger that runs at the start can spawn an object of the setup again. Such triggers wait for nothing, for the launch, for the entry to space or for a timer. For a base start, they can also wait for the end of the launch or for the base. The scripts spawn an object again only after the first object left space. So the setup leaves out the old object, and the page names the trigger that makes it again.

Such a trigger can also destroy an object of the setup and not spawn it again. That object does not travel with the player, because it leaves soon after the start. An old timer that waits at the start does not make the objects of a trigger again when the path already ran that trigger. A timer whose time the path does not show still waits at the start, also when the game ran it long before.

A ship or a formation of the start system travels with the player when one of these is true. The path must not make it hostile to the player.

- Its last orders follow, trail or dock with the player, or with another ship that travels with the player.
- The newest FollowPlayer list of the player names it. A newer list of the player replaces the formation of the player.
- It jumped with the player, and no later line moved it.
- A nag keeps the player near it, or a waiting trigger watches its tether.

Such a ship starts next to the player. The first rule that applies gives its point:

1. A ship that is already within 2,500 units of the player keeps its point.
2. A debug trigger or a checkpoint of the script can move the player to this step and place the ship. Then the ship gets the same offset from the player.
3. A Follow order with an offset gives that offset.
4. Else the ship starts in a free slot to the left or to the right of the player.

No ship starts nearer than 50 units to the player or to another ship of this list. A point that is too near goes to the next rule.

For a base start, these ships start 1,000 units in front of the dock of the base. The dock is an object of the system files, or a mission solar of the script that holds the base. When neither exists, they keep their points, and the page warns. Each other object of the start system keeps the point of its lines. An object that the setup leaves out does not come back when the player flies to its system later.

## The live view

While a mission play runs, the graph shows the state of the triggers in the OpenLancer game. It uses the chips of the dry run: Waits, Ran, Has run and Stopped. The Run panel shows the Run log of the game, with the time of each change, for example "1:05.3". The toggle "Dry run" is off while the play runs.

| Item | Meaning |
|---|---|
| Waits {m} min | The trigger is active for 10 minutes or more. When its condition has no effect in OpenLancer, the tooltip tells it, because the trigger never runs here. The Console also gets a stall note for each trigger that waits for 10 minutes. |
| Rules differ | OpenLancer runs this trigger with another rule than the retail game. The tooltip gives the reason. |
| Play setup: {trigger} | A row of the Run log about a setup trigger of the test layer. |
| Not in the graph: {trigger} | The game runs a trigger that the graph does not have, for example after an edit that you did not save. |
| The game dropped {n} changes. | The game sent the changes too fast. The graph can miss some of them. |

The banner above the graph names the play and has a Stop button. The button is Force stop when the game does not respond, as in the Play menu. When the graph shows another mission than the game runs, the banner has a button that opens the mission of the game. A new mission outside the story slots also shows its live view, with the nickname of the new mission in the banner. Sometimes the editor cannot find the script of the mission of the game. An example is a random mission of the job board. The banner then gives a plain name of the mission, and the graph shows no state. The tooltip of the banner gives the name of the game.

While a mission play runs, a second banner tells that OpenLancer runs the triggers with its own rules. The dry run shows the retail rules.

The OpenLancer game differs from the retail game in some trigger rules. They are about two conditions, lines before the nickname, repeated nicknames, triggers without a condition and the order of starts. They are also about restarts, repeatable triggers, Cnd_SystemEnter, Cnd_SpaceEnter with a system and the COMPLETE state.

After the game exits, the live view stays with the time of the exit until the next play. The next play, also a play from the camera, starts a new live view. Click "Clear" in the Run panel to remove it. While the toggle "Dry run" is on, the graph shows the dry run. When you turn the dry run off, the live view comes back.

The Console gets only the notes of the play: the start, the end of the mission, the stall notes and the restart. The trigger changes go to the Run log only.

## The Hierarchy and the Inspector

In Mission mode, the Hierarchy lists the items of the open mission in groups. The groups are Logic, Cast, Labels, Orders, Objectives, Conversations and Links. Then come Random encounters, Behavior prefabs, Placed near the player, System unknown and Other sections.

The Inspector shows the page of the selected item. Each page has the same parts:

1. The header with the glyph, the name, the kind and the info icon. The info icon tells what the item is and what it writes to the game files.
2. The completeness panel, for example "4 of 5 steps complete". Each missing step tells why it is necessary. "Fix" makes the change when it needs no choice.
3. The sections with named fields, for example "Starts when" and one section for each group of actions.
4. The INI block of the section, with the marks of the checks.

A field that the active mod sets has a blue bar at the left of its label. A prefab override has a violet bar and a bold label (see "Behavior prefabs").

### Comm lines and their audio

The section "Voice lines" of the Mission page has one row for each comm line of the script. The lines of a conversation have the same rows under their list.

- The Play button plays the line with the voice that plays it in the game. A line that you did not save plays from memory.
- The length of the audio shows after the editor measures it.
- The start of the transcript comes from `audio/lines.json` of the active mod. Hover it to read all of the transcript.
- Hover the name of the line to see its voice and its voices file.

A row can show a state:

| State | What the game does |
|---|---|
| No audio, Cannot play | The voice has the line, but the game finds no audio for it that it can play. So the line is silent. |
| Not in the voice of the speaker | A line of the script sends the comm line with a voice that does not have it. The game plays nothing. It ends the line only when another comm line plays at that time. The save checks give the same problem. Play plays the line of the first voice that has it. |
| Unsaved | The audio of the line is new. The game plays it after the save. |
| Loose file | The voice has no bank, so the retail games play the loose file of the line. |
| Missing | No voices file has the comm line. |

A new line of the player needs a voice of the mod and a head in Send comm line. "Edit a mission" tells the steps.

The picker of a comm line shows the lines of the voice of the speaker first. Then it shows a group for each other voice. The group header tells that it is not the voice of the speaker. A line name of another group can also be in the voice of the speaker. Then the footer of that row tells that the game plays the line with the voice of the speaker. Each row shows the start of its transcript, and the footer shows all of it. The Play button at the right of a row plays the line. The picker of a voice shows the face and the number of comm lines of each voice. The picker of a space cutscene shows the space cutscenes first, then the other cutscenes. A space cutscene is a script that an `Act_CallThorn` line names, or a script of the active mod with the user property `main_object`.

## Edit a mission

The studio takes edits when the profile has an active mod. Each gesture is one entry of the edit history. Undo and Redo work as in the Scene. A save writes the patch of each changed script and the editor files of the mod.

| Where | Gesture |
|---|---|
| Graph | Drag from the "+" pin of a trigger to the Start pin or the Stop pin of another trigger. Drag from an output pin to an empty place, then pick an item in quick add. The new trigger links to the pin. A prefab places a new instance, and the pin links to its first trigger. |
| Graph | Right-click a link to insert a trigger on it or to remove it. Right-click a node for "Starts with the mission", "Repeats", "Add action...", "Set condition...", Rename, Duplicate and Delete. |
| Graph | Drag nodes to move them. Right-click the background for "New act from selection". |
| Library | Drag an item of the strip at the left of the graph onto a trigger or onto an empty place. An item is a prefab, an event, an action or a condition. A double-click adds it to the selected trigger, or at the center of the view. |
| Quick add | Press Space, type a part of the name, then press Enter. |
| Inspector | Change a field. A name has a picker, a word has a dropdown and a list has the buttons Add and Remove. "Pick in Scene" sets a position with a click in the Scene. |
| Inspector | Click "Fix" on a problem or on a missing step. |
| Hierarchy | Use the "+" menu to add an item. Drag a ship from the Assets panel onto the group Cast to add a mission ship. F2, Ctrl+D and Delete work on the selected row. On a prefab instance, Ctrl+D and Delete work. |
| Raw INI | Edit the text of the script or of the INI block of a page. |

A delete of a trigger keeps each line that names it, and the line shows "Missing". A rename changes each line that names the trigger, in the same entry of the history.

The field "Name text" of Send comm line is the name that the comm window shows. The value 0 means no name. The game uses the name and the voice of the line only when the line also has a head other than NO_HEAD. Without a head, the game plays the line with the voice of the sender and shows no name. `set_text` gives the field the text of the mod, as it does for the name of Send comm line with a face.

The player talks with the voice of the save, `trent_voice` in a new game. A mod cannot add lines to that voice. For a new line of the player, use these steps:

1. Make a voice of the mod, for example `mymod_player`, and add the line to it.
2. Send the line with Send comm line from `Player`, with the voice of the mod and a head: `Act_SendComm = Player, <receiver>, <line>, -1, <mod voice>, 0, pi_pirate5_head, pl_trent_body`.

`pi_pirate5_head` and `pl_trent_body` are the head and the body of the costume `trent`. The game uses the voice of the line only when the line has a head. Without the head, the game plays the line with the voice of the player, which does not have the line. The comm window shows no face for a line that the player sends, as in the retail story. So the head only makes the game use the voice.

A row of `Player` in a conversation plays with the voice of the player. So such a row cannot play a new line. The resource `openlancer://guide/audio` of the agent server gives the same rule to an agent ([MCP.md](MCP.md)).

Each comm line of a mission must be a line of the voice that plays it. Else the game plays nothing. It ends the line only when another comm line plays at that time, so the conversation can stop. The save gate stops such a line of the mod. It also stops a line of another script when the mod changes the voice that plays it, and the base game plays that line. A Send comm line with a voice and no head, and a speaker without a voice, give warnings. [MOD_FORMAT.md](MOD_FORMAT.md), section "Voices and comm lines", tells how the game finds the voice of a line.

A trigger line that plays a cutscene in space (`Act_CallThorn`) gets the checks of that cutscene when the active mod adds or changes the cutscene. A cutscene without a MONITOR, a CAMERA or a cut at 0 s gives an error on the line. The retail games then show an undefined view in space. The save gate stops such a line of the mod, and the agent tools refuse it.

Two or more MONITOR entities give a warning on the line, because the retail games use only the last one. A cutscene that plays only in space gets a warning for its SOUND, PSYS and DEFORMABLE entities. The game does not make these entities in space. A cutscene of the base game or of a lower mod gets none of these checks on the line. An edit of the cutscene runs the checks of its lines again, also before the save. "Make a new cutscene" in [CUTSCENES.md](CUTSCENES.md) tells how the game plays a cutscene in space.

Each line that plays a cutscene in space also gets warnings about its place in the mission. A line that names a cutscene of the base game gets them too. An anchor other than `Player` needs an entity with the user property `main_object` in the cutscene, because only that entity follows the anchor. The anchor must also be in space when the line plays, or the game shows no cutscene. So a spawn line in the trigger of the line, or in a trigger that can run before it, must spawn it. The check counts each trigger that the trigger of the line starts, directly or through other triggers, as a trigger after the line. It does this also when another trigger can start it.

The view comes back by itself at the end of the cutscene, and "End camera" before the end cuts the shot. The clock of a cutscene runs slower than real time at a high frame rate. So a trigger that ends the camera after a delay must wait the length of the cutscene times 1.15, rounded up. The check reads each trigger with "End camera" that the trigger of the line starts, or that a trigger that starts it starts. A shorter delay gives a warning. The check counts the delay of such a trigger from the start of the trigger of the line. So a wait in the trigger of the line can hide a warning or give a wrong one. An end of the camera after a comm line always gives a warning, because the editor does not know the length of the line.

The save gate stops a save when a script has an error that the edit made, for example a trigger without a condition. A problem that the base game has too is a warning. The Console lists the problems after each edit.

An agent of the agent server edits a mission with the same commands. `mission_edit` runs each command of the studio. The trigger tools, `mission_add_item`, `mission_place_prefab` and `mission_add_space_cutscene` do the gestures with named arguments, for example `mission_add_trigger` and `mission_link_triggers`. `mission_set_link` sets the link of a new mission, as the Mission link page does. Each agent edit is one entry of the history with "Agent: " before its label. The agent tools refuse each edit that adds an error to a script. Beside `mission_dry_run`, `mission_start_plan` gives the plan of a play from a trigger, and `mission_play` starts the play in the editor. [MCP.md](MCP.md) tells about the tools.

### Base scenes

A base scene plays a cutscene with characters in a room of a base, for example a talk in a bar. An `Act_AddRTC` line of a trigger adds the scene to its room. Then the scene plays when the player enters the room. An `Act_RemoveRTC` line ends it, and `Cnd_RTCDone` waits for its end.

In 1.0, an agent makes a new base scene with the tool `base_scene_create`. The tool writes these parts as one entry of the history:

1. The scene file `DATA\MISSIONS\<mod id>\SCENES\<name>.ini`, with the base, the room, the cutscene, the reserve spots and one `[Char]` for each character.
2. An `[NPC]` in `specific_npc.ini` for each new character with a costume, with the nickname `<name>_<actor>`.
3. When the agent names a trigger, the `Act_AddRTC` line at the end of that trigger, with `repeatable` when it asks.

The tool refuses a scene that the retail games cannot play. The base, the room, each spot, the cutscene and each character must exist. The cutscene must play in a room, not in space. Each `actor` must be the `userprops.Actor` value of a DEFORMABLE entity of the cutscene. The games read at most 127 characters of the path of the scene. They read 63 characters of the cutscene path or the room, and 31 characters of the base or an `actor`.

The list of the base scenes holds a new scene before the save, so a later `Act_AddRTC` line can name it. A rename of the scene changes the mission lines that name it, and a delete makes them "Missing". [MOD_FORMAT.md](MOD_FORMAT.md), section "Base scene files", tells the file. [MCP.md](MCP.md), section "Base scenes", tells the tools.

#### The base scene page

Select the `[CharacterEncounter]` of a base scene file to open its page in the Inspector. For example, use "Go to" of a Console message, or ask the agent to show the scene. The page reads the edits before the save, so a new scene of the agent shows at once. The info icon of each section tells what it shows and what it writes. The page has these parts:

1. The completeness panel, for example "3 of 4 steps complete". The steps are "Base and room", "Cutscene", "Characters with spots" and "Added by a trigger". Each missing step tells what is missing and why the game needs it. "Go to" opens the raw INI block, selects the section of the problem or opens a mission of the active mod in the Mission tab. When the active mod has no mission, "Go to" of "Added by a trigger" opens the Missions tab.
2. The section "Base scene": the name, the file, the base and the room, and "Plays when the player enters". Then come the cutscene with "Open in Cutscene tab" and "Delete base scene". The button of the Base row and the Room row selects that part of the base.
3. The section "Characters": one group of rows for each `[Char]`, with Actor, NPC, Costume, Spot and Fidget. The button of the Actor row selects the `[Char]`, and the button of the NPC row selects its `[NPC]` in `specific_npc.ini`. A character without a spot shows "Next free spot of the reserve".
4. The section "Reserve spots": the spots of the `[Reserve]`, and the number of spots of the room. Hover "Spots of the room" to read their names. A mark shows a spot that the room does not have.
5. The section "Mission lines": the `Act_AddRTC`, `Act_RemoveRTC` and `Cnd_RTCDone` lines that name the scene. A click opens the mission at the line in the Mission tab.
6. The raw INI block with each section of the file.

In 1.0, the page changes three things. Each change is one entry of the edit history, so Undo reverts it:

- "Plays when the player enters" adds the line `autoplay = true` or removes the `autoplay` line. The retail games play the scene when the line is there and do not read its value. So a line `autoplay = false` also shows "Plays when the player enters" as on.
- Name renames the file. Type the new name, then press Enter or click outside the field. A rename that changes mission lines shows the plan first. The selection follows the scene to its new file.
- "Delete base scene" deletes the file and each new `[NPC]` that only this scene names. A delete that leaves mission lines with "Missing" shows the plan first. The delete clears the selection, as in Unity.

The other rows are read-only. Change the base, the room, the cutscene, the characters and the spots in the raw INI block, or ask the agent. A scene of the base game or of a lower mod is read-only, and the note at the top tells why. Its missing steps are hidden while the base-game messages are hidden, because the base game misses them too. The other sections of the file, for example a `[Char]`, show their own rows and a link to the scene.

### The ship build file

The `npc_ship_file` line of the `[Mission]` section names the file of the ship builds of a mission. A new ship build of the mission goes into this file. The field "Ship build file" in the Files section of the Mission page sets the line:

- The dropdown lists each ship build file that the line can name. Such a file is in a folder under `DATA\MISSIONS`, outside the encounters folder, and has only `[NPCShipArch]` sections. A new file that you did not save is in the list too. The list keeps a new file when the line names another file again.
- The list also has the shared files directly in `DATA\MISSIONS`, for example `npcships.ini` and `npcships_test.ini`, with a note: encounters and bases use their builds too.
- A pick changes only the line. The builds of the old file do not move.
- A value that names no file has a note: the editor makes the file when you add the first ship build of the mission.
- A value that names a file that cannot be a ship build file has a note too. Examples are a file with other sections and an encounter file. Pick a file of the list, or make a new file.
- When the checks find a problem at the line, the note shows the problem.

The game looks for the build of a mission ship in the ship build file of the mission first. Then it looks in the shared files `DATA\MISSIONS\npcships.ini` and `DATA\MISSIONS\npcships_test.ini`. It does not spawn a ship whose build it does not find.

So a file of the dropdown has a warning when builds of the mission are only in the old file. The choice of such a file shows the warning mark, and its tooltip gives the warning. The line at the top of the dropdown tells this. The popup of "New file..." shows the warning too. The warning names these builds. The mission checks do not find this problem, so a save does not stop for it.

To make a new ship build file for the mission:

1. Open the dropdown of the field "Ship build file".
2. Click "New file...".
3. Type a name. Use only letters, digits, `_` and `-`, with at most 64 characters. Do not use a name that Windows uses for a device, for example `nul` or `com1`. The popup starts with a free name, for example `npcships_2`.
4. Read the install path under the name. The file goes into the folder of the script.
5. If the popup shows a refusal, type another name.
6. If the popup shows a warning about builds of the old file, read the warning. The game does not spawn the ships that use these builds.
7. To keep the old file, click "Cancel".
8. To make the new file, click "Create".

The editor makes an empty file in the active mod and sets the line. This is one entry of the edit history. A save writes the file. To remove a new file that you do not use, undo "New ship build file" before the save. A script directly in `DATA\MISSIONS` cannot get its own file, because encounters and bases use the files of that folder. For such a script, pick a file of the list.

## Behavior prefabs

A behavior prefab is a group of triggers with named fields, for example "Spawn wave" with the fields Ships, "Spawn when", Orders and Sides. The studio knows three forms:

- A **matched instance** is a group of retail triggers that has the pattern of a prefab. The graph shows it in a frame. Its fields read the lines of its triggers. A field with a write rule writes those lines.
- A **linked instance** is a group of triggers that the editor made from a prefab. The graph file of the mod records its prefab, its field values and its triggers. A change of the prefab changes each linked instance.
- A **prefab asset** is a prefab file of a mod, `prefabs/missions/<id>.ini`. The editor also has 18 built-in prefabs. They are Checkpoint, Offer mission, Play space cutscene with lines, Play space cutscene, Branch, Ambush, Spawn wave, Destroy targets and Conversation. Then come Mission success, Mission fail, Keep applying, Set reputation, Lock or unlock gate, Objective, Watched state, Escort and Patrol.

"Play space cutscene with lines" plays a space cutscene with a conversation of comm lines. Its play trigger has the system, an optional move line for the anchor and the cutscene line. The game does not read the system of a trigger, so make "Starts when" wait for the system of the cutscene. It starts a trigger that starts the conversation after a wait, and the trigger with "End camera". The move line puts the anchor at its start pose at the same time as the cut, so the player does not see the jump. Each row of the conversation speaks with the voice of its speaker. So a row that is not in that voice stops the save.

### Place a prefab

1. Make sure that the profile has an active mod.
2. Open a mission.
3. Open the group "Prefabs" of the library strip. The built-in prefabs come first, then the prefabs of the active mod, then the prefabs of the lower mods with a lock.
4. Drag a prefab onto an empty place of the graph. Or drag a tile of the category "Mission prefabs" of the Assets panel.
5. Select the new frame. The Inspector shows the fields and the completeness panel of the instance.
6. Set the fields. Each edit compiles the triggers of the instance again.
7. Link the outputs of the instance (see "Outputs").

### Outputs

A prefab can have outputs, for example "When all are destroyed" of "Spawn wave". An output is a port of the prefab. It starts triggers of the mission when its trigger in the prefab runs. So a placed instance continues the mission through its outputs.

- The section "Outputs" of the instance page has a trigger list for each output. Add a row, and pick a trigger of the mission.
- In the graph, drag from the "+" pin of an instance trigger to the Start pin of another trigger. When the prefab has an output for that instance trigger, the link goes to the output.
- Remove link on such a link removes the trigger from the output.

A trigger of the instance without an output for the link refuses the drag, with the reason.

### Overrides

A field of a linked instance that differs from the prefab is an override. Its label is bold with a violet bar. An override that is not saved also has the blue bar. A field that each instance sets, for example the ships of a spawn wave, never shows as an override.

In the graph, a collapsed linked instance with overrides has a violet dot after its name. Hover the dot to read the number of overrides. When the name or a chip does not fit, the tooltip of the header also gives this number.

The menu of an override has:

- **Revert**: use the value of the prefab.
- **Apply to prefab '{name}'**: make the value the value of the prefab. Each instance of the prefab in the active mod without an override of the field gets it.
- **Make a variant with this value**: for a built-in prefab or a prefab of a lower mod, which cannot change. The editor copies the prefab into the active mod with the value, and the instance uses the copy.
- **Show in raw INI**: go to the line of the field in the Raw INI view. A field whose value is in a line has this item.

The page menu "Overrides ({n})" lists each override with Revert and Apply. It also has "Revert all" and "Apply all", as the Overrides list of Unity does. The info icon of an override tells what it is and what it writes.

A trigger of a linked instance takes no line edits, because the prefab gives its lines. Change a field of the instance, open the prefab, or unpack the instance. The Raw INI view shows its lines dim. Hover a line to see its prefab. An edit of such a line stops, and the Console names the line.

A rename of an item that a field of the instance names, for example a cutscene file, a system or an object, changes that field. The instance then compiles again and stays linked. When the prefab itself writes the name, the rename stops. A default value of the prefab is a name that the prefab writes. The rename also stops at an instance with a hand edit, because a compile removes the hand edit.

A delete of such a trigger is allowed. The section "Triggers in this prefab" of the instance page then shows the trigger as "Removed", with the violet bar. The other triggers of the instance lose each line that names it, as Unity sets a reference to a removed child to None. Revert adds the trigger again. "Apply to prefab" removes it from the prefab and from each instance.

### Save as prefab and unpack

- **Save as prefab...** in the menu of a matched instance makes a prefab asset from its triggers. Each value that a field reads becomes a field of the prefab, with the value of the instance as its default. A start, stop or checkpoint line to a trigger outside the instance becomes an output. The instance becomes a linked instance of the new prefab, with no override, and it stays selected.
- **Unpack** removes the link of a linked instance. The triggers stay, and the studio can find them again as a matched instance. The first trigger of the instance becomes the selection.

The dialog "Save as prefab" has two fields:

| Field | Content |
|---|---|
| Name | The name in the library. |
| File name | The name of the prefab file. Use lowercase letters, digits, `_` and `-`, with at most 47 characters. No prefab of the library can have the same file name. |

### Prefab mode

Prefab mode edits a prefab asset of the active mod. A change there changes each linked instance of the prefab in the active mod.

1. Click "Open prefab" in the menu of a frame or on the page of an instance. Or double-click a tile of "Mission prefabs" in the Assets panel. Or right-click a prefab of the library strip, then click "Open prefab".
2. Read the bar at the top of the Mission tab. It names the mission and the prefab, and it tells how many instances change. For example: "Changes here change 3 instances in 2 missions of mod my-mod."
3. Edit the triggers of the prefab in the graph and in the Inspector, as in a mission. The Scene part closes, because a prefab has no world.
4. To make a value a new field, open the menu of the value. Then click "New field from this value".
5. To make a whole condition or line a new field, open its menu. Then click "New field from this line".
6. To use a field that exists, click "Field: {label}" in the menu of the value. "Fixed value" gives the value one fixed text again.
7. To see the Prefab page, select the prefab row of the Hierarchy.
8. On the Prefab page, change a default, the name of the prefab, or remove a field.
9. To go back to the mission, press Esc or click the back arrow.

The Prefab page shows the steps of the prefab, the fields with their kind, "Per instance" and default, the ports and the sections. A field that no line holds is a missing step. The page also shows the text of the prefab file, read-only, with a mark on each line with a problem.

Each edit in prefab mode and the compile of all instances are one entry of the history. The Console says how many instances changed, and names each instance that did not change.

A built-in prefab and a prefab of a lower mod cannot change. They open read-only, with the button "Make variant". "Make variant" copies the prefab into the active mod with a new file name and name, and opens the copy in prefab mode. You can also make a variant in the library strip. Right-click a built-in prefab, then click "Make variant".

### The Assets panel

The category "Mission prefabs" of the Assets panel shows the prefab assets of the active mod and of the lower mods. A prefab of a lower mod has a lock.

- F2 or Rename changes the name of a prefab of the active mod in the library.
- "Rename file..." changes the file name of a prefab of the active mod. Its id and each instance record of the active mod change too.
- Delete removes a prefab of the active mod. The editor asks first when instances use it. The instances keep their lines, show "Missing prefab" and get the warning P02. Undo restores the prefab.
- A drag of a tile into the graph places the prefab.

### Warnings of linked instances

| Rule | Cause | Fix |
|---|---|---|
| P01 | The lines of the instance differ from the last compile, for example after an edit of the patch with a text editor. A change of the prefab does not change this instance. | "Compile again" or "Unpack" |
| P02 | No mod has the prefab, or the prefab file has a problem. The triggers stay as they are. | "Unpack", or add the prefab again |
| P03 | The prefab changed after the last compile of the instance. | "Compile again" |

## Missions outside the story slots

A mod can add new missions to the story of the retail games. This section tells how to link, play and ship a new mission, and its limits. [Mission lists](MOD_FORMAT.md#mission-lists) in MOD_FORMAT.md gives the format of the files.

### What a new mission is

The game code has 14 story slots for Missions 1 to 13. Mission 1 has two slots. Each slot has a fixed script path in the game code, and the story starts the slots in a fixed order. So a mod cannot add a slot, and it cannot move a slot to another time of the story. A mod can change the script of a slot, but then it changes that story mission.

A new mission is a mission script without a story slot. The mission list of the mod links the script to the story. The link tells when the mission can start, how it starts and at which base. The game never starts such a script without a link.

- In the retail games, the mission plugin `olmissions.dll` reads the mission lists and starts the new missions. It runs one new mission at a time, in a mission controller that the story does not use.
- OpenLancer Play reads the same lists with the rules of the plugin. A few cases differ (see [Mission lists in OpenLancer Play](MOD_FORMAT.md#mission-lists-in-openlancer-play)).

### The story windows

A new mission can start only in a story window. A window is a time when no story mission runs and the story waits for the worth of the player. When the worth of the player grows by the worth gap of the window, the story starts its next mission. Then the window closes.

The story has a window after Missions 1, 2, 3, 4, 5, 7 and 8, and a window after the story. The story starts Mission 7 at once after Mission 6. It also starts Missions 10 to 13 at once after the mission before them. So no window comes after Missions 6, 9, 10, 11 and 12. The window "After the story" never closes.

The link of a mission names a first window and a last window. The mission can start in these windows and in each window between them. For example, a mission from "After Mission 3" to "After Mission 5" can start after Mission 3, 4 or 5. The windows table of [Mission lists](MOD_FORMAT.md#mission-lists) in MOD_FORMAT.md gives the stage and the worth gap of each window.

Keep "Worth at least" of a link below the worth at which the story starts its next mission. Else the story starts its mission first, and the new mission does not start in that window. The editor warns about such a value.

"Missions done first" makes a chain of new missions. For example, mission B can wait for the success of mission A. So a mod can add a new story arc in one window, or a new campaign after the story.

You can remove the link of mission A, or delete its script, also when mission B waits for it. The link of mission B keeps its line, as a line that names a deleted item does. The line shows "Missing" on the Mission link page of B and in the column Link of the story order. The mission checks give an error, because the game never starts mission B. Click the fix "Remove the line" on the Mission page of B, or link the script of A again. A change of another field of the link of B keeps the line. One Undo of the remove gives the link of A back.

### Link a new mission

The script must be a whole file of the active mod. The script of a story slot cannot have a link. To link a script:

1. Open the script in the Mission tab.
2. Click the toolbar chip "Link: Not linked" of the Mission tab. The Mission link page shows in the Inspector.
3. Select the first window and the last window.
4. Select the start and the base.
5. For a start on the job board, type the offer title, the offer text and the briefing.
6. For a start on the job board, select the offer icon.
7. Click the toggle "Story order" in the Missions tab. The mission shows below its first window.

The editor writes the link when the page has a first window, a start and a base. A start on the job board also needs the offer fields. [The Mission link page](#the-mission-link-page) tells each field. [The Missions tab](#the-missions-tab) tells the story order view and the column Link. An agent links a script with the tool `mission_set_link` (see "Link a new mission" in [MCP.md](MCP.md#link-a-new-mission)).

### Play a new mission

F5 plays a new mission in OpenLancer, as the mission list starts it. "Play a mission" in [PLAY.md](PLAY.md#play-a-mission) tells the details.

- At the mission start, the suggested start place of F5 is docked at the base of the link. The mission starts at once, with its accept.
- Play > Play mission > From the link plays the link as the game starts it. The play starts docked at the base of the link, and no mission runs. Launch from the base, or accept the offer of the link on the job board. For this play, the rules of the success, the windows of the link, `after` and the worth do not apply.
- A checkpoint start plays from the restore trigger of an `Act_Save`. The mission does not get a second accept.
- [Play from a trigger](#play-from-a-trigger) works as for a story slot, with one difference. When no line of the path gives a place, the start is docked at the base of the link, not at the Scene camera.
- A trigger that waits for the player near a point starts where the player is before that point (see [How the editor suggests the start place](#how-the-editor-suggests-the-start-place)). To play the success at a waypoint, do these steps:
  1. Open the system of the point in the Scene.
  2. Move the camera into the radius of the point.
  3. Pick the Scene camera as the start place.
- A script without a link plays at the stage of the window "After the story". Its nickname is `<mod id>_<file name>`.
- The Console, the banner above the graph and the live view name a new mission by its nickname.

To play a new mission in your own game, use Play in the game. The editor installs the mission plugin, its line and the mission lists into the play copy. Your game folder does not change.

1. Open the script in the Mission tab.
2. Click Play > Play mission in the game > From the link in HD Edition 0.7.1, or the item of another game.
3. In the main menu of the game, load a saved game in a story window, when no mission runs.
4. For a start at a launch, launch from the base of the link. The mission starts after the delay of the link.
5. For a start on the job board, open the job board of the base and accept the offer.

Only the mission list of the play copy gets `test = true` for the link. So the rules of the success, the windows of the link, `after` and the worth do not apply. The next Play in the game, for example Ctrl+F5, installs the list without `test = true`. The plugin writes each decision and the reason for each skipped link into its log. The Console names the log of the play copy. [New missions](PLAY.md#new-missions) in PLAY.md tells the details.

### Ship a new mission

Export the mod as you export any other mod (see [Export](MOD_FORMAT.md#export) in MOD_FORMAT.md). When the mod has a mission list, each package of a retail target also holds these parts:

- The mission plugin at `DLLS\BIN\olmissions.dll`. The export takes it from the folder `tools\olmissions` next to the editor.
- The plugin line in the section `[Initial SP DLLs]` of `EXE\freelancer.ini`. It is the last `DLL` line of the section.
- The mission lists, the scripts of the new missions and the text of the mod.

The plugin line:

```ini
DLL = olmissions.dll, olmissions, NORMAL
```

The package of the target OpenLancer holds no plugin, because OpenLancer Play reads the lists itself. [The plugin line](MOD_FORMAT.md#the-plugin-line) in MOD_FORMAT.md tells where the export puts the line.

The export refuses a mod when a link of its mission list has `test = true`. Only Play writes this key. Without the plugin in `tools\olmissions`, the export refuses the packages of the retail targets. The game stops at the main menu when its line names a plugin that is not there.

- The drop-in zip holds the plugin and the merged `freelancer.ini` with the line. Its README gives the line and its place, so a player can add it to their own `freelancer.ini`. It also gives the version and the SHA-256 of the plugin. See [Drop-in zip](MOD_FORMAT.md#drop-in-zip).
- The FLMM package copies the plugin and adds the line with an operation of its script. FLMM removes both when the player deactivates the mod. See [FLMM package (preview)](MOD_FORMAT.md#flmm-package-preview).
- The FLMM package refuses a mission list or a script with mod text, for example the offer texts of a start on the job board. The drop-in zip carries new missions with mod text.

Remove a mod with new missions only when no new mission runs. A save with a running new mission loads without that mission. When another mod with new missions stays in the game, keep the plugin line and the plugin. Remove only the mission lists and the scripts of the mod.

When no other mod with new missions stays, remove the plugin line first. Then remove the plugin, the mission lists and the scripts. With the line and without the plugin, the game stops at the main menu. The README of the drop-in zip gives these rules.

Two mods with new missions hold the same plugin and the same line. Keep the `olmissions.dll` with the highest file version. When the section has the line two times, only the first plugin is active.

The new missions in the retail games are a preview. OpenLancer did not confirm them in a play test of the retail games yet. The README of each package, the publish checklist and the Export dialog tell this. The publish checklist also tells you to name the plugin and its SHA-256 on the mod page.

### Rules for the script of a new mission

The plugin starts a new mission and accepts it at once. The rules below keep the mission and its saves correct. The editor checks them for each script of the active mod that a link names. The Console and the Mission page show the problems (see [Mission lists in the editor](MOD_FORMAT.md#mission-lists-in-the-editor)).

- Give the script a trigger that starts with the mission and waits for the accept (`Cnd_MsnResponse = accept`). The plugin sends the accept when it starts the mission.
- Do not put `Act_Save` into the trigger of the accept. A save there keeps the mission as not accepted.
- Put an `Act_Save` early in the mission, after the accept. The save of the game at the accept has no name in the load list.
- Give the script a success (`Act_ChangeState = SUCCEED`). A new mission has one success. After it, the mission does not start again, and the missions that wait for it can start.
- Give each conversation (`[Dialog]`) of the script its own nickname. The game keeps one list of conversations for all the scripts that it loads. The first conversation with a nickname wins.
- Keep the script path below `DATA` at 59 characters or fewer, without `,` and `;`. The game does not open a longer path, and a save cannot keep such a path.

### Known limits of new missions

- A new mission runs only in a story window: after Missions 1, 2, 3, 4, 5, 7 and 8, and after the story.
- One new mission runs at a time. While it runs, the story waits, and the job board refuses its random missions, as during a story mission.
- A new mission does not move the story. The news, the rumors, the rank and the difficulty of the job board stay at the stage of the story.
- A new mission starts at a launch from a base or from the job board. The plugin cannot add a bar character with an offer. A script can make its own bar scene.
- No new mission starts at a new game, because the story starts Mission 1 there. The earliest window is "After Mission 1".
- A mission on the job board is optional. When the player gets the worth gap of the window first, the story starts its next mission, and the window can close.
- When a rule stops a new mission after its offer shows, the job board refuses the mission. The refusal text always tells that the player has a mission, also when another rule stops the mission.
- The save of the game at the accept has no name in the load list. Give the script a save early in the mission.
- All scripts share one list of conversation nicknames. The editor finds the clashes.
- The script path has at most 59 characters.
- Single player only. The plugin and OpenLancer Play start no new mission in a multiplayer game.
- The FLMM package carries no new mission with mod text. The drop-in zip carries it.
- No test checked two active FLMM mods with new missions yet. Both mods hold the plugin and its line. FLMM can remove the plugin when you deactivate one of them, and the line of the other mod then stops the game at the main menu. So keep only one active FLMM mod with new missions, or deactivate all of them together.
- Remove a mod with new missions only when no new mission runs.
- After the end of a story mission, the plugin follows the fixed order of the story. When the end does not fit that order, for example after a failure, the plugin starts no new mission until the next load.
- HD Edition loads other plugins of its own. A start of HD Edition with the mission plugin showed no conflict at the load. No play test checked the rest yet.
- The new missions in the retail games are a preview until a play test of both retail games passes.
- In the linked game, a new mission starts only at the start rule of its link. A play from a trigger in the linked game comes with a later version.
- In OpenLancer Play, the player cannot abort a random mission of the job board yet. When the player does not finish such a mission, the next story mission and the new missions wait until the next load of a save. See [issue #111](https://github.com/spool1/openlancer/issues/111).
- A save can name a story mission that the story does not know. When the save also names a running new mission, the games differ at the load. The plugin of the retail games drops the new mission, and OpenLancer Play starts it again.

## Files of the studio

The editor keeps the places of the nodes, the acts and the records of the linked instances in a graph file of the mod. It keeps each prefab asset in a prefab file. The game does not read these files. See "Editor files of missions" in [MOD_FORMAT.md](MOD_FORMAT.md).

## For developers

To build the editor from the source code and start it, run `start.bat` in the folder of the repository. "Set up > Developers" in [README.md](../README.md#developers) gives the steps before the first build.

The frame time bench of the Mission tab, `--bench-mission`, is in [README.md](../README.md#for-developers-the-frame-time-bench).
