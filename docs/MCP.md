# The agent server (MCP)

OpenLancer has an agent server. An agent program, for example Claude Code, connects to it and reads the data of a profile. The server uses the Model Context Protocol (MCP), so each agent program with MCP support can use it.

The agent reads the data as the editor shows it. It reads the systems and their items, the data lists, the assets, the missions and the cutscenes. It also reads the raw INI text and the problems of the checks. In the editor, the agent can also open views and select items. It gets images of a system, a cutscene, a panel and the running game.

The agent can also edit the items of the active mod. It sets fields and texts, renames, deletes and copies items, and undoes its own edits. It creates objects, zones and lights, places assets and prop groups, moves items and makes items from templates. It makes new star systems, connects systems with jump gates and jump holes, and makes trade lanes (see "Make a new system with an agent"). It also changes the mission scripts with the commands of the mission studio, and the cutscenes with the commands of the Cutscene tab. See "The edit tools", "The Scene and data tools", "The universe tools", "The mission tools" and "The cutscene tools".

Each agent edit goes through the same commands, checks and Undo history as an edit of the user. An edit changes the edit view of the editor. The edit stays unsaved until you or the agent save the mod (see "Save"). In the editor, the agent can also start and stop Play, also a play of a mission from a trigger (see "Play"). The editor marks each agent edit, and you can pause the agent edits (see "What you see in the editor").

## The two hosts

Two programs can host the server. They give the same tools, with the same names and results.

| Host | How it starts | Transport | Tools |
|---|---|---|---|
| The editor | **Agent > Start agent server** in the editor | HTTP on `http://127.0.0.1:<port>/mcp` | All tools |
| oltool | The agent program starts `oltool mcp serve` | Standard input and output (stdio). It opens no port. | All tools. The tools of the editor give `not_available`. `--read-only` and `--no-save` leave out tools. See "The oltool host". |

Use the editor host when you work in the editor. The agent then sees your unsaved edits, and the view tools show its work to you. Use the oltool host for a script or for an agent that works without the editor. An editor-only tool gives the error `not_available` in the oltool host.

## Connect an agent to the editor

1. Open a profile in the editor.
2. Pick **Agent > Start agent server**.
3. At the first start, read the notice. It tells what the agent reads. Click **Start server**.
4. Pick **Agent > Connect an agent...**.
5. Click **Copy**.
6. Paste the text into the file `.mcp.json` in the folder of your agent project.
7. Start the agent program in that folder.

The status bar shows the state of the server, for example "Agent server: on, port 47815". While an agent calls, it shows the name of the agent program and the number of its edits since the last save. An example is "Agent: claude-code, 3 edits". While you pause the agent edits, it shows "Agent paused". Click the status bar segment to open the Agent menu.

### The .mcp.json entry

**Connect an agent...** gives this text with the real port and the real folder of OpenLancer:

```json
{
  "mcpServers": {
    "openlancer": {
      "type": "http",
      "url": "http://127.0.0.1:47815/mcp",
      "headersHelper": "\"<OpenLancer folder>\\oltool.exe\" mcp token"
    }
  }
}
```

The text does not hold the token. When the agent program connects, it runs the helper `oltool mcp token`. The helper gives the token of the running server.

### The token

Each start of the server makes a new random token of 256 bits. Each request needs the header `Authorization: Bearer <token>`. A request without the right token gets the status 401.

The editor writes the port, the token and its process into a file in `%LOCALAPPDATA%\OpenLancer\agent`. That folder is in your user profile, so other users of the computer cannot read it. The editor deletes the file when the server stops.

`oltool mcp token` prints the header as JSON, for the `headersHelper` of Claude Code. Claude Code gives the address of the server in the variable `CLAUDE_CODE_MCP_SERVER_URL`. The helper gives the token only when all of these conditions are true:

- An editor with a running server has written the file, and that editor still runs.
- With an address, the address uses `127.0.0.1` and the port of that server.
- Without an address, only one editor runs a server.

Else the helper prints no token and exits with the code 2. It writes the reason to the standard error, for example "2 editors run an agent server". Read this reason when the agent program does not connect. Use the address with `127.0.0.1`, not `localhost`. The helper gives no token for `localhost`, because another program can listen on the IPv6 address of `localhost`.

### The Agent menu

| Item | What it does |
|---|---|
| Start agent server | Starts the server on the port of the settings. At the first start, a notice tells what the agent reads. |
| Stop agent server | Stops the server at once. |
| Pause agent edits | Stops all agent edits until you pick **Resume agent edits**. The agent can still read the data and stop each game of Play. |
| Follow agent | Opens and frames the item of each agent edit. It is on by default. It stops when you move the camera of the Scene or the graph of the Mission tab, or select an item. |
| Connect an agent... | Shows the text for `.mcp.json` and a Copy button. |
| Show agent messages | Shows the messages of the server in the Console. |
| Start the agent server with the editor | Starts the server when the editor starts. The server is off by default. |
| Agent settings | The port, the tool groups and the limits. |

When another program uses the port, the server does not start. The status bar then shows "Agent server: port 47815 is in use". Close the other program, or pick another port in **Agent > Agent settings**. Then change the port in `.mcp.json` too. The server never moves to another port by itself.

### The agent settings

**Agent > Agent settings** has the port, the audio import folder and the tool groups. Its section **Advanced** has the limits of one agent call.

| Setting | Default | What it does |
|---|---|---|
| Agent server port | 47815 | The port of the server on this computer. Stop the server to change it. |
| Auto-save and continue when an MCP agent starts Play | Off | When an agent starts Play and the active mod has unsaved edits, the editor saves them and plays. Off: the editor asks you first. See "Agent Play" in [PLAY.md](PLAY.md). The setting applies to the tools `play` and `mission_play`. |
| Audio import folder | `import\audio` next to the profile file | The folder that the agent tools read the audio files from. **Select folder...** sets another folder. **Use the default folder** sets the default folder again. A relative folder is relative to the folder of the profile file. A change applies at the next call. See "Audio files". |
| Agent tool groups | All groups | The agent can use the tools of the selected groups: Scene, Missions, Cutscenes and Play. The `scene_` tools, the `prop_group_` tools and `render_scene` are in the group Scene. So are the base tools `list_bases`, `get_base` and `base_create`. The `cutscene_` tools, `list_cutscenes`, `get_cutscene`, `get_space_context`, `render_cutscene` and `sound_create` are in the group Cutscenes. `play`, `play_stop`, `mission_play` and `play_capture` are in the group Play. The other `mission_` tools and the read tools of the missions are in the group Missions. So are `list_audio_files`, `list_voices`, `get_voice`, `voice_create`, `voice_add_line`, `voice_set_line` and `base_scene_create`. `mission_play` plays a mission script, so it also refuses when you clear the group Missions. These read tools are always available: `studio_status`, `get_item`, `find_references`, `list_values`, `get_raw_ini`, `check` and `get_console`. The edit tools of "The edit tools" are always available too, and so are `save`, `export_mod`, `publish_checklist`, `create_loadout`, `create_from_template`, `open_view`, `select_items` and `capture_panel`. A tool of a cleared group tells the agent that you cleared the group. An edit tool also refuses an item of a cleared group. For example, it refuses an object of a system when you clear the group Scene. It refuses a cutscene event when you clear the group Cutscenes. The sections of `mBases.ini` and `news.ini` are in the group Scene, because they hold the bar data and the news of the bases. So an edit tool changes them also when you clear the group Missions. |
| Rows of a page without a limit | 50 | The rows of a list result when the agent gives no limit. |
| Largest page limit | 200 | The largest limit that the agent can ask for in one list result. |
| Size of a result (KB) | 256 | The most text of one result. A larger result asks the agent for pages. An edit with a larger result changes nothing. |
| Calls each second | 10 | The most calls that the server takes in one second. A read of the catalog of the prefabs counts as a call. |
| Wait for the editor (s) | 30 | How long a call waits while you edit a field, rename an item or drag an item, and while a dialog is open. A call also waits while the editor loads the game data. A longer wait gives the error `busy`. A read of the catalog of the prefabs has the same wait. |
| Time of a check or an image (s) | 60 | How long a check of a retail target or an image can take. An image of the game (`play_capture`) can take 60 s more for its `delay`. |
| Size of a request (MB) | 4 | The largest request. The change applies at the next start of the server. |
| Largest side of an image (pixels) | 2048 | The most pixels on each side of an image. A larger panel capture or image of the game becomes smaller. A `render_scene`, `render_cutscene` or `play_capture` call with a larger `width` or `height` gives the error `limit`. |
| Items of one edit | 200 | The most items that one call of `delete_items`, `duplicate_items` or `prop_group_save` names. Also the most moves of one `scene_transform` call, the most events of one `cutscene_move_events` call and the most rows of `expect_events`. Also the most rows of `goods` and the most goods of `remove` of one `base_set_market` call. Also the most rows of `add` and the most characters of `remove` of one `base_set_characters` call. Also the most rows of `add` and the most rooms of `remove` of one `base_set_rooms` call. |
| Sections of one edit | 2000 | The most sections that one edit call changes, adds or removes. Also the most keys of `fields` of cutscene items that one call sets, in all steps of `edit_batch`. A larger edit changes nothing and gives the error `limit`. |
| Steps of one batch | 100 | The most steps of one `edit_batch` call, and the most commands of one `mission_edit` call. |
| Legs of one route | 50 | The most legs of one `scene_place_patrol_route` call. Each leg is one zone. A retail route has at most 12 legs. |
| Time of an export (min) | 10 | How long one `export_mod` call can take. A longer export gives the error `limit`. A write of the packages that started goes on to its end. |
| Audio of one call (s) | 600 | The most seconds of new audio that one call imports, also in all steps of `edit_batch`. The editor keeps the new audio in memory until you save. A larger call gives the error `limit` with `AudioSeconds` and changes nothing. |
| Length of one audio file (s) | 60 | The most seconds of one audio file that the agent imports as a comm line or a sound, after the trim of the silence. A longer file gives the error `limit` with `AudioTooLong`. |

## Make a new system with an agent

This example makes a new star system next to Li02 with an agent. The system gets a jump hole pair to Li02, a trade lane from the jump hole toward the sun, and NPC traffic. Each request is a message that you type in the agent program. The names in the requests, for example Av01, are examples.

The prompt `new_system` gives the agent similar steps, with a jump gate pair and a patrol (see "Resources and prompts").

1. Open the profile in the editor.
2. If your mod is not the active mod, make it active with **Make active mod** in **Mod > Mods...**.
3. Start the agent server, and connect the agent program to the editor (see "Connect an agent to the editor").
4. Ask the agent: "Make the system Av01 like Li02, next to Li02 on the nav map." The agent calls `get_universe` to find a free place, then `system_create`.
5. Ask the agent: "Connect Av01 and Li02 with a jump hole pair." The agent calls `connection_create` with the kind `jump_hole`.
6. Ask the agent: "Make a trade lane from the new jump hole toward the sun." The agent calls `trade_lane_create` with `start_near` and `end_near`. The last ring stays outside the death zone of the sun.
7. Ask the agent: "Give the new lane zone and traffic zone the encounters and factions of the Li02 zones." The agent reads the lane zones and the traffic zones of Li02, then calls `scene_set_encounters`.
8. Ask the agent: "Check the mod and the lane, and tell me the problems." The agent calls `check` and `get_trade_lane`. An error stops the save. A warning does not stop it.
9. Click **File > Save**, or ask the agent to save.
10. Wait until the editor loads the game data again. The agent waits until `studio_status` gives `data_load: ready`.
11. Double-click Av01 in the Universe panel. The Scene opens the system. A double-click on the row of Av01 in the Systems table of the Database also opens it.
12. Select a ring of the lane in the Scene. The Inspector shows the Trade lane ring section and the completeness panel of the lane.
13. Press Ctrl+F5 to play the mod in your game.
14. In the game, fly to the new jump hole in Li02.
15. Dock with the jump hole. The expected result: the ship jumps to Av01.
16. Dock with the first ring of the lane. The expected result: the HUD shows the two end names of the lane, and the ride goes to the last ring.

OpenLancer Play (F5) showed these results in a test. Nobody checked them in the retail games yet.

Before the save, the Database, the Universe panel and the Inspector show the new system. The Scene shows a card that asks for the save (see "What you see in the editor"). The agent can make the system, the pair and the lane in one `edit_batch`, so one undo takes them back.

The known limits of this version:

- The Scene and `render_scene` open a new system only after the save and the reload of the game data.
- The FLMM package refuses a mod with a new system file, because the file holds the text of the mod. The drop-in zip holds the new system. Give `export_mod` the argument `"formats": ["drop_in"]` to make only the zip.
- OpenLancer Play (F5) does not lock gates. A gate that a new game of the retail game locks is open in OpenLancer Play.
- A new system has no `msg_id_prefix`. NPC speech that names the system is silent.
- The editor renames and deletes only a system that the active mod adds. A delete of a system also deletes its bases. A base of the game or of a lower mod in the system stops the delete.
- A system holds at most 10 jump gates, jump holes and airlock gates. In vanilla 1.1, Li01 has 9 of them and Li02 has 5. So Li01 takes only one more.
- An encounter spawns NPCs only when its faction has ships for the ship classes of the encounter. The check does not test this. So use the encounter and the faction of a retail zone of the same kind.
- The Universe panel is read-only. The editor has no hand tools that make a system, a jump connection or a lane. The agent tools make them. The Inspector has the "Lock at start" choice of a jump connection and the ring buttons of a lane.

## Make a new base with an agent

This example makes a new station in New York with an agent. The station copies the rooms, the bar characters, the dealers, the news and the market of the Rochester base, a station of New York. Each request is a message that you type in the agent program. The names in the requests, for example ol_harbor_base, are examples.

The prompt `build_outpost` gives the agent similar steps, with a market of three commodities and one ship package (see "Resources and prompts"). When the template has an equipment dealer, the market also gets one equipment good.

1. Open the profile in the editor.
2. If your mod is not the active mod, make it active with **Make active mod** in **Mod > Mods...**.
3. Start the agent server, and connect the agent program to the editor (see "Connect an agent to the editor").
4. Ask the agent: "Which bases can be a template for a station?" The agent reads `openlancer://catalog/base-templates`, or calls `list_bases` with `kind: station`.
5. Ask the agent: "Make the base ol_harbor_base in Li01 like Li01_13_Base. Name it Harbor Rock, and put a new station near Rochester." The agent calls `get_system` to find a free place, then `base_create` with `dock_object`.
6. Ask the agent: "Sell water and food at the new base. Use two times the price of Rochester." The agent calls `base_set_market` with `copy_from` and `price_scale`, or with one row for each good.
7. Ask the agent: "The base belongs to the Junkers. Put two Junker characters in the bar." The agent calls `base_set_characters` with `local_faction` and two rows of the crowd.
8. Ask the agent: "Check the new base, and tell me the problems." The agent calls `get_base` and `check`. An error stops the save. A warning does not stop it.
9. Click **File > Save**, or ask the agent to save.
10. Wait until the editor loads the game data again. The agent waits until `studio_status` gives `data_load: ready`.
11. Pick **Play > Play at base**, then the new base in the list of Li01. The expected result: the player is on the deck of the new station, with the bar and the dealers of the template.
12. Launch, and fly back to the station with the autopilot. The expected result: the ship docks with the new station.

OpenLancer Play (F5) showed these results in a test. Nobody checked them in the retail games yet.

`base_create` makes these parts in one Undo step:

- The `[Base]` in `universe.ini`, directly before the first `[system]`, with the run-by line and the terrain lines of the template.
- A base file in the folder of the mod, with the start room and one room for each kept room of the template. Each room uses the room file of the template. A kept room with a door to a room that the base does not keep gets a copy of its room file without that door.
- The `[MBase]` at the end of `mBases.ini`, with copies of the bartender, the dealers and the bar crowd. Each copied bartender and dealer gets its own name text. The text has three lines: the faction, the title at the new base and the name of the person.
- A copy of each news item of the template, with the new base.
- A copy of the market lines of the template from each market file, also `market_misc.ini`.
- The station, or a planet with a docking ring, with the lines of the dock object of the template.
- One name text for the base and its dock object. The games link a base to its object only when the two have the same name id. To change the name later, call `set_text` on `base:<nickname>` with the field `name` (see "The base tools").

Before the save, the Scene and the Hierarchy show the new station, and the Inspector shows its lines. The Bases group of the Hierarchy, the base page of the Inspector and the Bases table of the Database show the new base too. "Bases in the editor" in [MOD_FORMAT.md](MOD_FORMAT.md) tells more. Play at base gives the base only after the save and the reload of the game data. The agent can make a system and a base in it in one `edit_batch`, so one undo takes them back.

The known limits of this version:

- The FLMM package puts a new base before the first `[system]`. It writes each line end of a text as `\n`. So it holds the three-line name of each copied bartender and dealer, and the infocard of a new station or planet. It refuses a text with a `)` (see "The export"). The drop-in zip holds each text. Give `export_mod` the argument `"formats": ["drop_in"]` to make only the zip.
- `base_set_rooms` adds a room only from a base of the same kind, and only with a door from the start room. It makes other doors only to keep a way from the start room to each room and back. `set_fields` and `set_text` change single lines of the sections of a base. The one exception is a new name of a base, which also goes to its dock objects. `rename_item` and `delete_items` take the whole base.
- The editor has no hand tools that make a base. The agent tools make it.

## The tools

`oltool mcp tools` prints the name, the title and the description of each tool. `oltool mcp tools --json` prints the tool list of the protocol with the schemas.

### The read tools

These tools work in both hosts. They change nothing.

| Tool | What it gives |
|---|---|
| `studio_status` | The profile, the active mod, the revision, the tool groups, the limits, the state of the game data (`data_load`) and the audio import folder (`import_folder`). The agent calls it first. See "Save" and "Audio files". |
| `list_systems`, `get_system` | The star systems, and one system with its counts, bases, connections and problems. `get_system` also gives the place on the nav map, the zoom of the system map and the jump objects of the system. |
| `get_universe`, `get_route`, `get_trade_lane` | The systems with their jump connections, the shortest routes from one system, and one trade lane with its rings. See "The universe tools". |
| `list_bases`, `get_base` | The bases, and one base with its rooms, its characters, its market lines, its dock objects, its completeness and its problems. See "The base tools". |
| `list_items`, `get_item` | The items of a system, and one item with its fields, their origins and their problems. A cutscene entity or event gives its fields by their THN paths. A nebula or an asteroid field gives its zone, its file and the parts of the file (see "The nebula and field tools"). An object row of `list_items` and a connection row of `get_system` give the `solar_radius` of the archetype. |
| `find_references` | Each line and each file that names an item, also in the mission scripts. A `thn:` reference gives the lines that name a cutscene script. |
| `list_values` | The values that a field can take, from one data list. With `base`, the rooms or the characters of one base. With `file`, the texture shapes of one nebula or asteroid field file. |
| `search_assets`, `list_prop_groups` | The assets of the Assets panel, and the prop groups of the mods. |
| `list_missions`, `get_mission`, `get_trigger`, `describe_mission_name` | The mission scripts, one script, one trigger, and the plain name of a condition or an action. |
| `mission_dry_run` | A dry run of one mission script, without a game world. The trigger rules of the game run step by step on the inputs that the agent gives. The result gives each step and the state after the last step. The section "The dry run" of `docs/MISSIONS.md` gives the rules. |
| `mission_start_plan` | The plan of a play of one mission script from a start, as the Play start page shows it. A plan that cannot start gives the status `refused` and the reason. See "The start plan". |
| `list_cutscenes`, `get_cutscene` | The cutscene scripts, and one script with its entities, its events and their fields, in pages. A script also tells where the game plays it. |
| `get_space_context` | The mission context of a space cutscene. It gives the mission lines, the anchor, the mission objects with their voices, the nav points and the objects near the anchor. See "The context of a space cutscene". |
| `list_audio_files` | The files of the audio import folder, with the length, the channels, the sample rate and the format of each audio file. See "Audio files". |
| `list_voices`, `get_voice` | The voices with the state of each bank. One voice with its comm lines, the audio of each line and the lines that use the voice. See "Voices". |
| `get_raw_ini` | The INI text of a section or a file, with the problems of each line. |
| `check` | The problems of the checks of the editor, in pages. |

`list_values` gives the texture shapes of one nebula or asteroid field file with the argument `file`. An example is the list `texture_shape` with the file `DATA\SOLAR\NEBULA\Bw05_Crow_nebula.ini`. The shapes come from the shape files that the `[TexturePanels] file` lines of the file name. The detail of each row is the texture of the shape. The list `texture_shape` without `file` gives `invalid_argument`, and each other list refuses `file`. A file that the edit view does not have gives `not_found`.

`get_item` and `set_fields` take the sections of a nebula or field file that a `[Nebula]` or an `[Asteroids]` section names, with a `sec:` reference. The lines of a hole of `[Exclusion Zones]` belong together, so `set_fields` refuses them. A file that no section names stays read-only. The Scene and `render_scene` show such an edit at once, before the save. An edit of a shared file changes each nebula and field that uses the file.

Two or more nebulae or asteroid fields can use one file, as Unity renderers share a material. A change of such a file changes each of them.

So `set_fields` on a section of a shared file gives `needs_confirmation`, and the message names the file and each nebula or field that uses it. Show the message to the user and ask. When the user agrees, call `set_fields` again with `confirm: true`. A file with one user does not ask. The Inspector asks the same question before the first edit of such a file in one selection.

### Audio files

A tool reads an audio file only from the audio import folder of the profile. So an agent cannot read other files of your computer. The default folder is `import\audio` next to the profile file. In the editor, **Agent > Agent settings** can set another folder. The oltool host always uses the default folder. `studio_status` gives the absolute path of the folder in `import_folder`.

Copy the audio files into the folder, or let the agent program make them there. Then call `list_audio_files`. It gives one row for each file of the folder and of its subfolders, in the order of the names. It leaves out hidden files, system files and links. A folder that does not exist gives no rows.

| Field | What it gives |
|---|---|
| `name` | The name of the file in the folder, with its subfolders, for example `vane\line_01.ogg`. A tool that reads an audio file takes this name in its argument `audio_file`. |
| `size` | The size of the file in bytes. |
| `seconds`, `channels`, `sample_rate` | The length of the audio, 1 or 2 channels, and the sample rate in Hz. |
| `format` | The container and the codec, for example `wav`, `wav_mp3`, `mp3`, `ogg_vorbis` or `flac`. |
| `readable`, `reason` | `readable` is true when OpenLancer can read the file. Else `reason` tells why, and the other facts are empty. A file that OpenLancer cannot read is a row, not an error. |

OpenLancer reads WAV, MP3, Ogg Vorbis and FLAC files of at most 50 MB. A WAV file can have integer samples of 8, 16, 24 or 32 bits, float samples of 32 or 64 bits, or MP3 data. Each file has 1 or 2 channels. An edit tool can still refuse a readable file, for example a silent file.

An edit tool imports at most 60 s of one file after the trim. One call imports at most 600 s of audio, also in all steps of `edit_batch`. **Agent > Agent settings > Advanced** changes both limits, and `studio_status` gives them in `limits`. The audit log keeps the SHA-256 and the size of each file that a call reads. So a replay finds a file that changed after the call (see "The audit log").

The name of an audio file follows these rules:

- It is a file name or a relative path in the folder.
- It has no drive, no root, no `:`, no `..` part and no device name, for example `CON`.
- It has no character that Windows does not allow in a file name.
- No part of it starts or ends with a space or a dot, for example `.take1.wav`.
- Its path goes through no link: no junction and no symbolic link.

A name outside the rules gives `invalid_argument` with the detail `AudioPathNotAllowed`. The row of a file of the folder with such a name has `readable` false, and its `reason` names the rule. Rename the file, then call `list_audio_files` again. A name with no file in the folder gives `not_found` with the detail `AudioMissing`.

### Voices

A voice is a `[Voice]` section of a voices file with its comm lines, the `[Sound]` sections after it. The game reads the audio of each line from the bank of the voice, `DATA\AUDIO\<nickname>.utf`. `list_voices` gives the voices in load order. It uses the rules of the game. For example, the game keeps only the first voice of a name. Each row gives the `voice:` reference, the file, the layer and the face. It also gives the number of comm lines, the number of lines without audio and the state of the bank. `origin` gives only the voices of the base data (`base`) or of the mods (`mod`). `problems_only` gives only the voices with a line without audio or with a bank that the game cannot read. A line whose bank leaf is not audio counts as a line with audio here. `get_voice` gives it as `unreadable`.

The state of a bank is one of these values:

- `ok`: the game reads the bank.
- `missing`: no layer has the bank. The game then plays the loose WAV file of each line, if it has one.
- `unsaved`: the active mod has an edit of the bank that is not saved.
- `unreadable`: the game cannot read the bank, so each line of the voice is silent.

`get_voice` takes a nickname or a `voice:` reference. It gives the voice with its `script` lines and the files that add lines to it with `extend`. It also gives its bank, its problems and the lines that name it. A problem that the base game has too does not show. It also gives a page of its comm lines in load order. Each line has a `comm:` reference, its level in dB, the length of its audio and the state of the audio. A line also gives its transcript and its source from the active mod, and the mission lines that send it or wait for it. `text` gives only the lines whose name or transcript holds the text.

The state of the audio of a line is one of these values:

- `ok`: the bank has audio for the line that the game can play.
- `missing`: the game finds no audio. The game waits 3 s at the line and then goes on.
- `loose_file`: the voice has no bank, and the line plays its WAV file. The retail games play it, but OpenLancer Play plays only the bank.
- `unreadable`: the game cannot play the audio of the line.
- `unsaved`: the audio of the line is not saved. It differs from the bank of the last save.

`get_item`, `find_references`, `select_items` and `open_view` also take a `voice:` reference, a `comm:` reference and a `list:sound/` reference. A sound is a `[Sound]` of a sounds file, for example a sound that a room cutscene plays. A result gives the `voice:` and `comm:` forms, also for a `sec:` reference of the section. An `extend` section and a section that the game drops keep the `sec:` form.

- `get_item` gives the fields of the `[Voice]` or of the `[Sound]`. A comm line and a sound also give `audio`: the state of the audio, its length, its sample rate and its format. It also gives the peak and the RMS level in dB of full scale and the milliseconds of silence at the start. `clipped` marks a run of samples at full scale. The levels are of the mix of the channels to mono. `audio` also gives the transcript and the source from the active mod. A sound plays the file of its `file` line, so its state is `ok`, `missing`, `unreadable` or `unsaved`.
- `find_references` gives the INI lines and the mission lines that name the item. It also gives the files that name it as text, for example a cutscene. A comm line name is a name in one voice. So a `comm:` reference gives only the mission lines that send the line with its voice or wait for it, and no files. The `sec:` reference of a sound gives the same mission lines as its `list:sound/` reference.
- `list_values` gives the lists `voice`, `comm_line`, `sound`, `head`, `body`, `accessory` and `costume`. A row of `voice` gives the `voice:` reference of the voice that the game keeps. A row of `comm_line` gives the voice of the line in its detail.
- `select_items` selects the section, and the Inspector shows it.
- `open_view` with the argument `item` selects the section and shows the Inspector with its page. A voice or a comm line also shows in the category Voices of the Database. The row of the voice of a comm line opens, and the table scrolls to the row. The result gives the kind `item` and the reference of the item. `item` takes only a voice, a comm line or a sound. For another item, use `select_items`.

#### Make voices, comm lines and sounds

These edit tools change the voices, the comm lines and the sounds of the active mod. They work in both hosts. Each call is one Undo step. Each tool takes `preview`, `with_patch`, `if_revision` and `confirm`, and it can be a step of `edit_batch`. `voice_create`, `voice_add_line` and `voice_set_line` are in the group Missions. `sound_create` is in the group Cutscenes. The resource `openlancer://guide/audio` gives the agent the rules of the audio and the voices, and the rule for the lines of the player.

| Tool | What it does |
|---|---|
| `voice_create` | Makes a voice. `nickname` is a letter, then letters, digits and `_`, at most 31 characters. The game makes the file name of the bank, `DATA\AUDIO\<nickname>.utf`, from it. `face` is the animation of the comm window: `male` (the default), `female` or `none`. `like` copies the face of another voice. |
| `voice_add_line` | Imports a file of the audio import folder and adds it as a comm line to a voice of the active mod. The audio goes into the bank of the voice. `line` is the name of the line. Without it, the editor makes `<voice>_<nn>` with the next free number. `volume_db` is the level in dB, from -30 to 0, and the default is -6. |
| `voice_set_line` | Changes the audio, the transcript, the level or the source of a comm line of the active mod. `line` takes a `comm:` reference. The name stays, so the mission lines that name the line stay valid. |
| `sound_create` | Imports a file of the audio import folder and makes a sound for a room cutscene. `kind` is the volume setting of the game options that the sound uses: `voice` (the default) or `normal`. `is_2d` plays the sound with no position in the room. The default `volume_db` is 0. Then add a SOUND entity with the sound as template, and a START_SOUND event. The Cutscene tab of the editor plays the new sound before the save. |

The first voice makes the voices file of the mod, `DATA\MODS\<mod id>\AUDIO\voices.ini`, and its `[Data] voices` line in `freelancer.ini`. The first sound makes the sounds file and its `[Data] sounds` line in the same way. Only a mod with `formatVersion` 2 can add these lines. A mod with version 1 gives `refused` with the detail `FormatTooOld`.

`audio_file` takes the name of a file of the import folder, as "Audio files" tells. The import mixes the audio to mono and changes the sample rate to 22,050 Hz. It removes the silence at the start and the end, and keeps 50 ms of it. It also sets the level to the level of the retail lines, with a peak of at most -1 dB. `trim_silence: false` keeps the silence, and `normalize: false` keeps the level. `transcript` is what the line or the sound says. Only the editor shows it. `source` is `recorded` (the default) or `speech_service`. A speech service needs `speech_service`, the name of the service and its voice.

The result gives the reference of the item in `voice`, `line` or `sound`. `audio` gives the numbers of the take: `seconds`, `peak_db`, `rms_db`, `clipped`, `trimmed_ms`, `input_rate` and `input_channels`. Use them to judge the take, also with `preview`. `new_files` and `changed_files` give the files that the call makes or changes, for example the bank of the voice. A step of `edit_batch` gives only the result of the edit. A `voice_set_line` call with the values that the line has gives `no_change` with a note.

The tools refuse these requests. Most errors give the argument that causes it in `field`.

- `voice_create`: the name of a voice that exists gives `name_taken` with the detail `VoiceTaken`. The game keeps only the first voice of a name. A name whose bank file exists gives `BankTaken`. A Windows device name gives `invalid_value` with `NameInvalid`. `face` and `like` together give `invalid_argument` with `FaceAndLike`.
- `voice_add_line`: a voice of the base game or of another mod gives `refused` with `BaseGameVoice`. The game reads the lines of such a voice only from its own bank. A line name that the voice has gives `name_taken` with `LineTaken`. A name with the hash of another line of the voice gives `HashTaken`, because the game plays only one of them.
- `voice_set_line`: a line of the base game or of another mod gives `refused` with `BaseGameLine`. A call without a value to change gives `invalid_argument` with `NothingToSet`. `trim_silence: false` or `normalize: false` without `audio_file` gives `invalid_argument`.
- `sound_create`: the name of a sound that exists, or a name whose WAV file exists, gives `name_taken` with `SoundTaken`. A Windows device name gives `invalid_value` with `NameInvalid`.
- The audio: a name outside the rules gives `AudioPathNotAllowed`, and a name with no file gives `AudioMissing`. A file that OpenLancer cannot read gives `invalid_value` with `AudioUnreadable`. A file of more than 50 MB gives `limit` with `AudioTooLarge`. Silent audio gives `AudioSilent`. Audio that is longer than the limit of one file after the trim (60 s by default) gives `limit` with `AudioTooLong`. A call that imports more audio than the limit of one call (600 s by default) gives `limit` with `AudioSeconds` and changes nothing. In `edit_batch`, this limit counts the audio of all steps, and the error names the step that goes above it.
- The source: `source: speech_service` without `speech_service` gives `invalid_argument` with `SpeechServiceMissing`. So does a `speech_service` of only spaces. `speech_service` without that source gives `invalid_argument`. `voice_set_line` takes `speech_service` alone for a line whose source is already `speech_service`.

#### Rename, change and delete voices, comm lines and sounds

The generic edit tools take the `voice:`, `comm:` and `list:sound/` references of the voices, the comm lines and the sounds of the active mod. They also take the `sec:` reference of the same section. The editor pages call the same commands. A voice and a comm line are in the group Missions, and a sound is in the group Cutscenes. While the user hides that group, the tools give `not_available` for the item.

- `rename_item` gives the item a new name. A voice moves its bank to `DATA\AUDIO\<new nickname>.utf`. A comm line gets the leaf of the new name in the bank, with the same audio. A sound moves its WAV file when its `file` line names the WAV file of its name. The mission lines, the lines of the system files and the transcripts follow the rename. Each SOUND entity of a cutscene of the mod that names the old name of a sound gets the new name too. A comm line name is a name in one voice, so only the mission lines that send the line with its voice change. The result gives the old and the new reference in `renames`. A rename that changes other files needs `confirm: true`.
- `delete_items` deletes the item with its parts, as Unity deletes a GameObject with its children. A voice goes with its comm lines, its bank and their transcripts. A comm line goes with its audio, and a bank without audio goes. A sound goes with its WAV file. The last voice or sound takes its file and its `[Data]` line with it. Mission lines that name the item keep the name and show "Missing", and the save stops at them. An object of a system file that talks with a voice that goes keeps the name, and the game then plays no sound for it. In both cases the delete needs `confirm: true`, and the question names the lines and the objects.
- `set_fields` changes the other keys, for example the `attenuation` of a line or a sound, or the `script` lines of a voice. The `nickname` of a voice or a sound and the `msg` of a comm line are locked. The `file` of a sound is locked too while it names the WAV file of the name of the sound. They give `refused` with the detail `KeyLine`, because a rename moves the audio with the name. Use `rename_item`. A rename does not change the `file` of a comm line, which names a loose WAV file. It also does not change a `file` of a sound that names another WAV file. So `set_fields` changes them.
- `duplicate_items` gives `refused` with the detail `VoiceCopy`, because a copy needs new audio. Use `voice_create` and `voice_add_line`.
- `set_text` sets the name of a speaker. It takes the `individual_name` of a mission `[NPC]`, and the value `name` of an `Act_SendComm` line, the name in the comm window. The game shows that name only when the line also names a voice and a head.

A voice, a comm line or a sound of the base game or of a lower mod keeps its name and its audio. `rename_item` and `delete_items` give `refused` with the detail `BaseGameVoice`, `BaseGameLine` or `BaseGameSound`. `set_fields` changes the fields of such a voice or sound with a patch, also the `file` of the sound. Only the key line stays locked. A comm line of such a voice gives `refused` with the detail `ReadOnlySection`. The game reads its audio only from the bank of the voice. A name that the game cannot use gives `invalid_value` with `NameInvalid`. A name that another item has gives `name_taken` with `VoiceTaken`, `BankTaken`, `LineTaken`, `HashTaken` or `SoundTaken`. These errors name `new_name` in `field`. A refusal of `delete_items` names the place of the reference in `refs`, for example `refs[1]`.

### Base scenes

A base scene is a character scene that plays in a room of a base, for example a talk in a bar. It is a whole INI file with `[CharacterEncounter]`, `[Reserve]` and one `[Char]` for each character. An `Act_AddRTC` line of a mission adds it to its room. [MOD_FORMAT.md](MOD_FORMAT.md), section "Base scene files", tells the file. The resource `openlancer://guide/audio` gives the agent the steps of a base scene with a voice line, in order.

A base scene has the reference `list:base_scene/<path>`, with the path of its file relative to `DATA`, for example `list:base_scene/MISSIONS\mymod\SCENES\mymod_bar_talk.ini`. `list_values` with the list `base_scene` gives each base scene with this reference, also a new scene before the save. `get_base` gives the spots of each room in `spots`. A spot is a place of the room where a base scene can put a character.

#### Make a base scene

`base_scene_create` makes a base scene of the active mod. It works in both hosts and it is in the group Missions. Each call is one Undo step. The tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`.

| Argument | What it does |
|---|---|
| `name` | The file name without `.ini`: letters, digits, `_` and `-`, at most 48 characters. The tool writes `DATA\MISSIONS\<mod id>\SCENES\<name>.ini`. |
| `base`, `room` | The base and a room of it. `get_base` gives the rooms. |
| `cutscene` | The room cutscene that the scene plays: its `thn:` reference. |
| `characters` | One row for each character: `actor`, then `costume` or `npc`, and optional `spot` and `fidget`. |
| `spots` | The reserve spots, in order. A character without its own `spot` takes the next one. The game keeps the other characters of the room off these spots. |
| `autoplay` | The scene plays when the player enters the room. The default is true. |
| `add_to`, `repeatable` | The trigger that gets the `Act_AddRTC` line of the scene. With `repeatable`, the scene stays until an `Act_RemoveRTC` line. |

- `actor` is the `userprops.Actor` value of a DEFORMABLE entity of the cutscene. The cutscene moves the character through that entity. Add the entity with `cutscene_add_entity` first, with the position and the orientation of the spot from `get_base`. A new entity stands at the origin of the room.
- Give the camera of the cutscene the camera place of the spot: `set_fields` with `spatialprops.pos` and `spatialprops.orient`. The guide `openlancer://guide/audio` gives all steps.
- A row with `costume` gets a new `[NPC]` in `specific_npc.ini`. Its nickname is `<name>_<actor>`, and it has the costume and `individual_name = 1`, as the retail characters of the scenes have. `set_text` with the field `individual_name` gives the character a name.
- A row with `npc` shows an `[NPC]` that `specific_npc.ini` has.
- The `Act_AddRTC` line of `add_to` runs as a mission command in strict mode. So the result gives its `inverse` and the `versions` of the script.
- The adds of the result start with the `list:base_scene/` reference. Then come the `sec:` reference of the `[CharacterEncounter]`, the new `[NPC]` sections and the `line:` reference of `Act_AddRTC`.

The tool refuses these requests. Each error gives the argument that causes it in `field`, for example `characters[1].spot`.

- A base, a room, a spot, a costume or an `[NPC]` that the game data does not have gives `not_found`. The details are `BaseNotFound`, `RoomNotFound`, `SpotNotFound`, `CostumeNotFound` and `NpcNotFound`. The message names the rooms of the base or the spots of the room.
- An `actor` that no DEFORMABLE entity of the cutscene has gives `not_found` with `ActorNotFound`. Two characters with one `actor` give `invalid_argument` with `ActorRepeated`.
- A cutscene that plays only in space gives `refused` with `SpaceCutscene`.
- Fewer reserve spots than the characters without their own spot give `invalid_argument` with `TooFewSpots`. A row with both `costume` and `npc`, or with neither, gives `CostumeAndNpc`.
- A value that is longer than the retail games read gives `invalid_value` with `PathTooLong` or `NameTooLong`. The games read 127 characters of the path of the scene, 63 of the cutscene path or the room, and 31 of the base. The input schema of the tool limits an `actor` to 31 characters, so a longer `actor` gives `invalid_argument`.
- A name that a file has gives `name_taken` with `PathInUse`. A name that the rules refuse, for example a Windows device name, gives `invalid_value` with `NameInvalid`.
- `repeatable` without `add_to` gives `invalid_argument`. A trigger that the script does not have gives the error of the mission tools.

#### Read, change and delete base scenes

The generic tools take the `list:base_scene/` reference of a base scene. The `sec:` reference of its `[CharacterEncounter]` names the scene too, except in `get_item`.

- `get_item` gives the base, the room, the cutscene and the reserve spots, and the spots of the room. It gives each character with its `actor`, its `[NPC]`, its costume, its name, its spot and its fidget. It also gives the mission lines that add, remove or wait for the scene. Then come the problems of each section of the file, with the problems of the base scene checks. With the `sec:` reference, `get_item` gives the fields of the section.
- `find_references` gives the `Act_AddRTC`, `Act_RemoveRTC` and `Cnd_RTCDone` lines that name the file, in any letter case and with either slash. No INI line names a base scene.
- `select_items` selects the `[CharacterEncounter]`, and `open_view` with `item` shows it in the Inspector. Both results give the `list:base_scene/` reference.
- `check` with the scope `item` gives the problems of each section of the file, as `get_item` does. The `sec:` reference of a `[Char]` or a `[Reserve]` gives the problems of that section. `set_fields` gives a new problem of the base scene checks in `new_problems`, also when it is in another section of the file.
- `set_fields` changes the lines of the `[CharacterEncounter]`, for example `autoplay`. The `sec:` reference of a `[Char]` or a `[Reserve]` changes the lines of that section.
- The retail games play a scene when its `[CharacterEncounter]` has an `autoplay` line, and they do not read the value. So `"autoplay": null` removes the line and stops the autoplay, but `"autoplay": false` keeps the line, and the retail games still play the scene. `get_item` gives `autoplay` true when the line is there.
- `set_text` with the field `individual_name` gives an `[NPC]` of `specific_npc.ini` its name.
- `rename_item` moves the file in its folder. Each mission line that names the file gets the new path. The `[NPC]` sections keep their nicknames. A rename that changes a mission line, or that warns about two spellings of the path, needs `confirm: true`. The result gives the old and the new reference in `renames`.
- `delete_items` deletes the file with each `[NPC]` of the active mod that only this scene shows. A mission line that names the file shows "Missing", and the save stops at it. Such a delete needs `confirm: true`.
- `duplicate_items` gives `refused` with the detail `BaseSceneCopy`. Use `base_scene_create`.

`rename_item` and `delete_items` change only a base scene that the active mod adds in its `SCENES` folder. Another scene gives `refused` with the detail `NotOwnFile`.

### The tools of the editor

These tools work only in the editor host.

- `get_console` gives the entries of the Console.
- `open_view` opens a system in the Scene, a mission in the Mission tab or a cutscene in the Cutscene tab. It also shows a voice, a comm line or a sound in the Inspector, and a voice or a comm line in the Database.
- `select_items` selects an item, as a click does. By default, it also opens the view of the item and moves the view to it. With `frame: false`, it opens no view and does not move the camera.
- `render_scene` gives an image of a system from a camera that the agent chooses. The camera of the Scene does not move, and the Scene keeps its system. The result also gives the place of each item in the image.
- `render_cutscene` gives an image of a cutscene at a time. The preview in the Cutscene tab does not change. A space cutscene shows in its system with the mission objects. See "Images of a cutscene".
- `capture_panel` gives an image of a panel as you see it, with its marks and labels. The panels are `scene`, `mission`, `timeline`, `inspector`, `hierarchy`, `console` and `universe`. The tab of the panel must show. `universe` is the Universe panel: the systems on the nav map grid and their jump connections. A name on the map shows only where it has space, and `get_universe` gives each name. A capture of `scene` or `universe` needs the tool group Scene, `mission` needs Missions and `timeline` needs Cutscenes.
- `play` and `play_stop` start and stop Play in OpenLancer. See "Play".
- `mission_play` plays a mission script from a start in OpenLancer, and `mission_play_trace` gives the trigger changes of that play. See "Mission play".
- `play_capture` gives an image of the running game of Play in OpenLancer. See "Images of the game".

`open_view` and `select_items` change what the editor shows. They do not change the data. The image tools change nothing.

### Images

An image has at most 2048 pixels on each side. A larger panel or game window gives a smaller image. A `render_scene`, `render_cutscene` or `play_capture` call with a larger `width` or `height` gives the error `limit`. **Agent > Agent settings > Advanced** can set a smaller limit. The editor does not draw a frame while it renders an image. An image of a system that the Scene does not show also loads that system first.

The agent program can send each image to its model service. A capture of a panel can show the names of your folders.

To measure the images, start the editor with `OpenLancer.Editor <profile.json> --bench-agent-render <system>`. Give the nickname of a system of the profile. The bench opens the profile without an active mod and opens the system. It renders one image of 1024 by 640 to warm up. Then it renders one image from each of 10 directions, as `render_scene` does.

For each image, the bench writes two times to the engine log of the editor. The first is the time on the UI thread. The second is the time until the PNG is ready. The time on the UI thread includes the work of the GPU. Then the bench closes. The gate is a median under 100 ms. A median above the gate, or an image that fails, gives the exit code 1. The bench needs no agent server and does not change the editor settings.

#### Images of a cutscene

`render_cutscene` renders a cutscene at a time through the active camera, or through the CAMERA entity of `camera`. `context` selects the context of the image:

| `context` | The image |
|---|---|
| `auto` | The chosen context when the cutscene is open in the Cutscene tab, else the first context of the cutscene. This is the default. |
| `space` | The cutscene in its system. |
| `script_only` | The script alone. |

The contexts read the mission lines with the unsaved edits, as the Cutscene tab does. With `use`, `script`, `system`, `anchor` or `anchor_at`, `auto` is `space`. `script_only` with one of these arguments gives `invalid_argument`.

The space context comes from a mission line, or from a script and a system, as in `get_space_context`. `use` selects the row of `uses`, and the default is 0. `script`, `system` and `anchor` replace the mission, the system and the anchor of the line. A cutscene without a mission line needs `script` and `system`. Without them, the call gives `refused` with the detail `NoSpaceUse`. `mission_add_space_cutscene` adds the mission line. A `use` after the last row gives `invalid_value`. An `anchor` that names no object gives `not_found` with the detail `AnchorNotFound`.

In space, the image shows the system, the objects of the scripts and stand-ins of the mission objects. The stand-ins are at their start poses, as in the Cutscene tab. `script_objects` and `mission_objects` show or hide these objects, as the toggles **Script objects** and **Mission objects** do. The toggles of the Cutscene tab do not change the image. The game takes only the pose of the camera in space. So the image uses the lens of the space camera of the game: `fovh` 35 and the planes 3 and 250,000.

`anchor_at` puts the anchor at a point for this image only. The anchor keeps the orientation of its start pose. The Cutscene tab keeps the start pose of the mission. To make the two poses the same for a line that exists, add an `Act_RelocateShip` line to the trigger of the line with `mission_add_action`. For a new line, give `anchor_pose` in `mission_add_space_cutscene`. It adds an `Act_RelocateShip` line to the play trigger.

The result gives `context`, the nickname of the `system` that the image shows, and `notes`. `system` is null when the image shows no system. A note tells what the image shows in another way than the game. For example, the mission objects stand still, but in the game they fly their orders. A note also names each mission object without a stand-in and the reason.

The image uses the system of the Cutscene tab when the tab shows the same system. Else the editor loads the system for the image and frees it after the image. A system that the mod has not saved gives `refused` with the detail `NotLoaded`. Then ask the user to save the mod. When the editor cannot load the system, the call gives `refused` with the detail `StageFailed`, and the message tells the reason. When the Cutscene tab changes its system during the image, the call gives `refused` with the detail `StageGone`. When the game data loads again during the image, the call gives `refused` with the detail `DataReloaded` or `StageGone`. After `StageGone` or `DataReloaded`, call the tool again.

A script of the image with a path text that is not only a path does not go to the engine. The call then gives `refused` with the detail `NoPreview`, and the message names the entity.

### The edit tools

These tools change the data of the active mod. They work in both hosts. The oltool host with `--read-only` does not list them.

| Tool | What it does |
|---|---|
| `set_fields` | Sets fields of one item by their INI keys, or of a cutscene entity or event by their THN paths. |
| `set_text` | Sets the name, the infocard or another text of one item, or a text id of a mission line. The text goes into the `strings.json` of the active mod. It does not change cutscene items. Use `set_fields` for their texts. |
| `rename_item` | Gives an item a new nickname, and changes each line that names it. A line that the active mod cannot change keeps the old nickname and shows "Missing". A data item, a system and a base must be items that the active mod adds. A rename of a ship or equipment also changes the templates of the cutscene COMPOUNDs that name it. A cutscene entity gets a new name, and the events of its script that name it change too. A voice, a comm line or a sound of the active mod moves its audio with the name. See "Rename, change and delete voices, comm lines and sounds". A new cutscene of the active mod moves its file. See "Rename and delete a cutscene file". |
| `delete_items` | Deletes items of a system with their children, mission items, and cutscene entities and events. Other lines that name them show "Missing". A cutscene entity goes with the events that name it. A trade lane ring goes, and its neighbors link to each other. A system that the active mod adds goes with its file and its bases. A base that the active mod adds goes with its files, its bar data, its market and its news. A voice, a comm line or a sound of the active mod goes with its audio. A new cutscene of the active mod goes with its file. |
| `duplicate_items` | Copies items of a system with their children, mission items and cutscene events. A nebula or an asteroid field takes a copy of its zone, and the copy shares its file. With `volume_files: copy`, the copy gets its own file. With `offset`, the copies of a system move by the offset. A copy without a position, a mission copy and a copy of a cutscene event do not move, and the result warns about them. With `time_offset`, each copy of an event is at the time of its event plus the offset. A voice, a comm line and a sound give `refused`, because a copy needs new audio. |
| `undo` | Undoes the last edit of the agent. |
| `redo` | Redoes the last edit that the agent undid. |
| `edit_batch` | Runs edit steps as one Undo step, all or nothing. |

Each edit is one Undo step. The Edit menu shows its label with "Agent: " before it, for example "Undo Agent: Delete my_station_1". You can undo and redo each agent edit, as each of your own edits. `undo` undoes only an agent edit at the top of the history. `redo` redoes only an agent edit that the agent undid. So the agent never undoes your edit, and never redoes an edit that you undid with Ctrl+Z. All agent programs of one editor have the same edit origin. So `undo` of one agent program can undo the last edit of another agent program.

The five tools `set_fields`, `set_text`, `rename_item`, `delete_items` and `duplicate_items` also change mission items. "The generic tools on mission items" tells which references each tool takes. Four of them also change cutscene items, as "The generic tools on cutscene items" tells. The other edit tools change only items of INI files that are not mission files. A reference of a mission item gives them `invalid_argument` with the detail `MissionItem`. A reference of a cutscene item gives them `invalid_argument` with the detail `CutsceneItem`, and the message names the tools that change cutscenes.

A rename of an object of a system also changes the mission lines that name it, as in the editor. The question of the rename names these mission scripts.

Of the items of a system, `delete_items` takes objects, zones, lights, nebulae and asteroid fields. A jump gate or a jump hole goes with its pair, its gate lock lines and the traffic zones that `connection_create` made for it. The delete needs `confirm: true` when the other end is in another file, or when a jump traffic zone with another name stays at an end. A one-way object whose `goto` line names an end gives `refused`, because it is no part of the pair. Name it in the same call, or delete it first.

A trade lane ring goes, and the neighbors of the ring link to each other. The end name of a removed end ring moves to the new end ring, and the lane zone follows the new ends. These changes are parts of the lane, so they do not make the delete ask.

When a lane keeps one ring or none, the whole lane goes with its lane zone, and the delete needs `confirm: true`. A one-way link to a ring of the call gives `refused`, because the relink does not change such a line. The message names the fix. `trade_lane_delete` deletes a whole lane (see "The universe tools").

`delete_items` also takes a system that the active mod adds, by its `system:` reference. The delete always needs `confirm: true`. The system file goes too, and each object of another system whose `goto` line names the system goes with its pair. Each base of the system goes with its parts, as a delete of the base removes them (see "The base tools").

The mission lines that name the system or its bases show "Missing". A call can also name items of the system. These items go with the system.

A system of the game or of a lower mod gives `refused` with the detail `GameSystem`. A system with a base of the game or of a lower mod gives `refused` with the detail `LowerBase`.

`duplicate_items` takes objects, zones, lights, nebulae and asteroid fields of a system. The zone of a nebula or a field holds its place, its shape and its size. So a copy of a `nebula:` or `field:` reference also copies its zone, and the new section names the zone copy. A copy of a zone also copies each nebula and field of the zone. With `offset`, the zone copy moves, and the nebula or the field moves with it.

A copy uses the file of its original, and the result warns about it. A later change of the file changes both. `volume_files: copy` gives each copy its own file (see "The nebula and field tools").

A jump gate, a jump hole, an airlock gate and a trade lane ring give `refused`, because a copy has no partner. Use `connection_create` for a pair, and `trade_lane_create` or `trade_lane_insert_ring` for a lane. A base gives `refused` with the detail `BaseCopy`. Use `base_create` with the base as the template.

`rename_item` takes an item of a system, and a ship, equipment or a good that the active mod adds. It also takes a system and a base that the active mod adds. The rename of a system changes the `goto` lines, the `[Base]` lines and the mission lines that name it, and its file keeps its path. The rename of a base moves its files (see "The base tools"). Another section, for example a loadout, gives `refused`. A rename of a trade lane ring also changes the link lines of its neighbors, as each rename changes the lines that name the item.

A rename of a ship or equipment also changes the template of each cutscene COMPOUND that names it, as the data API does. A rename of a good also renames its equipment, so the COMPOUNDs of that equipment change too. The result gives these entities in `changes` as `thn:` references. Such a change alone needs no `confirm: true`. When the rename asks for another reason, the question also names their cutscenes. A cutscene that the editor cannot change keeps the old name, and the rename asks with a warning.

#### Values of set_fields

`set_fields` takes the INI key of each field, as `get_item` gives it:

- A text, a number or `true` or `false` is one line with one value, for example `"loadout": "my_loadout"`.
- An array of values is one line, for example `"pos": [100, 0, -500]`.
- An array of arrays gives one line for each array, for example `"cargo": [["my_good", 5], ["my_other_good", 1]]`.
- `null` or `[]` removes the key. The engine then uses its default.

A value never holds a comma. A value that a list check refuses still applies, as in the Inspector. The result gives the problem in `new_problems`.

The key line, a key of linked lines, the `file` of a system, and the `goto`, `prev_ring` and `next_ring` lines of an object are locked. `get_item` marks them. The `goto` line links the two ends of a jump connection, and `prev_ring` and `next_ring` link the rings of a trade lane. So these lines give `refused` with the detail `FieldNotWritable`. Use `trade_lane_insert_ring`, `trade_lane_repair` or `delete_items` to change the links of a lane. Use `rename_item` for the nickname. Use `scene_set_encounters` for the `encounter`, `faction` and `faction_weight` lines of a zone. The name keys of a voice, a comm line and a sound of the active mod are locked too. So is the `file` of such a sound (see "Rename, change and delete voices, comm lines and sounds").

A mission item takes the field forms of `mission_add_item` in place of these forms, and it runs in strict mode. See "The generic tools on mission items". A cutscene item takes THN paths and the value forms of "The generic tools on cutscene items". Its position also takes a point form, and its rotation a look-at form (see "Point forms and look-at rotations").

#### Preview, confirmation and revision

Each edit tool takes these arguments:

| Argument | What it does |
|---|---|
| `preview` | Runs the edit and gives its result, then changes nothing. The revision, the history and the unsaved state stay the same. The views do not change. |
| `with_patch` | With `preview`: also gives the text that a save writes for each INI file and each cutscene that the edit changes. This is the patch, or the whole file when the mod has one. |
| `if_revision` | Refuses the edit with `stale_revision` when the edit view changed after this revision. Each result gives the revision as `rev`. A save does not change it. |
| `confirm` | `rename_item`, `delete_items` and `mission_edit`: applies an edit that changes more than its targets. `trade_lane_delete`: applies the delete of the whole lane, which always asks. `set_fields`, `scene_cut_hole`, `scene_set_hole`, `scene_set_volume_section`, `scene_set_field_asteroids` and `scene_set_field_loot`: apply a change of a nebula or field file that other nebulae or asteroid fields also use. The prop group writes: writes the files. |

When you would see a dialog for a delete or a rename, the tool gives `needs_confirmation`, and nothing changes. A delete or a rename that leaves "Missing" lines also needs it. The text of the question gives the reasons first. The new links of a trade lane and the gate lock lines of a jump connection come last, because these parts alone do not ask. The server tells the agent to show the changes to you and to ask you first. When you agree, the agent calls the tool again with `confirm: true`. A preview tells it in `needs_confirmation`, and the warnings of the preview tell why.

The result of an edit gives the new items (`adds`), the changed items (`changes`), the removed items (`deletes`) and the renamed items (`renames`). It also gives the "Missing" lines, the warnings, the text mentions, and the problems that the edit adds and removes. Each reference names the item as it is after the call. So an item that a call adds and then deletes is not in the result, and two renames of one item are one rename. A call that changes nothing gives the status `no_change`, an empty `changes` list and no Undo step.

`new_problems` gives the problems that the edit adds, and `fixed_problems` gives the problems that it removes. These lists also give the problems of the items that the checks link to the items of the edit. Examples are the partner of a jump gate and the system that a jump gate leads to. Other examples are the base of a dock object and the other rings of a trade lane. So a player lock of a gate pair gives the lock warning of each end, as `check` gives it.

`select` names the item that the call selects last, with its last reference. So a create and a rename of the new item in one call give the new nickname. A call that deletes that item gives no `select`, as Unity selects nothing after a delete of the selected item. Each step of `edit_batch` gives the `select` of its own commands.

#### Batches

`edit_batch` takes a list of steps. Each step names an edit tool and its arguments. All steps are one Undo step with the label of the batch. Each step sees the result of the steps before it, so a later step can name an item that an earlier step made or renamed.

The result also gives the result of each step, with the revision and the files of the batch. A step can delete items, so `edit_batch` has the destructive hint of the protocol, as `delete_items` has.

When one step fails, the error `step_failed` gives its index and its error, and the batch changes nothing. A step that needs a confirmation fails unless its arguments have `confirm: true`. `undo`, `redo`, `edit_batch`, the read tools and the tools of the editor cannot be steps. `prop_group_save`, `prop_group_rename` and `prop_group_delete` cannot be steps either, because they write files at once.

#### Limits and pauses

One call names at most 200 items or cutscene events, changes at most 2000 sections and sets at most 2000 fields of cutscene items. One batch has at most 100 steps, one `mission_edit` call has at most 100 commands, and one route has at most 50 legs. One call imports at most 600 s of audio, and one audio file has at most 60 s. **Agent > Agent settings > Advanced** changes these limits. One call also runs at most 1000 mission commands, and no setting changes this budget (see "The mission tools"). A call above a limit gives the error `limit` and changes nothing. The size limit of a result applies to an edit too. The edit checks the size of its result before it applies, so a larger edit also changes nothing.

While you pause the agent edits, each tool that changes data, writes files or starts a play gives the error `paused`. Examples are the edit tools, `undo`, `redo`, `save`, `export_mod`, `play` and `mission_play`. The read tools still work, also `publish_checklist`, `mission_play_trace` and `play_capture`. `play_stop` also works. It stops each game of Play, also a game that you started. Pick **Agent > Pause agent edits** to pause the agent edits, and **Resume agent edits** to let the agent edit again.

The edit tools refuse with `read_only` when the editor takes no edits, and the message tells the reason. For example, another editor has the mod open, or the profile or the active mod is in the game folder. A mod in the OpenLancer repo also refuses until you allow its edits.

### The Scene and data tools

These tools call the commands of the Scene, the Assets panel and the Database of the editor. Each tool is one Undo step, except the three prop group writes. They work in both hosts.

| Tool | What it does |
|---|---|
| `scene_create_object` | Creates a station, a planet, a sun, a satellite or another solar object, as the Create menu of the Scene does. |
| `scene_create_zone` | Creates a zone with a shape, a size and a rotation. |
| `scene_create_light` | Creates a point light. |
| `scene_spawn_asset` | Places an asset of `search_assets` at a point, as a drop on the Scene does. |
| `scene_transform` | Moves, rotates and sizes objects, zones and lights, as the gizmo does. |
| `scene_set_component` | Adds a component with its value to an object, or removes a component. |
| `prop_group_place` | Places the members of a prop group as new items of a system. |
| `prop_group_save` | Saves items with their children as a new prop group of the active mod. |
| `prop_group_rename` | Gives a prop group of the active mod a new nickname. |
| `prop_group_delete` | Deletes a prop group of the active mod. The copies in the systems stay. |
| `scene_place_wreck` | Places a wreck with cargo: a new object of a wreck archetype and a new loadout of a ship. |
| `scene_place_patrol_route` | Places a patrol or trade route: one cylinder zone for each leg. |
| `scene_set_encounters` | Sets the encounter groups of a zone, with its faction weights and density restrictions. |
| `create_loadout` | Makes a new loadout with an archetype, equipment and cargo. |
| `create_from_template` | Makes a new ship or new equipment from a template, as "New from template" of the Database does. |

A create can also give the new item a nickname, a rotation, a size, a name and more fields. These parts go into the same Undo step, and the label is "Create" and the nickname. The result gives the new item with its last reference and selects it. Without a nickname, the item gets the next free nickname, as in the Create menu. The editor rounds a position to whole numbers.

A station archetype with a docking sphere needs a base, because the Create menu asks for one. A station archetype without a docking sphere takes no base. A `parent` must be an object of the same system. An archetype of another template gives `invalid_value` with the reason.

A jump gate, a jump hole, an airlock gate and a trade lane ring need a partner or a lane. So `scene_create_object` and `scene_spawn_asset` refuse their archetypes. Use `connection_create` for a jump gate pair or a jump hole pair. Use `trade_lane_create` for a trade lane, and `trade_lane_insert_ring` for one more ring of a lane. `list_values` with the list `solar_archetype` and the text `TRADELANE_RING` gives the ring archetypes.

`scene_spawn_asset` takes the template of the type of a solar archetype. A ship, an asteroid or a model makes a new static prop archetype. The Scene shows its object after a save, when the editor loads the new archetype, and the result tells it.

`scene_transform` takes rows with a reference and a position, a rotation or a size. The mode `absolute` sets the values, and `relative` adds each value to the value now. A relative rotation adds the degrees to the values of `rotate`.

Each item moves alone, as with the gizmo, so the children do not move. An item without a position refuses. An object and a light have no size. A `nebula:` or `field:` reference moves, turns and sizes the zone of the item.

The size values of a zone depend on its shape. A sphere takes the radius, an ellipsoid the three half-widths and a box the three full widths. A cylinder takes the radius and the height, and a ring the outer radius, the inner radius and the height. All values are in meters. `scene_create_zone`, `scene_transform`, `scene_create_volume` and `scene_cut_hole` take the same values.

`scene_set_component` adds only a component that "Add component" of the Inspector offers. For example, Dockable station needs an archetype with a docking sphere. The value of an added component must be an entry of its list, as in the picker of the Inspector. Another value gives `invalid_value` with the closest names. The component Solar cannot go, as Unity keeps a component that another component needs.

`prop_group_place` refuses a group with lines that name entries that this profile does not have. The error lists each such line. With `leave_out_error_lines: true`, the tool places the group without these lines, as "Place without these lines" does.

`prop_group_save`, `prop_group_rename` and `prop_group_delete` write the files of the group in the `props` folder of the active mod at once. Undo does not change these writes, as in the Unity Project window. So each one needs `confirm: true`, and its result tells that the change is not on the undo stack. A preview writes nothing. A group of another mod refuses a rename and a delete. A rename to the nickname that the group has gives `no_change`. Before each prop group tool reads the groups, it reads the `props` folders again. So a group file that another program wrote is known, and a save never replaces it.

#### The builders

`scene_place_wreck`, `scene_place_patrol_route`, `scene_set_encounters` and `create_loadout` build items that no single menu item of the editor makes. Each call is one Undo step. The rules of these builders are in the rule data file `list-rules.json` of the editor, in `sceneBuilders`.

A value of a row that names other data must be an entry of its list, as a picker of the Inspector gives it. Examples are an equipment, a cargo good, a faction and an encounter. The tool writes each value as the list spells it. A value that its list does not have gives `invalid_value`. The error names each such row, for example `encounters[1].factions[0].faction`, and gives the closest names.

- `create_loadout` adds the loadout to the first loadout file of `freelancer.ini`, the ship loadout file in retail. Its archetype is a ship or a solar archetype. A hardpoint has no list in the rule data. So a hardpoint that the `hp_type` lines of the ship do not name gives a warning, not an error. The editor does not edit the loadout file, so only undo can change or remove the new loadout. To correct a warning, undo the call and call the tool again.
- `scene_place_wreck` takes a solar archetype of the type `MISSION_SATELLITE` and the ship that the wreck was. It adds a loadout with that ship, the `equip` rows and the `cargo` rows. It also adds the object with the `loadout` line and `visit = 16`, as most retail wrecks have. The loadout gets the nickname of the wreck with `_loadout`. Only undo can change the new loadout. Without `name`, the wreck gets the name "Wreck". It always gets a short infocard.
- `scene_place_patrol_route` adds one cylinder zone for each leg between two next points. The zone has its center at the middle of the leg, and its local Y axis goes along the leg. Its `size` is the radius and the length of the leg. Its `path_label` is the name of the route and the number of the leg, from 1. The other keys come from the route template of the usage, `patrol` or `trade`. `fields` changes these keys on each zone. It cannot give a key that the tool writes itself, for example `pos`, `size`, `usage` or `encounter`. Such a key gives `invalid_argument`, and the error names the argument to use. Each coordinate of a point is from -10000000 to 10000000 meters, as the position of a wreck. A path label that the system has gives `name_taken`.
- `scene_set_encounters` writes the `faction_weight` and the `density_restriction` lines before the first `encounter` line. Then each `encounter` line comes with its `faction` lines, because the game gives a faction line to the encounter line before it. Without `faction_weights` or `density_restrictions`, the zone keeps these lines. A kept `density_restriction` line after an `encounter` line moves before the first `encounter` line, because the game reads it at each place in the zone. A `faction_weight` line after an `encounter` line belongs to that encounter, so the new groups replace it. An empty `encounters` list removes the encounter groups.

An encounter must have an `[EncounterParameters]` section in the system file. When the system has none for an encounter, and another system has one, the same Undo step adds a copy of it. The result tells it in `fixes`.

#### Example: a patrol and a wreck

These steps build an NPC patrol and a wreck with cargo in a system. The prompt `patrol_and_wreck` gives the agent these steps (see "Resources and prompts").

1. Call `studio_status`. Make sure that `can_edit` is true.
2. Find a free area with `list_items`, the system and the kinds `object` and `zone`.
3. Find a faction with `list_values` and the list `faction`. Read the label of each row.
4. Find a patrol encounter with `list_values`, the list `encounter_of_system` and the system. An encounter spawns NPCs only when its faction has ships for the ship classes of the encounter. So use a pair of encounter and faction that a zone of the system has. `get_raw_ini` on the zone gives its encounter lines.
5. Call `scene_place_patrol_route` with a name, the usage `patrol`, three points, a radius of 750 and one encounter group with the encounter and the faction.
6. Find a wreck archetype with `list_values`, the list `solar_archetype` and the text "MISSION_SATELLITE".
7. Find the ship that the wreck was with `list_values` and the list `ship`.
8. Call `scene_place_wreck` with a position, the two archetypes, the cargo rows, a nickname and a name.
9. In the editor, call `render_scene` with the wreck in `frame`. A new system is not in the game data until the save. If `render_scene` gives `refused` with the detail `NotLoaded`, go to the next step.
10. Call `check`.
11. If the loadout of the wreck has an error, call `undo` before the next edit. Only `undo` changes the loadout of a placed wreck, and it reverts the last edit of the agent.
12. If you called `undo`, call `scene_place_wreck` again with the correct rows.
13. Correct each other error with `set_fields`, for example an error of the patrol.
14. Tell the user what you added. Save the mod only when the user asks for it.

### The universe tools

These tools make new star systems, jump connections and trade lanes, and read the jump graph and the lanes of the edit view. They work in both hosts. Each edit tool is one Undo step, also when it changes two system files, the gate locks and the text of the mod. Each edit tool can be a step of `edit_batch`. A later step can name a system or an object that an earlier step made.

| Tool | What it does |
|---|---|
| `system_create` | Makes a new star system of the active mod like a template system. It adds the `[system]` to `universe.ini`, and a system file with a sun and its death zone. |
| `connection_create` | Makes a jump gate pair or a jump hole pair between two systems, or a jump hole pair inside one system. |
| `connection_set_lock` | Sets the lock of a jump gate or a jump hole at the start of a new game, and of its partner. |
| `trade_lane_create` | Makes a trade lane in a system: a chain of rings with the end names and the lane zone. |
| `trade_lane_insert_ring` | Adds a ring to a lane, after a ring or before the first ring. |
| `trade_lane_repair` | Writes the links of the rings of a lane again in the order of the rings on the line. It also moves the end names to the end rings. |
| `trade_lane_delete` | Deletes a lane: all its rings and its lane zone. |
| `get_universe` | Gives the systems with their places on the nav map and their jump objects, and their jump connections. |
| `get_route` | Gives the shortest routes from one system, as the route tables of the retail games give them. |
| `get_trade_lane` | Gives the lane of a ring: the rings in order, the end names, the lane zone, the length and the problems of the lane checks. |

`system_create` puts the new file into the folder of the active mod, as "New systems" of `docs/MOD_FORMAT.md` tells. The nickname has 2 to 15 letters, digits or `_`, and starts with a letter. `map_pos` takes two whole numbers from 0 to 15. Each value that names other data, for example `local_faction` or the archetype of `sun`, must be an entry of its list.

The result gives `system`, `file` and `sun`. It also warns that no jump gate or jump hole leads to the new system yet. In the editor, the Scene opens the new system only after a save and the reload of the game data, and the result tells it. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `NameTaken` | `name_taken` | Another system has the nickname or its FLHash. |
| `PathInUse` | `invalid_value` | The game data, a lower mod or the active mod has the file of the nickname. |
| `MapPosRange` | `invalid_value` | A place outside 0 to 15. |
| `LikeNoFile` | `invalid_value` | The template system has no file. |
| `LikeNoSun` | `invalid_value` | The template system has no sun, and `sun` gives no archetype and star. |
| `SunType` | `invalid_value` | The archetype of `sun` is not of the type `SUN`. |

`connection_create` takes `kind`, `from` and `to`. Each end names its system. Without `object`, the end is a new object. With `object`, the end is an existing jump gate or jump hole of the system without a partner. The tool then writes only its `goto` line. The other members of such an end give `invalid_argument`.

A new end gets its lines, its nickname, its name, its position and its traffic zone as "Jump connections and gate locks" of `docs/MOD_FORMAT.md` tells. The result gives `pair`, `traffic_zones`, the `loadout` and the `pilot` of each end, `routes` and `jump_objects`. `routes` counts the routes of the table of all connections that the edit adds, makes shorter, makes longer and removes. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `JumpLimit` | `refused` | A system would have more than 10 jump objects. A hole pair inside one system counts 2. |
| `GateSameSystem` | `invalid_value` | A jump gate pair inside one system. |
| `KindMismatch` | `invalid_value` | The archetype or the existing end is of another kind. |
| `EndPaired` | `invalid_value` | The existing end has a partner that goes back to it. |
| `NameTaken` | `name_taken` | Another object has the nickname of a new end. |
| `EndOtherSystem` | `invalid_argument` | An `obj:` reference of an end names an object of another system. |

When a refusal is about one argument, the `field` of the error names it, for example `to.object`. `JumpLimit` names no argument, because the limit is about the jump objects of a system. The message is the text that the editor shows for the same refusal.

`connection_set_lock` sets `locked` to `none`, `player`, `npc` or `both`. With `pair`, the default, the partner gets the same lock when it goes back to the object. A gate of the game or of a lower mod works too, because the patch of the gate lock file changes. The patch adds and removes only the lock lines of the gates, so the other lock lines of each target game stay (see "Item lists" in `docs/MOD_FORMAT.md`). A player lock gives a warning: the route tables leave out the jump gate or the jump hole, also after a mission unlocks it. A second call with the same lock gives `no_change`. An object that is no jump gate and no jump hole gives `invalid_value` with the detail `NotConnection`.

`get_universe` gives one page of systems in the order of `universe.ini`, and the connections of these systems in the order of each system file. With `system`, it gives one system and its connections. Each connection gives its kind, the object that it goes to, if that object goes back (`pair_ok`), and its lock. `route_files_change` is true when the route tables of the mods differ from the route tables of the game without mods. Ctrl+F5 and an export for a retail game then write the route files, as "Route tables" of `docs/MOD_FORMAT.md` tells.

`get_route` gives the shortest route from `from` to each system that the table reaches, and the systems that it does not reach. `kind` picks the table: `all`, `gates` or `holes`. The tables leave out each jump gate and each jump hole that is locked for the player. OpenLancer Play computes its own routes, so these tables show what the retail games read.

`trade_lane_create` makes the rings, the end names and the lane zone, as "Trade lanes" of `docs/MOD_FORMAT.md` tells. Each end is a point (`start`, `end`), an object of the system (`start_near`, `end_near`), or both. Give the object by its nickname or by its `obj:` reference, as for the `object` of an end of `connection_create`. An end at an object and without a point goes on the line toward the other end. Its distance from the object is the `solar_radius` of the archetype of the object plus a clearance. A zone with damage at that place, for example the death zone of a sun, moves the end out of the zone. An end without `start_name` or `end_name` takes the name of its object.

Without `rings`, the lane gets one ring for each 7500 m of length, plus one. With `zone: false`, the tool makes no lane zone, and the lane has no lane traffic. The result gives `rings` in order, `zone` and `spacing`. A ring inside a zone with damage or inside an object gives a warning. A spacing outside the retail range of 5165 to 9445 m also gives a warning. Give the lane zone its encounters with `scene_set_encounters`.

`trade_lane_insert_ring` takes `after` or `before`, not both. `before` takes only the first ring of a lane. The new ring takes the links of its place and copies the lines of its neighbor. Without `position`, it goes in the middle between two rings, or one spacing beyond the end. A ring without a position needs `position`. At an end, the end name moves to the new ring, and the lane zone follows the new end. The result gives `ring`, its `place` in the lane from 1, and the ring `count`.

`trade_lane_repair` finds the rings of the lane of a ring from their links and from their places on the line. It sorts them along the line, writes their `prev_ring` and `next_ring` lines again, and moves the end names to the two end rings. The positions stay. A ring without links joins the nearest lane whose line passes it. A lane with good links gives `no_change`. The result gives `rings` in the new order.

`trade_lane_delete` always needs `confirm: true`. The question names the lane by its first ring and gives the ring count. It also names the lane zone that goes with the rings, or tells that no lane zone goes. To delete one ring and relink the lane, use `delete_items` (see "The edit tools").

`get_trade_lane` gives the lane of any ring. Each ring row has its position and the distance to the next ring. `start_name` and `end_name` give the text that the HUD shows and the value of the `tradelane_space_name` line. `zone` is null when no lane zone covers the first and the last ring. `problems` gives the problems of the lane checks on the rings. It also gives the problem of each lane zone that does not cover the lane, for example after the move of an end ring with `set_fields`.

The refusals of the trade lane tools are:

| Detail | Error | Cause |
|---|---|---|
| `LaneRings` | `invalid_value` | A ring count above 100, or a spacing outside 1000 to 20000 m. The message gives the length of the lane, the spacing of the ring count and the ring counts that fit the length. |
| `LaneEnd` | `invalid_argument` | An end without a point and without an object. Or two ends at objects that are too close for the clearance, so that the rings pass each other. |
| `LaneEndName` | `invalid_argument` | An end without a name and without an object with a name. |
| `LaneArchetype` | `invalid_value` | `like` is not a trade lane ring, or the profile has no ring archetype. |
| `NotLaneRing` | `invalid_value` | The object is not a ring of a trade lane. |
| `BeforeNotFirst` | `invalid_value` | `before` names a ring that is not the first ring of its lane. |
| `LaneNotLine` | `invalid_value` | The rings of the lane do not stand on one line, so the repair cannot sort them. |
| `NameTaken` | `name_taken` | Another object has the nickname of the new ring. |
| `NameInvalid` | `invalid_value` | An INI line cannot hold `nickname`, for example a nickname with a `;` or a line break. |
| `FieldValue` | `invalid_value` | An object without a position: `start_near` or `end_near` without a point, a ring without a position for an insert without `position`, or a ring of a repair. |
| `ItemNotFound` | `not_found` | `start_near` or `end_near` names an item that is not an object, for example a zone. Or it gives a nickname that no object of the system has. |
| `EndOtherSystem` | `invalid_argument` | `start_near` or `end_near` names an object of another system. |

When a refusal is about one argument, the `field` of the error names it, as for `connection_create`. A ring count below 2 gives `invalid_argument` with the detail `BadArgument` before the plan runs, because the input schema of `rings` has the minimum 2.

In `edit_batch`, a step of these edit tools gives the result of its edit, without `system`, `pair`, `rings` and the other parts above. The `adds` of the step name the new items. So a batch can make a system, a gate pair to it and a lane from the new gate. The `start_near` of `trade_lane_create` names the gate that `connection_create` made in an earlier step.

### The base tools

These tools make a new base, set the market, the characters and the rooms of a base and read the bases of the edit view. They work in both hosts. They are in the group Scene.

`base_create` is one Undo step, also when it changes `universe.ini`, `mBases.ini`, `news.ini`, the market files, a system file and the text of the mod. `base_set_market` is one Undo step, also when it changes more than one market file. `base_set_characters` is one Undo step, also when it changes `mBases.ini`, a system file and the text of the mod. `base_set_rooms` is one Undo step, also when it changes the base file, room files, `mBases.ini`, `universe.ini` and the text of the mod. Each one can be a step of `edit_batch`. A later step can name the new base.

| Tool | What it does |
|---|---|
| `list_bases` | Lists the bases in the order of `universe.ini`, also a new base before the save. The intro bases of the main menu are not in the list. |
| `get_base` | Gives one base with its parts, its completeness and its problems. |
| `base_create` | Makes a new base of the active mod from a template base. See "Make a new base with an agent" for the parts that it makes. |
| `base_set_market` | Sets the goods that a base sells and buys, and their prices. It works on each base, also a base of the game. |
| `base_set_characters` | Adds, replaces and removes the bar characters and the dealers of a base that the active mod adds. It also sets the faction that owns the base. |
| `base_set_rooms` | Adds rooms of other bases to a base that the active mod adds, removes rooms and sets the start room. The doors follow the rooms. |

`list_bases` takes the filters `system`, `text`, `has_rooms`, `kind` and `active_mod_only`. `text` reads the nickname and the name. `has_rooms` keeps the bases that have each room of the list. `kind` is `station` for a base whose start room is Deck, `planet` for Cityscape or Planetscape, and `other`. `active_mod_only` keeps the bases that the active mod adds.

Each row of `list_bases` gives the name, the system, the kind, the rooms and the origin. It also counts the characters, the goods and the objects that dock with the base.

`get_base` takes a nickname or a `base:` reference. It gives the base file, the start room and each room. A room has its file, its dealers, its virtual rooms, its places for ships for sale, its doors and its cutscene scripts. It also has its spots for the characters of a base scene (see "Base scenes"). Each spot has its name, its position and its rotation in degrees. It also has the position and the rotation of a camera that looks at a character at the spot. `shared` is true when another base uses the same room file. A change of such a file changes each of these bases.

`get_base` also gives the `[MBase]` of the bar data with its faction and its difficulty. Each character has its role, room, faction, voice and name text.

The market rows of `get_base` come from each market file, in load order. `kept` marks the line that the games keep for each good. The result also gives the objects that dock with the base, the named object and the terrain lines.

`completeness` gives the seven steps of a base. These are the universe entry, the base file, the start room, the rooms, the characters, the market and the dock object. A missing step gives what is missing, why the step is necessary and the item to go to. `problems` gives the problems of the base checks, as "The save gate" of `docs/MOD_FORMAT.md` tells.

`base_create` takes `nickname`, `system`, `template` and `name`. The nickname has 1 to 31 letters, digits or `_`, and starts with a letter. A mission condition holds at most 31 characters of a base nickname. The nickname cannot start with `intro`, because the OpenLancer engine shows such a base in the main menu.

`rooms` picks the rooms of the template that the base keeps, and `start_room` the room where the player lands. `characters` is `template`, `dealers` or `none`. `local_faction` sets the faction that owns the base and the reputation of each new dock object. `market` is `template`, `none` or the nickname of another base whose market the base copies.

`dock_object` makes the object that docks with the base. For a station, give `position`. `archetype` gives a station archetype with a docking sphere, and without it the station has the archetype of the dock object of the template. For a planet base, give `planet` for a planet of the system, or `archetype` and `position` for a new planet.

`fields` of `dock_object` gives more keys of the new station or the planet, as `set_fields` takes them. The tool sets them after the lines of the template, in the same Undo step.

`ring` gives the docking ring of the planet. Without `ring`, the ring copies the ring of the template, at the same height above the surface. Without `dock_object`, no object docks with the base. The result then gives the problem of the base checks in `new_problems`.

The result gives `base`, `file` and `dock_object`. Only a planet base also gives `ring`, the new docking ring of its planet. `select` is the dock object, or the base without one. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `NameInvalid` | `invalid_value` | A nickname that starts with `intro`, or a nickname of `dock_object` that an INI line cannot hold. The input schema refuses another form with `invalid_argument`. |
| `NameTaken` | `name_taken` | Another base has the nickname or its FLHash, an `[MBase]` has the nickname, or another object has the nickname of `dock_object`. |
| `ReferenceNotFound` | `not_found` | `system`, `template` or `market` names an item that the edit view does not have. |
| `FieldValue` | `invalid_value` | `name` has only spaces, or `local_faction` names a faction that the list `faction` does not have. |
| `IntroTemplate` | `refused` | The template is a scene of the main menu. |
| `NoBaseFile` | `refused` | The template has no base file with rooms. |
| `RoomUnknown` | `invalid_value` | `rooms` names a room that the template does not have. |
| `StartRoomNotKept` | `invalid_value` | The start room is not one of the rooms that the base keeps. |
| `NoSystemFile` | `refused` | The system of a dock object has no file that takes edits. |
| `DockArchetype` | `invalid_value` | An unknown archetype, a station archetype without a docking sphere, or an archetype of another type. |
| `NotAPlanet` | `invalid_value` | `planet` is not a planet of the system, or another base uses it. |
| `DockPlace` | `invalid_argument` | A new station, a new planet or a new ring without a position. |

When a refusal is about one argument, the `field` of the error names it, for example `dock_object.archetype`. An error of a key of `dock_object.fields` has the error of `set_fields`, and its `field` names the key, for example `dock_object.fields.loadout`. The message is the text that the editor shows for the same refusal.

`list_values` gives the parts of one base with the argument `base`. The list `room_of_base` gives the rooms of its base file, and the list `character_of_base` gives the characters of its `[MBase]`. Each other list refuses `base`. `get_system` gives each base whose `system` line names the system, also a new base before its dock object. Then it gives the other bases that an object of the system names. `find_references` on a `base:` reference also gives the mission lines that name the base.

In `edit_batch`, a step of `base_create` gives the result of its edit, without `base`, `file`, `dock_object` and `ring`. The `adds` of the step name the new base first.

`base_set_market` takes `base` and changes the `marketgood` lines of the base. The games keep the last line of a good at a base (see "Markets" in `docs/MOD_FORMAT.md`). So a line of a lower layer changes through a later line of the active mod in the same market file. A line of the active mod changes in its place.

- `copy_from` copies the market of another base first: the line that the games keep for each good, into the market file of that line.
- `goods` gives one row for each good: `good`, `transaction` (`buy_and_sell`, `buy_only` or `sell_only`), `price_multiplier`, `min_stock`, `max_stock`, `rank` and `reputation`. A value that the row does not give keeps the value of the line. A new line gets the default value that the help of the member gives.
  - A `buy_only` row without stock values sets both stock values to 0, also on a line that the base has.
  - A `buy_and_sell` or `sell_only` row without stock values on a line in the buy-only form sets the stock values of a new line. So a copied buy-only line of a ship package becomes a sale with one ship.
  - On a line in the buy-only form, `rank` and `reputation` have no effect. A row that gives them gets a warning.
- `replace` removes each good of the base that `copy_from` and `goods` do not give.
- `price_scale` multiplies the price multiplier of each copied and named good, or only of the goods of one `category`: `commodity`, `equipment` or `ship`. It does not change a ship package. It needs `copy_from` or `goods`. To scale the prices of the base itself, set `copy_from` to the same base.
- `remove` gives the goods that the base stops selling. A line of the active mod goes. For a line of a lower layer, the tool writes the buy-only form. For a hull good, it writes the price multiplier 1, so the ship costs the price of the hull good.

The price of a ship comes from the market line of its hull good, not of its ship package. A row that gives the `price_multiplier` of a ship package gets a warning that names the hull good. The tool adds no buy-only lines for the ship packages that the base does not sell. They change nothing in the games.

The result gives the changed, added and deleted `[BaseGood]` sections. `new_problems` gives the new problems of the base checks. Examples are more ships than the ship dealer shows, or goods without their dealer. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `ReferenceNotFound` | `not_found` | `base` or `copy_from` names a base that the edit view does not have. |
| `ItemNotFound` | `invalid_value` | A row names a good that the goods files do not have. The `field` names the row, for example `goods[2].good`. |
| `FieldValue` | `invalid_value` | A price factor of 0, or a `price_scale` without `copy_from` and `goods`. Also a row whose values after the good all have their default values, because the games skip such a line. The input schema refuses a value outside its range, for example a reputation of 2, with `invalid_argument`. |
| `RepeatedGood` | `invalid_argument` | One good is in two rows, or in `goods` and in `remove`. |
| `EditItems` | `limit` | More rows in `goods`, or more goods in `remove`, than the limit "Items of one edit" (200 by default). |
| `NoChange` | `refused` | The call changes no line. |

`base_set_characters` takes `base` of a base that the active mod adds. It changes the characters of the bar data of the base in `mBases.ini`, and it can set the faction that owns the base.

- `add` gives one row for each new character: `role`, `room`, `faction`, `look_from`, `head`, `body`, `accessory`, `voice` and `name`. `role` is `bartender`, `trader`, `equipment` or `ship_dealer` for a dealer at a fixed place, or `crowd` for a character of the bar crowd. Without `faction`, the character has the faction that owns the base.
- `look_from` names a character whose look and voice the new character copies. It takes a `sec:` reference from `get_base`, or the nickname of a character of `mBases.ini`. A part that the row gives takes the place of the part of that character. Without `look_from`, the row gives `head`, `body` and `voice`. The hands then come from a character with the same head, else with the same body.
- `name` is the name of the person. For a dealer, the tool writes a name text of three lines: the name of the faction, the title and the name of the person. The title is the name of the base and the word of the role, for example "Harbor Rock Bartender". A character of the crowd gets two lines, as the bar crowd of the game has. These are the name of the faction and the name of the person. Without `name`, the character gets the name of the person of `look_from`.
- A dealer takes the place of the character of the fixture of its role in its room. The old character goes when no other line names it. When the room has no such fixture, the tool takes the place and the idle script of that role from another base. That base has the same room file, or a room file with the same scene.
- A character of the crowd gets a `room` line and an `npc` line in the `[BaseFaction]` of its faction. A faction without a `[BaseFaction]` at the base gets a new one. Its weight is the largest weight of the faction rows of the base, or 1 when the base has none. For each character of the crowd, the games pick a faction row by its weight. So the new faction shows as often as the faction of the largest row.
- A room without an `[MRoom]` gets a new one with a crowd density. An `[MRoom]` without a crowd density gets one. The density is the number of the characters of the crowd in the room. The games show no crowd in a room without a density.
- `remove` gives the characters that go: their nicknames or their `sec:` references. Their fixture lines and their crowd lines go as fixes.
- `local_faction` sets the faction that owns the base in the `[MBase]`, and the `reputation` of each dock object. A base without an `[MBase]` gets one.

Each new `[GF_NPC]` goes before the `[MRoom]` sections of the block. The retail games show no character for a fixture that names a character after it. The tool changes only the sections of the block of the base. So two new bases with an `[MRoom]` Bar each keep their own bar.

The result gives the new and the changed sections, the characters that go and the fixes. `new_problems` gives the new problems of the base checks. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `LowerBase` | `refused` | The base is a base of the game or of a lower mod. In this version, the tool changes the characters only of a base that the active mod adds. |
| `RoomUnknown` | `invalid_value` | The `room` of a row is not a room of the base. The `field` names the row, for example `add[1].room`. |
| `FieldValue` | `invalid_value` | A value that its list does not have, or a `look_from` that is not a character. Also a character of `remove` that the base does not have, or a row without `faction` when no faction owns the base. |
| `NoFixturePlace` | `refused` | A dealer row for a room without a fixture of its role. No other base with the same room file or scene has a place for that role. |
| `NoLook` | `invalid_argument` | A row without `look_from` that does not give `head`, `body` and `voice`. The game does not show a character without a body or a voice. |
| `NoName` | `invalid_argument` | A row without `name`, when `look_from` gives no name. |
| `RepeatedRole` | `invalid_argument` | Two rows add a dealer of one role to one room. |
| `ReferenceNotFound` | `not_found` | `base` names a base that the edit view does not have, or `look_from` names no character. |
| `EditItems` | `limit` | More rows in `add`, or more characters in `remove`, than the limit "Items of one edit" (200 by default). |
| `NoChange` | `refused` | The call changes nothing. |

`base_set_rooms` takes `base` of a base that the active mod adds. It changes the rooms of the base file of the base, and the doors follow the rooms. Each door of the base then leads to a room of the base.

- `add` gives one row for each new room: `room` and `from`. `from` names another base that has the room, for example the ship dealer room of another station. It must be of the kind that the base has before the call. No other room of the base can show the room as a virtual room. The room also cannot show another room of the base as a virtual room. Many stations show their dealers inside the deck, so such a station cannot get a ship dealer room.
- The new room keeps the room file of `from` when no door must change. Else it gets a copy of the file in the folder of the mod. In the copy, a door to a room that the base does not have goes. A door to the start room of `from` leads to the start room of the base instead. This applies only when the two start rooms are of one kind, for example a cityscape and a planetscape. A door that sets a virtual room that its room does not have goes too.
- The start room of the base gets a door to the new room. The door is a copy of the door to the room in the start room of `from`. Without such a door, the door gets the usual name of a door to that room in the retail rooms, for example `IDS_HOTSPOT_SHIPDEALER_ROOM`. A room without either gives `refused`, because the player cannot walk to it.
- The dealers of the room come with it, as `base_create` copies them. Each one is a new character before the `[MRoom]` sections of the block, with a name of three lines. The room gets a new `[MRoom]` at the end of the block. When a scene of the room shows a `$terrain_*` template, the base gets the `terrain_*` line of `from`.
- `remove` gives the rooms that go. A room goes with its `[MRoom]` sections and with the characters that stand only in it. Their crowd lines go as fixes. Each door to the room goes. A room file of the active mod that only the removed rooms use goes too.
- A room in `remove` and in `add` is a replace. The old room goes with its characters, and the room of `from` comes in its place. The `[Room]` keeps its place and names the room file of the new room. The doors to the room stay, except a door that sets a virtual room that the new room does not have.
- `start_room` sets the room where the player lands. It must be a room of the base after the change. The start room goes only with a new `start_room` or with a replace. The kind of a base comes from its start room, as `list_bases` tells. A `start_room` that changes the kind gives a warning, because a later call can then add rooms only from a base of the new kind.
- The doors keep a way from the start room to each room and back. A remove or a new start room can cut the way to a room that the start room reached before. The start room then gets a door to that room. A room that the player can enter and that has no way back gets a door to the start room. This applies to a new room, and to a room that had a way back before the call.
  - Such a door is a copy of a door of the rooms of the base, the old start room first. Else it gets the usual door name. A room that needs a door without a door name gives `refused`.

A room file changes in its place only when the active mod adds it in its folder for this base only. Else the room gets a copy of the file at `DATA\MODS\<mod id>\BASES\ROOMS\<base>_<room>.ini`, and the `[Room]` names the copy. The result lists each copy and each changed door in `fixes`. A mod in the OpenLancer repo gets no copy, because the content scan cannot tell a copy from a retail file.

The result gives the new and the changed sections, the sections that go and the fixes. `new_problems` gives the new problems of the base checks. To replace a room, give it in `remove` and in `add` of one call. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `LowerBase` | `refused` | The base is a base of the game or of a lower mod. In this version, the tool changes the rooms only of a base that the active mod adds. |
| `RoomUnknown` | `invalid_value` | A room of `remove` that the base does not have, or a `room` that `from` does not have. Also a `start_room` that is not a room of the base after the change. The `field` names the part, for example `add[1].room`. |
| `RoomExists` | `invalid_value` | The base already has a room with the nickname of `room`, or `from` is the base itself. |
| `RepeatedRoom` | `invalid_argument` | Two rows add one room. |
| `KindMismatch` | `refused` | `from` is a base of another kind, for example a planet base for a station. |
| `VirtualRoomExists` | `refused` | A room of the base already shows the room as a virtual room, for example the ship dealer inside the deck. Also two new rooms that give one dealer twice, or a new room that shows a room of the base as a virtual room. |
| `StartRoomGoes` | `refused` | `remove` names the start room, `add` does not replace it, and `start_room` gives no other room. |
| `NoDoor` | `refused` | A room needs a door, but no door leads to it in the start room of `from` or in the rooms of the base. The retail rooms have no usual door name for it either. |
| `ReferenceNotFound` | `not_found` | `base` or `from` names a base that the edit view does not have. |
| `EditItems` | `limit` | More rows in `add`, or more rooms in `remove`, than the limit "Items of one edit" (200 by default). |
| `NoChange` | `refused` | The call changes nothing. |

The generic edit tools also work on bases:

- `delete_items` takes `base:<nickname>` of a base that the active mod adds. The delete always needs `confirm: true`, and a preview lists the side effects. The base goes with its `[MBase]` and its child sections, its base file and its own room copies. The `[BaseGood]` sections and the news items of the active mod go too, and so do the texts that only these parts use.
  - A news item that names other bases too loses only the lines of the bases that go. The `dock_with` and `base` lines of the dock objects go as fixes, and the objects stay. The mission lines that name the base show "Missing".
- `delete_items` takes the `sec:` reference of a `[GF_NPC]` of a base that the active mod adds. The character goes with its fixture lines and its crowd lines. These lines are parts of the character, so the call needs no `confirm: true`.
- `rename_item` takes `base:<nickname>` of a base that the active mod adds. It changes the `[Base]`, the `[BaseInfo]`, the `[MBase]` and the market and news lines of the active mod. It also changes the dock lines of the objects in each layer and the mission lines. The base file and the room copies move to the places of the new nickname.
  - A file that another base uses stays, and the `[BaseInfo]` of a base file that stays gets the new nickname in place. The text key of the name stays. The rename needs `confirm: true` when it changes mission lines. The result gives the old and the new `base:` reference.
- `set_fields` takes `base:<nickname>` for the lines of the `[Base]`, and the `sec:` references of the parts of a base. The `file` line of a `[Base]` gives `refused`, as the `file` line of a `[system]` does, because a change moves all rooms of the base.
- `set_text` on `base:<nickname>` changes the name of the base and of each dock object with the same text key. The games link a base to its object only when both have the same name id, so the key stays one key. The result names each other section in a warning. `set_text` on such a dock object keeps the key of the base too.
  - To change the name of a new base, call `set_text` on `base:<nickname>` with the field `name`.
  - A number in the `ids_name` of the dock object (`set_fields`) or a raw edit breaks the link. No object with `base = <nickname>` then shows the name of the base. The base checks warn that the trade lists of the game skip the base.
  - To link the objects again, call `set_text` on `base:<nickname>` with the field `name`. Each object with `base = <nickname>` in the system of the base then gets the name key of the base. This applies only when the active mod adds or sets the `ids_name` of the object. An example is the planet that `base_create` gives the name of the base. The result names each of them in a warning, and the warning of the base goes to `fixed_problems`.
  - An object with the name of the game or of a lower mod keeps its name. While an object shows the name of the base, the other objects keep their names too.
- `duplicate_items` refuses a base with the detail `BaseCopy`. Use `base_create` with the base as the template.

A delete and a rename warn about save games. A save game that ended at the base does not find the base after the edit. The refusals of a delete and a rename are:

| Detail | Error | Cause |
|---|---|---|
| `LowerBase` | `refused` | The base is a base of the game or of a lower mod. In this version, the editor deletes and renames only a base that the active mod adds. It deletes a character only of such a base. |
| `NameInvalid` | `refused` | The new nickname breaks the rule of a base nickname, or starts with `intro`. A nickname that differs only in letter case gives it too. |
| `NameTaken` | `name_taken` | Another base has the new nickname or its FLHash, or an `[MBase]` has the new nickname. |
| `ReferenceNotFound` | `not_found` | The reference names a base that the edit view does not have. |

### The nebula and field tools

These tools make nebulae and asteroid fields, give one its own file and delete an unused file. They also cut and change holes, and change the sections, the asteroids and the mining loot of a file. They set the nav map look of an area too.

The tools work in both hosts. They are in the group Scene. Each tool is one Undo step, also when it changes a system file, a nebula or field file and the text of the mod. Each one can be a step of `edit_batch`. A later step names the new item by the nickname of its zone.

A nebula or an asteroid field is a `[Nebula]` or an `[Asteroids]` section of a system file. Its zone holds its place, its shape and its size, as a Transform does in Unity. Its file holds its look and its holes. Two or more items can use one file, as Unity renderers share a material.

| Tool | What it does |
|---|---|
| `scene_create_volume` | Makes a nebula or an asteroid field in a system from a template, with its zone and its file. |
| `scene_make_volume_unique` | Gives one nebula or asteroid field its own file in the active mod. The other items keep the old file. |
| `scene_cut_hole` | Cuts a hole in nebulae and asteroid fields of one system. Each file gets one hole line for a new zone or a zone of the system. |
| `scene_set_hole` | Changes the values of one hole, or removes the hole and keeps its zone. |
| `scene_set_volume_section` | Sets, adds or removes one section of the file of a nebula or an asteroid field. |
| `scene_set_field_asteroids` | Sets the asteroids in each cube of an asteroid field and its moving asteroids. |
| `scene_set_field_loot` | Sets the mining loot of an asteroid field. |
| `scene_set_map_look` | Sets how the nav map shows a zone, a nebula or an asteroid field. |
| `scene_delete_volume_file` | Deletes a nebula or field file of the active mod that no nebula or asteroid field uses. |

`get_item` with a `nebula:` or `field:` reference gives the volume view (`volume`):

- `kind`, `name`, `info`, `origin` and `read_only_reason`. The name and the infocard are the texts of the zone.
- `fields`: the keys of the `[Nebula]` or `[Asteroids]` section, for example its `zone` line and its `file` line, with their origins and their problems. So a `file` line that names no file shows here.
- `zone`: the `zone:` reference, the shape, the size line and the `extent` in meters. The extent is the width, the height and the depth along the axes of the zone. The zone also gives its position, its rotation, its edge fraction, its nav map look by name (`map_look`) and its nav map color (`map_color`). A zone with a hole bit has the look `hole`.
- `file`, `file_origin` (`base`, `lower_mod` or `active_mod`) and `shared_by`: the other items that use the file, with their systems. A patch of the active mod does not give the file, so a patched retail file has the origin `base`.
- `sections`: each section of the file without the holes, in file order. Each section has its `sec:` reference for `set_fields`, its id, its plain label and the keys that have lines. Each key has its plain label, its lines, its origin, `retail_reads`, `play_reads` and its problems. `index` gives the place of a section when the file has two sections of its type.
- `holes`: each hole with its zone and the shape, the size and the extent of the zone. Each hole also gives its values by the names of the hole tools. `inside` tells where the center of the hole is in the zone of the item: `inside`, `fade_band` or `outside`. The retail games skip a hole of a nebula outside its zone. `roles` gives the other roles of the zone, for example `trade_lane`.
- An asteroid field also gives `asteroids` with the `cube` rows and the `dynamic` rows, and `loot` with its rows and `drops_loot`. `drops_loot` is false when the field has no moving asteroids, because only they drop loot.
- `shapes` gives the shapes of the shape files with their textures. `render` gives what OpenLancer Play draws: the most cube places and the far asteroids of a field, or the most outer puffs of a nebula. `cube_places` is none when the host cannot count the cubes.
- With `include_raw`, `raw` gives the INI text of the section and of its file.
- `problems` gives the problems of the section that name no key, and the problems of the holes.
- `include_used_by` has no effect, because no line names a nebula or a field. Get the zone of the item for the lines that name the zone.

`get_system` gives `volumes`: one row for each nebula and asteroid field with its zone, its file, `shared` and `own_file`. A `nebula:` or `field:` reference finds the item through its zone. So an item whose system file has no zone of its key has its `sec:` reference. `list_items` takes `contains`, a point in meters. It gives the zones, nebulae and asteroid fields whose zone holds the point, as OpenLancer Play finds it. The row of a zone that is a hole gives `hole_of`: the nebulae and fields whose file names the zone as a hole.

`scene_create_volume` takes `system`, `kind` and `template`. The template is a `nebula:` or `field:` reference of any system. `openlancer://catalog/volume-templates` gives good templates.

- `file: copy`, the default, makes a new file of the active mod at `DATA\MODS\<mod id>\SOLAR\NEBULA\<name>.ini` or `DATA\MODS\<mod id>\SOLAR\ASTEROIDS\<name>.ini`. The file has the sections of the file of the template. It has no holes and no loot of a zone, because these name zones at the place of the template. The result warns about them. `file_name` gives the name without `.ini`. Without it, the name is `<system>_<template stem>_<n>` in lowercase.
- `file: share` uses the file of the template. A later change of the file changes each item that uses it.
- Without `zone`, the tool makes a new zone at `position`. `shape`, `size`, `rotation` and `nickname` give its parts. Without them, the zone gets the shape and the size of the zone of the template, and no rotation. Its nickname is then the next free `Zone_<system>_nebula_<n>` or `Zone_<system>_field_<n>`.
- The new zone also gets the other keys of the zone of the template. Examples are the nav map look and color, the music, the space dust, the damage and the population keys such as `density`. It gets no encounters, no factions and no keys of a trade lane or a path. The population keys have no effect until the zone gets encounters.
- `zone` gives a zone of the system to hold the item. Only a new zone takes `position`, `shape`, `size`, `rotation`, `nickname` and `fields`.
- `name` and `info` give the texts of the zone. They go into the strings of the active mod. `map_look` sets the nav map look and keeps the other bits of the zone. `fields` gives more keys of the new zone. A key that the tool writes itself gives `invalid_argument`, and the error names the argument to use.

The result gives `volume`, `zone`, `file` and `new_file`. `adds` names the new zone and the new item, and `select` is the new item. In `edit_batch`, a step gives the result of its edit, without these four parts. The refusals are:

| Detail | Error | Cause |
|---|---|---|
| `NotAVolume` | `invalid_value` | The template is not a nebula or an asteroid field. |
| `KindMismatch` | `invalid_value` | The template is of the other kind. |
| `TemplateIncomplete` | `invalid_value` | The template names no file that exists, or the system of the template has no zone of the template. |
| `ZoneHolds` | `invalid_value` | The zone holds an item of the kind already. A zone holds one nebula and one asteroid field at most. |
| `ShapeNotAllowed` | `invalid_value` | A nebula takes only a sphere or an ellipsoid. No retail nebula has another shape, and OpenLancer Play draws no cloud for it. An asteroid field takes no ring. |
| `NoFileName` | `invalid_argument` | `file_name` with `file: share`. |
| `NeedsPosition` | `invalid_argument` | A new zone without `position`. |
| `NewZoneOnly` | `invalid_argument` | An argument of a new zone with `zone`. |
| `NameTaken` | `name_taken` | The active mod has a file with the name, or another item has the nickname. |
| `NameInvalid` | `invalid_value` | A nickname that an INI line cannot hold, or a nickname of more than 63 characters. The game reads at most 63 characters of the zone of a nebula or a field. |
| `FieldValue` | `invalid_value` | A size that does not fit the shape, or a name or an infocard of spaces only. |
| `ItemNotFound` | `not_found` | `zone` names a zone of another system. |
| `SystemNoFile` | `refused` | The system has no file that takes edits. |

`scene_make_volume_unique` takes `ref` and an optional `file_name`. The new file is a copy of the file of the item, and the item names the copy. The other items keep the old file. The copy keeps each hole and each loot zone of the system of the item. A hole or a loot zone of another system that uses the file goes, and a warning names them. An item without other users still gets the file, so a mod can stop the patch of a retail file.

A file of the active mod that only the item uses gives `no_change` with a note. The result gives `volume`, `file` and `new_file`. `NotAVolume` and `TemplateIncomplete` give `invalid_value`, and `NameTaken` gives `name_taken`.

`scene_delete_volume_file` takes `file`, the install path of a nebula or field file of the active mod. One Undo gives the file back, and the save removes the file. The result names the file in `file` and in `files`. `deletes` holds item references only, so it does not name the file. A deleted file has no patch text, so `patch` of a preview with `with_patch` does not show it.

A file that an item uses gives `refused` with the detail `FileInUse`, and the message names the items. Another file gives `invalid_value` with the detail `NotOwnFile`. The editor deletes only the nebula and field files that the active mod makes.

The other tools take nebulae and asteroid fields too:

- `duplicate_items` takes `volume_files`: `share`, the default, or `copy`. With `share`, a warning names the file that each copy uses, and a note names the ways to a separate file. With `copy`, each copy gets its own file, and a note names the new files. `volume_files` without a nebula or a field to copy gives `invalid_argument`.

  With `copy`, a plain hole zone of the system gets a copy with only the keys of a hole, and the offset moves it too. A hole of a zone with another role leaves the new file, and a warning names it. Another role is a trade lane, a nebula, an asteroid field, encounters or damage.
- `delete_items` deletes the section of a nebula or a field, and its zone stays. A note names the nav map look that the zone keeps, and `scene_set_map_look`. A file of the active mod that no item uses after the delete stays, as Unity keeps a material asset when its last user goes. A note names the file and `scene_delete_volume_file`. The save warns about such a file too.
- `scene_transform` takes a `nebula:` or `field:` reference and moves, turns and sizes its zone. An item whose system has no such zone gives `invalid_value` with the detail `VolumeNoZone`. The message names the item by its `sec:` reference.
- `set_text` with a `nebula:` or `field:` reference sets a text of the zone, for example with the field `name`, `info` or `ids_name`. A nebula or an asteroid field has no text of its own. An item whose system has no such zone gives `VolumeNoZone`.
- `rename_item` with a `nebula:` or `field:` reference renames the zone, and each line that names the zone changes too.

#### Holes and the nav map look

A hole is a zone of the system that the file of a nebula or an asteroid field names in its `[Exclusion Zones]` section. Each hole starts with an `exclusion` line, and the lines after it give its values. A file with two or more users gives the hole to each of them.

`scene_cut_hole` takes `refs`, the `nebula:` and `field:` references of one system. `list_items` with `contains` gives each nebula and field at a point. Give both when a nebula and a field cover the place. The tool takes one place for the hole:

- `zone`: a zone of the system. Give no part of a new zone with it. A zone without a nav map look gets the hole bit of each kind of item, and keeps its other bits. A zone with a look keeps its bits, and a note names `scene_set_map_look`.
- `around`: an object of the system. The new zone has its center at the object. Without `size`, it is a sphere with a radius of 3000 m, as the station holes of Li01.
- `position` and `size`: the center and the size of a new zone. `shape` and `rotation` give its other parts. The default shape is a sphere.

A new zone gets the nickname `Zone_<system>_hole_<n>`, or `nickname`. It gets the lines of the hole template of the rule data after its place: the hole bits, `visit` and `sort`. A nebula hole also gets `edge_fraction` and the nav map color of the nebula. The hole values are:

| Argument | Line | Kind | What it does |
|---|---|---|---|
| `fog_far` | `fog_far` | nebula | The fog distance in meters inside the hole. A larger value gives clearer space. |
| `wall` | `zone_shell` | nebula | The model of the visible wall at the edge of the hole, from `list_values` with the list `zone_shell`. A wall that is not in the list refuses, because the game crashes when it draws it. |
| `wall_scale` | `shell_scalar` | nebula | The size of the wall as a share of the size of the hole, from 1. |
| `wall_opacity` | `max_alpha` | nebula | The highest opacity of the wall, from 0 to 1. |
| `wall_tint` | `exclusion_tint` | nebula | The color of the wall, each value from 0 to 255. |
| `remove_billboards` | `exclude_billboards` | asteroid field | True removes the far asteroids in the hole. |
| `remove_dynamic_asteroids` | `exclude_dynamic_asteroids` | asteroid field | True removes the moving asteroids in the hole. The retail games read it only for a sphere or an ellipsoid hole. |
| `empty_cubes` | `empty_cube_frequency` | asteroid field | The share of empty cubes in the hole, from 0 to 1. |
| `billboard_count` | `billboard_count` | asteroid field | The number of far asteroids in the hole. |

Each file gets one hole at the end of its `[Exclusion Zones]`, with the lines in the retail order. A file without the section gets it. The wall values need `wall` in the same hole. The retail games give a wall value without a wall to the wall of an earlier hole in the file, or ignore it.

An item whose file names the zone as a hole already does not change, and a note names `scene_set_hole`. When no item changes, the result is `no_change`. Two items with one file give one hole. The result gives the hole zone in `zone`, in `select` and in `adds` or `changes`. `changes` names each nebula and field that uses a changed file, also when only its file changed. `files` gives each changed file.

`scene_set_hole` takes `ref`, the `zone:` reference of a hole and `action`. `set`, the default, changes the hole values that the call gives. A given value replaces its line, and a new line goes to its retail place. `clear` lists the values to remove, so that the game uses its default. A null value counts as a missing argument, so a value goes only through `clear`.

A clear of `wall` also needs a clear of each wall value of the hole, as Unity keeps a component that another component needs. A file can name a zone in more than one hole, and each such hole gets the change.

`remove` removes each hole of the zone in the file of the item, and the zone stays. A zone that keeps a hole bit gives a note that names `scene_set_map_look`. The note comes only when no other nebula or field of the system names the zone as a hole. The result of `scene_set_hole` gives `volume`, `zone` and `file`.

The hole tools edit a file that other items can use. Such a change gives `needs_confirmation`. The message names the file and the other items, and tells you to ask the user or to call `scene_make_volume_unique` first. A preview gives the same text in its warnings, and `shared_by` names the other items with their systems. When the user agrees, call the tool again with `confirm: true`.

A hole names a zone of one system, so a file with users in two systems refuses. Call `scene_make_volume_unique` first.

The refusals of `scene_cut_hole` and `scene_set_hole` are:

| Detail | Error | Cause |
|---|---|---|
| `NotAVolume` | `invalid_value` | A reference is not a nebula or an asteroid field. |
| `TemplateIncomplete` | `invalid_value` | The item names no file that exists. |
| `NebulaHoleShape` | `invalid_value` | A hole of a nebula is not a sphere. The retail games log a data error for another shape. |
| `OwnZone` | `invalid_value` | `zone` is the zone of an item that uses a file of the hole. Such a hole covers the whole item. |
| `OtherSystem` | `invalid_value` | An item and the place of the hole are in two systems. |
| `NeedsPlace` | `invalid_argument` | The call gives no place or two places, a position without a size, or a zone with a part of a new zone. |
| `WrongKindValue` | `invalid_argument` | A hole value of a nebula for an asteroid field, or the other way. The error names the value. |
| `WallValueNeedsWall` | `invalid_argument` | A wall value without a wall in its hole, or a clear of the wall that leaves wall values. |
| `SharedAcrossSystems` | `refused` | The file has users in two systems. |
| `NotAHole` | `invalid_value` | `scene_set_hole`: the file of the item does not name the zone as a hole. |
| `SetAndClear` | `invalid_argument` | `scene_set_hole`: the call gives a hole value and also lists it in `clear`. |
| `ValueMissing` | `invalid_argument` | `scene_set_hole`: a set without a value and without `clear`. A remove with values gives `BadArgument`. |
| `ItemNotFound` | `not_found` | `zone` or `around` names no zone or no object with a position of the system. |
| `NameTaken`, `NameInvalid` | `name_taken`, `invalid_value` | The nickname of the new zone. |
| `FieldValue` | `invalid_value` | A size that does not fit the shape, or a `wall` that is not in the list `zone_shell`. |

`scene_set_map_look` takes `ref`: a `zone:`, `nebula:` or `field:` reference. With a `nebula:` or `field:` reference, the tool changes the zone of the item. `look` sets the texture of the area on the nav map, and the other bits of the zone stay. The looks are `rock`, `debris`, `ice`, `lava`, `nomad`, `crystal`, `mines`, `badlands`, `nebula`, `none` and `hole`. `crystal` shows the ice texture.

`hole` draws the area black. It sets the hole bit of each kind of item whose file names the zone as a hole. A zone that no hole names gets both bits. Each other look and `none` remove both hole bits, so the nav map stops drawing the area black.

`color` sets the nav map color of the nebula look, `property_fog_color`. A color without the nebula look gives `invalid_argument` with the detail `ColorNeedsNebula`. A call without `look` and `color` gives `invalid_argument` with the detail `ValueMissing`. The tool changes only the system file, so it does not ask. The result gives the zone in `changes` and in `select`.

#### Sections, asteroids and mining loot

`scene_set_volume_section` takes `ref`, `section` and `action`. The section ids are the ids that `get_item` gives:

| Kind | Ids |
|---|---|
| nebula | `fog`, `exterior`, `clouds`, `nebula_light`, `background_lightning`, `dynamic_lightning`, `lightning`, `texture_panels` |
| asteroid field | `field`, `cube_rotation`, `band`, `asteroid_billboards`, `texture_panels` |

The holes, the moving asteroids and the mining loot have tools of their own. No game reads `[properties]`, and OpenLancer Play does not read the band of a hole. So `set_fields` changes these sections.

`set`, the default, changes the keys of `fields` and adds the section when the file does not have it. `fields` takes the value forms of `set_fields`, one line for each key, and `null` removes a key. The schema of each key checks its value, as for `set_fields`. A value that a list check refuses still applies, and the result gives the problem in `new_problems`.

The engine has no schema for `[Lightning]`, because only the retail games read it. So the tool checks the values that the retail games read: one number for `gap`, `size` and `duration`, and three numbers for `color`. `set_fields`, the Inspector and the save checks use the same check. The retail games read one `[Lightning]` of a nebula file. So a patch of a lower file adds or changes that one section, as for the other sections.

`shapes` gives the shapes of `exterior` or `clouds` with their weights, at most 8. The tool writes one shape line for each row and one weights line in the order of the shapes. `files` gives the shape files of `texture_panels`.

`index` picks one of two sections of a type, from 0. A lower file can also have two, for example two `[NebulaLight]` sections. A patch cannot change one of them, so the tool gives `NotPatchable`. Call `scene_make_volume_unique` first, then give the index.

A new section gets each key that OpenLancer Play needs, unless `fields` gives it. Without such a key, OpenLancer Play drops the nebula or the field. The value is the retail default, or the most frequent retail value when the retail games have no default. `defaults_written` names these keys. A change that gives a section the line that makes such a key necessary also writes the key. An example is the first outer puff shape.

In a whole file of the active mod, a new section goes to its retail place. In a patch of a lower file, it goes at the end of the file. The retail games look up a shape while they read its section. They also tint the band and the far asteroids with the colors of `[Field]` while they read them.

So each section that must come after the new section moves after it, as a delete and a new section. A section before `[TexturePanels]` that gets its first shape moves after the panels too. `fixes` tells each move.

`remove` removes the section. The tool keeps a section that the file needs, as Unity keeps a component that another component needs. These are the fog of a nebula, `[Field]` while cube asteroids or far asteroids need it, and `[TexturePanels]` while a section names a shape. A remove of a section that the file does not have gives `no_change` with a note.

A new fog color also sets the nav map color of the zone of the item, in the same Undo step. `map_color: false` keeps the nav map color. A warning names the zones of the other users of the file, which keep their color. A set of `lightning` gives a note: with a gap above 0, the retail games show no bolt. OpenLancer Play does not read `[Lightning]`.

The refusals of `scene_set_volume_section` are:

| Detail | Error | Cause |
|---|---|---|
| `SectionOfOtherKind` | `invalid_value` | The section belongs to the other kind of file. |
| `FogRequired`, `FieldRequired`, `PanelsRequired` | `invalid_value` | A remove of a section that the file needs. |
| `KeyUnknown` | `invalid_argument` | The section has no such key. The message names its keys. |
| `UseRows` | `invalid_argument` | A key of the shapes, the weights, the shape files or the cube asteroids in `fields`. Use `shapes`, `files` or `scene_set_field_asteroids`. |
| `NoSuchIndex` | `invalid_value` | The file has no section of the type at `index`. |
| `Shapes` | `limit` | More than 8 shapes. The retail games keep 8. |
| `NotPatchable` | `refused` | The file has two sections of the type, and the edit goes into a patch. Call `scene_make_volume_unique` first. |
| `ValueKind` | `invalid_argument` | A remove with values, shapes or files, or a key that `fields` gives two times. |
| `FieldValue` | `invalid_value` | A value that the schema of its key refuses, or a key with more than one line. Also a value of `lightning` that the retail games cannot read, shapes for a section without shapes, or files for another section. |

`scene_set_field_asteroids` takes `ref` of an asteroid field, with `cube`, `dynamic` or both:

- `cube` rows replace the `asteroid` lines of `[Cube]`, and the rotation lines of the cubes stay. Each row has `asteroid`, `position`, `rotation` and `kind`. Each position value is from -1 to 1, a share of half the cube size. The retail games clamp a larger value. `kind` is `rock`, `mine` or `instant_kill`. A mine with the kind `rock` gives a warning, because each retail mine has the kind `mine`.
- `dynamic` rows replace the `[DynamicAsteroids]` sections, one section for each row. Each row has `asteroid`, `count`, `placement_radius`, `placement_offset`, `max_velocity`, `max_angular_velocity` and `color_shift`. A row of an asteroid that the file has already changes that section, so a patch writes only the changed lines. Only these moving asteroids drop mining loot. A field with loot and no working moving asteroid gives a warning.

Each asteroid must be in its list: `asteroid` or `asteroid_mine` for a cube row, and `dynamic_asteroid` for a moving row. Another name gives `invalid_value` with the detail `FieldValue`, and the argument names the row, for example `cube[2].asteroid`. Two moving rows of one asteroid give `RepeatedNickname`. A call without `cube` and `dynamic` gives `invalid_argument` with `ValueMissing`. A nebula gives `invalid_value` with `KindMismatch`. A patch of a file with two `[Cube]` sections gives `refused` with `NotPatchable`.

`scene_set_field_loot` takes `ref` of an asteroid field and `loot`, the rows that replace its `[LootableZone]` sections. An empty list removes the loot. Each row has `zone`, `commodity`, `container`, `count` and `difficulty`. A row without `zone` is the loot of the whole field, and at most one row has no zone. Without `count` and `difficulty`, a row writes one unit and the difficulty 1.

Only a shot of the player that hits a moving asteroid can drop loot in the retail games. Each hit drops with the chance 1 in `difficulty`. The game picks the loot of the first zone in file order that holds the player, else the loot of the whole field. So the zone loot sections follow the order of the rows. A section out of that order moves as a delete and a new section. The retail games do not read the `asteroid_loot_*` keys, but a row of a zone that the file has already keeps them.

OpenLancer Play drops no loot from asteroids, so each result has a note. Check the loot in a retail game. A field without a working moving asteroid gives a warning. The commodity must be in the list `commodity`, and the crate in the list `loot_crate`. Another name gives `invalid_value`, and the argument names the member, for example `loot[0].commodity`.

Two rows without a zone give `invalid_value` with `TwoFieldRows`. A zone of another system gives `not_found`, and two rows of one zone give `RepeatedNickname`. A loot zone in a file with users in two systems gives `refused` with `SharedAcrossSystems`, because a zone is a zone of one system.

These three tools edit a file that other items can use, so they ask as the hole tools do. `shared_by` names the other users. Each result gives `volume` and `file`, and `changes` names each nebula and field that uses the changed file.

### The mission tools

The mission tools change the mission scripts of the active mod with the commands of the mission studio. They work in both hosts. `mission_edit` runs any commands of the mission studio. The trigger tools of "The trigger tools" add and change triggers and their lines with named arguments. `mission_add_item` adds a ship, an NPC or another item of a mission, as "The item tool" tells. `mission_place_prefab` places a behavior prefab, as "The prefab tool" tells. `mission_add_space_cutscene` plays a space cutscene with comm lines, as "The space cutscene tool" tells. `mission_set_link` links a new mission to the story, as "Link a new mission" tells. The generic edit tools rename, delete, copy and change mission items, as "The generic tools on mission items" tells. In the editor, `mission_play` plays a mission from a start, as "Mission play" tells.

`mission_edit` runs a list of commands. Each call is one Undo step with all its commands, as each other edit tool. It takes `preview`, `with_patch`, `if_revision` and `confirm`, as the edit tools do. The result names each item as it is after all commands of the call, as "The edit tools" tells. So a trigger that one call adds and then removes gives no add, no delete and no `select`.

| Argument | What it does |
|---|---|
| `commands` | The mission commands in order. Each command is an object with a `kind`, for example `add_trigger`, `set_condition_value` or `remove_trigger`. The input schema of the tool gives each kind with its fields, and a description of each kind and of each field. A field that is true when the command does not give it has `default: true`, for example `change_references` of `rename_item` and `rename_trigger`. So a rename changes each line that names the item, unless the command gives `change_references: false`. |
| `label` | The label of the Undo step. Without it, the call takes the label of its one command, or "Mission edit". |
| `options` | `reject_new_warnings: true` also refuses an edit that adds a warning. Then a new warning gives the error `new_errors` with the detail `NewWarnings`. A new error gives the detail `NewErrors`. |
| `expect_versions` | The versions of the scripts that the agent read, by install path. When a script has another version now, the call gives `stale_revision` with the detail `ScriptChanged`. |

The input schema gives each command with its help and the value names of each key of a line. So it is large: about 230 KB of JSON. An agent program can send the whole tool list to its model, and then the schema fills a part of the context of the model.

A line of a trigger is an object with its key and its values by name, for example `{"key": "Act_ActTrig", "values": {"trigger": "my_next"}}`. `describe_mission_name` gives the value names of each condition and action. A line can also give its value texts by position in `texts`.

Each command sees the result of the commands before it. So a later command can name a trigger that an earlier command added. When one command refuses, the call changes nothing, and the error names the command, for example `commands[2]`. An error of one field of a command names the field too, for example `commands[0].ship_build_file`. A path of a reference must be an install path. A new script must be under `DATA\MISSIONS`. The `ship_build_file` of `create_script` is an install path in a folder under `DATA\MISSIONS` too, for example `DATA\MISSIONS\MY\npcships.ini`. The result gives the `msn:` reference of a new ship build file in `adds`. `delete_script` takes it, but it is not a script, so read its builds with `get_item`.

`set_mission_link` sets the link of a script in the mission list of the active mod, and `remove_mission_link` removes it. A link starts a new mission outside the 14 story slots. `mission_set_link` runs the same commands with named arguments. The fields of `set_mission_link` have the keys of the list, for example `first_window`, `start` and `base`. `after` takes the `msn:` references of scripts with a link. The offer texts are plain text, and the command puts them into `strings.json`. A value that the game cannot use gives `invalid_value` with the detail `LinkValue`, and the error names the field. An `after` script without a link gives `invalid_value` with `AfterNotLinked`, and a loop gives `LinkLoop`. `delete_script` also removes each link of the script from the list of the active mod, in the same Undo step. A remove of a link that another link waits for applies. The `after` line of the other link stays and shows "Missing", as a line that names a deleted item does. A set with fields replaces each `after` line, so such a line goes. `keep_missing` keeps each "Missing" line that it names at its place, as the Mission link page does. "Mission lists in the editor" in [MOD_FORMAT.md](MOD_FORMAT.md) gives the rules.

`new_ship_build_file` gives a script that exists a new empty ship build file, as "New file..." of the field "Ship build file" in the editor does. The file goes into the folder of the script, for example `DATA\MISSIONS\MY\npcships_2.ini`, and the `npc_ship_file` line of the script names it. The command and the editor use the same check, with the same text.

A name has only letters, digits, `_` and `-`, with at most 64 characters. A name that Windows uses for a device, for example `nul` or `com1`, is not correct in any letter case. A bad name gives `invalid_value` with the detail `NameInvalid`, as the other names of the mission commands do. A path with a file gives `name_taken` with the detail `PathInUse`. A script directly in `DATA\MISSIONS` cannot get its own file, so the command gives `BadPath`.

The builds of the old file do not move. The game looks for the build of a mission ship in the ship build file of its script first. Then it looks in the shared files `DATA\MISSIONS\npcships.ini` and `DATA\MISSIONS\npcships_test.ini`. It does not spawn a ship whose build it does not find.

So each batch that points the line at another file gives a warning, also with `set_item_key`. The warning names the builds that are only in the old file, and the two files. The mission checks do not find this problem, so strict mode does not refuse the batch.

The commands do not change the world files of the missions, for example the pilot files and the encounter files, because encounters and bases use them too. The `npc_ship_file` line of a script can name only a ship build file or a new file. A ship build file is in a folder under `DATA\MISSIONS` outside the encounters folder, and it has only `[NPCShipArch]` sections. The shared ship build file `DATA\MISSIONS\npcships.ini` is also correct. A command that sets the line to another file gives `invalid_value` with the detail `NotShipBuildFile`, and nothing changes. A command in a `command_group` gets the same check.

A command that puts a section other than `[NPCShipArch]` into the ship build file of a script gives `NotShipBuildFile` too. An example is `add_section` with the type `Room`. A new script cannot take the path of a ship build file that a script names. So the ship build file stays a mission file, and the inverse of each edit of it works. A file with a section that is not a ship build is a world file, also when a script names it, so the commands give `WorldFile` for it.

The commands read the mission files again after each command, also in a `command_group`. A command can point the `npc_ship_file` line of a script at another file. Then the old ship build file is a world file for the later commands of the call, unless another script names it. So a later command that changes the old file gives `WorldFile`, and nothing changes. Change the old file first, and then point the line at the other file. The inverse of such a call points the line back first, so it can change the old file again.

The mission tools always run in strict mode. An edit can add an error to a script or to a link of a mission list. Then the tool gives the error `new_errors` with the first new error, and nothing changes. `options` with `reject_new_errors: false` gives `invalid_argument`. A line that a delete or a rename leaves "Missing" does not count as a new error. But the delete or the rename needs `confirm: true`, as in "Preview, confirmation and revision". The other changes that the mission studio asks about need it too. An example is a change of a build in the shared ship build file of the missions.

The mission checks of a script also check each ship build of its ship build file. The ship archetype, the loadout and the pilot of a build must be in the game data, else the game drops a mission ship with the build. The state graph must be one of the words FIGHTER, TRANSPORT, GUNBOAT, CRUISER, NOTHING or PLAYER. `get_item` gives the names of each line of a ship build with its problems.

The problems of a script also give the problems of its links in the mission lists, for example a base that does not exist. A script of the active mod that a link names also gets the script checks of a link, for example a trigger of the accept. "Mission lists in the editor" in [MOD_FORMAT.md](MOD_FORMAT.md) lists the checks. An error of a link of the active mod stops the save.

Strict mode compares the problems of the mission checks before and after the edit. The save gate also has other rules. For example, in a mod that names a retail target, the loadout of a ship build must have an engine. `check` with the scope `mission` does not give the errors of these rules. `check` with the scope `all` gives each error that stops a save, so call it before `save`.

The result gives `inverse`: a mission command that reverts the call. To revert the call after later edits of other items, give the inverse in `commands` of a new `mission_edit` call. The inverse checks each section that the call changed or added. When a later edit changed such a section, the inverse gives `stale_revision` with the detail `SectionChanged`, and nothing changes. `undo` reverts only the last edit of the agent. `row_moves` gives the lines whose place in their trigger changed. Each line comes once, with its row before the call and its row after the call. Each command that adds, removes or moves a line of a trigger adds its moves, for example `set_trigger_start` and `link_triggers` with `before`. `set_trigger_start` and `set_trigger_repeats` remove the old state line and add a new one at the place of a state line, so each line between the two rows moves by one row. A line that the call changes keeps its row. A new line has no row before the call, so it is not in `row_moves`. So an agent can map each `line:` reference that it read before the call to its new row.

Each script has a version. It starts at 1 and grows at each edit, undo and redo of the script. The result of each edit call gives the versions of the scripts that it changed in `versions`. A rename of an object that changes the mission lines that name it gives them too. `list_missions` gives the version and the state of each script. The state `replaced` means that a whole file of a mod gives the script. A new script of the active mod is a whole file, so it has the state `replaced` too, also when the base game has no such script.

`list_missions` and `get_mission` give the slot state of each script in `slot_state`. `story_slot` tells that a story slot loads the script. `linked` tells that a link of a mission list starts the script as a new mission. Then `link` gives the link in the form of the arguments of `mission_set_link`, so a read feeds a change. The offer texts are plain text. `after_missing` gives each nickname of `after` that no link has. `not_linked` tells that the game never starts the script. The problems of `get_mission` include the problems of the link.

With `order: true`, `list_missions` gives the scripts in story order, as the story order of the Missions tab shows them. Then `story_order` gives the parts in order: each story mission, each story window with its new missions, and the scripts without a link. A window part gives its window in `window`, for example `after_m03`, as `first_window` takes it.

The result of a call with `create_script` gives `play`: one plain text for each new script, by its path. The text tells how the game starts the script, and the story stage where `mission_play` and F5 play it. For a script without a link, the text tells to link it with `mission_set_link`. In `edit_batch`, the batch gives `play` with the state after the last step.

`mission_edit` can be a step of `edit_batch`. The strict check of the missions runs once, at the end of the batch. So a step can start a trigger that a later step adds. Each mission step gives its own `inverse` and `row_moves` in `steps`, and the batch gives no inverse. The `row_moves` of a step count from the rows before that step. One undo reverts the whole batch.

One call has at most 100 commands. A `command_group` counts as one command of the 100, and each step of `edit_batch` has its own limit too. One call also runs at most 1000 mission commands in all. This budget counts each command, and each command in a `command_group` at each level. It also counts each command of each mission step of `edit_batch`, and the commands that the trigger tools and the generic tools make. The budget is not a setting, so the editor does not stop for a long time on one call.

A call above the budget gives `limit` with the detail `MissionBudget` and the field `commands`, and nothing changes. In `edit_batch`, the field names the step where the count goes above the budget, for example `steps[10].arguments.commands`. The inverses that the result gives must fit the budget too. A large delete can have a large inverse. The count includes the `command_group` that joins the inverses of a call or a step with more than one mission request. An example is `mission_add_item` for a ship with more keys. When the inverses have more than 1000 commands, the call gives `limit` with the detail `InverseBudget`, and nothing changes.

#### The trigger tools

Each trigger tool changes one trigger or its lines. It runs the commands of the gestures of the mission studio in one request, so the text of the files is the same as after the gesture. Each call is one Undo step and runs in strict mode, as `mission_edit` does. Each tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`. The result gives `inverse`, `row_moves` and `versions`, as the result of `mission_edit` does.

| Tool | What it does |
|---|---|
| `mission_add_trigger` | Adds a trigger to `script` with `condition` and at most 64 `actions`. `starts_with_mission`, `repeats` and `system` set the state lines of the trigger. Each trigger of `started_by` gets an action that starts the new trigger. |
| `mission_set_condition` | Replaces the condition of `trigger`. |
| `mission_add_action` | Adds `action` to `trigger`, before the line `before`, or at the end. |
| `mission_set_action` | Sets each value of `values` in the action `line`, by the name of the value. With `expect_key`, a line with another key gives `stale_revision` with the detail `RowChanged`. |
| `mission_move_action` | Moves the action `line` before the line `before` of its trigger, or to the end. |
| `mission_link_triggers` | Adds a link from the trigger `from` to the trigger `to`. `start` adds `Act_ActTrig`, `stop` adds `Act_DeactTrig`, and `restart` adds both, the stop first. With `remove: true`, the tool removes the lines of the link. |
| `mission_insert_trigger` | Puts a new trigger on the start line `line`. The trigger of the line then starts the new trigger, and the new trigger starts the old target. The `actions` of the new trigger come before its start of the old target. |

A line is `{key, values}` with the value names of `describe_mission_name`, as in `mission_edit`. For example, `{"key": "Cnd_Timer", "values": {"seconds": 3}}` waits 3 seconds. A value is a number, a text, true or false, or a list for a position or a value that repeats.

A line can also give its value texts by position in `texts`, in place of `values`. A line with both gives `invalid_argument`. The editor checks only the form of a line with texts. A key without values, for example `Cnd_True`, needs no values. The editor then writes `Cnd_True = no_params`, as the game data and the mission studio do.

`trigger` and `from` take a `trg:` reference, or the `sec:` reference of a trigger section. `line` and `before` take a `line:` reference, for example `line:DATA\MISSIONS\M01A\m01a.ini#Trigger/my_trigger/3`. `get_trigger` gives the reference of each line. `before` must name a line of the same trigger. `to` and each trigger of `started_by` take a nickname or a `trg:` reference of the same script. A trigger of another script gives `invalid_argument`.

A new nickname has letters, digits, `_` and `-`, with at most 47 characters, and it cannot be a number. Without a nickname, the editor makes a free name, for example `m01a_trigger_3`.

A link to a trigger that does not exist adds an error, so strict mode refuses it. In `edit_batch`, the strict check runs at the end, so a step can link to a trigger that a later step adds. A link from a trigger of a linked prefab instance goes through the output of its prefab, as the link gesture of the graph does. The output then starts the target, and the instance keeps the lines of its prefab. With `remove: true`, the tool takes the target from the output. A trigger of an instance without such an output gives `refused` with the detail `PrefabMember`.

Each other trigger or line that does not exist gives `not_found`, and a trigger also gives the closest names. An error names its argument in `field`, for example `actions[2]` or `values.ship`. The result names each new or changed item in its shortest form: `trg:` for a trigger and `line:` for a line.

This call adds a trigger that the trigger `my_start` starts. The new trigger waits 3 seconds, then spawns a ship:

```json
{
  "script": "msn:DATA\\MISSIONS\\M01A\\m01a.ini",
  "nickname": "my_ambush",
  "condition": { "key": "Cnd_Timer", "values": { "seconds": 3 } },
  "actions": [ { "key": "Act_SpawnShip", "values": { "ship": "my_pirate" } } ],
  "started_by": [ "my_start" ]
}
```

#### The item tool

`mission_add_item` adds one item to `script`. `kind` tells the kind of the item, and `fields` gives its keys. Each call is one Undo step and runs in strict mode, as the trigger tools do. The tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`. The result gives the `sec:` reference of the new item in `adds`, and `inverse` and `versions`.

| Kind | The new item |
|---|---|
| `ship` | A ship, `[MsnShip]`. `fields.npc` must name an `[NPC]` of the script. |
| `formation` | A formation, `[MsnFormation]`. Its `ship` lines name ships that come before it in the script. |
| `npc` | The pilot and the voice of a ship, `[NPC]`. `npc_ship_arch` names a ship build. |
| `ship_build` | A ship build, `[NPCShipArch]`, in the ship build file of the script. |
| `solar` | A solar, `[MsnSolar]`. |
| `loot` | A loot, `[MsnLoot]`. |
| `order_list` | An order list, `[ObjList]`. `steps` gives its orders. |
| `objective` | An objective, `[NNObjective]`. |
| `conversation` | A conversation, `[Dialog]`. |
| `random_encounter` | A random encounter, `[MsnRandEnc]`. |

The fields are the keys of the section, as `get_item` gives them for an item of the same kind. A key that the section does not have gives `invalid_value` with the detail `NotAKey`, and the message gives the keys of the section. A random encounter takes each key, because the encounter reads the keys of its own grammar. The editor checks only the keys of a random encounter that it knows. The value of each field has one of these forms:

- One value: a number, a text, `true` or `false`. For example, `"system": "my_system"`.
- A list of numbers or texts for a position, a rotation or the values of one line. For example, `"position": [0, 0, 1000]` or `"npc_class": ["lawful", "d5"]`. A position or a rotation also takes the text with commas that `get_trigger` and `get_item` give, for example `"position": "0, 0, 1000"`. So an agent can read a line, change one value and write the values back.
- An object of values by name, for a key with more than one value. For example, `"rel_pos": {"heading": 90, "anchor": "my_station", "range": 500}`. `describe_mission_name` does not give the names of the keys of a section. Read the item with `get_item` to see them.
- `{"texts": [...]}`: the value texts by position. The editor checks only the form of the line. For example, `"type": {"texts": ["navmarker", "my_system", "12345", "12346", "0", "0", "0"]}` for an objective. An empty list is a line without values: the editor gives each default value, or refuses a value that the key needs.

The first value of the `type` line of an objective is its form: `ids`, `navmarker`, `rep_inst` or `base`. The form sets the names of the values after it, for example `{"form": "navmarker", "system": "my_system", "text_id": 1, "explanation_id": 2, "position": [0, 0, 0]}`. The resource `openlancer://schema/mission-sections` gives the values of each form in `forms`. To give an objective its own text, add the objective and call `set_text` with the field `type` in one `edit_batch`. An objective needs a type, so a call that adds an objective without a type gives `new_errors`. For example:

```json
{ "steps": [
  { "tool": "mission_add_item", "arguments": { "script": "msn:DATA\\MISSIONS\\MY\\my.ini", "kind": "objective", "nickname": "my_goal", "fields": { "state": "HIDDEN" } } },
  { "tool": "set_text", "arguments": { "ref": "sec:DATA\\MISSIONS\\MY\\my.ini#NNObjective/my_goal", "field": "type", "text": "Destroy the pirate ambusher." } } ] }
```
- For a key that repeats, for example `label`, `cargo` or the `ship` lines of a formation, a list of these forms. Each form is one line. One form without a list is one line too. For a key that repeats with a position, a list of numbers is one position. For example, `"formation_position": [0, 0, 100]` of a random encounter is one line, and `[[0, 0, 100], [0, 0, 200]]` is two lines.
- `null` or an empty list writes no line.

The tool writes the lines in the order of `fields`, with two exceptions:

- The `encounter_type` line of a random encounter comes first, because the encounter reads only the keys after it.
- The `formation` and `ship` lines of a formation come last, because the game can stop when a key of the ship comes after them.

Give the nickname in `nickname`, not in `fields`. The schema gives the ship key `cargo` only one value name, the good. To give the count of the good too, use the texts form, for example `"cargo": [{"texts": ["my_good", "5"]}]`.

A ship needs `fields.npc`, the nickname of an `[NPC]` of the script. Without it, the tool gives `invalid_argument` with the detail `NeedsNpc`. To make the build, the NPC and the ship in one Undo step, use one `edit_batch`. Its steps are `mission_add_item` calls with the kinds `ship_build`, `npc` and `ship`. `mission_edit` with `add_mission_ship` and `new_build` also makes all three.

A ship starts at `position`, or near an object with `rel_pos`, not at both. When a formation of the script names the new ship, the ship goes before the formation in the same Undo step. The game puts only an earlier ship in a formation. The save then places the ship with an `ol.before` line.

`steps` gives the orders of an order list in order, as lines of the 23 directives. An example is `{"key": "GotoVec", "values": {"movement": "goto_cruise", "point": [0, 0, 1000], "range": 100}}`. `describe_mission_name` gives the values of each directive. An order without values, for example `BreakFormation`, gets `no_params`, as the game data writes it. Only the kind `order_list` takes `steps`.

A new nickname has letters, digits, `_` and `-`, with at most 47 characters. A random encounter has at most 31 characters, because the game has room for only 31 characters of that name. A longer name gives `invalid_value` with the detail `NameInvalid`. Without a nickname, the editor makes a free name, for example `m01a_ship_2`.

A script that names no ship build file cannot get a ship build: the tool gives `refused` with the detail `NoShipBuildFile`. The inverse of a new NPC or ship build gives `refused` with the detail `RequiredBy` while a ship or an NPC names it. Remove the ship or the NPC first. The inverse of a new ship that a formation names gives `needs_confirmation`, because the `ship` line of the formation then names a ship that is gone. Call `mission_edit` again with the inverse and `confirm: true`.

This call adds a ship with the NPC `my_pirate_npc` at a position in the system `my_system`:

```json
{
  "script": "msn:DATA\\MISSIONS\\M01A\\m01a.ini",
  "kind": "ship",
  "nickname": "my_pirate",
  "fields": { "npc": "my_pirate_npc", "system": "my_system", "position": [8000, 0, -2000], "label": ["my_pirates"] }
}
```

#### The prefab tool

`mission_place_prefab` places one linked instance of a behavior prefab in `script`, as a drop of the prefab on the graph does. `script` is a mission script. A prefab cannot hold a prefab instance, so a `prefab:` reference as `script` gives `refused` with the detail `PrefabInPrefab`. `prefab` is a `prefab:builtin:` or `prefab:mod:` reference. Each call is one Undo step and runs in strict mode, as the trigger tools do. The tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`. `adds` gives the members of the instance and the `inst:` reference of the instance. A member trigger has its `trg:` reference, and a member item has its `sec:` reference, for example the `[ObjList]` of the built-in prefab Patrol. The result also gives `inverse` and `versions`.

`get_item` with the `prefab:` reference gives the fields, the outputs and the roles of a prefab. Each field gives its `kind` and its `default` rows. A list field also gives its `columns`. A condition field and a lines field give the `keys` that they take.

`fields` gives the values of the fields by field id. A field without a value takes the default of the prefab. The value of a field has the form of its kind:

| Kind of the field | Form of the value | Example |
|---|---|---|
| A value kind, for example `formation`, `trigger` or `number` | One value, or a list of numbers for a position or a rotation | `"ships": "my_wave"` |
| `list` | A list of rows. Each row is an object of values by column id. | `"waypoints": [{"point": [0, 0, 500]}, {"point": [1000, 0, 0]}]` |
| `triggers` | A list of triggers | `"targets": ["my_next"]` |
| `condition` | One condition line | `"spawnWhen": {"key": "Cnd_Timer", "values": {"seconds": 5}}` |
| `lines` | A list of action lines or order lines | `"sides": [{"key": "Act_SetVibe", "values": {"from": "my_ship", "to": "my_other_ship", "attitude": -0.9}}]` |

A line has the form of a line of the trigger tools. A trigger is a nickname or a `trg:` reference of the same script. A list is the form of a value only for a position or a rotation. So a list for a trigger, a name or a number gives `invalid_argument`, also in a column of a list row. `null` gives the field no value, and a field that needs a value then gives `invalid_value`. The editor writes the rows of the record of the instance in their text form, as the Inspector does. The agent never writes that text.

`outputs` gives the triggers that each output of the instance starts, by output id, for example `{"done": ["my_next"]}`. Each trigger then gets a start line in the member of the output.

`id` gives the id of the instance. The names of the members start with the id, for example `my_wave_spawn`. An id has letters, digits, `_` and `-`, with at most 47 characters. Without an id, the editor makes a free id.

A prefab that does not exist gives `not_found` with the closest names. An id in use, or a member name that another section of the script has, gives `name_taken`. A value that the field refuses gives `invalid_value` with the detail `FieldValue`. A value that a line of the game cannot hold gives `invalid_value` with the detail `PatchText`, for example a text with a comma or the number `1e300`. A value in another form gives `invalid_argument`. A field, a column or an output that the prefab does not have gives `invalid_argument` too.

The error names its argument in `field`:

- A value in another form, a column, an output or a trigger of another script: the place of the value, for example `fields.waypoints[1].point`, `fields.targets[0]` or `outputs.done[0]`.
- `FieldValue`: the field, for example `fields.delay`. A bad value in a row of a list field names the field too, for example `fields.marks`.
- `PatchText`: the value or the row, for example `fields.delay`, `fields.marks[0]` or `fields.sides[0]`.
- The game reads only the whole part of some values, for example the point of `GotoVec`. Such a value with a fraction gives `invalid_value` with the detail `TemplateLine` and the field `fields`, because the compile of the prefab finds it. Each other error of the compile names `fields` too.
- The strict check of the whole call gives `new_errors` without a field, for example for an output that starts a trigger that the script does not have.

This call places the built-in prefab Spawn wave. The wave spawns 5 seconds after the trigger starts, and the trigger `my_reward` starts when all its ships are destroyed:

```json
{
  "script": "msn:DATA\\MISSIONS\\M01A\\m01a.ini",
  "prefab": "prefab:builtin:spawnWave",
  "id": "my_wave",
  "fields": { "ships": "my_pirates", "spawnWhen": { "key": "Cnd_Timer", "values": { "seconds": 5 } } },
  "outputs": { "done": [ "my_reward" ] }
}
```

#### The space cutscene tool

`mission_add_space_cutscene` plays a space cutscene in `script`, with optional comm lines. It places the built-in prefab "Play space cutscene with lines" (`spaceCutsceneDialog`), as `mission_place_prefab` does. It also adds a start line for the first trigger of the instance to `after`. Both edits are one Undo step and run in strict mode. The tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`. A batch with `cutscene_create` and this tool makes the script and its mission line in one Undo step.

| Argument | What it does |
|---|---|
| `script` | The mission script. |
| `cutscene` | The `thn:` reference of the space cutscene. The tool writes its INI value in the `Act_CallThorn` line. |
| `anchor` | The object that the `main_object` entity follows: a mission object, a system object or `Player`. |
| `system` | The system of the triggers and of the conversation. The game does not read the system of a trigger, so start the cutscene in this system. |
| `after` | The trigger that starts the cutscene, a nickname or a `trg:` reference. The tool adds `Act_ActTrig` to it. |
| `starts_when`, `start_condition` | `true` (the default) or `condition`. With `condition`, the first trigger also waits for `start_condition`. |
| `anchor_pose` | Moves the anchor to `position`, turned to `look_at`, when the cutscene starts. Both are point forms. |
| `lines` | The comm lines in order: 0 to 20 rows, each with `speaker`, `listener` and `line`. |
| `lines_delay` | The seconds from the start of the cutscene to the first comm line. The default is 1. |
| `ends_when`, `end_condition` | When the trigger with `Act_RevertCam` runs: `auto` (the default), `script_end`, `last_line` or `condition`. |
| `id`, `outputs` | The id of the instance, and the triggers that start when the camera is back, as for `mission_place_prefab`. The output is `cameraBack`. |

The camera of a space cutscene comes back by itself at the end of the script. A camera end before that cuts the shot. So `auto` and `script_end` write a `Cnd_Timer` of the length of the script times 1.15, rounded up. The factor gives a margin, because the clock of a cutscene runs slower at a high frame rate. `last_line` writes `Cnd_CommComplete` of the last comm line. `condition` writes `end_condition`. `ends` in the result gives the condition that the tool wrote.

`anchor_pose` adds an `Act_RelocateShip` line before the `Act_CallThorn` line. Then the start pose of the line is the pose at the cut, so the editor and the game show the same start. The cut hides the move from the player. The anchor must be a ship of the mission. Without `look_at`, the anchor keeps the rotation of its start pose. To move the player, add `Act_MovePlayer` to the trigger of `after` with `mission_add_action`.

Each comm line must be in the voice of its speaker. Else the game plays nothing, and the line ends only when another comm line plays at that time. So a trigger that waits for the line can never start. `get_space_context` gives the voice of each object. `list_values` with the list `comm_line` gives the comm lines, and the detail of each line gives its voice. A row that is not in the voice of its speaker gives `new_errors` with the field of the row, for example `lines[1]`. A new line of the player needs `Act_SendComm` with a voice and a head. Add it after this call with the trigger tools.

Without `lines`, the instance has no conversation. The tool then removes the members `lines` and `dialog` of the instance. The Inspector shows each removed member as an override, with Revert.

The result also gives these warnings:

- `RoomTemplates`: the cutscene has entities with room templates. In space, the game makes none of them.
- `LastLine`: with `last_line`, the lines can end before the end of the script. Then the game cuts the shot.
- The warnings of the point forms of `anchor_pose`, for example `MovingShip`.

The mission checks of the new lines come in `new_problems`. For example, they tell when the anchor is not the player and the script has no `main_object` marker. They also tell when no line spawns the anchor before the cutscene, and when the camera comes back before the end of the script.

The refusals:

- A script without a MONITOR, a CAMERA or a cut at 0 s gives `refused` with the detail `NoMonitor`. In space, the game then shows an undefined view.
- An INI value of the script with more characters than a mission line holds gives `invalid_value` with the detail `PathLength`. The text gives the length.
- `start_condition` without `starts_when` `condition` gives `invalid_argument`, and so does `starts_when` `condition` without `start_condition`. `end_condition` and `ends_when` follow the same rule.
- `last_line` without `lines`, and `lines_delay` without `lines`, give `invalid_argument`.
- `anchor_pose` with the anchor `Player`, or with an anchor that is not a ship of the mission, gives `invalid_argument`.
- Each refusal of `mission_place_prefab`.

This call plays a flyby with one comm line after the trigger `my_arrive`. The escort moves to its start pose at the cut, and the trigger `my_next` starts when the camera is back:

```json
{
  "script": "msn:DATA\\MISSIONS\\M01A\\m01a.ini",
  "cutscene": "thn:DATA\\MODS\\my_mod\\CUTSCENES\\my_flyby.thn",
  "anchor": "my_escort",
  "system": "my_system",
  "after": "my_arrive",
  "anchor_pose": { "position": [0, 0, -2000], "look_at": { "at": "obj:my_station" } },
  "lines": [ { "speaker": "my_escort", "listener": "Player", "line": "my_line_01" } ],
  "outputs": { "cameraBack": [ "my_next" ] }
}
```

The prompt `space_cutscene` gives all steps of a space cutscene with this tool (see "Resources and prompts").

#### Link a new mission

`mission_set_link` sets the link of `script` in the mission list of the active mod, `DATA\MODS\<mod id>\ol_missions.ini`. A link starts a new mission outside the 14 story slots. The tool runs `set_mission_link`, or `remove_mission_link` with `remove: true`. The Mission link page of the editor runs the same commands. Each call is one Undo step and runs in strict mode. The tool takes `preview`, `with_patch`, `if_revision` and `confirm`, and it can be a step of `edit_batch`. The result gives `inverse`, and the version of the script in `versions`.

| Argument | What it does |
|---|---|
| `script` | The `msn:` reference of a script of the active mod without a story slot. |
| `first_window`, `last_window` | The story windows of the start, for example `after_m03` and `after_m08`. Without `last_window`, the last window is `after_story`. |
| `start` | `launch`: the mission starts after a launch from `base`. `jobboard`: the job board of `base` offers the mission, and the mission starts at the accept. |
| `base` | The nickname of the base of the start. |
| `delay` | For a launch: the seconds from the launch to the start, from 0 to 60. The default is 3. |
| `worth_min` | The worth in credits that the player needs. |
| `after` | The `msn:` references of the scripts whose missions must have a success first. Each script needs a link. |
| `offer` | For the job board: `title`, `text`, `briefing`, `icon` from 1 to 6, and `reward`. The texts are plain text. |
| `remove` | `true` removes the link. Then give only `script`. |
| `confirm` | `true` applies a remove of a link that another link waits for. Without it, such a remove gives `needs_confirmation`, and nothing changes. |

The arguments replace all lines of the link. So for a change, give each field again. The first set makes the list a whole file of the active mod, and gives the link the nickname `<mod id>_<file name>`. A later set keeps the nickname and the letter case of the script line. The game finds the list by a scan of `DATA\MODS`, so the mod needs no `[Data]` line for it. The tool puts the offer texts into `strings.json` of the active mod: the title and the text as strings, and the briefing as an infocard.

Strict mode also compares the link checks of the mission lists. A new error of a link, for example a base that does not exist, gives `new_errors` with the detail `NewErrors`, and nothing changes. A new warning of a link comes in `new_problems`, for example a worth at which the next story mission can start first. A link problem that the call fixes comes in `fixed_problems`. "Mission lists in the editor" in [MOD_FORMAT.md](MOD_FORMAT.md) lists the checks.

A remove of a link that another link waits for is not a new error, and neither is a delete of its script. The `after` line of the other link stays and shows "Missing". The game keeps that link, but it never starts its mission. The remove needs `confirm: true`, as each delete that leaves "Missing" lines does. The result names each such line in `missing`, and `new_problems` gives the error L04 of the line. A later `mission_set_link` of the other link writes only the `after` scripts that it gets, so the line goes.

An error of a link of the active mod stops the save. To correct the other link, set it again without the missing mission, or link the script of the missing mission again. `get_mission` and `list_missions` give the nickname in `after_missing` of the other link. A new `after` line that names a link that the call removed is a new error.

The refusals:

- A script that does not exist and a `prefab:` reference give `not_found` with the detail `ScriptNotFound`.
- A script of a story slot gives `refused` with the detail `SlotScript`. A script that is not a whole file of the active mod gives `refused` with `NotWholeFile`.
- A link in the mission list of another mod gives `refused` with `LowerModLink`. Change that link in its mod.
- A value that the game cannot use gives `invalid_value` with the detail `LinkValue`, and the error names the argument, for example `offer.briefing`. Examples are a last window before the first window, and a job-board start without its title, text, briefing and icon. An offer with a launch start and a delay with a job-board start give `LinkValue` too, because they have no effect.
- A script of `after` without a link gives `invalid_value` with `AfterNotLinked`, and the field names its row, for example `after[1]`. A loop of `after` gives `LinkLoop`.
- `remove` for a script without a link gives `not_found` with the detail `NoLink`. `remove` with a field of the link gives `invalid_argument`.

This call offers a new mission on the job board of `li01_01_base`. The offer stays from the free time after Mission 3 to the free time after Mission 8:

```json
{
  "script": "msn:DATA\\MISSIONS\\MY\\my_rescue.ini",
  "first_window": "after_m03",
  "last_window": "after_m08",
  "start": "jobboard",
  "base": "li01_01_base",
  "worth_min": 12000,
  "offer": {
    "title": "Rescue the miners",
    "text": "Pirates hold a mining crew.",
    "briefing": "Fly to the mine.\nFree the crew.",
    "icon": 6,
    "reward": 12000
  }
}
```

#### The start plan

`mission_start_plan` gives the plan of a play of `script` from `start`, as the Play start page of the editor shows it. It changes nothing. `start` is `mission_start`, or the `trg:` or `sec:` reference of a trigger of the script. `start_place` is `suggested`, `camera`, or `base:` and the nickname of a base. `target` takes only `openlancer` in this version. A play from a trigger in a retail game comes with a later version.

The result gives the plan in `plan`: the status, the kind of the start, the story state, the start place and the setup triggers. It also gives the replay path and the warnings. A plan that cannot start is data: `status` is `refused`, and `reason` tells why. For example, a path to the trigger that passes a trigger without a condition gives `refused`.

A script without a story slot plays as a new mission, and its plan has no `slot`. `host` names the host of the play: `story_slot` with the slot, or `new_mission` with the nickname of the new mission. The `link` of a new mission gives the windows and the start of its link. The agent tools have no start from the link. The Play menu of the editor has it. A script without a link also gives `refused` when a save of the game cannot keep its path. A trigger that the script does not have gives `not_found`. A trigger of another script gives `invalid_argument`. A `prefab:` reference as `script` gives `invalid_argument` too, because a play starts only a mission script.

#### The generic tools on mission items

`set_fields`, `set_text`, `rename_item`, `delete_items` and `duplicate_items` also change the items of a mission script and of the ship build file of a script. Each call runs the commands of the mission studio in one Undo step and in strict mode, as the mission tools do. One call can name items of a system and mission items together. All its commands are then one Undo step. The result gives `versions`, and `inverse` and `row_moves` when the call changed a mission item.

| Tool | Mission references | What it does with them |
|---|---|---|
| `set_fields` | `sec:` of an item, for example a ship, an NPC, a ship build or the `[Mission]` section | Sets each key with the field forms of `mission_add_item`. `null` or `[]` removes the key. |
| `set_text` | `line:`, `trg:` and `sec:` | Puts the text into the `strings.json` of the active mod, and the line gets its placeholder. See below. |
| `rename_item` | `trg:` and `sec:` | Renames the trigger or the item, as F2 does. Each line that names it changes too. |
| `delete_items` | `trg:`, `inst:` and `sec:` | Deletes as Delete in the graph and the Hierarchy does. See below. |
| `duplicate_items` | `trg:` and `sec:` | Copies as Ctrl+D does. A trigger copy gets the name of the trigger with `_2`, `_3` and so on. Each copy goes to the end of its file. |

`set_fields` does not change a trigger, because its lines are conditions and actions: it gives `refused`. Use the trigger tools or `mission_edit` for them. The key line `nickname` gives `refused` too. Use `rename_item` for the name. A key that the section does not have gives `invalid_value` with the detail `NotAKey`, and the message gives the keys of the section. The orders of an order list are not fields: use `mission_edit` with `set_orders`.

With a `line:` reference, `field` of `set_text` is the name of the value, for example `text` of `Act_ChangeState`. With a `trg:` or `sec:` reference, `field` is the key of a line, for example `individual_name` of an `[NPC]`. The tool then sets the first text id of the first line of the key. An item without such a line gets the line in the same Undo step, as the mission studio does. A trigger without such a line gives `invalid_argument`: add the action first. A key without a text id gives `invalid_argument` with the detail `NotTextId`. The message then gives the keys of the item that hold a text id.

`delete_items` deletes a trigger, a prefab instance with its members, and each other item. A mission ship goes with its NPC and its ship build when nothing else uses them. When lines name a deleted item, they stay and show "Missing", and the delete needs `confirm: true`. An `[NPC]` that a ship names and a ship build that an `[NPC]` names give `refused` with the detail `RequiredBy`. The `[Mission]` section gives `refused`. To delete a whole script, use `mission_edit` with `delete_script`.

One `delete_items` call can name an item and an item that its delete removes. Examples are a prefab instance and one of its members, and a mission ship and its NPC. The tool deletes each item one time, as Delete in the graph does. It deletes the prefab instances first, then the triggers, the other items and the ships, and last the NPCs and the ship builds. So the order of the references does not change the result. An NPC that another ship still names gives `RequiredBy`.

Two triggers can have the same nickname. The game runs only the first, and the second has a `sec:` reference with an ordinal, for example `sec:...#Trigger/ol_wave~1`. `delete_items` deletes the second trigger with this reference. `rename_item` and `duplicate_items` find a trigger by its nickname, so they refuse the second trigger with `refused` and the detail `MissionItem`.

`duplicate_items` with `offset` moves no mission copy. The result warns about each mission copy. To move a copy with a position, for example a ship or a formation, use `set_fields`.

Each tool refuses the other mission references with `invalid_argument` and the detail `MissionItem`. Examples are a `label:` reference, a `line:` reference in `delete_items`, and a `msn:` or `act:` reference. The message names the tool for the change, for example `mission_edit` with `remove_action` to delete a line.

Another file under `DATA\MISSIONS` that is not a script and not the ship build file of a script is a world file, for example a pilot file or `formations.ini`. The generic tools take a section of a world file through the commands of the Inspector, so they give the same result as the Inspector. `set_fields`, `set_text`, `rename_item`, `delete_items` and `duplicate_items` take its `sec:` or `list:` reference, for example `list:pilot/my_pilot`. The editor reads the pilot files only for its lists now, so `set_fields` gives `refused` with the detail `ReadOnlySection`, as the Inspector shows these fields read-only. A `line:` or `trg:` reference of a world file gives `refused` with the detail `WorldFile`. `mission_edit` gives `WorldFile` with the same text for each section of a world file, because the mission commands change only the mission files. A shared ship build file, for example `DATA\MISSIONS\npcships.ini`, gives `refused` with the detail `SharedBuildChange` in each tool except `mission_edit`. `mission_edit` changes the lines of a build of this file after a confirmation: `set_item_key` and `set_line` give `needs_confirmation`. Random encounters can use the build, so the agent asks you first. Then it calls `mission_edit` again with `confirm: true`. The mission commands do not rename, delete or copy a build of this file.

### The cutscene tools

The cutscene tools change the cutscene scripts of the active mod with the commands of the Cutscene tab. They work in both hosts and are in the group Cutscenes. The group also has `sound_create`, which makes a sound for a room cutscene (see "Make voices, comm lines and sounds"). Each call is one Undo step. Each tool takes `preview`, `with_patch` and `if_revision`, and it can be a step of `edit_batch`.

| Tool | What it does |
|---|---|
| `cutscene_create` | Makes a new cutscene script, as **New cutscene** does. The script has a scene, the monitor `Monitor`, the camera `Camera_01` and a cut to the camera at 0. `name` is the file name without `.thn`. `kind` is `room` (the default) or `space`. `duration` is the length in seconds, and the default is 10. The result gives `path_length`. |
| `cutscene_add_entity` | Adds an entity to a script, with the records that the game needs for its type. `type` is the entity type, `name` the name of the entity, and `template` its template. `position` is in meters or a point form. `orientation` is three angles in degrees, as the Inspector shows them, or a look-at form. `fields` gives more values. |
| `cutscene_add_event` | Adds an event to a script, as **Add event** of a Timeline row does. `type` is the event type, `time` the time in seconds, and `targets` the names of the target entities. `length` is the length in seconds. `fields` gives more values. |
| `cutscene_add_shot` | Adds a camera shot to a space cutscene: a camera with the space lens, the events that move it, and a cut to it. `kind` is `fixed`, `follow`, `track` or `path`, and `frame` is `anchor` or `system`. `start` and `length` give the time of the shot in seconds. See "Shots of a space cutscene". |
| `cutscene_move_events` | Moves events of one cutscene in time and changes their length, as a drag on the Timeline does. `time_delta` and `length_delta` give the seconds to add. An event without a length has the length 0. |
| `cutscene_set_duration` | Sets the length of a script in seconds, as the duration field of the Inspector does. |
| `cutscene_set_flags` | Sets the flags of one entity, as the flag boxes of the Inspector do. The flags are REFERENCE, LIT_DYNAMIC, LIT_AMBIENT and HIDDEN. A SOUND has SPATIAL in place of LIT_DYNAMIC. The flags that the list does not name go off. |

`kind: space` makes a script that a mission line plays in space. The camera has the lens of the game in space: `fovh` 35, `hvaspect` 1.333, `nearplane` 3 and `farplane` 250,000. The script also has the marker `Mk_main_object` at the origin, with the user property `main_object`. In space, the game moves that marker with the anchor of the line. A new camera of a space cutscene gets the same lens from `cutscene_add_entity`. A script is a space cutscene when an entity has `main_object`, or when an `Act_CallThorn` line plays it.

`path_length` is the number of characters of the INI value of the new script, for example `MODS\my_mod\CUTSCENES\flyby.thn`. A mission line holds at most 47 characters of that value. A script of the kind `space` with a longer value gets the warning with the rule `PathLength`, and the tool still makes it. When the mod id alone leaves no room for a name, the warning has the rule `ModIdLength`. Give the mod a shorter id. A script of the kind `room` gets no such warning.

In `edit_batch`, a step gives the result of its edit, without `path_length`. A call with `preview` gives `path_length` and changes nothing.

A new cutscene goes into the folder `DATA\MODS\<mod id>\CUTSCENES` of the active mod, and a save writes it as a whole file. A name can have letters, digits, `_` and `-`, and at most 64 characters, as in the name field of **New cutscene**. The tool refuses a name that Windows uses for a device, for example `nul` or `com1`, in any letter case. Another name gives `refused` with the detail `NameInvalid`, and the message gives the rule. A name of a cutscene that exists gives `name_taken`, also in other letter case.

A mission line can name the new script before the save. For example, one `edit_batch` with `cutscene_create` and `mission_add_space_cutscene` makes the script and its mission line. An undo of `cutscene_create` removes the file, and the mission line then names a file that does not exist.

Each argument takes one kind of `thn:` reference. `cutscene` takes a script, `entity` takes an entity, and `events` takes events. Another reference gives `invalid_argument`. All events of one call must be in one cutscene. One call names at most 200 events. `targets` of `cutscene_add_event` takes entity names, not references. A reference in `targets` gives `not_found`, because no entity has that name. The message then tells that `targets` takes names.

A cutscene that the editor cannot change gives `refused` with the reason. An example is a cutscene whose THN patch in the active mod has an error.

#### New entities and events

`cutscene_add_entity` takes the entity types of the retail scripts: CAMERA, MARKER, DEFORMABLE, COMPOUND, LIGHT, SOUND, PSYS, MOTION_PATH, MONITOR and SCENE. A new entity gets the records that the game needs for its type:

- Each type except MONITOR and SCENE gets `spatialprops` with the position and the rotation. The default is the origin without a turn. The game does not put a MONITOR or a SCENE at a place, so `position` and `orientation` give `invalid_argument` for them.
- A CAMERA gets the lens of the camera of a new cutscene.
- A LIGHT gets `lightprops` for a directional light that is on, as most retail lights are. Its color is white. Change `lightprops.type` and the other keys with `fields` or `set_fields`.
- A SCENE gets the ambient color 0, 0, 0. No retail script has two SCENE entities, so a second SCENE gives `refused`.
- A MOTION_PATH gets no path. Give the keys in `pathprops.path_data` with `fields`.

`template` is the costume of a DEFORMABLE, the sound of a SOUND or the effect of a PSYS. `list_values` with the list `costume` gives the costumes. A COMPOUND takes as its template the nickname of an item of its category. For example, it takes a solar archetype when `userprops.category` is `"Solar"`, and a ship when it is `"Spaceship"`. So a COMPOUND with a template needs `userprops.category` too. The tool does not write a default category, because the category depends on the template. A template with a character outside ASCII, or with the character U+0000, gives `invalid_value`.

The tool adds a DEFORMABLE without a template and without `userprops.Actor`, and a COMPOUND with a template and no category. The result gives the error in `new_problems`, and the save stops until you correct it. The same is true for a template that names no item of its data list. Such a template is not a refusal of the call.

A name of another entity of the script gives `name_taken`, also in other letter case, because the game finds an entity by its name without letter case. An empty name gives `refused` with the detail `NameInvalid`. A name with a character outside ASCII, or with the character U+0000, gives the same error.

`cutscene_add_event` takes the event types of the **Add event** menu. The resource `openlancer://catalog/thn-events` gives them with the entity types of their targets. Another type gives `invalid_value`, and the message gives the types and names the resource. Each target must be an entity of a type that fits its place, as the target list of the Inspector shows. For example, SET_CAMERA takes a MONITOR, then a CAMERA. START_MOTION takes a DEFORMABLE or a COMPOUND, so a CAMERA gives `refused`, and the message names the types that fit. Too many targets, or a missing second target that the type needs, give `invalid_argument`. A name that no entity of the script has gives `not_found` with the closest names.

The new event gets the usual values of its type, as **Add event** gives them. The time rounds to the 1 ms grid. `length` sets `props.duration` on the 1 ms grid. A SET_CAMERA event has no length, so `length` gives `invalid_value` there. Without `length`, the event has the length of its type, mostly 1 s.

`fields` of both tools takes the THN paths and the value forms of `set_fields`, with the same rules (see "The generic tools on cutscene items"). The tool sets them after it adds the item, in the same Undo step. An error names its field, for example `fields.props.duration`, and nothing changes. The result gives only the add of the new item.

#### Point forms and look-at rotations

A position of `cutscene_add_entity` and of `set_fields` is three numbers in meters, or a point form. A point form is an object that names an item of the unsaved data. The tool writes the numbers of the point and keeps no link, so a later move of the item does not move the entity.

| Form | The point |
|---|---|
| `{ "at": "obj:my_station" }` | The position of a system object. An object of a new system file counts at once. |
| `{ "at": "sec:<mission>#MsnShip/my_escort" }` | The start pose of a mission ship. `MsnSolar` and `MsnFormation` also work in place of `MsnShip`. |
| `{ "at": "thn:<script>#entity/Mk_main_object" }` | The start pose of an entity of the same cutscene. |
| `{ "at": "anchor" }` | The start pose of the anchor of the mission line that plays the cutscene, in the axes of the system. |

`offset` adds meters to the point, for example `"offset": [0, 300, -2000]`. The offset is in the axes of the system. With `"axes": "local"`, the offset turns with the rotation of the item.

The start pose of a mission object and of the anchor comes from the rules of the Space row of the Cutscene tab (see [CUTSCENES.md](CUTSCENES.md)). The trigger of the mission line of the cutscene counts. For example, an `Act_RelocateShip` line in that trigger gives the place of the ship.

The result warns about a point that can be at the wrong place when the cutscene plays:

- `MovingShip`: the point names a mission ship or a formation. The ship moves in the game, and only the anchor moves with the cutscene.
- `MovingAnchor`: the point names the anchor, and the anchor can move before the line plays. The pose of the anchor is exact when an `Act_RelocateShip` line, a spawn line or an `Act_MovePlayer` line puts it there. That line must be in the trigger of the mission line or in a trigger that activates it. `anchor_pose` of `mission_add_space_cutscene` adds such an `Act_RelocateShip` line to the play trigger. A solar and a system object do not move, so they give no warning.

An item that the data does not have gives `not_found` with the detail `PointRef`. Another kind of reference, and an entity of another cutscene, give `invalid_argument`. `anchor` gives `refused` with the detail `NoAnchorPose` when no mission line plays the cutscene, or when no rule finds the start pose of the anchor. So add the mission line with `mission_add_space_cutscene` before a shot of frame `system` that names the anchor. A mission object without a start pose gives `refused` with the detail `NoStartPose`.

A rotation also takes a look-at form: `{ "look_at": <point form>, "up": [0, 1, 0] }`. The entity looks from its position at the point, along its negative Z axis, as the camera of the game does. `up` is the direction of the top of the view, and the default is `[0, 1, 0]`. An `up` that is parallel to the view gives `invalid_value`, and so does a point at the position of the entity. These rotations take the look-at form:

- `orientation` of `cutscene_add_entity`. The rotation looks from `position`. Without `position`, it looks from `spatialprops.pos` of `fields`, else from the origin.
- `spatialprops.orient` of an entity in `set_fields`. The rotation looks from `spatialprops.pos` of the entity. A new `spatialprops.pos` in the same call applies first.
- `props.spatialprops.q_orient` of an event in `set_fields`. The rotation looks from `props.spatialprops.pos` of the event. A new `props.spatialprops.pos` in the same call applies first. An event without that position gives `invalid_value`.

#### Shots of a space cutscene

`cutscene_add_shot` adds one shot to a space cutscene in one Undo step. A shot is a new CAMERA with the space lens, the events that move the camera, and a cut to the camera at `start`. The cut goes from the last MONITOR of the script, because the game shows the view of the last MONITOR. When the script has a SET_CAMERA event at `start`, that event gets the new camera, and the tool adds no second cut. The tool changes only the script and asks for no confirmation.

In space, the game moves only one entity of the script: the entity with the user property `main_object`. That entity takes the pose of the anchor of the mission line in each frame. The other entities stay at their positions in the system, unless an event attaches them to that entity or moves them. So `frame` tells where the camera lives:

| Frame | The points |
|---|---|
| `anchor` | Offsets from the live anchor, in the axes of the anchor: `[x, y, z]`, or `{ "at": "anchor", "offset": [x, y, z] }`. The camera or its path attaches to the `main_object` entity. |
| `system` | Point forms in the axes of the system (see "Point forms and look-at rotations"). The anchor form is the start pose of the anchor. |

The default frame is `anchor` for `follow`, and when `position` or a point names the anchor. Else the default is `system`. A close shot of a moving anchor needs frame `anchor` or a `follow` shot.

| Kind | Frames | Inputs | The camera |
|---|---|---|---|
| `fixed` | `anchor`, `system` | `position`, optional `look_at` | In frame `system`, the camera stands still and does not turn. In frame `anchor`, it keeps its place and its rotation relative to the anchor. With `look_at`, it looks at that point. |
| `follow` | `anchor` | `offset` | Moves and turns with the anchor, as the retail flyby cameras do. `offset` is in the axes of the anchor, for example `[0, 20, 80]` (above and behind). |
| `track` | `anchor`, `system` | `position`, optional `look_at` | Stands at `position` and keeps `look_at` in the frame. Without `look_at`, it keeps the live anchor in the frame. In frame `anchor`, `position` moves with the anchor. |
| `path` | `anchor`, `system` | `points`, optional `look_at` | Moves along 2 to 64 points during the shot. Each row has `point` and an optional `look_at`. A key looks at the `look_at` of its row, else at the `look_at` of the shot, else along the path. |

In frame `anchor`, a `fixed` shot can look only at a point that moves with the anchor: three numbers or the anchor form. `{ "at": "anchor" }` in `look_at` of a `track` or a `path` shot is the live anchor. With `{ "at": "anchor" }` in `look_at`, a `fixed` camera of frame `system` looks at the start pose of the anchor. It does not turn, so the result warns with the rule `FixedLook`.

`camera` is the name of the new CAMERA. The default is the first free name `Camera_<n>`, for example `Camera_02`. A `path` shot also adds the MOTION_PATH `<camera>_path`. A `track` or a `path` shot that looks at a point of the system adds the MARKER `<camera>_target` at that point. A name of another entity of the script gives `name_taken`.

`start` and `length` round to the 1 ms grid. A shot that ends after the end of the script gives `invalid_value` with the detail `ShotEnd`. Give `extend_duration: true` to make the script longer in the same Undo step.

The result selects the camera. `shot` gives the reference of the camera, the frame, the start and the end of the shot, and the references of the new events. The result also gives the warnings of the point forms, for example `MovingAnchor`. In `edit_batch`, a step gives the result of its edit, without `shot`. The `select` of the step names its camera. The resource `openlancer://catalog/thn-events` gives the inputs of each kind in each frame, and the two entities that the game binds in space.

A refusal changes nothing, and its `field` names the argument, for example `points`:

| Code | Detail | When |
|---|---|---|
| `invalid_argument` | `ShotInput` | The kind does not take the frame or an input, or a necessary input is missing. A path with fewer than 2 or more than 64 points also gives it. So does a point of frame `anchor` that is not an offset from the anchor. |
| `invalid_value` | `ShotEnd` | The shot ends after the end of the script, and the call has no `extend_duration: true`. |
| `invalid_value` | `FieldValue` | A start below 0 or a length below 1 ms. Also a look point at the camera, or two points of the path in a row at one place. |
| `refused` | `NoMonitor` | The script has no MONITOR. Add one with `cutscene_add_entity`. |
| `refused` | `NoMainObject` | The shot has frame `anchor` or looks at the live anchor, and no entity of the script has `main_object`. Add a MARKER with the field `userprops.main_object`. |
| `refused` | `NoAnchorPose` | A point of frame `system` names the anchor, and the anchor has no pose. "Point forms and look-at rotations" gives the reasons. |
| `not_found` | `PointRef` | A point names an item that the data does not have. |
| `invalid_argument` | `BadReference` | A point text is not a point form, or it names an item of a kind that has no position. See "Point forms and look-at rotations". |
| `name_taken` | `NameTaken` | The camera, its path or its marker has the name of another entity. |
| `refused` | `NameInvalid` | The camera name is empty, or it is not a THN text. |

#### Times, durations and flags

`cutscene_move_events` rounds each new time and length to the 1 ms grid, as the Timeline does. A move that rounds to the old values gives `no_change` with a warning that tells it. When the lower cutscene has the event and the event has no length there, a length of 0 removes the key `props.duration`. Else the event keeps the length 0. A SET_CAMERA event has no length, as the Inspector shows. So a `length_delta` other than 0 on a SET_CAMERA event gives `invalid_value`, and the message names the event. A time below 0 and a negative length give `invalid_value` too.

`cutscene_set_duration` writes the value as you give it, as the duration field does. A negative duration gives `invalid_value`. A flag that the entity type does not have gives `invalid_value` too. A flags value that the engine cannot read gives `refused` with the reason.

#### Event references and guards

An event reference is `thn:<install path>#event/<index>`. The index is the place of the event in the event list of the script, from 0. An add, a delete and a reorder of an event can change the index of the events after it. So each row of `events` can also give `expect_type` and `expect_time`: the type and the time that the agent read.

When the event at the index has another type or time, the call gives `stale_revision` with the detail `RowChanged`, and nothing changes. The message gives the type and the time of the event now. The agent then reads the cutscene again with `get_cutscene`. With the guards, a replay of the audit log on a copy of the profile changes the same events.

The result gives each new and changed item as it is after the call. So an event reference in `adds` or `changes` has the index after the call. A deleted event has its index before the call, because the script does not have the event after the call. A new script is one add, and `select` names the last new item. A shot of `cutscene_add_shot` selects its camera. The follow mode of the editor selects the new events of a shot, as a Timeline edit does. Each step of `edit_batch` gives its references as they are after that step.

The result also gives the problems of the cutscene checks that the call adds and removes, in `new_problems` and `fixed_problems`. The save stops for each error. The game crashes when it plays a cutscene with an error. The message of an error starts with "The game crashes when it plays this cutscene." The problems of the space checks of the script come in the same lists, as the save gate gives them. A mission line that plays the script in space gives its new problems too. An example is a script without a MONITOR.

A template that names no item of the data lists is a problem too. An example is a costume or an effect that the game data does not have. The message of a template that does not crash the game tells what the scene does without the item. When the lists have the name but the game cannot use the item, the message tells why.

The check reads the data lists with the unsaved edits. So a change of the active mod in the game data that deletes, renames or breaks the item also gives the problem. The result of a call with such a change, for example an INI edit, gives the problems of each cutscene that the save gate checks. These are the cutscenes that the active mod changes. They are also the cutscenes of the edit view that use an item that such a change deletes, renames or breaks. An example is a retail cutscene that the call and the active mod do not change.

`check` with the scope `all` lists each problem of these cutscenes. `save` refuses the save and gives the text of the save gate of the editor. A call that changes only cutscenes gives no problem of another cutscene.

To find these cutscenes, the save gate reads an index of the templates and the clips that each script uses. The index runs each script, so it also finds a template that the Lua text of a script joins from parts, for example with `..`. The server builds the index when it opens the profile. Until the index is complete, the first call after such a change waits for it.

A problem of a cutscene that the active mod does not change has the field `note`. It is the note of the Problems section of the Cutscene page. The note tells that a change of the active mod in the game data causes the problem. To correct it, undo that change, or pick another item or clip.

`check`, `get_cutscene` and the new problems of a call result give the note. The error `save_blocked` adds it one time after the messages of the errors. A fixed problem of a call result has no note, because the call corrected it. A problem of a cutscene that the active mod changes, or that has unsaved edits, has no note either.

`list_values` gives the names of the data lists of the templates:

| Template | Lists |
|---|---|
| DEFORMABLE | `costume` |
| COMPOUND | By the category: `solar_archetype`, `ship`, `petal_room`, `petal_cart`, `petal_prop`, `equipment`, or `asteroid` and `asteroid_mine` |
| PSYS | `effect` and `vis_effect` |

A clip of a START_MOTION event on a character that the game does not have is a problem too: the character does not move. An empty clip is such a problem, so give the clip in the `fields` of `cutscene_add_event`. The clip is the value of `props.animation`. Without this key, the event crashes the game. `save` refuses such a clip with the text of the save gate of the editor. A COMPOUND plays the scripts of its own model, so the check skips a clip on a COMPOUND.

Get the clip names from `list_values` with the list `animation`. The detail of each row is the file of the clip. The list has the clips of the `.anm` files that the `[Animations]` lines of bodyparts.ini name, with the files of the mods. The tools cannot change these lines. The active mod can remove a clip, for example with its own `.anm` file without the clip. `check` and `save` then give the problem of each cutscene that plays the clip, also a cutscene that the active mod does not change.

Each such problem gives the reference of its element. It gives the reference of the script when the problem is about the whole script. It also does so when another entity has the same name, or another event has the same time, type and targets. The active mod causes these problems, so their origin is the active mod. `check` with the scope `all` and the error `save_blocked` name the same references.

`get_cutscene` gives the entities and the events of a script, each with its fields. They come in pages, as the rows of a list tool do: first the entities, then the events. `entity_count` and `event_count` give the numbers of the whole script, and `next_cursor` gives the next page. A large retail script has more than a thousand elements. Use a smaller `limit` when a page is larger than the size limit of a result, or read one element with `get_item`.

`get_cutscene` also gives `plays_in`: the contexts in which the game plays the script. They come from the INI lines with the unsaved edits, so an unsaved mission line counts at once. The headless host gives them too.

| `kind` | The context |
|---|---|
| `room` | A room plays the script. `base` and `room` name the room, and `role` tells how it plays the script, for example `start` or `encounter`. |
| `fidget` | A room NPC plays the `START_MOTION` events of the script. A fixture gives `base`, `room` and the stand marker in `spot`. A fidget without a room comes from `[Char] fidget` or from the generic scripts. |
| `space` | A mission line plays the script in space. `system` is the system of the line, or none when no rule finds it. `trigger` is the `trg:` reference of its trigger, and `main_object` is its anchor. A line gives one context for each of its systems. |

`get_cutscene` also gives `used_by`: each INI line that names the script, in the order of the INI files. Each line gives its `file`, its `section`, its `key` and the `ref` of its section. A mission line gives the `trg:` reference of its trigger. An unsaved line counts at once, and its undo removes it. A retail fidget has more than a hundred lines, so `used_by` gives only the first lines, as many as the default limit of a list. `used_by_total` gives the number of all lines, and `find_references` gives them all in pages.

`find_references` with the `thn:` reference of a script gives each line that names the script one time. `lines` has the INI lines outside the mission scripts, for example a room line or a fidget line. Their `list` is `cutscene`. `mission_lines` has the `Act_CallThorn`, `Act_AddAmbient` and `Act_RemoveAmbient` lines, also the unsaved lines. A path in any letter case and with either slash names the script.

`mentions` gives the files that name the file name of the script as text. A script that no line names gives no lines. The reference of an entity or an event of a script gives `invalid_argument`.

A space cutscene is a script that a mission line plays in space, or a script with an entity that has the user property `main_object`. `space_problems` of `get_cutscene` gives the problems of such a script:

- An error when the script has no MONITOR, no CAMERA or no cut at 0 s. In space, the game shows the view of the MONITOR, so the view is not defined. A script with exactly one MONITOR, one CAMERA and no SET_CAMERA passes, because the game adds the cut at 0 s.
- A warning when the script has more than one MONITOR. The retail games use the last one, and OpenLancer uses another one.
- A warning when a script that plays only in space has SOUND, PSYS or DEFORMABLE entities. The game makes none of them in space. A script plays only in space when no INI line names it, other than a mission line. So a new space cutscene gets the warning before its mission line exists.

The save gate checks these problems for each script that the active mod adds or changes. The error stops the save, and the warnings do not. A script of the lower layer gets no result. A problem that the lower script has too is a warning of the base game. `space_problems` of a room cutscene is an empty list. `check` with the scope `cutscene` gives the problems of the save gate.

`get_item` of an entity or an event of a space cutscene gives `notes`, as the Inspector shows them. A COMPOUND, a DEFORMABLE, a LIGHT, a PSYS and a SOUND get the stand-in note: the game makes no object of them in space. A CAMERA and a START_CAMERA_PROP_ANIM get the note that the game does not use their lens values in space. The notes are information, not problems.

`steps` of `get_cutscene` gives the completeness of a space cutscene, as the panel at the top of its Inspector page shows it. A room cutscene gives none. `done` counts the steps that are done, and `total` counts all steps.

Each step gives its `name`, its `state`, its `reason`, and for a missing step its `detail`, its `go_to` and its `fix`. `go_to` is the reference of the place. It is the element or the script for a step of the script, and the `trg:` reference of the trigger for a mission step. `fix` names the tool that makes the missing step. The steps read the unsaved data, so an unsaved line or trigger counts at once.

| Step | Done when | `fix` of a missing step |
|---|---|---|
| A MONITOR and a camera | The script has a MONITOR and a CAMERA. `is_error` is true. | `cutscene_add_entity` without a MONITOR, else `cutscene_add_shot`. |
| A cut at 0 s | A SET_CAMERA starts at 0 s, or the game adds that cut. `is_error` is true. | `cutscene_add_event` when the script has a camera, else `cutscene_add_shot`. |
| An anchor marker | An entity has the user property `main_object`. | `cutscene_add_entity` |
| A trigger plays it | An `Act_CallThorn` line names the script, and its trigger starts active or another trigger starts it. | `mission_add_space_cutscene` without a line. When nothing starts the trigger, `mission_add_action` with an `Act_ActTrig` line in a trigger that has a system. |
| A trigger ends the camera | Each `Act_CallThorn` line has a later `Act_RevertCam` line, as the mission check of the end of the camera reads it. | `mission_add_space_cutscene` without a line, else `mission_add_trigger`. |
| Comm lines (optional) | A comm line plays after the cutscene line in its trigger, or in a trigger that its trigger starts. | `mission_add_space_cutscene` with `lines` when no line plays the script, else `mission_add_action`. |

A missing optional step counts in `done`. The two view steps are the error of the space checks above.

`list_cutscenes` gives `space`: true for a space cutscene. With `system`, it gives only the scripts that a mission line plays in that system, also an unsaved line. Give the system by its nickname or its `system:` reference. A system that the data does not have gives `not_found`.

In the editor, the Console entry of a cutscene edit links to its element, and follow mode opens the script in the Cutscene tab. "What you see in the editor" tells more.

#### The context of a space cutscene

`get_space_context` gives the facts that an agent needs to place the cameras of a space cutscene. It reads the data with the unsaved edits, so an unsaved mission line, a new system and an unsaved object count at once. The headless host gives it too.

Give `cutscene`. The tool then reads each mission line that plays the cutscene in space, and `use` selects the line that gives the context. A cutscene without such a line gives `refused` with the detail `NoSpaceUse`. Then add the line with `mission_add_space_cutscene`, or also give `script` and `system`, and `anchor` when the anchor is not the player. These three arguments also replace the mission, the system and the anchor of a line. Without `cutscene`, give `script` and `system`, else the tool gives `invalid_argument`. An `anchor` that names no mission object, no system object and not `Player` gives `not_found` with the detail `AnchorNotFound`. The anchor of a mission line can name no object. Then `anchor` has no `kind`.

| Part | What it gives |
|---|---|
| `uses` | Each mission line that plays the cutscene in space, one row for each system of the line. A row gives the trigger, the system, the anchor in `main_object`, and the start pose of the anchor with its `start_rule`. `ends` is the trigger with `Act_RevertCam` that the trigger of the line starts, with its first condition and the seconds of its `Cnd_Timer`. |
| `anchor` | The anchor of the context: its kind, its start pose, its voice and `moves`. |
| `mission_objects` | The ships, solars and formations of the mission in the system, each with its archetype, start pose, `moves` and voice. |
| `nav_points` | The objectives of the mission with a nav marker in the system. |
| `system_objects` | The objects of the system within `radius` of `center`, nearest first, at most 100. The default radius is 20,000 m. `center` is the start position of the anchor, or the origin when the anchor has no start pose. |
| `entities` | The entities of the cutscene with their start poses. `main_object` names the entity that takes the pose of the anchor. |
| `notes` | The rules of the game for a space cutscene, one rule in each line. |

The start pose of an object is its pose at the start of the mission. A line that moves or spawns the object can also give the start pose. `start_rule` tells which data gave it:

| `start_rule` | The data |
|---|---|
| `player_position` | `Act_SetInitialPlayerPos` or `Act_MovePlayer` in the trigger of the line, or in a trigger that starts it. |
| `relocate` | `Act_RelocateShip` in the trigger of the line, or in a trigger that starts it. `anchor_pose` of `mission_add_space_cutscene` writes this line. |
| `spawn` | A line that spawns the object at a position. |
| `mission_object` | The position of the `[MsnShip]` or `[MsnSolar]`. |
| `formation` | The position of the `[MsnFormation]` of the ship. |
| `system_object` | The position of the object in its system file. |

`start_exact` is true when the anchor is at the start pose when the line plays. A relocate, a spawn or an `Act_MovePlayer` line in the trigger of the line, or in a trigger that starts it, gives true. A solar and a system object do not move, so they give true too. Else the anchor can be far from its start pose. A point form `anchor` then gets the warning `MovingAnchor`. A shot of frame `anchor` moves with the anchor, so it is a better choice.

The voice of an object is the voice that the game uses when the object speaks in the mission. A ship talks with the voice of its `[NPC]`, and a formation with the voice of its first ship. A solar and a system object talk with their own voice, and the player with the voice of the player. `moves` is true for the player, and for a ship or a formation that an `Act_GiveObjList` line gives an order list. The positions are in meters. The orientations are three angles in degrees, as `cutscene_add_entity` takes them.

#### The generic tools on cutscene items

`set_fields`, `rename_item`, `delete_items` and `duplicate_items` also change the entities and the events of a cutscene, with the commands of the Cutscene tab and the Inspector. Each call is one Undo step. One call can name cutscene items with items of a system and mission items. A cutscene item is in the group Cutscenes, so these tools refuse it with `not_available` when you clear that group.

| Tool | Cutscene references | What it does with them |
|---|---|---|
| `set_fields` | `#entity/` and `#event/` | Sets each value by its THN path, as the fields of the Inspector do. See below. |
| `rename_item` | `#entity/`, and a whole script | Renames the entity, as its name field does. The event targets and the speakers of the script that name the entity change too. A new cutscene of the active mod gets a new file name. See "Rename and delete a cutscene file". |
| `delete_items` | `#entity/` and `#event/`, and a whole script | Deletes as Delete in the Timeline does. An entity goes with the events that name it. A new cutscene of the active mod goes with its file. See "Rename and delete a cutscene file". |
| `duplicate_items` | `#event/` | Copies the events as Duplicate in the Timeline does. The copies start at the end of the events. |

`set_text` does not change cutscene items. It gives `invalid_argument`, and the message names `set_fields`. A reference of a whole script gives `set_fields` the error `refused`: use `cutscene_set_duration` for the duration. `duplicate_items` gives `refused` for an entity, because the editor has no copy of an entity. Another kind of `thn:` reference gives `invalid_argument` with the detail `CutsceneItem`.

`get_cutscene` and `get_item` give the fields of an element by their THN paths. An entity gives each key of its record, and an event gives each key of its props, for example `cameraprops.fovh`, `spatialprops.pos` and `props.duration`. A record gives the keys in it, at each depth. The name, the type, the template and the flags of an entity are own properties, not fields. So are the time, the type and the targets of an event. Each value has the form that `set_fields` takes. So you can give a field back to `set_fields` as it is, and the call changes nothing.

The game uses the last entity with a name, also in other letter case. Some retail scripts have two entities with one name. The earlier entity then has `read_only_reason` and no fields, because its reference names the later entity. So the edit tools change only the later entity.

The value forms of the THN keys:

| Kind of key | Form | Example |
|---|---|---|
| Number | A number. | `"cameraprops.fovh": 20` |
| Text | A text. | `"props.animation": "Sc_wave"` |
| Yes or no | `true` or `false`. A stored number stays a number, 0 or 1. | `"lightprops.on": false` |
| Vector | Three numbers. | `"spatialprops.pos": [0, 10, -50]` |
| Quaternion | Four numbers: w, x, y and z. | `"props.spatialprops.q_orient": [1, 0, 0, 0]` |
| Rotation | Three angles in degrees, as the Inspector shows them. The file holds a matrix. A value of the matrix within 0.000001 of 0, 1 or -1 becomes that value. | `"spatialprops.orient": [0, 90, 0]` |
| Name | A THN name of the group of the key, or the number of such a name. Another number gives `invalid_value`. A stored number stays a number. | `"lightprops.type": "L_DIRECT"` |
| Bits | A list of the names of the bits that are on, or a whole number. The other named bits of the key go off, so `[]` turns off all named bits. A bit without a name keeps its state. | `"props.event_flags": ["Loop"]` |
| Motion path | `closed`, and one row for each key: a `point`, and an `orientation` (w, x, y and z) when the path has them. A JSON text also sets the path text, for example `"OPEN, {0,0,0}, {1,0,0,0}, "`. That text holds `OPEN` or `CLOSED`, numbers and tables of numbers, with a comma between two items. A number can have a minus sign. A text in quotes, a table in a table, a field, a comment and each other part give `invalid_value`. The editor does not run such a text, and the message tells the rule of a path text. The same rule applies to each new path text of another entity type, in each form of the value (see Other key). | `"pathprops.path_data": { "closed": false, "keys": [ { "point": [0, 0, 0], "orientation": [1, 0, 0, 0] } ] }` |
| Curve | `clsid`, and one row for each point: `time`, `value`, `in` and `out`. | `"props.param_curve": { "clsid": "FreeFormPCurve", "points": [ { "time": 0, "value": 0, "in": 0, "out": 0 } ] }` |
| Turn | `degrees`, and an optional `axis`: an axis name or three numbers. | `"props.spatialprops.axisrot": { "degrees": 90, "axis": "Y_AXIS" }` |
| Other key | Lua text in a JSON text, as the engine reads it. A key that the THN schema does not know has this form too. The text holds one value: a number, a text, a THN name, or a table of them. An operator, a call, a second value and another name give `invalid_value`, and the editor does not run the text. A text that the Lua 3.2 compiler cannot read to its end, a line that starts with `$` and tables in more than 32 levels also give `invalid_value`. The engine reads `pathprops.path_data` of an entity of each type as a path. It also reads the key from a `pathprops` table with list items, for example `{ 1; path_data = "..." }`. So each new path text of a CAMERA, a MARKER or another entity needs the rule of the Motion path row. This rule applies to the key `pathprops.path_data` and to a whole `pathprops` table, with or without list items. Another path text gives `invalid_value`. | `"props.custom": "{ 1, 2 }"` |

A position, `spatialprops.pos` or `props.spatialprops.pos`, also takes a point form. A rotation, `spatialprops.orient` or `props.spatialprops.q_orient`, also takes a look-at form. See "Point forms and look-at rotations".

Only `null` removes the key. A key of a record goes with its own path. A record as a value gives `invalid_argument`. A value of the wrong form gives `invalid_value`, and the message gives the form. A stored value that does not fit its form shows as Lua text, and the same text keeps the value.

A THN file is ASCII. So a text with a character outside ASCII, or with the character U+0000, gives `invalid_value`. This rule applies also to a text in Lua text, and to an escape such as `\200` that gives such a character. A path with such a character gives `invalid_argument`.

Some keys have their own rules, as in the Inspector:

- `time` and `props.duration` move the event, as the time and length fields do. They round to the 1 ms grid, and a time below 0 gives `invalid_value`. A SET_CAMERA event has no length, so `props.duration` gives `invalid_value` there.
- `targets` takes one entity name for each target of the event, for example `["Monitor", "Camera_01"]`. Another number of names gives `invalid_argument` with the detail `TargetCount`, as in `cutscene_add_event`. Each entity must fit the role of its target. A target of the wrong type gives `refused`, and the message names the types that fit. A name that no entity of the script has gives `not_found`.
- `template_name` sets the template of an entity, as the template field of the Inspector does, for example `"template_name": "li_manhattan_shipdealer"`. Get the names from `list_values` with the list of the template (see the table of the lists of the templates above).
- `entity_name` and `type` give `refused`. Use `rename_item` for the name. To change the type, delete the element and add another one.
- The `flags` of an entity give `refused`. Use `cutscene_set_flags`.

`set_fields` takes `expect_type` and `expect_time` for an event reference. `delete_items` and `duplicate_items` take them in the rows of `expect_events`: each row names one event of `refs`. These guards work as the guards of `cutscene_move_events`. A guard for a reference that is not an event gives `invalid_argument`.

A rename of an entity needs `confirm: true` when other data uses the name. An example is the `name` of a `[Camera]` in a room that plays the script as its set script. Another example is a REFERENCE entity with the name in another script of the room. The rename changes only the script, so these uses keep the old name, and the message names them. The tool reads the files of the mod folders on disk for the uses. Its first call after an open or a save reads each INI file.

A new name that another entity has gives `name_taken`, also in other letter case. A new name with a character outside ASCII, or with the character U+0000, gives `refused` with the detail `NameInvalid`. The result gives the rename and the events that the rename changes.

A delete of an entity that events name needs `confirm: true`, as the editor asks. The message names the events with their indexes before the call. One call that deletes more than one entity asks with one message for all of them. The result gives each event with its index before the call, and the reason `cascade`. In `edit_batch`, the message and the result of a step give the indexes before the step.

`duplicate_items` with `time_offset` puts each copy at the time of its event plus the offset, in seconds. A copy at the time of its event has the key of the event, so an offset of 0 gives `invalid_value`. A copy before 0 gives `invalid_value` too. `time_offset` without an event gives `invalid_argument`. An event has no position, so `offset` does not move a copy of an event, and the result warns about each copy.

#### Rename and delete a cutscene file

`rename_item` and `delete_items` take the `thn:` reference of a whole script, for example `thn:DATA\MODS\my_mod\CUTSCENES\my_flyby.thn`. They change only a new cutscene of the active mod: a script with the state "New here". Unity is the model. A rename of an asset keeps its references, and a delete leaves "Missing" references.

- `rename_item` moves the script to the file name of `new_name` in its folder. Give the name without `.thn`. Each line of the active mod that names the script gets the new path in the same Undo step. These are the mission lines, for example `Act_CallThorn`, and the room lines. A line of a linked prefab instance, for example of `mission_add_space_cutscene`, changes through the field `file` of the instance, so the instance stays linked. A line of the lower layer and a line that the editor cannot change keep the old path and show "Missing". Then the call needs `confirm: true`. Another INI line that keeps the old path, without a list check of cutscenes, gets a warning in `warnings`. It does not stop the save. The result gives the old and the new `thn:` reference in `renames` and the sections of the changed lines in `changes`. It gives the lines that keep the old path in `missing`.
- `delete_items` deletes the script. The save deletes its file. Each line that names the script keeps the path and shows "Missing", and the save stops at such a line of the active mod. Another INI line that names the script, without a list check of cutscenes, gets a warning in `warnings`. It does not stop the save. When a line names the script, the call needs `confirm: true`. The result gives the `thn:` reference in `deletes` and the lines in `missing`.
- One undo takes back the file and the lines.
- After a rename or a delete, `list_cutscenes` does not give the old path, also before the save deletes the file.
- In the editor, **Rename** and **Delete** in the row menu of the Cutscenes tab make the same edits. See "The Cutscenes tab" in [CUTSCENES.md](CUTSCENES.md).

The new name must give a path of a new cutscene. A name with other characters, or the same name in another letter case, gives `invalid_value` with the detail `NameInvalid`. A path that a cutscene has gives `name_taken` with `PathInUse`. A space cutscene must fit the path buffer of a mission line. A longer path gives `invalid_value` with `PathLength`. These errors name `new_name` in `field`.

A retail script, a patch and a script of a lower mod give `refused` with the detail `NotNewCutscene`. The message names the state of the script. Use Revert to remove a patch of the active mod. A refusal of `delete_items` names the place of the reference in `refs`, for example `refs[1]`. `find_references` on the script gives the lines that a rename changes and a delete leaves "Missing".

### Save

`save` saves the edits of the active mod into its patch files, as **File > Save** does. In the editor, the save writes its report to the Console, loads the game data again and validates the saved files. The result of `save` then also gives the result of the validation. The oltool host does not validate.

After a save that changed files, the editor loads the game data again. `studio_status` gives `data_load: reloading` until the load ends, and `ready` after it. The first load of a profile also gives `reloading`. The oltool host loads no game data, so it always gives `ready`.

During a load, only `studio_status` runs. Each other call waits until the load ends, because the load fills the game data of the editor. The call then reads the game data of the save. So a view or a play of a system or a base that the save added works after the wait. When the load takes longer than the wait limit of the agent settings, the call gives `busy` with the reason. Call `studio_status` until `data_load` is `ready`, then call the tool again.

A system that you did not save gives `refused` with the detail `NotLoaded`. The load reads only the saved files, so save the mod first. A new object, zone or light of a system that the game data has shows at once, without a save.

The save gate runs first, as in the editor. When the checks find errors, the save stops and writes nothing. `save` then gives the error `save_blocked` with the messages of the first errors. Call `check` to read each error. When a file of the mod changed outside OpenLancer, `save` gives `changed_on_disk` and writes nothing. In the editor, a dialog then asks you to replace the file or to keep it. The agent never replaces such a file. While an export runs, `save` gives `busy` and writes nothing, because the export reads the saved files.

The result gives the written and the deleted files, relative to the folder of the mod. A save does not change the revision `rev`, and it is not an Undo step. The server instructions tell the agent to call `check` before `save`, and to save only when you ask for it.

### The export

`export_mod` exports the saved files of the active mod as packages, as the Export dialog does. It runs the checks of each target, the same-version guard, the write of the packages and the record in the publish history. The packages always go into the default export folder of the mod: `exports\<mod id>\<version>` in the workspace of the profile. The tool takes no folder.

| Argument | What it does |
|---|---|
| `targets` | The target games of the packages. Without it, the export takes each target of `mod.json` that it can make. It can make each retail target with a linked game, and the target `openlancer`, which needs no linked game. In the oltool host, the base folder of the profile is the one linked game. A refusal of a retail target without a linked game tells how to link one in the host. |
| `formats` | The package forms of a retail target: `drop_in`, `flmm` or both. Without it, the export makes both. |
| `replace_version` | Replaces an earlier export of the same version with other game files, as **Replace version** of the Export dialog does. |

The result tells each package and if the export wrote it. `recorded` tells if the publish history recorded the export. An export with a failed package also records the packages that it wrote.

When one form refuses, the other form still exports, and the result tells the refusal. `succeeded` is then false, because the export did not write each package that the call asks for. A mod with a new system exports as a drop-in zip, because the FLMM form refuses a new INI file with mod text. A new mission with mod text gets the same refusal. Give `"formats": ["drop_in"]` to make only the zip.

A mod with a mission list needs the mission plugin for a retail target. Each retail package then carries `DLLS\BIN\olmissions.dll` and its line in `[Initial SP DLLs]` of `freelancer.ini`. `CHECKLIST.txt` in the folder of the version names the plugin with its SHA-256. It also gives each link of the list with its script, its windows and its start. The README of each retail package gives the version and the SHA-256 of the plugin. When the program has no plugin in `tools\olmissions`, the export refuses the retail packages, and the result tells the reason. The export also refuses a mod whose list has a link with `test = true`. The FLMM form adds the line with an operation of its script. It refuses a list or a script of a new mission with mod text, for example an offer text. Then only the drop-in zip carries the new missions. "The plugin line" in `docs/MOD_FORMAT.md` tells more.

A mod with a new base of `base_create` exports in both forms. The drop-in zip holds the base file, the room copies and each merged file. The FLMM form puts the new `[Base]` before the first `[system]` and copies the base file and the room copies. "Bases" in `docs/MOD_FORMAT.md` tells more.

The FLMM form writes each line end of a text as `\n`, as the read-me of FLMM tells. It keeps the quotes of a text plain, as a sample mod of FLMM does. So it holds the names of two or three lines of the copied bartenders and dealers and of `base_set_characters`. It also holds each infocard of the editor, for example the infocard that `scene_place_wreck` writes.

The FLMM form refuses a text with a `)`, because FLMM can end the macro of the text at that character. It also refuses a text with a backslash before the letter n, because FLMM makes a line end of these two characters. The refusal names the text and its section, for example the character. Give `"formats": ["drop_in"]` for such a mod. "FLMM package (preview)" in `docs/MOD_FORMAT.md` tells each limit.

The export refuses unsaved edits, because it uses the saved files. Save first. It also refuses while another export runs, a version that is not safe in a path and a publish history that does not load. A version with the mark "published" always gives the error `guard_conflict`. An earlier export of the version with other game files gives `guard_conflict` without `replace_version`.

The export runs the save gate of the mod first, as `save` does. When the gate finds errors, the export gives `save_blocked` with the detail `Gate` and writes nothing. The message starts with "The export of mod '<id>' stopped." and then gives the messages of the first errors, as the message of `save` does. An example is a patch with `ol.delete` of a costume that an unchanged retail cutscene loads for a DEFORMABLE without `userprops.Actor`. Call `check` with the scope `all` to read each error.

In the oltool host, the save gate checks the mission patches on no target game. The base folder of the profile is its one linked game, and the merge of the profile already checks the patches on that game. `oltool export` without `--game` runs the same gate. In the editor, the gate also checks the mission patches on the linked game of each retail target. To check a mission patch on another game, link that game in the editor, or give its folder to `oltool export --game`.

An export can take minutes. A client that asks for progress gets a progress notification at each step, before the result of the call. The time limit of an export is 10 minutes. When the call stops before the write, for example at a cancel of the client, the export writes nothing. A write that started always goes on to its end, and the publish history records it. While an export of the agent runs, the Export dialog and the Mods window wait for it. **File > Save** also writes nothing while an export of the agent runs, and the Console tells why.

### The publish checklist

`publish_checklist` gives the steps of the publish checklist of the active mod, as the Mods window and `oltool publish --json` give them. Each step is done, or tells what is missing and why. The checklist reads the saved files, so it does not count unsaved edits. The result then has a note. The tool changes nothing, so it also works while you pause the agent edits. A mod with a mission list and a retail target gets a recommended item: the retail packages carry the mission plugin. Name the plugin and its SHA-256 on the mod page. The README of each retail package gives them.

### Play

`play` and `play_stop` work only in the editor host. `play` starts the game in OpenLancer, as the Play menu does.

| Argument | What it does |
|---|---|
| `start` | `space` for a point in a system, or `base` for a dock at a base. |
| `system`, `position`, `orientation` | The start in space: the system, the point, and the heading of the ship in degrees, as the `rotate` key holds it. The Scene must show the system, because Play checks the start point with the shapes of the Scene. When a planet, a station or a death zone holds the point, Play moves the start out of it. |
| `base` | The base of a start at a base. |

A play of an agent never saves on its own. When the active mod has unsaved edits, the editor asks you to save them, with the buttons "Save and continue" and "Cancel". Cancel gives the agent the error `refused`, and Play does not start. The setting "Auto-save and continue when an MCP agent starts Play" skips the question. When the call ends before you answer, for example at its time limit, the question closes as Cancel does. "Agent Play" in [PLAY.md](PLAY.md) gives each case.

While a game runs, `play` gives `refused`, and the agent calls `play_stop` first. The Play menu closes the running game instead. `play` also gives `refused` with the detail `StartBlocked` when the checks of the Play menu refuse the start. An example is a system that the game data does not have. These checks are the same for the menu and the agent.

A start at a new base that the edit view has and the loaded game data does not have gives `refused` with the detail `SaveFirst`. The game data gets the base only after the save. The agent asks you to save, waits until `studio_status` gives `data_load: ready`, and then calls `play` again.

When Play saves the active mod, the save gate runs first, as for `save`. When the save stops, `play` gives `save_blocked` or `changed_on_disk`, and the game does not start. A second play request of an agent gives `busy` until the earlier request ends, because one dialog shows the question. Without an open profile, `play` gives `not_available`, as the tools that read the profile do. `play_stop` also works without a profile.

`play_stop` stops the game of Play in OpenLancer, else the game of a play copy, as Shift+F5 does. It also stops a mission play. It gives what it stopped and the state of Play. A play and a stop are not Undo steps.

#### Mission play

`mission_play` plays one mission script in OpenLancer from a start. It works only in the editor host. It takes the arguments of `mission_start_plan`: `script`, `start`, `target` and `start_place`. So `mission_start_plan` with the same arguments gives the plan of the play first. A script without a story slot plays as a new mission. `target` takes only `openlancer` in this version.

The rules of `play` apply to `mission_play` too:

- The play never saves on its own. When the active mod has unsaved edits, the editor asks you first, and Cancel gives `refused`. The setting "Auto-save and continue when an MCP agent starts Play" skips the question.
- When the call ends before you answer, the question closes as Cancel does.
- One dialog shows the question for both tools. So a second request of either tool gives `busy` until the first request ends.
- When the save gate stops the save of Play, the tool gives `save_blocked` or `changed_on_disk`.
- Without an open profile, the tool gives `not_available`. `mission_play_trace` also works without a profile.

These cases are special to `mission_play`:

- While a mission play runs, the game starts again at the new start, as F5 does. While another play runs, the tool gives `refused`, and the agent calls `play_stop` first.
- When the plan of the start cannot start, the tool gives `refused` with the reason of the plan. A trigger or a script that does not exist gives `not_found`, and `field` is `start` or `script`. The editor does this check again after you answer the question.
- The play never changes the play start of the script in your settings. F5 still plays your play start.
- The player gets the ship of the Ship field of the play start of the script, as with F5. Without a pick in the field, the player gets the ship of the profile. "The Play start page" in [MISSIONS.md](MISSIONS.md) tells about the field. When the edit view does not have that ship package or its ship, the tool gives `refused` with the reason.
- When you clear the group Missions or the group Play, the tool gives `not_available`.

The result gives the state of Play, the start, the kind and the name of the start, the host, and the warnings of the plan. Play makes the plan from the saved script. When the saved script does not have the trigger of the start, the game plays the mission start, and `start` is `mission_start`.

`mission_play_trace` gives the trigger changes of the mission of the OpenLancer game, oldest first: each trigger that starts, runs or stops. It works only in the editor host, and it changes nothing. Each change has a sequence number in its play, its time in seconds and the `trg:` reference of its trigger. The number of the play grows at each start of a game and at each start again of a mission play.

The reference gives the name of the trigger now. When you rename a trigger after the game loaded the mission, the trace gives the new name. This is also true after an undo or a redo of the rename. So `get_trigger` and the mission tools find the trigger of each change. Play saves before it starts the game, so at the load the game has the names of the editor. Play > Restart the mission does not save. After a rename that you did not save, the game then loads the old name again, and the trace gives the old name.

| Argument | What it does |
|---|---|
| `play` | The play number of the last result, or 0. Another number than the current play gives all changes of the current play. |
| `since` | Give only the changes after this sequence number. Use the sequence of the last change of the previous result. A value above 0 needs `play`. Without `play`, the tool gives `invalid_argument`. |
| `limit` | The most changes of the result. When the play has more changes, `more` is true. Call the tool again with the play number of the result as `play` and the last sequence as `since`. |

The result also gives the state of Play, the mission and its script. `dropped` gives the number of changes that the game dropped because its queue was full. While only the game of a play copy runs, the result has no changes, because that game sends no changes to the editor. `game_runs` is then true.

For a new mission outside the story slots, `mission` is the nickname of the new mission. Sometimes the editor cannot find the script of the mission. An example is a random mission of the job board. Then the result has no `script`. Each change then gives the nickname of its trigger.

#### Images of the game

`play_capture` gives an image of the running game of Play in OpenLancer, as the player sees it. The game hides its debug windows for the frame of the image. It works only in the editor host, and it changes nothing. So it also works while you pause the agent edits. The previews of the editor do not run the mission orders. So an image of the game is the only true image of a mission shot, a comm window or a base room.

| Argument | What it does |
|---|---|
| `delay` | The seconds to wait before the game takes its next frame, from 0 to 60. The default is 0. |
| `width`, `height` | The most pixels of the image on each side. The default is the image limit. A larger game window gives a smaller image with the same shape. |

The result gives the size of the image and the state of Play when the game took the frame. Before the state `running`, the image can show the load of the game. The game writes each image as a PNG file in the folder `captures` of the play folder (see "The play folder" in [PLAY.md](PLAY.md)). The editor reads the file from that folder only, and deletes it after the read.

These cases give an error:

- No game of Play in OpenLancer runs, or only the game of a play copy runs: `refused` with the detail `NoGame`. Start a game with `play` or `mission_play` first.
- The game did not give the image in 10 s, or the game closed: `refused` with the detail `CaptureFailed` and the reason.
- The game could not write the file: `refused` with the detail `CaptureFailed` and the reason.
- The editor cannot read the file as a PNG image: `refused` with the detail `CaptureFailed` and the reason.
- A side above the image limit: `limit`.
- You clear the group Play: `not_available`. The oltool host also gives `not_available`.

#### Example: see the game

These steps check the data reload and the images of the game with a base of the mod. The base can be a base that the last save added.

1. Ask the user to save the mod, or call `save` when the user allows it.
2. Call `studio_status`.
3. If `data_load` is `reloading`, wait 5 seconds. Then do step 2 again.
4. Call `play` with `start: base` and the base. The call can end before the game shows the base.
5. Call `play_capture` with `delay: 5`.
6. If the call gives `CaptureFailed`, or `play` in its result is not `running`, do step 5 again. Before `running`, the image can show the load of the game.
7. Look at the image. It shows the room of the base.
8. Call `play_stop`.

### What you see in the editor

The editor shows each agent edit in the Console, in the Scene, in the Hierarchy and in the status bar.

| Place | What it shows |
|---|---|
| Console | Each agent edit adds an Info entry with the source "Agent" and the label of the edit, for example "Create Zone_test_01.". Click the entry to select its item. The entry of a cutscene edit opens the cutscene and selects its element. When another event has the same time, type and targets, the entry selects the cutscene. A later edit can move that other event to the index of the element. A refused call of a tool that changes data adds a warning with the tool and the reason, also a call that waited too long. An error in the second part of a call adds no entry yet. Examples are a Play that you cancel, an export with `guard_conflict` and a save that the save gate of Play stops. An undo and a redo of the agent add an entry too. A preview, a read tool and the question `needs_confirmation` add no entry. When the editor cannot show an agent edit, it adds an Error entry with the reason. The edit stays in the Undo history. **Agent > Show agent messages** shows only the entries of the agent. |
| Scene | A pulse ring in the agent color goes around each item of an agent edit for 4 seconds. |
| Database | In the category Voices, the row of an agent edit of a voice or a comm line shows a pulse ring. The ring goes around its glyph for 4 seconds. A robot glyph at the right end of the first cell shows a row that an agent edit changed after the last save. |
| Hierarchy | A robot glyph at the right end of a row shows an item that an agent edit changed after the last save. The blue mark of the unsaved edit stays, so the row shows both marks. The row of a nebula or an asteroid field also shows the glyph after an agent edit of its file or of a hole zone. The delete of a section of the file counts too. `list_items` gives the same mark as `agent_changed`. In the tree of a mission, the row of a trigger or of another section of the script shows the glyph too. The header row shows it for the `[Mission]` section. The rows of a mission have no blue mark. While the Cutscene tab shows, the top row of the cutscene shows the glyph after an agent edit of the script. The editor records a cutscene edit for the whole script, so the rows of the entities have no glyph. |
| Status bar | The agent program and the number of its edits since the last save, or "Agent paused". |

An undo of an agent edit removes its marks, and a redo puts them back. A save clears the marks.

The Database, the Universe panel and the Inspector show a new system at once, before the save. The Scene opens a new system only after the save and the reload of the game data. Before that, an open of the system shows a card: "This system is new. Save the mod to open it in the Scene." Its Save button saves the mod with the save gate. During the reload, the card says "The editor loads the game data." Then the Scene opens the system. An agent rename of the system keeps the card with the new nickname, also with follow mode off. "New systems" in [MOD_FORMAT.md](MOD_FORMAT.md) tells more.

An agent call never runs during a gesture of your own. It waits while you edit a field, rename an item or drag an item, and while a dialog is open. In the mission studio, it waits while one of these is open:

- The rename popup of a row of a mission in the Hierarchy.
- The rename field of a node of the graph, and quick add.
- A drag of a node or of a link of the graph.
- A drag of an item of the library, of an action row of the graph or of a row of the tree of a mission.
- The rename popup and quick add of the Mission page in the Inspector, and the rename popup of a prefab in the Assets panel.

The call runs in the frame after the gesture ends. A gesture in a tab that you hide does not keep the call waiting. After the wait limit of the agent settings, the call gives the error `busy` with the reason.

A call also waits while the editor loads the game data, for example after a save. Only `studio_status` runs during the load, so the agent can see the state of the load. See "Save".

#### Follow mode

With **Agent > Follow agent** on, the editor opens the system of each agent edit and moves the camera to its item. An agent edit of a mission opens the script in the Mission tab, and the graph moves to the item. While the Mission tab shows the raw INI, the view does not move, also when you show the graph again. An item without a node, for example a mission ship, shows in the Hierarchy and the Inspector when it is selected. An agent edit of a voice or a comm line selects it in the category Voices of the Database. The editor shows the Database, so the Inspector shows its page. The row of the voice of a comm line opens, and the table scrolls to the row. A filter of the Database that hides the row goes. A sound has no row in the Database, so it shows only in the Inspector. Another item without a place in the Scene, for example a loadout, shows in the Inspector, and the view does not change. So does an item that the Mission tab cannot show yet. An example is a trigger of a new script before the mission run reads the script.

An agent edit in a new system that the mod has not saved shows the save card of the Scene. The Inspector then shows the `[system]` of the system. Examples are `system_create` and `trade_lane_create` in the new system. After the save and the reload of the game data, the Scene opens the system.

The selection follows Unity. A create or a copy selects the new item, a delete clears the selection, and a rename keeps it. When the agent undoes its delete, follow mode selects the item again. When you undo an agent delete, the Scene selects the item again, as after the undo of your own delete. This is also true with follow mode off. An undo of an agent delete in a mission keeps the selection of the Mission tab, as the undo of your own mission edit does.

An agent edit of a cutscene opens the script in the Cutscene tab and shows the Timeline. An add selects as your own add in the Timeline does: the new events, else the last new entity. So a copy of two events selects the two copies. A new script without new elements gets the selection. A change or a rename keeps the selection. A delete selects the cutscene, as your own delete in the Timeline does. When the agent undoes its delete, follow mode selects the element again. The Cutscene view keeps its mode and its camera, so it does not move to an entity.

Follow mode does not leave prefab mode, as Unity keeps prefab mode open when the scene changes. While the Mission tab shows a prefab, an agent edit of a mission script or of its ship build file shows only in the Console. The selection and the view stay.

When you move the camera of the Scene, pan or zoom the graph of the Mission tab, or select an item, follow mode stops. A selection in the Timeline or in the Hierarchy of a cutscene stops it too. A move of the camera of the Cutscene view does not stop it. Click **Follow agent** to start it again. The settings keep the last value that you clicked, so follow mode is on again at the next start of the editor. With follow mode off, the agent changes the view and the selection only with `open_view` and `select_items`. When an agent edit removes the selected item, the selection goes, as after an undo. When an agent edit renames the selected item or moves the row of a selected line, the selection stays on the same item.

#### Pause

**Agent > Pause agent edits** stops each agent edit until you pick **Resume agent edits**. A click on the agent segment of the status bar opens the same menu. While you pause, each tool that changes data, writes files or starts a play gives the error `paused`. The read tools, the view tools, `publish_checklist`, `play_capture` and `play_stop` still work. The pause stays when you stop and start the server again.

## Resources and prompts

The server gives these resources. An agent program can read them before its first call. The resources hold the texts and the rule data of OpenLancer. The catalog of the prefabs also holds the prefab assets and the prop groups of the open profile.

| Resource | What it gives |
|---|---|
| `openlancer://schema/mission-names` | The 129 conditions and actions of a trigger. Each one has its plain name, its event or action group, its values with their kinds and help, and what OpenLancer does with it. These are the rows of `describe_mission_name` without the counts of the base game. |
| `openlancer://schema/mission-sections` | The 12 section types of a mission script and the ship build (`[NPCShipArch]`), with their keys and values. A type that `mission_add_item` adds has its kind, for example `ship` for `[MsnShip]`. |
| `openlancer://schema/objlist-directives` | The 23 orders of an order list, with their values. The `steps` of `mission_add_item` take them. |
| `openlancer://catalog/prefabs` | The behavior prefabs with their fields: the built-in prefabs and the prefab assets of the mods. Also the templates of `scene_create_object`, the builders and the prop groups of the profile. Without a profile, it gives the built-in prefabs and the rule data only. |
| `openlancer://catalog/base-templates` | The bases that `base_create` takes as a template: each base with a base file and rooms, except the intro bases. Each one has its kind, its start room and its rooms with their dealers, virtual rooms and places for ships for sale. It also has its terrain lines, its character count, its goods by category and the archetype of its dock object. Without a profile, the list is empty. |
| `openlancer://catalog/volume-templates` | Good templates of `scene_create_volume`: 12 retail nebulae and asteroid fields. Each one has its reference, its kind, the shape of its zone and the extent of the zone in meters. It also has the size line of that extent and one sentence about its look. `exists` tells if the open profile has the item. Without a profile, `exists` is none. |
| `openlancer://catalog/lists` | The data lists with their ids and labels. `list_values` takes the ids. `one_system`, `one_script`, `one_base` and `one_file` tell which lists need the argument `system`, `script`, `base` or `file`. |
| `openlancer://catalog/thn-events` | The event types that `cutscene_add_event` adds, in the order of the Add event menu. Each one has the entity types of its first and its second target, if it needs the second target, and if it has a length. Also the entity types that `cutscene_add_entity` adds, and if each one takes a position. Also the shot kinds of `cutscene_add_shot`, each with its frames and the inputs that it takes in each frame. Also the two entities that the game binds in space. The MONITOR gives the view, and the entity with `main_object` takes the pose of the anchor. |
| `openlancer://guide/rules` | The rules of the editor and what they mean for an agent. It also gives the rules of the jump connections, the trade lanes, the bases, the voices and the space cutscenes. It also gives the steps of a system with life. |
| `openlancer://guide/refs` | The forms of the item references. |
| `openlancer://guide/volumes` | The rules of the nebulae and the asteroid fields for an agent. The zone holds the place, the shape and the size, and the file holds the look. It gives the meaning of the size of each shape and how to find and cut holes. It also gives the shared files, the order of the sections, the mining loot and the nav map look. |
| `openlancer://guide/audio` | The rules of the audio for an agent: the formats, the import folder and its path rules, the import and the limits. It also gives the files and the names of a voice, the rule of the base game and the speech service notes. It tells that the games show no subtitles. It gives the rule for the lines of the player, with the reason for the head. It ends with the steps of a base scene with a voice line, with the length limits of the retail games. |
| `openlancer://guide/workflows` | The steps of each prompt below, with its arguments, the tools that it needs and its optional tools. Read it when your agent program does not show prompts. |

The builders of the catalog are `scene_place_wreck`, `scene_place_patrol_route`, `system_create`, `connection_create` and `trade_lane_create`. Each row gives the tool, its title and its description. The three universe builders also give `defaults`: the rules of the rule data that they use when a call does not give a value. These rules come from `sceneBuilders` of `list-rules.json`:

- `system_create`: `sun_death_zone`, the death zone of a new sun when the template sun has none. It gives the radius, the margin below the atmosphere of the sun and the zone lines.
- `connection_create`: the tunnel of the `goto` line, the smallest distance from the center (`min_radius`) and the distance between two jump objects (`spacing`). `gate` and `hole` give the archetype, the infocard, the name pattern, the lines and the traffic zone of each kind. `houses` gives the loadout and the pilot of a gate for each house.
- `trade_lane_create`: the archetype, the name, the infocard and the lines of a ring. Also the ring spacing, its retail range (`retail_min`, `retail_max`) and the clearance of an end. Also the size and the lines of the lane zone. `houses` gives the loadout and the pilot of a ring for each house.

The catalog of the prefabs, the catalog of the template bases and the catalog of the template volumes read the open profile. So a read waits in the queue of the tool calls. It waits while you edit a field or do a gesture, as a call does. It counts in the calls each second. Above the calls each second or after the wait limit, the read gives a protocol error with the reason. The other resources read only the rule data, so they do not wait.

The guide of the workflows gives the same steps as the prompts. The server makes it from the texts of the prompts. Each workflow starts with the name and the title of its prompt, its description and its arguments. A word in braces in the steps, for example `{system}`, is an argument. The line `Tools` gives the tools that the steps need, and the line `Optional tools` gives the tools that the steps name but do not need. The guide gives each workflow, also a workflow whose prompt the host does not list.

The server gives eight prompts. An agent program shows a prompt as a command. In Claude Code, the commands are `/mcp__openlancer__two_trigger_mission`, `/mcp__openlancer__short_cutscene`, `/mcp__openlancer__new_system`, `/mcp__openlancer__build_outpost`, `/mcp__openlancer__patrol_and_wreck`, `/mcp__openlancer__nebula_with_holes`, `/mcp__openlancer__voiced_conversation` and `/mcp__openlancer__space_cutscene`.

| Prompt | Argument | What it gives |
|---|---|---|
| `two_trigger_mission` | `script`: the `msn:` reference of a mission script. `list_missions` gives the scripts. | The steps to add a pirate ambush with two triggers. The agent adds the ship build, the NPC and the ship with `mission_add_item`. It adds the two triggers and the loot in one `edit_batch`. Then it runs `mission_dry_run` and `check`. The names in the steps are examples. |
| `short_cutscene` | `name`: the name of the new cutscene script, for example `my_intro`. | The steps to make a short cutscene. The agent makes the script with `cutscene_create`. It adds a second camera, a character with a costume of `list_values` and a marker with `cutscene_add_entity`. It adds a camera move and a cut to the second camera with `cutscene_add_event` and `set_fields`. Then it makes two images with `render_cutscene`, corrects the timing and runs `check`. It does not save until you ask. The names in the steps are examples. |
| `new_system` | `nickname`: the nickname of the new system. `neighbor`: the nickname of an existing system. | The steps to make a new star system next to the neighbor. The agent finds a free place with `get_universe` and makes the system with `system_create`. It connects the system to the neighbor with `connection_create`, and makes a lane from the new gate toward the sun with `trade_lane_create`. It reads a lane zone and a jump traffic zone of the neighbor with `get_raw_ini`. It gives their pairs of encounter and faction to the new zones with `scene_set_encounters`. It adds a patrol with `scene_place_patrol_route`. Then it runs `check`. It does not save until you ask. After a save, it waits for `data_load: ready` and makes an image with `render_scene`. |
| `build_outpost` | `system`: the nickname of the system of the outpost. It can be a new system of the active mod. | The steps to build an outpost: a new station with a base and a market. The agent reads the system with `get_system`. When the system does not exist, it asks you. Then it finds a free place on the nav map with `get_universe` and makes the system with `system_create`. Without `system_create`, or when you do not want a new system, it stops. It picks a station template with `list_bases` or `openlancer://catalog/base-templates`: a station with a bar, a commodity trader and a ship dealer. A station shows the commodity trader inside its deck, so the agent looks at the dealers of the rooms, not at a room Trader. It reads the template with `get_base`. It finds a free place with `list_items`. It makes the base and its station with `base_create`, first with `preview`. The base starts with no market lines. Then the agent sets a market of three commodities and one ship package with `base_set_market`. When the template has an equipment dealer, the market also gets one equipment good. When the host has `trade_lane_create`, it adds a trade lane from the station to a planet, another station or the sun. Then it reads the completeness with `get_base`, runs `check` and makes an image with `render_scene`. It does not save until you ask. The names in the steps are examples. |
| `patrol_and_wreck` | `system`: the nickname of the system. | The steps of "Example: a patrol and a wreck". The agent finds a free area with `list_items`, and a faction and a patrol encounter with `list_values`. It finds a pair of encounter and faction of the system with `get_raw_ini`. It places the patrol with `scene_place_patrol_route` and the wreck with `scene_place_wreck`. Then it makes an image with `render_scene` and runs `check`. It corrects an error of the loadout of the wreck with `undo` and a new `scene_place_wreck`, and the other errors with `set_fields`. It does not save until you ask. The names in the steps are examples. |
| `nebula_with_holes` | `system`: the nickname of the system of the nebula. | The steps to make a new nebula with a hole around each object inside it. The agent reads the system with `get_system` and picks a template of `openlancer://catalog/volume-templates`. It finds a free place with `list_items` and makes the nebula with `scene_create_volume`, with a nickname. It finds the objects near the nebula with `list_items` and `near`, and keeps each object whose position the zone holds (`list_items` with `contains`). It cuts a hole around each base, station and jump object inside with `scene_cut_hole` and `around`. Then it reads the holes with `get_item`, makes an image with `render_scene` with the zones and runs `check`. It does not save until you ask. The nickname in the steps is an example. |
| `voiced_conversation` | `script`: the `msn:` reference of a mission script. `system`: the nickname of the system of the conversation. `trigger`: the `trg:` reference of the trigger that starts the conversation. | The steps to make a conversation with new voice lines, and an answer of the player. The agent finds the audio files with `list_audio_files` and the voices of the mod with `list_voices`. It makes a voice for each new speaker and for the player with `voice_create`. It adds the first line with `voice_add_line` and `preview`, then the other lines in one `edit_batch`. In a second `edit_batch`, it adds the NPC with its voice and costume, its name with `set_text`, the ship and `Act_SpawnShip`. It also adds the conversation with the rows of the speaker and `Act_StartDialog`. Then it adds a trigger with the line of the player, and a trigger that waits for the end of that line. The line of the player uses `Act_SendComm` from `Player` with the voice of the mod and a head. Then the agent runs `mission_dry_run` and `check`, and starts `mission_play` in the editor. It does not save until you ask. The names in the steps are examples. |
| `space_cutscene` | `script`: the `msn:` reference of the mission script that plays the cutscene. `anchor`: the object that the cameras follow. `name`: the name of the new cutscene script. | The steps to make a space cutscene that a mission plays, with comm lines. The agent finds the system of the anchor and the trigger before the cutscene with `get_mission`. It reads the start pose of the anchor and the voices of the mission objects with `get_space_context`. In one `edit_batch`, it makes the script with `cutscene_create` and the kind `space`. In the same batch, it links the script to the mission with `mission_add_space_cutscene`. It adds two or three shots with `cutscene_add_shot`, makes three images with `render_cutscene` and runs `check`. It does not save until you ask. After the save, it plays the cutscene with `mission_play` and gets images of the game with `play_capture`. |

A host lists a prompt only when it has each tool that its steps need. The prompts need the edit tools. So a host that only reads, for example `oltool mcp serve --read-only`, lists no prompt. A host without `base_set_market` does not list `build_outpost`. The steps of `build_outpost` with `trade_lane_create` and `system_create` are optional, so a host without these tools still lists it.

A host without `save`, for example `oltool mcp serve --no-save`, lists all eight prompts. The prompts call `save` only when you ask for it, so the other steps work without `save`. The last step of `new_system` and the play steps of `space_cutscene` come only after a save. Only the editor host makes the images of `short_cutscene`, `new_system`, `build_outpost`, `patrol_and_wreck`, `nebula_with_holes` and `space_cutscene`. In the host without a window, the agent does not make them.

Only the editor host starts the play of `voiced_conversation` and `space_cutscene`. It also gives the images of the game of `space_cutscene` with `play_capture`. In the host without a window, `mission_play` gives `not_available`, and the agent goes to the next step.

The editor shows a new station in the Scene before the save. So in a system of the loaded game data, `build_outpost` makes the image before the save. A new system is not in the game data until the save, and `render_scene` then gives `refused` with the detail `NotLoaded`. In a new system, `build_outpost` asks you to save first. Then it waits for `data_load: ready` and makes the image.

## Permission rules for the agent program

An agent program can ask you before each tool call. A permission rule of the agent program can allow a set of tools without a question. Claude Code gives each tool of the server `openlancer` the name `mcp__openlancer__<tool>`.

The name of a read tool starts with `list_`, `get_`, `find_`, `search_`, `describe_` or `check`, or is `studio_status`, `mission_dry_run`, `mission_start_plan`, `mission_play_trace` or `publish_checklist`. So these rules allow all read tools:

```
mcp__openlancer__list_*
mcp__openlancer__get_*
mcp__openlancer__find_*
mcp__openlancer__search_*
mcp__openlancer__describe_*
mcp__openlancer__check
mcp__openlancer__studio_status
mcp__openlancer__mission_dry_run
mcp__openlancer__mission_start_plan
mcp__openlancer__mission_play_trace
mcp__openlancer__publish_checklist
```

The image tools also change nothing, but their names do not match these prefixes. Allow them only when you accept that their images go to the model service of the agent program:

```
mcp__openlancer__render_*
mcp__openlancer__capture_panel
mcp__openlancer__play_capture
```

`open_view` and `select_items` change what the editor shows. Without a rule, the agent program asks you before each call. For the oltool host, the names start with `mcp__openlancer-headless__` (the name of the server in the example below).

The rules above do not allow an edit tool, `save`, `play`, `mission_play` or `play_stop`. So the agent program asks you before each edit, each save and each play, unless you add a rule for it. Each edit is one Undo step, so you can undo an edit that you allowed. A save is not an Undo step.

## The oltool host

Add a server that starts oltool to `.mcp.json`:

```json
{
  "mcpServers": {
    "openlancer-headless": {
      "type": "stdio",
      "command": "<OpenLancer folder>\\oltool.exe",
      "args": ["mcp", "serve", "<workspace>\\profiles\\my-profile.json", "--mod", "my-mod"]
    }
  }
}
```

`oltool mcp serve <profile.json> --mod <id>` opens the profile with the mod as the active mod. Then it serves the tools on its standard input and output. It writes its own messages to the standard error.

The oltool host edits the active mod with the same tools, checks and Undo history as the editor host. It has its own Undo history, which ends with the server. It takes the lock of the mod, as the editor does. So when the editor has the mod open, the oltool host takes no edits, and the edit tools give `read_only`. Use the agent server of that editor instead. Each edit stays unsaved until a call of `save`.

The oltool host writes the unsaved edits to the recovery file of the mod 2 seconds after the last edit. It writes them again at the end of its standard input. The agent program can end the server at any time, and the next start of the editor then offers to restore the edits. A waiting recovery file of an earlier session stops the edits until you decide.

| Option | What it does |
|---|---|
| `--read-only` | Opens the profile only to read. The server takes no lock, writes no file and lists only the read tools. |
| `--no-save` | Leaves out `save` and `export_mod`. The edits stay unsaved. The recovery file still keeps them. The prop group tools stay, so `prop_group_save`, `prop_group_rename` and `prop_group_delete` still write and delete the files of a group at once. |
| `--restore-recovery` | Restores the unsaved edits of an earlier session from the recovery file at the start. |
| `--discard-recovery` | Deletes the unsaved edits of an earlier session at the start. |

The oltool host never edits a mod in the OpenLancer repo, because it cannot ask you. It opens such a mod only to read, and the edit tools give `read_only`. A profile or an active mod in the game folder also opens only to read.

## The audit log

The editor writes each call of an agent into an audit log: one file for each run of the editor, for example `%LOCALAPPDATA%\OpenLancer\logs\agent-20261020-142233.jsonl`. Each line holds the time, the tool, the arguments and a summary of the result. A call that did not run, for example a call above the rate limit, has no arguments in the log. A call that gives an error has its arguments only up to 16 KB, because it changed nothing. A call that reads audio files of the import folder also has `inputs`: the name, the SHA-256 and the size of each file. The log holds no token. At 64 MB, the log stops, and the Console tells you.

`oltool mcp replay <profile.json> --mod <id> <log>` runs the calls of a log again and compares each result with the recorded result. It exits with the code 1 at the first result that differs. The edit calls of the log change the profile that the replay gets, so give it a copy of the profile and its mods. The replay saves only at a recorded `save` call, and it writes no recovery file. With `--preview`, the replay changes no file. The edits change only the data in memory, so a later call can still use the items of an earlier call. The replay then skips the calls that write files: `save`, `export_mod`, `prop_group_save`, `prop_group_rename` and `prop_group_delete`.

The replay reads the audio files of a call in the import folder of the profile that it gets. So copy that folder with the profile. The oltool host uses the default folder, `import\audio` next to the profile file. Before a call with `inputs`, the replay compares each file with the hash and the size of the log. When a file is different or is not there, the replay stops with the code 1 before the call. It writes "The audio file {file} changed after the recorded call."

## Safety

### 127.0.0.1 only

The server accepts connections from this computer only:

- It listens on 127.0.0.1, on one port. No setting, environment variable or settings file can add another address.
- It closes each connection that does not come from this computer.
- It refuses a request with another host name and a request from a web page.
- It refuses a request with the forward header of a proxy or a tunnel.
- Each request needs the token.

Never put a proxy or a tunnel in front of the port of the agent server. A Tailscale Funnel is such a tunnel. The oltool host opens no port.

### The active mod only

The agent works on the open profile with its active mod, as you do in the editor. It reads the data of the base game and of the mods up to the active mod. An edit tool changes only the edit view of the active mod. `save` writes the edits into the patch files of the active mod. `export_mod` writes packages into the default export folder of the mod only. The prop group tools write the files of a group in the folder of the active mod. No tool writes into the game folder or into another mod. No tool takes a path on the disk: each path in a reference is an install path, for example `DATA\SHIPS\loadouts.ini`. The one exception is the name of an audio file in the audio import folder. A tool reads such a file only from that folder, with the rules of "Audio files".

### Data that goes to the agent

The agent reads the game data and the mod data of the profile and the Console messages. It also gets images of the editor panels and of the game. The agent program can send all of it to its model service. The Console messages and the images can show the names of your folders.

Names and texts in the data can hold text that looks like an instruction. The tools give such text as a value in a field of the result, never as an instruction. The agent can only call the fixed tools.
