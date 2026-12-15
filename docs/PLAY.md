# Play in the editor

Play starts the game from the editor with the edits of the active mod. The game reads the profile through the mod overlay, as the editor does. It needs no deploy. While the game runs, a save of the editor reloads the game, and the player continues at the same place.

The game is a second program, `OpenLancer.Play.exe`, next to the editor. The build of the editor builds it too.

Play in the game plays the mods in your own copy of the retail game, and the test server hosts them on FLServer. See "Play in the game" and "The test server" at the end of this page.

## The Play controls

The main menu bar has a Play menu after the Mod menu. Three buttons in the middle of the bar do the same as the menu: Play, an arrow that opens the Play menu, and Stop.

| Control | Key | Effect |
|---|---|---|
| Play button, or Play > Play from camera | F5 | Plays at the Scene camera. While a game runs, the game closes and a new game starts. In the Mission tab with an open mission, F5 and the Play button play the mission from its play start (see "Play a mission"). |
| Play > Play at base | | Plays docked at the base that you click. |
| Play > Play mission | | While a mission is open in the Mission tab: plays the mission. The play starts from its play start, its link, the mission start or a checkpoint. "Restart the mission" starts a running mission play again (see "Play a mission"). |
| Play > Ship: ... | | Shows the ship of the profile. It is not a command. |
| Play > Use the default ship | | Sets the ship of the profile back to the default. |
| Play > Play in HD Edition 0.7.1, and one item for each other linked game with its game program | Ctrl+F5 | Plays the profile in the play copy of that game (see "Play in the game"). Ctrl+F5 plays in the game of the last Play in the game, or in the first game. |
| Play > Play mission in the game > From the link in HD Edition 0.7.1, and one item for each other linked game | | While a mission with a link is open in the Mission tab: plays the profile in the play copy of that game. Only the mission list of the play copy gives the link `test = true` (see [New missions](#new-missions)). |
| Play > Host test server | | Starts FLServer of the play copy of a game with the mods (see "The test server"). |
| Play > Join test server | | Starts the game of the play copy of the test server. |
| Play > Stop test server | | Stops FLServer. It becomes Force stop test server after the first click. |
| Play > Reload game | | Reloads the running game without a save. |
| Stop button, or Play > Stop | Shift+F5 | Stops the game. Stop becomes Force stop when the game does not close. |

F5, Ctrl+F5 and Shift+F5 do not work while a text field or a dialog is open. A click on the Play button works also while a field of the Inspector is open: the click ends the field, and the save of Play has its edit. The tooltip of a control that is not available tells why.

## Play from camera

1. Open a profile and a system.
2. Move the Scene camera to the start place. The ship starts at the camera and points where the camera looks.
3. Press F5, or click the Play button in the middle of the main menu bar. The Play menu has the same command: Play from camera.

Play then does these steps:

1. Play saves the edits of the active mod. The Console shows the save.
2. The game window opens at once, and the game loads its data. At the same time, the editor validates the save.
3. When the validation finds no errors, the ship spawns. The Console shows the place, the ship and the time from Play to flight, for example "Playing in New York (Li01) with Starflier ge_fighter. From Play to flight: 3.9 s."

Validation errors stop Play. Warnings do not stop it. Only the problems that the active mod adds count. A problem that vanilla or a lower mod has does not stop Play. When the validation cannot run, Play goes on with a warning.

Play loads the base data and the mods up to and with the active mod. These are the mods that the editor shows. When the profile has mods after the active mod, the Console names them. Without an active mod, Play loads all mods.

### What Play saves

| Case | What Play does |
|---|---|
| The active mod has unsaved edits | Play saves them, with all checks of Ctrl+S. When the save does not complete, Play stops. |
| No mod is active | Play saves nothing and plays the saved files of all mods. |
| Another editor has the mod open, or a recovery file waits | Play saves nothing and plays the saved files of the mod. The Console tells why. |
| The mod is in the OpenLancer repo, and you did not allow its edits | Play saves nothing and shows no dialog. It plays the saved files of the mod. |

### The start check

The camera can be inside a planet, a station or a death zone. A death zone is a zone with 1,000 or more damage per second, for example the zone around a sun. Then the start moves along the view axis to the nearer exit, plus 100 units. The Console tells how far the start moved, ahead of the camera or behind it.

A zone with less damage, for example a radiation cloud, does not move the start. The Console warns when the ship starts in such a zone.

The check knows the objects and the zones of the system. It does not know mines, asteroids or other ships.

The check reads the Scene. So Play first lets the Scene show each edit, also while another tab shows. A new model of an edit can wait for the load of the game data. Then Play waits for the end of the load, and the Console tells why.

## Play at base

Open the Play menu and select Play at base. The list shows the bases of the open system first. The other bases are in one submenu for each system. Click a base. The game starts with the ship docked at that base. Play at base needs no open system.

The list shows the bases of the loaded game data. A new base of the active mod, for example a base of the agent tool `base_create`, gets into the game data only after the save. Until then, the list ends with the note "New bases of the mod show here after the save and the reload of the game data." Save the mod and wait until the editor loads the game data again. Then the new base is in the list.

## The ship

The default ship is the ship of a new multiplayer character. In vanilla, this is the Starflier (`ge_fighter`) with the loadout `MP_ge_fighter` and 2,000 credits.

To fly another ship:

1. Open the Database and click Goods.
2. Right-click a row of category `ship`. Such a row is a ship package.
3. Click Use for Play.

The Play menu shows the ship of the profile, for example "Ship: Starrunner". To go back to the default ship, click Use the default ship in the Play menu. Each profile keeps its own ship.

A mission play uses the Ship field of the Play start page. When you pick nothing, the field uses the ship of the profile. To fly another ship in one mission, pick a ship package in that field. The editor keeps the field for each script. The field does not change the ship of the profile. [MISSIONS.md](MISSIONS.md) tells about the Play start page.

The equipment of the package goes on its hardpoints. An item with an amount above 1 goes into the hold. A good that the engine cannot mount, for example a battery, also goes into the hold.

A ship package gives only the equipment of the package. The retail ship packages have no guns, nanobots or shield batteries. So a retail package gives a ship that cannot fight back. In vanilla, the default ship gets two guns, three nanobots and three shield batteries from the loadout of a new character.

## In the game

A character of a play is an admin. These chat commands work:

| Command | Effect |
|---|---|
| `/pos` | Shows the position of the ship. |
| `/warp x y z` | Moves the ship to the position. |
| `/base <nickname>` | Docks the ship at the base. |
| `/godmode` | Keeps the ship alive. The hull does not go below 9 percent. Type it again to stop. |

The game window shows the debug view. Its Debug window shows the position of the player.

The market of a base keeps the last line of each good, as the retail games do. So a mod can change or remove a market line of the game with a later line. OpenLancer Play skips a line with only default values, as the retail games do. These values are rank 0, reputation -1, min 0, max 0, transaction type 0 and price multiplier 1.

The ship dealer gives the price of a ship from the market price of its hull good at the base. A market line of the hull good changes that price. Without such a line, the price is the price of the hull good. The trade-in value of your ship is that price times 0.8. OpenLancer Play does not use the price variance of a base or the damage of your ship.

The server gives your dock request a free dock bay of the base, and the autopilot flies to that dock bay. For a dock bay on the far side of the station, the autopilot flies around the station first. When each dock bay is busy, the autopilot stops outside the dock path and waits. It flies in when a dock bay becomes free. A ship that launches from a dock bay flies out first, and its next order starts after that, as in the retail games.

Known limits of the dock: OpenLancer Play gives the asked dock bay or the first free dock bay. The retail games give the nearest free dock bay. A dock bay stays reserved after you cancel a dock, until your ship docks or leaves the system. A new dock request of your ship gets the same dock bay again. A ship that got a dock bay has no time limit to come. The retail games give it 90 s.

OpenLancer Play does not lock gates. In a new game of the retail game, the gate locks of `InitialWorld.ini` lock some jump gates and jump holes. In OpenLancer Play, each gate and hole is open.

### Nebulae and asteroid fields

OpenLancer Play shows the fog, the clouds, the holes and the walls of a nebula, and the asteroids of a field. It does not show some parts as the retail games show them. The save gate gives a warning for most of these cases (see "The save gate" in [MOD_FORMAT.md](MOD_FORMAT.md)). Check these parts in a retail game (see "Play in the game"):

- Mining loot. OpenLancer Play drops no loot from asteroids. In the retail games, a shot of the player that hits a moving asteroid can drop the loot of the field.
- The band and the far asteroids of a field whose zone is a box, a cylinder or a ring. OpenLancer Play draws the cube asteroids and the moving asteroids of such a field. It draws no band, and it draws the far asteroids in the wrong place.
- The cloud of a nebula whose zone is a box, a cylinder or a ring. OpenLancer Play draws no cloud outside such a zone. No retail nebula has such a zone.
- Shared wall values. Two holes of a nebula can use one wall model with other wall values. The retail games then give both holes the values of the last hole. OpenLancer Play gives each hole its own values. A wall value before the wall model of its hole goes to the wall of an earlier hole in the retail games. OpenLancer Play gives it to the wall of its own hole.
- The lightning bolts of `[Lightning]`. OpenLancer Play does not read this section.

## The status of the game

The status bar of the editor shows the state of the game:

| Text | Meaning |
|---|---|
| Play: starting... | The game loads its data, or the ship spawns. |
| Play: validating save 2... | The game waits for the validation of the save. |
| Playing: New York (Li01), save 2 | The player is in the game. The game shows the files of save 2. |
| Playing: New York (Li01), parts of save 3 | Save 3 came while the game read the mod files. The game can show parts of save 3 and parts of the save before it. A reload follows when the validation of save 3 passes. |
| Play: reloading save 3... | The game loads the files of save 3 again. |
| Play: the game does not respond | The game did not load its data in 60 s, or it did not end a reload in 30 s. |
| Play: stopping... | The game closes. |

## Stop

Press Shift+F5, or click the Stop button. The game closes. The Stop button of the banner of a mission play does the same. When no OpenLancer game runs, Stop stops the game of the play copy (see "Play in the game").

When the game does not close in 5 s, the Stop button becomes Force stop. Force stop ends the game process at once. When the game does not respond, Stop is Force stop at once.

Press F5 while the game runs to play again. The game closes, and a new game starts at the new camera place.

The game also closes in these cases:

- You close the profile.
- You change the active mod, or you make a new mod.
- You close the editor. The game gets 2 s to close, then Windows ends it.
- The editor ends in another way, for example by a crash. Windows then ends the game too.

## The reload

A save of the editor reloads the running game:

1. Press Ctrl+S.
2. The editor validates the save, as after each save.
3. When the validation finds no errors, the game shows its loading screen for less than 1 s.
4. The player continues in the same system, at the same place, with the same heading. At a base, the player is docked at the same base.

The Console then says, for example, "The running game shows save 3 (reload 0.6 s, 3.4 s from the save)." The first time is the time of the reload in the game. The second time is the time from the save.

When the validation finds errors, the game does not reload. The Console says which save the game keeps, for example "The running game keeps save 2. The validation of save 3 found 1 error."

When the validation cannot run, the reload goes on with a warning, as Play does.

A reload runs only while the player is in space or at a base. A save before the spawn reloads the game after the spawn.

One reload runs at a time. Saves during a reload wait. When the reload ends, the game reloads the last save. The older saves drop.

### Reload game

Click Play > Reload game to reload the game without a save. Use it after you change a mod file outside the editor. Reload game loads the last save also when its validation found errors.

Reload game is not available while the last save is not complete, because the game cannot load the files of such a save. Correct the problem of the file and save again. That save reloads the game.

### When a reload fails

The game keeps its data and continues at the same place. The Console gives the reason. These are the usual reasons:

- The new data does not have the system, the base or the ship of the player. For example, you renamed the ship of the player in the Database. Correct the data and save again, or press F5 to play again.
- A save of the mod is not complete. Correct the problem of the file and save again.
- The game left the play, for example with Quit to menu or Load game. Stop the game and press Play.

The editor does not send a failed reload again by itself. The next save, or Reload game, sends a reload.

### Saves while the game reads the mod files

The game reads the mod files while it loads and while it reloads. A save in that time can give the game parts of two saves. The editor knows this. After the load or the reload, the game reloads the last save when its validation passes. When the validation finds errors, the Console says "The running game can show parts of save 3. The validation of save 3 found 1 error."

## What needs Stop and Play

A reload loads all INI data and the texts of the mods again. Some data loads only at the start of the game. For a change to such data, stop the game and press Play.

| Data | After a reload |
|---|---|
| INI data: system objects, zones, lights, ships, equipment, loadouts, goods, prices, markets, factions, encounters and missions | New. A new price shows in the shops after the reload. |
| Texts of mods (`strings.json`) | New, also in the user interface of the game. |
| A changed cutscene (`.thn`) file that the mod had at the last load or reload | New, also without a reload. The game reads the file each time it plays the cutscene. |
| A cutscene (`.thn`) file that is new in the mod, also the first change of a vanilla cutscene | New after a reload. The game makes the list of the mod files when it loads them. |
| Models, textures and `.sur` files | Old. Stop and Play. |
| Sounds, voices and voice banks (`.utf`) | New. After a reload, the game reads the sound files and the voice banks again. So a changed comm line plays its new audio. |
| Fonts, the key map, the cursors, effect shapes and character animations | Old. Stop and Play. |
| The interface code, its stylesheet and its resources | Old. Stop and Play. |

The editor writes only INI patches, cutscene (`.thn`) files, voice banks, WAV files, `strings.json` and the editor data file `audio/lines.json`. The game does not read `audio/lines.json`. So each save of the editor needs only a reload.

A reload keeps what a save keeps: the position, the cargo, the reputation, the story and the active mission triggers. Ships that a mission made come again from the triggers, so they can differ from the ships before the reload. A trade lane or a jump does not continue after a reload.

Equipment of the player that the new data does not have goes away without a message. When the new data makes a mounted good combinable, that good goes into the hold, because the engine cannot mount it.

## The play folder

Each profile has a play folder next to the profile file: `<profile folder>\<profile name>.play\`.

| File or folder | Content |
|---|---|
| `lancer.ini` | The game settings of the play. The game options write it, so the volumes and the graphics options stay between plays. The game always starts in a window with the debug view. |
| `saves\` | The saves of the player, `AutoSave.fl` of the reloads, and the files of the scripts. |
| `start\start.fl` | The start save of the last mission play (see "Play a mission"). |
| `start\layer\` | The test layer of the last mission play. It is a mod folder. For an approximate start, it holds the setup triggers. For a start "From the link", it holds the link with `test = true`. It is not a mod of the profile, and an export never holds it. |
| `start\game-layer\` | The test layer of the last Play mission in the game > From the link. It is a mod folder that holds the link with `test = true`. Play in the game merges it after the mods of the profile only for that install. |
| `captures\` | The images of the game that an agent asks for with the tool `play_capture`. The editor deletes each image after it reads it. |

The main menu of the game is not part of a play. When you quit to the menu, the menu lists the saves of `Documents\SavedGames\OpenLancer`, and New Game saves there. The key map is in that folder too.

## Play a mission

A mission play starts a mission at a point of its script: the mission start, a checkpoint or any trigger. The Mission tab sets the point. [MISSIONS.md](MISSIONS.md) tells how, in "Play from a trigger", and it also tells about the live view of the graph. This section tells what Play does.

Play saves the edits of the active mod first, as F5 does. Then the editor makes the start plan from the saved script. It writes the start save `start\start.fl` and the test layer `start\layer\` into the play folder. The game loads the start save, and the mission starts at the point of the start. The other steps are the same as for Play from camera.

The start save also holds the ship and its loadout. They come from the ship package of the Ship field of the Play start page, else from the ship of the profile. The equipment goes on its hardpoints, and an item with an amount above 1 goes into the hold, as for the ship of the profile. Without a ship package, the start save has no ship, so the game gives the default ship. When the edit view does not have the ship package or its ship, the play does not start, and the Console gives the reason.

The player starts at the start place of the Play start page. The suggestion is where the player is at that point of the mission in the game. That is a base or a point in space. "How the editor suggests the start place" in [MISSIONS.md](MISSIONS.md) tells the rules.

For an approximate start, the setup triggers make only the world of the start system. The ships that travel with the player start next to the player. The setup starts the triggers that wait at the start after it makes the world. So their lines find the ships of the world. "How the setup builds the world" in [MISSIONS.md](MISSIONS.md) tells the rules.

A checkpoint start restores only the triggers of the checkpoint. This version does not restore the objective, the dock and lane rules and the reputations of a saved game. The Play start page shows this limit for a checkpoint start, and also for a start whose path starts at a checkpoint.

The Console then names the play, for example "OpenLancer plays M02 from Checkpoint t_restore." For an approximate start, a second line says that setup triggers rebuild the state of the path. When the start cannot start, the Console says why. An example is a path to the trigger that passes a trigger without a condition.

A start in space at a point of the plan gets the start check of Play from camera when the Scene shows its system. The start moves out of a planet or a station, and the Console warns about a death zone. When the Scene shows another system, Play checks the start point only for the damage zones of the game data. So the start also moves out of a death zone. The Console then warns that a planet or a station can hold the start point.

A script without a story slot plays as a new mission, as the mission list of a mod starts it (see "Mission lists" in [MOD_FORMAT.md](MOD_FORMAT.md)). F5, a checkpoint and Play from here work as for a story slot, with these changes:

- The start save names no story mission. Its section `[OLMissions]` names the new mission and its script, so the game starts the script at the load.
- The nickname of the mission is the nickname of its link in the mission list. A script without a link gets the nickname `<mod id>_<file name>`, with the file name without its extension, in lower case. A script outside a mod gets the file name alone. When a link has this nickname, a number goes at the end, for example `mymod_rescue_2`.
- A save of the game cannot keep a script path of more than 59 characters below DATA, or a path with a ',' or a ';'. For a script without a link, the start refuses such a path before the launch, with the reason. The mission list skips a link with such a path.
- The story stage is the stage of the first window of the link. A script without a link plays at stage 42, "After the story". The stage does not change at the accept, because a new mission does not move the story.
- The start save sets no worth target, so the story waits. No story mission starts during the play.
- At the mission start, the suggested start place is docked at the base of the link. A later start uses the place of the script. When no line of the script gives a place, it also uses the base of the link.
- At the mission start, the game sends the accept after the load, as the plugin does when it starts the mission. The Play log shows this accept as a "repair" line, because the start save has no accept. This is the expected start. A checkpoint start already has the accept. Another start has it when its path passes the accept.
- The Console and the banner above the graph name the new mission by its nickname, for example "OpenLancer plays ol_rescue from Mission start." The graph shows the live view of the new mission (see "The live view" in [MISSIONS.md](MISSIONS.md)).

Play > Play mission > From the link plays a script with a link as the game starts it. Play saves the edits of the active mod first, as F5 does. The play starts docked at the base of the link, at the stage of the first window of the link. No mission runs at the load. The test layer of the play gives the link `test = true` in the mission list of its mod. So the rules of the success, the windows of the link, `after` and the worth do not apply. The mod does not change. Then the start rule of the link starts the mission:

- For a link with the start "launch", launch from the base. The mission starts after the delay of the link.
- For a link with the start "jobboard", open the job board of the base. It shows the offer of the link. Accept the offer to start the mission.

The Console names this start "Link start", for example "OpenLancer plays ol_rescue from Link start." The item does not change the play start. For the script of a story slot and for a script without a link, the item is off. Its tooltip then gives the reason.

Play has no abort of a random mission of the job board yet. When the player does not finish such a mission, the next story mission and the new missions wait until the next load of a save. See [issue #111](https://github.com/spool1/openlancer/issues/111). [Known limits of new missions](MISSIONS.md#known-limits-of-new-missions) in MISSIONS.md lists the other limits.

To start the link in the retail game, use Play > Play mission in the game > From the link (see [New missions](#new-missions) in "Play in the game"). A play from a trigger in the retail game comes with a later version.

### Comm lines

OpenLancer Play ends a comm line of a mission as the retail games do:

- A line with audio ends when its audio ends.
- A line that is in its voice but has no audio plays nothing. It ends after about 3 s of game time.
- A line that is not in its voice plays nothing, and the game log gets a warning. OpenLancer Play ends the line at once. The retail games end such a line at once only when another comm line plays at that time. Else they never end it, and a trigger that waits for the line never starts. So the save gate stops such a line of the mod (see "Voices and comm lines" in [MOD_FORMAT.md](MOD_FORMAT.md)).

Some Send comm lines play with their own voice, as in the retail games. Such a line has a voice and a head of the body parts other than `NO_HEAD`. So a line from `Player` with a voice of the mod and a head plays the voice of the mod. A Send comm line without a voice or without a head plays with the voice of its speaker.

OpenLancer Play finds the voice of the player, of a mission ship and of a mission solar. For another speaker, for example an object of a system, it uses the voice `trent_voice`. Such a line ends when its audio ends, or at once without audio. A line of the player without its own voice plays with `trent_voice`. OpenLancer Play does not read the `[Pilot] voice` of `NewCharacter.ini`.

A save during Play reloads the voices and their banks. The next comm line then plays its new audio (see "What needs Stop and Play").

Known difference: the comm window of OpenLancer Play does not show the name text and the head of a line. This applies to Send comm line and to Send comm line with a face. It also ignores the delay of Send comm line. A line to the player from a mission ship shows the face of that ship. The retail games show the name and the head of the line.

### Base scenes

A base scene shows its characters in the room. OpenLancer Play places them with these rules of the retail games:

- A spot of `[Reserve]` counts only when the room has it.
- A character without its own spot takes the next free spot of `[Reserve]`. A `[Char]` spot that the room does not have counts as no spot.
- A character uses the NPC that its `npc` names. When `npc` does not name a known NPC, the character uses the NPC with the name of its `actor`.

A character stands at its spot until the cutscene of the scene starts. An autoplay scene starts its cutscene when the player enters the room. During the cutscene, the retail games and OpenLancer Play move each character with its `DEFORMABLE` entity, and the camera of the cutscene shows the view. So put the entity of each character at its spot, and put a camera of the cutscene in front of it. The agent tool `get_base` gives the place of each spot and a camera place in front of it. A new entity and a new camera stand at the origin of the room.

Known difference: OpenLancer Play does not show a character with no free spot, no known NPC or no `actor`. The game log gets a warning for each such character. It also gets a warning for a `[Char]` spot that the room does not have. The retail games show a character with no spot, and they need a known NPC for each character.

Known problem: F5 often shows another character of the room at the spot of a `[Char]`, or no character at all. The cause is not known yet. Check a base scene in the retail games before you publish it.

The save gate checks each base scene file of the mod: the room, the cutscenes, the characters, the spots and the reserve. Some problems give only a warning, for example a character without a free spot. The other problems stop the save (see "The save gate" in [MOD_FORMAT.md](MOD_FORMAT.md)).

### Space cutscenes

OpenLancer Play shows a space cutscene (`Act_CallThorn`) with these rules of the retail games:

- The game makes no ship, effect, character, light or sound of the script. It shows the objects of the mission in their place.
- The view uses the lens of the space camera of the game: `fovh` 35 and the planes 3 and 250,000. The lens of the CAMERA entity has no effect in space.
- The player ship takes no damage from the start of the line until `Act_RevertCam`.
- The launch triggers and the mission timers wait until the game has loaded the system. So the cutscene of a launch trigger plays for its full time, also after a slow load.
- During the script, the flight input, the maneuver keys and the maneuver buttons of the HUD do nothing.
- At the end of the script, the view and the controls come back to the player, also before `Act_RevertCam`.
- A line without an anchor, or with the anchor `Player`, plays on the player ship.
- When the anchor is not in space when the trigger runs, the game plays no cutscene. OpenLancer Play writes a warning that names the anchor into the game log.

Known difference: an `Act_Invulnerable` of the mission on the player ship stays after `Act_RevertCam` in OpenLancer Play. The retail games end it with `Act_RevertCam`. "Make a new cutscene" in [CUTSCENES.md](CUTSCENES.md) tells how to make a space cutscene.

### A save during a mission play

During a mission play, a save whose validation passes starts the mission again at the start of the play. The game does not reload at the place of the player. So you can change a mission and test it again from the same point.

1. Press Ctrl+S.

The editor validates the save, as after each save. Then it makes the start plan again from the new script, and it reads the Ship field again. The game loads the data of the save and starts the mission again. The process stays, so this takes about the time of a reload.

When the start place can be a point in space, the start check of the restart reads the Scene. So the restart first waits until the Scene shows each edit, also while another tab shows. A new model of an edit can wait for the load of the game data. Then the Console tells why the restart waits. A base that you pick on the Play start page does not wait for the Scene.

The Console says, for example, "Save 4 changed the files of the mission play. The game starts M02 again from Checkpoint t_restore." The start of the play changes only when the game started the mission again.

When the editor cannot make the start again, for example because a new edit breaks the path of an approximate start, the editor sends nothing. The running game keeps its save and its mission. The Console says "The game cannot start M02 again." with the reason.

When the game cannot start the mission again, it goes on with its old data from its autosave. In space, the autosave keeps only the last checkpoint of the mission. So the mission goes back to its last checkpoint, or to the mission start when no checkpoint ran. The Console tells it.

F5 during a mission play starts the game again at the play start of the open mission. When that start cannot start, the save of F5 still starts the running play again. A play from the camera or at a base still closes the game first.

Play > Play mission > Restart the mission starts the game again at the start of the running play. It does not save, so the game uses the saved files.

Play > Reload game during a mission play loads the mod files and the test layer again. The game then continues at the place of the player, as after each reload.

When you rename the trigger of the start, the start of the running play follows the rename, also its Undo and its Redo. When the trigger of the start is not in the script any more, the game plays the mission start, and the Console tells it. Only F5, the Play button of a node and "Play from here" then make the play start the mission start again.

### Agent Play

An agent of the agent server can start Play with the tool `play`, at a point in space or at a base. The tool `mission_play` starts a mission play from a start of a mission script, and it never changes your play start. The tool `play_stop` stops each kind of play, as Shift+F5 does. The tool `play_capture` gives an image of the running game. [MCP.md](MCP.md) tells about the tools. A request of an agent never saves on its own:

| Case | What the editor does |
|---|---|
| The active mod has no unsaved edits | Play starts at once. |
| The active mod has unsaved edits | The dialog "An agent wants to start Play. Mod '{id}' has unsaved edits. Save them and continue?" opens. "Save and continue" saves and plays. "Cancel" gives the agent the error "The user did not save. Play did not start." Cancel is the default button, so Enter does not save. |
| The setting "Auto-save and continue when an MCP agent starts Play" is on | Play saves and starts without the dialog. The setting is in Agent > Agent settings. It is off by default. |
| The active mod gets unsaved edits after the request, before the save of Play | Play does not save and does not start. The agent gets an error, and a new request opens the dialog. |
| Another play runs, for example a play from the camera | Play does not start. The agent must stop the other play first with `play_stop`. The editor checks it again after "Save and continue". |
| A mission play runs | A mission play of an agent starts the game again at the start of the request. `play` does not start, and the agent must stop the mission play first. |
| The start cannot start | Play does not start. The agent gets the reason of the start plan of a mission play, or of the checks of the Play menu. |
| The start is a new base that the game data gets only after the save | Play does not start. The agent gets the reason with the detail `SaveFirst`. It asks you to save, waits for the reload of the game data and asks for Play again. |
| The call of the agent ends before you answer, for example at its time limit | The dialog closes as Cancel does. A click after the end of the call does not start Play. |
| The dialog of another agent request is open | Play does not start. The agent gets an error and waits for the result of the other request. |
| You clicked "Save and continue" for another agent request, and Play did not end that request yet | Play does not start. The agent gets an error and waits for the result of the other request. |

An agent request plays the start of the request. It does not change the play start of the mission. Your own F5 and Ctrl+F5 always save first, as before.

## When the game stops by itself

The Console tells why the game stopped:

| Exit code | Meaning |
|---|---|
| 0 | The game ended normally, for example with Exit in the game. The Console says "The game closed." |
| 1 | An error ended the game. |
| 2 | The editor gave wrong arguments. Report this as a bug. |
| 3 | The data cannot start the play: merge errors, a save that is not complete, or an unknown mod, system, base or ship package. |
| 4 | The save or the server stop of a reload did not end in 10 s. |
| 5 | The game did not start, for example because the game window did not open. |
| other | A crash. |

For an exit code other than 0 or 3, the Console gives the cause and the path of the game log, `%LOCALAPPDATA%\OpenLancer\logs\OpenLancer.Play.log.txt`. A crash writes the whole exception to that log. **Help > Open log folder** opens the folder of the log.

When the validation finds errors and the game closes during its load, the Console names the validation errors as the cause.

Each start of the game moves the log of the last run to the previous log, `OpenLancer.Play.log.previous.txt` in the same folder. So the next Play keeps the log of a crash. The Play after that replaces the previous log, so copy the log of a crash before that Play. When a log reaches its size limit of 32 MiB, its older lines go to `OpenLancer.Play.log.old.txt`. That file moves with the log, to `OpenLancer.Play.log.previous.old.txt`.

The editor keeps the log of its last session in the same way, in `OpenLancer.Editor.log.previous.txt`. As for the game, the second start of the editor after a crash replaces the log of the crash.

When the game crashes while the editor validates a save, the Console waits for the result of the validation before it reports the crash. Then the report can name the validation errors as the cause. When you stop Play first, the Console reports the crash at once. When you start Play again first, the Console reports the crash when the new game starts. Then the line names the previous log, because the new game moved the log of the crash there. When the new Play does not start, the line names the game log.

A program that keeps the game log open, for example a log viewer, stops the move to the previous log. Then the log of the crash stays in `OpenLancer.Play.log.txt`, and the new game writes its log to a file with a number, for example `OpenLancer.Play.log.0.txt`. The Console line still names the previous log, but that file has the log of an older run. Close the log viewer before you start Play again.

The warnings and errors of the game log also go to the Console with the source "Play". The Console adds a line only when it does not show the same line yet. The Console hides the lines that the base game without mods also gives, as it does for the lines of the editor. Turn on the base-game toggle of the Console to show them. When the game server is slow, the Console shows one info entry for the Play run. The Play log has each slow update.

A line of the game about a setup trigger of the test layer of a mission play has the origin OpenLancer. Its text ends with "(play start)", because the mod does not have the setup triggers.

The Console counts the lines of each load of the game: the start, each reload, and each start of a mission or a system. A line that a load gives more often than the base game shows. This is also true when the line has the same text as a base-game line, for example a line of a binary file, which has no line number.

## Play in the game

Play in the game plays the profile in your own copy of the retail game. The game can be Freelancer: HD Edition 0.7.1, Freelancer 1.1 or a source build (see [GAME_LINK.md](GAME_LINK.md)). For Freelancer 1.0, patch the game to 1.1 first. The 1.0 program does not start on Windows 10 and 11. The tooltip of the item of a 1.0 game and the Console tell this too.

The editor installs the mods into a play copy of the game, and starts the game program of the play copy. Your game folder does not change.

1. Link the game folder in File > Game link. The folder must contain the game program.
2. Click Play > Play in HD Edition 0.7.1, or the item of another game. Or press Ctrl+F5.

Play in the game then does these steps:

1. It checks each mod of the profile. A tier-2 mod, or a mod whose `mod.json` does not name the target of the game, stops Play.
2. It saves the active mod and waits for the validation of the save. Validation errors stop Play. When the validation cannot run, Play goes on with a warning.
3. It merges all mods of the profile on the files of the game, with the rules of the retail game. When the mods change the routes between the systems, the merge also makes the three route tables of the game. The format checks of the export and the content checks of the retail game run on the result. See "Export", "Route tables" and "Content checks of the retail game" in [MOD_FORMAT.md](MOD_FORMAT.md). Errors stop Play, and the Console lists them.
4. It makes the play copy of the game when it does not exist. The first make takes some seconds. Then it installs the merged files and the route tables into the play copy. An install writes only the files that changed.
5. It starts the game program of the play copy, with the program folder of the play copy as its working folder.

The Console then says, for example, "Play in HD Edition 0.7.1: OpenLancer installed 12 files. The game starts." Start a new game or load a save in the main menu of the game.

Play in the game differs from Play in OpenLancer:

- It installs all mods of the profile, also the mods after the active mod.
- The retail game reads its files only at its start. A save while the game runs gives the note "The game does not load changes while it runs. Stop the game and play again."
- The game starts at its main menu. It has no start at the camera and no admin commands.

### New missions

When the mods or your game folder have a mission list, Play in the game also installs the mission plugin of the retail games, `olmissions.dll`. A list of the game folder counts, because the game plays each list of the play copy. The merge adds its line to `[Initial SP DLLs]` of `EXE\freelancer.ini` in the play copy. The plugin starts the new missions of the lists in the game. See "Mission lists" in [MOD_FORMAT.md](MOD_FORMAT.md#mission-lists). "Missions outside the story slots" in [MISSIONS.md](MISSIONS.md#missions-outside-the-story-slots) tells how to link, play and ship a new mission, and its known limits.

- The plugin is a real file at `DLLS\BIN\olmissions.dll` of the play copy. Your game folder does not change.
- A source build of the game loads the DLLs of `[Initial SP DLLs]` from `bin` (`path = .`). So its play copy gets the plugin at `bin\olmissions.dll`, and the line goes into `bin\freelancer.ini`. In both layouts, the plugin finds `DATA` next to the folder of the game program.
- The editor takes the plugin from the folder `tools\olmissions` next to the editor, as the release has it. Without that file, Play stops with the reason. The game stops at the main menu when its line names a plugin file that is not there. When you build OpenLancer from its source code, build the plugin with its script (see [CONTRIBUTING.md](../CONTRIBUTING.md)).
- The Console names the log of the plugin in the play copy, `DLLS\BIN\olmissions.log` (`bin\olmissions.log` in a source build). The plugin writes the reason for each skipped link there. At a game start, the plugin moves a log of 1 MiB or more to `olmissions.log.old` in the same folder. The play copy never copies the plugin logs of your game, and an install keeps the logs of the play copy.
- An install without a mission list removes the plugin and its line from the play copy.
- The new missions in the retail games are a preview. OpenLancer did not confirm them in a play test of the retail games yet. The Console tells this after each install with the plugin.

To test one new mission in the game, open its script in the Mission tab. Then click Play > Play mission in the game > From the link in HD Edition 0.7.1, or the item of another game. Play in the game then does its steps, with these differences:

1. It reads the link of the script after the save. A script of a story slot, a script without a link and a link that names another script stop Play with the reason. The tooltip of the item gives the reason too.
2. The merge gives the link `test = true`, only in the mission list of the play copy. So the rules of the success, the windows of the link, `after` and the worth do not apply. The mod folder does not change.
3. The Console names the link, its start rule and its base, for example "The mission list of the play copy has test = true for link mymod_rescue. Its start rule: At a launch from li01_01_base, after 3 s."

Then do these steps in the game:

1. Load a saved game in a story window, when no mission runs. Any story window is correct. [Mission lists](MOD_FORMAT.md#mission-lists) in MOD_FORMAT.md tells the windows.
2. For a link with the start "launch", launch from the base of the link. The mission starts after the delay of the link.
3. For a link with the start "jobboard", open the job board of the base of the link. Accept the offer of the link to start the mission.

The next Play in the game, for example Ctrl+F5, installs the list without `test = true`. This is also true when the profile did not change. A play from a trigger in the retail game comes with a later version.

### Saves

| Game | Where the saves go |
|---|---|
| HD Edition | Into the folder `SAVE` of the play copy. The play copy sets `save_in_directory = true` in its own copy of `EXE\flplusplus.ini`. |
| Freelancer 1.0 or 1.1, and a source build | Into `Documents\My Games\Freelancer`, the folder of your normal saves. The Console tells it once. Load such a save only with the mod. |

### Stop the game

Press Shift+F5, or click the Stop button. The editor closes the main window of the game, as its close button does. When the game does not close in 5 s, Stop becomes Force stop. Force stop ends the game process at once. When you close the editor, the game ends too.

After the game closes, the editor checks the links of the play copy through handles. When a linked file changed, the Console tells which file of your game changed (see "Play copies" in [GAME_LINK.md](GAME_LINK.md)).

### Export and play

Mod > Export mod has the button Export and play. It exports the mod first. Then it installs the export of the first checked retail target into the play copy of its base, and starts the game. The play copy then holds this mod alone, with the text DLL of the export. The status bar shows "Playing the export of ol-sample in HD Edition 0.7.1 (play copy)", for example. The next Play in the game installs the mods of the profile again.

### Play one mod alone

In the Mods window, pick **Play > Play this mod alone in HD Edition 0.7.1**, or the item of another game. The editor merges this mod alone for the game, as the export does, and installs the result into the play copy. It writes no package. For the active mod with unsaved edits, the editor asks to save first, because the play uses the saved files. The status bar shows "Playing Starrunner alone in HD Edition 0.7.1 (play copy)", for example.

### Test plays

A game of a play copy that runs 60 s or more records a test play. The publish history of each mod that the play installed gets the record, with the content of the mod at the start of the install. The play counts only when the game ends without Force stop and without a crash code. The test server records nothing, but a game that joins it records a play. The publish checklist of the Mods window counts a test play of the current content. When you test the mod outside OpenLancer, click **Mark as tested** in the checklist.

### The status of the game of the play copy

| Text | Meaning |
|---|---|
| Play in HD Edition 0.7.1: validating save 2... | Play waits for the validation of the save. |
| Play in HD Edition 0.7.1: installing the mods... | Play merges the mods, and makes or updates the play copy. |
| Playing in HD Edition 0.7.1 (play copy) | The game of the play copy runs. |
| Playing Starrunner alone in HD Edition 0.7.1 (play copy) | The game of the play copy runs with one mod of the Mods window. |
| Stopping the game of the play copy | The editor closed the main window of the game, and the game did not end yet. |

## The test server

The test server is FLServer of a play copy, with the mods of the profile. Use it to test a mod in multiplayer on your own computer.

1. Click Play > Host test server, then the game.
2. Play in the game does its steps 1 to 4. Then FLServer of the play copy starts with `/c` in the program folder of the play copy. With `/c`, FLServer uses its saved settings.
3. At the first start, FLServer shows its dialog. Type a server name and click OK.
4. Click Play > Join test server. The game of the same play copy starts.
5. In the game, open Multiplayer, and join the server.

The status bar shows "Test server: HD Edition 0.7.1", for example. While the test server runs, Play in the game does not start, because an install would change the files of the server.

FLServer keeps `FLServer.cfg` and the multiplayer characters in `Documents\My Games\Freelancer`. The characters go to `Accts\MultiPlayer`, the folder of your normal server. Delete the test characters after the test, because a normal server cannot load a character with items of the mod.

Notes:

- HD Edition loads FLHook and FLSharp in the server. FLHook writes its files into `EXE` of the play copy.
- Windows can ask for the DirectPlay feature or for a firewall rule at the first start. You answer it. OpenLancer does not change Windows settings.
- The FLServer of a source build needs the Visual C++ runtime with MFC on the computer.

### Stop the test server

Click Play > Stop test server. The editor closes the main window of FLServer. FLServer saves its characters and stops its server thread, which can take up to 60 s. The status bar shows "Stopping the test server". The item is then Force stop test server, which ends FLServer at once. After 60 s, the editor ends FLServer itself.

When you close the editor while the test server runs, the editor asks: "The test server runs. Stop it and close OpenLancer?" Stop and close stops FLServer as above, and closes the editor when FLServer ended.
