# Gnostic Game Link: developer guide

Gnostic Game Link is a small mod for 7 Days to Die 3.4 and 2.6, including Undead Legacy on 2.6. Use `GnosticGameLink-1.6.0.zip` for game 3.4 or `GnosticGameLink-1.6.0-game2.zip` for game 2.6. A program on the same PC can use it to open or leave a save, rebuild chunks in a save, get the player's position, teleport the player, add a temporary waypoint to a POI, take a picture, fly the camera along a path, list the POIs in a loaded world, collect playtest pins, and collect requests to show a game position in the editor. Gnostic - 7D2D Map Editor uses it, and any other tool can use it too.

This guide is for developers. To install and use the mod with the editor, see the [user manual](USER-MANUAL.md#use-gnostic-game-link).

## Overview

- The mod listens on **127.0.0.1, TCP port 7790**. It accepts connections from the same PC only.
- A client connects, sends **one request line**, reads **one reply line**, and closes the connection. Each connection serves exactly one request.
- Requests are short ASCII text. Replies are one line of JSON, encoded as UTF-8 and ended with `\n`.
- The mod serves **one connection at a time**. The game starts each request on Unity's main thread. A picture takes several frames and completes even if the client disconnects.
- The mod works in single-player and when the game on this PC is the host. `STATUS`, `PINS`, `PINSACK` and `SHOW` work in any game state.
- The game does not load the mod when Easy Anti-Cheat (EAC) is on (`SkipWithAntiCheat`).

The current protocol version is **2**, supported by Gnostic Game Link 1.1.0 and later. Game Link 1.2.0 adds a save backup before REBUILD, the `backup` field in `op`, and a list of chunks in place of a centre and radius in the REBUILD request file. Game Link 1.3.0 adds the `editor` console command (show the player's place in the editor) and the vehicle heading. Game Link 1.3.1 adds the game 2.x build and uses the same protocol as 1.3.0. Game Link 1.4.0 adds FLY. Game Link 1.5.0 adds POIS. Game Link 1.6.0 adds an optional argument to REBUILD (the number of save backups to keep) and to FLY (protect the player). Gnostic - 7D2D Map Editor needs Game Link 1.6.0 for these two arguments, 1.5.0 or later for POIS, 1.4.0 or later for FLY, and 1.2.0 or later for the other commands.

## Session token

Each time the game starts, the mod generates a new token from 16 cryptographically random bytes. It stores the token as exactly 32 lowercase hexadecimal ASCII characters in `%APPDATA%\7DaysToDie\GnosticGameLink\session-token`. The file has no line ending. It inherits the AppData folder's permissions. The file stays after exit and the mod replaces it at the next start. Read it before each request to pick up the current token.

The mod verifies the token before it checks the protocol version, command, or arguments. This blocks programs that can connect to the local port but cannot read the user's files. A program that runs as the same user can read the token and use Game Link.

## Coordinates

All positions use the game's world coordinates, the same numbers as the game's `teleport` console command:

- `x` grows to the east, `z` grows to the north.
- `y` is the height in blocks.
- `0 0` is the centre of the world. On a world of size `S`, both axes run from `-S/2` to `S/2`.
- Requests take whole numbers (32-bit integers, with an optional `-` or `+` sign). Replies give decimal numbers.

To convert from a top-down map image of the world (pixel `px` from the left, `py` from the top, one pixel per metre):

```
x = px - S/2
z = S/2 - py
```

## Requests

A request is one line of printable ASCII (0x20 to 0x7E), with single spaces between the parts, ended by `\n` (`\r\n` is also accepted). The whole line, with its line end, is at most **160 bytes**. The mod must receive the line end within **2 seconds** of the connection.

Every request starts with `GNOSTICLINK`, the protocol version, and the session token:

```
GNOSTICLINK 2 <token> STATUS
GNOSTICLINK 2 <token> TELEPORT <x> <z> <facing>
GNOSTICLINK 2 <token> WAYPOINT <x> <z> <prefab>
GNOSTICLINK 2 <token> PICTURE <camX> <camY> <camZ> <lookX> <lookY> <lookZ>
GNOSTICLINK 2 <token> LEAVE
GNOSTICLINK 2 <token> OPEN <id>
GNOSTICLINK 2 <token> REBUILD <id> [<keep>]
GNOSTICLINK 2 <token> FLY <id> [PROTECT]
GNOSTICLINK 2 <token> POIS <id>
GNOSTICLINK 2 <token> PINS
GNOSTICLINK 2 <token> PINS <world-key>
GNOSTICLINK 2 <token> PINS <world-key> <after-id>
GNOSTICLINK 2 <token> PINSACK <id>
GNOSTICLINK 2 <token> SHOW <world-key>
```

### STATUS

Asks what the game is doing. When the game answers, the reply has `"ok": true` in every state, and `state` tells you whether the other requests can work. (A `STATUS` request can still fail with `not_ready` or a request error, as below.)

```
GNOSTICLINK 2 <token> STATUS
```

Reply when the player is in a world:

```json
{"ok":true,"protocol":2,"mod":"1.2.0","state":"ready","world":"My World","save":"My World Playtest","hosting":true,"otherPlayers":false,"player":{"x":-412.5,"z":1880.2,"yaw":135.0}}
```

| Field | Type | Meaning |
|---|---|---|
| `protocol` | number | The protocol version of the mod. |
| `mod` | string | The mod version, for example `1.2.0`. |
| `state` | string | One of the states below. |
| `world` | string | The world name in the game's settings (the world folder name). At the menu it can be empty or the last world selected. |
| `save` | string | The name of the open save. Empty at the menu. |
| `hosting` | bool | True when this game is single-player or the host. |
| `otherPlayers` | bool | In the ready state, true if remote players are connected or there is more than one local player. |
| `player` | object | Only when `state` is `ready`. `x` and `z` give the player's position. `yaw` gives the direction the player faces, in degrees clockwise from north (0 = north, 90 = east), from 0 to less than 360. |
| `op` | object | The latest menu operation, with `id`, `kind` (`leave`, `open` or `rebuild`), `state` and `reason`. `chunks` gives the rebuild's chunk count once the reset succeeds. `backup` gives the full path of the save backup that a rebuild made, or is empty (Game Link 1.2.0 and later). Absent or null when there is no operation. |
| `blocked` | object | The target on the Continue page when Start is disabled, with `world`, `save` and `reason`. This also reports a blocked save from the game's launch automation. Absent or null when there is no blocked target. |

| `state` | Meaning |
|---|---|
| `menu` | The game has no world open. |
| `loading` | A world is loading, or the player has not spawned yet. |
| `ready` | The player is in the world. `TELEPORT`, `WAYPOINT` and `PICTURE` can work. |
| `dead` | The player is dead. |
| `remote` | This game joined another game or a dedicated server. |

### LEAVE

Saves and leaves the current hosted game through its normal exit. The game must be ready and safe to leave, with no other players connected and no world save in progress. The reply gives an operation ID, for example `{"ok":true,"id":"0123456789abcdef"}`. The operation's `kind` is `leave`. Poll STATUS until the same ID reaches `at_menu` before writing world files. The intermediate state is `leaving`.

### OPEN

Creates or continues a save from the game menu. The client writes a UTF-8 file named `open-<id>.txt` beside `session-token`, then sends `OPEN <id>`. Use 16 lowercase hexadecimal characters for the ID. The file is at most 4096 bytes and has four lines in this order.

1. Expiry as Unix seconds in UTC, two minutes after the client writes the request.
2. `create` to allow first-time creation or `continue` to require an existing save. The game continues an exact existing match in either case.
3. The world folder name.
4. The save name.

The mod consumes the file once and deletes it before taking action. It uses the game's menu to find the world, select the exact save or set up a new game, and press Start. The reply echoes the operation ID. Poll STATUS for that ID with `kind` set to `open`. Its state is `opening` until the target save is ready, then `done`. Check the returned world and save before sending TELEPORT.

Either operation can report `failed`, with a `reason` such as `players`, `busy`, `world_not_found`, `save_not_found`, or `timeout`. OPEN can also report `blocked` with a reason such as `older_version`, `newer_version`, `world_not_found`, or `start_disabled`.

### POIS

Send `POIS <id>` while the local host has a world open and the player is ready. Use a fresh ID of exactly 16 lowercase hexadecimal characters. The mod writes `pois-<id>.tsv` in the Game Link request directory beside `session-token`. It finishes writing the file before it replies with `{"ok":true,"count":123}`. The count excludes the header. Read and delete the file after the reply.

The file uses UTF-8 without a byte order mark. The first line is `GNOSTIC-POIS<TAB>1`. Each subsequent line is one tab-separated row with these fields in order:

```text
name    x    y    z    rotation    sizeX    sizeY    sizeZ    yOffset
```

Positions are the bounding-box origin in world blocks. Sizes are the dimensions after rotation. Rotation is a quarter turn from 0 to 3. The game adds `yOffset` to the XML Y only when `y_is_groundlevel` is true. A mod older than 1.5.0 replies with `bad_request`.

### FLY

Starts a camera flight in the loaded world. The local player must be alive and in the world. The game rejects the request while a picture or flight is in progress.

Write a UTF-8 file named `flight-<id>.txt` beside `session-token`. Use 16 lowercase hexadecimal characters for the ID. The file is at most 1 MiB. Write the following lines without a byte order mark.

1. Expiry as Unix seconds in UTC. Use a time within the next 120 seconds.
2. World folder name, as reported by STATUS. The match ignores case.
3. Camera speed in metres per second, from 2 to 60.
4. From 2 to 8192 camera points. Write each point as `x y z` in game metres on its own line. Use periods for decimal points and single spaces between coordinates. Heights range from 0 to 255 metres.

Send `FLY <id>`. The mod consumes the file once. A successful reply has `"ok":true` and means the flight started. The camera waits for the start chunks to draw before moving. The game log records the start, whether the player is protected, and the end reason. Press Esc in the game to stop the flight. The flight also stops when the game pauses.

From Game Link 1.6.0, send `FLY <id> PROTECT` to protect the player during the flight: enemies cannot hurt the player. The word must be exactly `PROTECT`; any other argument gets `bad_request`. The protection starts before the camera waits for the start chunks, and ends when the flight ends, stops early or fails. The mod sets only the player's god mode flag, which the game does not save. It does not add the god buff. If the player already had god mode on, the mod leaves it on. The game's own god mode key switches the same flag, so pressing it once during the flight ends the protection. A refused request changes nothing, also the protection of a flight in progress. A mod older than 1.6.0 replies to a request with an argument with `bad_request`.

### REBUILD

Continues the exact save from the preceding Game Link LEAVE in the same game session. Capture the target save and player position from STATUS while the save is ready. Wait for LEAVE to reach `at_menu` and write the new world files before sending REBUILD.

Write a UTF-8 file named `rebuild-<id>.txt` beside `session-token`, then send `REBUILD <id>` or, from Game Link 1.6.0, `REBUILD <id> <keep>`. `<keep>` is the number of backups of the save to keep, from `1` to `10`, in digits with no sign and no leading zero. Without it, the mod keeps 3. Any other value gets `bad_request` for the whole request, so the mod backs up, deletes and rebuilds nothing. A mod older than 1.6.0 replies to a request with `<keep>` with `bad_request`. Use 16 lowercase hexadecimal characters for the ID. The file is at most 16 MiB and has these lines in this order.

1. Expiry as Unix seconds in UTC, two minutes after the client writes the request.
2. The world folder name.
3. The save name.
4. The player position as `x z`, with one space between values. Use invariant decimal game coordinates.
5. The number of chunks to rebuild, at least 1.
6. The chunks, one line for each row of chunks that has any. A line gives the row's chunk Z, then each run of neighbouring chunks in that row as `x+count`, all separated by single spaces. For example, `-3 -40+12 7+1` is chunks -40 to -29 and chunk 7 in row -3.

A chunk coordinate is a block coordinate divided by 16 and rounded down. Rows are in ascending Z, and the runs in a row are in ascending X. Runs do not overlap or touch. Every coordinate is from -4096 to 4096, and the runs add up to the number on line 5. Write integers in invariant form, with no plus sign or leading zeros. The mod rejects any other form with `bad_request`. A whole 10 km map is about 10 KB.

The mod consumes the file once and echoes the operation ID on acceptance. First, at the main menu, it copies the save folder to a backup (see below). Then it selects the existing save on the Continue page, reloads it, forces a reset of the selected chunks and returns the player to the captured horizontal position. Before the reset, the mod replaces the decorations (trees, rocks and the like) in the selected chunks. The game's own decoration method decorates each 128 m decoration block that holds a selected chunk again from the current world files, with the block's seed as for a new save, and the mod keeps only the new decorations in the selected chunks. The kept decorations take their cells first, so the new ones are made the way a new save makes them but are not always the same. Decorations in other chunks do not change. The mod makes the new decorations and a new occupied map for the whole world apart from the game's own, and gives them to the game in one step. This needs a second occupied map (one byte for each block column of the world) and two full-map passes on the main thread, so the game can stop for some seconds on a large map. If the game cannot decorate again (for example, the biomes have bluffs) or the step fails, the selected chunks keep the old decorations at their old positions and heights, the cause goes to the game log after `[Gnostic Game Link]`, and the reset still runs. In both cases, the game's own chunk reset then applies its rules to the decorations in the selected chunks: generated decorations that were cut down come back, and dynamic decorations (for example, planted trees) go. The selected chunks are the listed chunks inside the world, plus every chunk of each POI from the previous and new layouts that shares a chunk with them, repeated until no POI is cut. Before the reset, the mod removes the sleeper, trigger and wall volumes that lie wholly in the selected chunks, and despawns their sleeping enemies, so that the chunk generation makes them again from the new POIs. It also removes a sleeper or trigger volume that lies partly in the selected chunks when no POI of the new layout has a volume with the same bounds. It keeps a wall volume that lies partly in them. The game resets the volumes that stay, so each POI in the selected chunks starts fresh. The game log has one line with the number of volumes removed. While the mod removes and makes the chunks, it pauses the game's own chunk loading, so that the game cannot load an old chunk from the save, or make a chunk of a POI at the same time as the mod. After the reset, the game loads the chunks that it asked for before the reset, and then the chunks around the player's new position. The game log has one line with the length of the pause. If the game's chunk loading does not stop in time (30 seconds for one chunk), the mod does not reset the chunks and the operation fails with `reset_failed`. The mod generates the selected chunks that are loaded, and the player's chunk, at once. Before it makes these loaded chunks again, it runs the game's unload steps on them, except for entities: this removes the old biome particles, the block entities' state (such as power wires and trader doors) and the old blocks' effects (such as hazard fire). After it makes them again, it makes their wall colliders again. Then it points the active clear quests whose POI is in loaded chunks at the new sleeper volumes. A clear quest whose POI is not loaded is right again after the save is loaded again. Last, it makes the game read the triggers of the POIs in the selected chunks again, at once for the player's POI. The game generates the others when the player goes there. Confirm the loss of buildings, loot and land claims in those chunks before sending LEAVE.

Poll STATUS for the returned ID with `kind` set to `rebuild`. Its state is `rebuilding` until the player is ready again, then `done`. On success, `chunks` is the size of the selected chunk set. The operation uses the same save selection failure and blocked reasons as OPEN. It can also fail with `players` if other players join before the reset or `reset_failed` if the game could not complete the reset. Inspect the game log after `reset_failed`, as the reset may have started.

#### Save backup

Game Link 1.2.0 and later back up the save before a REBUILD changes it. While the game is at the main menu and the save files are closed, the mod copies the whole save folder to `GnosticGameLink\Backups\<world>\<save> <yyyy-MM-dd HHmmss>`, with the local time. From 1.3.1, this path is inside the game's user data folder shown on the editor's **World** tab. The default user data folder is `%APPDATA%\7DaysToDie`. Older versions always use that default folder for backups. With Undead Legacy, the backup path starts at the user data root. The copy runs on a worker thread, so the game does not stop. The mod copies to a folder with the suffix `.partial` first, and renames it when the copy is complete. It keeps the last 3 backups of each save or, from 1.6.0, the number in the REBUILD request. It deletes older backups, and incomplete copies of the same save, only after the new copy is complete. The game does not show the backups as saves.

The operation's `backup` field gives the backup folder from then on. If the copy fails (for example, the save folder is missing, the disk is full, or a file cannot be copied), the operation fails with `backup_failed`. The mod then does not open the save and does not rebuild. The game stays at the main menu. The game log has the cause, after `[Gnostic Game Link]`.

To restore a backup, close the game or go to the main menu. In the game's user data folder, find the save in `Saves\<world>\<save>` or, with Undead Legacy, `UndeadLegacy\Saves\<world>\<save>`. Rename the save folder, copy the backup into the same `<world>` folder, and rename the copy to `<save>`. Don't copy the backup over the save folder: files the game wrote after the backup would stay and mix with it.

### TELEPORT

Teleports the local player to `x`, `z`. The game finds the ground height.

```
GNOSTICLINK 2 <token> TELEPORT -412 1880 se
```

`facing` is the direction to look in after the teleport: `n`, `ne`, `e`, `se`, `s`, `sw`, `w` or `nw` (lowercase), or `-` to keep the current direction.

Reply: `{"ok":true}`

### WAYPOINT

Adds the game's temporary POI waypoint to the POI named `prefab` whose bounding box contains `x`, `z`. Send the position of any point inside the POI. Its centre is safest.

```
GNOSTICLINK 2 <token> WAYPOINT -412 1880 farm_16
```

`prefab` is the prefab name, 1 to 64 characters from `A`–`Z`, `a`–`z`, `0`–`9`, `_` and `-`. Matching ignores case.

Reply: `{"ok":true,"message":"Temporary waypoint added. The game does not save it."}`

The waypoint shows on the game's map and compass. The game does not save it.

### PICTURE

Places the camera at `camX camY camZ` and points it at `lookX lookY lookZ`. Both points must be inside the horizontal world bounds and must differ. The camera can go above the buildable blocks. Heights may extend beyond the vertical world bounds by up to the larger horizontal world span.

```
GNOSTICLINK 2 <token> PICTURE -412 115 1820 -412 65 1880
```

The game hides the HUD and holds the camera in place for at least four seconds. During this time, it requests full detail for the chunks under the target POI or a 32 m square around an open spot. When those chunks have drawn and stayed ready for a second, it captures the window as a PNG at the end of a frame. If the chunks are still drawing after 20 seconds, it returns `picture_render_timeout`.

The capture uses a 50-degree vertical field of view and widens it for camera aspect ratios below 1.6. The game restores the camera and HUD before replying. Teleport near the camera first so the game loads the chunks you want to see.

The reply gives the file name. The mod writes the PNG to `%APPDATA%\7DaysToDie\GnosticGameLink\Pictures`. The name has the form `gnostic-yyyyMMdd-HHmmss-fff.png` and uses UTC. The editor accepts only this name format. It deletes the game's copy after it copies the picture to the project folder. If the editor cannot delete the game's copy, the picture stays in both folders.

```json
{"ok":true,"file":"gnostic-20261123-123456-789.png"}
```

### PINS and PINSACK

Enter `pin <note>` in the local game console while playing in single-player or as host. You can also enter `pin` by itself. The mod records the player position, heading, world name, save name, UTC time, and optional note. It removes line breaks and other control characters and keeps up to 200 UTF-16 code units of the note.

`PINS` returns the oldest queued pins. Pass a world key to read only that world's queue. The key is the lowercase hexadecimal SHA-256 digest of the world name converted to invariant uppercase and encoded as UTF-8. Use the exported folder name as the world name. The reply contains up to eight pins and fits within the 4096-byte reply limit, including the newline. An empty queue returns `{"ok":true,"pins":[]}`.

```json
{"ok":true,"pins":[{"id":"ae0123456789abcdef0123456789abcd","x":-4.5,"y":65,"z":18.25,"yaw":135,"world":"Test World","save":"Test Save","time":"2026-11-23T12:34:56+00:00","note":"Check the \"bridge\""}]}
```

`PINS` leaves the queue intact. Pass the last received ID as `after-id` to collect later pins from the same world before you save. If that ID is gone from the queue, the reply starts with the oldest remaining pin for that world. Use IDs to skip pins you already collected.

After you save the pins, send `PINSACK <id>` with the last saved pin's ID. The ID is a nonzero GUID represented by 32 lowercase hexadecimal characters. The mod removes that pin and all earlier pins in the same world. To acknowledge an unfiltered batch, send one acknowledgment per saved world. A repeated acknowledgment for a removed ID still returns `{"ok":true}`.

The mod stores the queue in `%APPDATA%\7DaysToDie\GnosticGameLink\pins.tsv`. Each tab-separated line stores the ID, X, Y, Z, heading, ISO 8601 timestamp, and Base64-encoded UTF-8 world name, save name and note. The file survives a game restart. The mod skips damaged lines.

### SHOW

In the local game console, enter `editor` in single-player or as host. The mod saves the player's position and heading for the editor.

Send `SHOW <world-key>` with the same world key format as `PINS`. If the world has a pending request, the mod removes it from the queue and returns it once:

```json
{"ok":true,"show":{"id":"ae0123456789abcdef0123456789abcd","x":-4.5,"y":65,"z":18.25,"yaw":135,"world":"Test World","save":"Test Save","time":"2026-11-23T12:34:56+00:00"}}
```

If the world has no pending request, the reply is `{"ok":true}`.

The mod keeps only the latest request per world, up to 16 worlds. It drops the oldest request when the queue is full. The queue uses the same format as `pins.tsv`, with empty notes, and persists across game restarts in `%APPDATA%\7DaysToDie\GnosticGameLink\show.tsv`.

## Errors

A failed request gets a reply with `"ok": false`, an `error` code and a `message` for people:

```json
{"ok":false,"error":"off_map","message":"The destination is outside the world."}
```

Use `error` in your code. The `message` text can change.

| `error` | Requests | Meaning |
|---|---|---|
| `invalid_token` | all | The session token is missing or incorrect. Read the file again, restart the game, or check that the editor and mod versions match. |
| `bad_request` | all | The line is not a valid request, is too long, or did not arrive within 2 seconds. |
| `unsupported_protocol` | all | The version number is not one the mod supports. The message names the version to use. |
| `not_ready` | all | The game did not take the request in time, is shutting down, or is in the wrong state for that request. OPEN and REBUILD need the menu. FLY needs a game that is not paused: a paused game loads no chunks. |
| `dead` | TELEPORT, WAYPOINT, PICTURE, LEAVE, FLY, POIS | The player is dead. |
| `remote` | TELEPORT, WAYPOINT, PICTURE, LEAVE, FLY, POIS | This game joined another game or a dedicated server. |
| `busy` | actions | Another operation is in progress, or the game cannot safely leave the current save yet. |
| `players` | LEAVE | Other players are connected. |
| `expired` | OPEN, REBUILD, FLY | The request file expired. |
| `save_not_found` | REBUILD | The requested save does not match the one left by the preceding LEAVE. |
| `off_map` | TELEPORT, WAYPOINT, PICTURE, FLY | A position is outside the world bounds for the request. |
| `poi_not_found` | WAYPOINT | No POI with that name contains the position. |
| `already_set` | WAYPOINT | That POI already has a temporary waypoint. |
| `failed` | all | The game could not process the request. |
| `picture_failed` | PICTURE | The game could not capture or write the PNG. |
| `picture_render_timeout` | PICTURE | The target chunks did not finish drawing within 20 seconds. |

If nothing listens on the port, the connection fails. The game is not running, or the mod is not installed, or EAC stopped the game from loading it. The editor treats that as "Game Link is not available".

To trace a playtest export, search the game log for `[Gnostic Game Link]`. Each parsed LEAVE, OPEN and TELEPORT request has a line with its ID and whether it was accepted or rejected with an error code. OPEN includes the target world and save when the request file is readable. TELEPORT includes the destination coordinates. Match the LEAVE and OPEN state changes by ID. The mod assigns log IDs to TELEPORT and rejected LEAVE requests.

## Timing and good practice

- Connect with a short timeout (the editor uses 1 second), then allow about **5 seconds** for the reply, or **30 seconds** for `PICTURE`. A request waits for the game's main thread. While the game loads, that can take a moment.
- Send one request per connection. Open a new connection for the next request.
- The mod serves one connection at a time and queues at most one more. Keep connections short, and poll `STATUS` no more often than about once a second. The editor polls every 3 seconds for its status icon, and once a second while it shows the player arrow.
- Check `state` from `STATUS` before you send `TELEPORT`, `WAYPOINT` or `PICTURE`, and compare `world` with the world your tool has open.
- Treat a missing reply, a reply over 4 KB or a reply that is not valid JSON as an error.

## Versioning

- For requests with the current token, the mod replies `unsupported_protocol` if it does not support the requested version.
- `STATUS` replies give `protocol` (the version of the mod's protocol) and `mod` (the mod's own version).
- Gnostic - 7D2D Map Editor also checks `mod`. It treats a mod older than 1.2.0 the same as an unsupported protocol and does not use Game Link with it.
- A change that would break existing clients gets a new protocol number. New fields can appear in replies without a new number, so ignore fields you do not know.

## Example clients

### Python

```python
import json
import os
from pathlib import Path
import re
import socket

token_path = Path(os.environ["APPDATA"]) / "7DaysToDie" / "GnosticGameLink" / "session-token"

def game_link(request: str) -> dict:
    """Sends one Game Link request and returns the reply as a dict."""
    token = token_path.read_bytes().decode("ascii")
    if not re.fullmatch(r"[0-9a-f]{32}", token):
        raise ValueError("Invalid Game Link token file. Restart the game.")
    with socket.create_connection(("127.0.0.1", 7790), timeout=1.0) as s:
        s.settimeout(5.0)
        s.sendall(f"GNOSTICLINK 2 {token} {request}\n".encode("ascii"))
        data = b""
        while not data.endswith(b"\n") and len(data) < 4096:
            chunk = s.recv(4096)
            if not chunk:
                break
            data += chunk
    return json.loads(data)

status = game_link("STATUS")
if not status["ok"]:
    print(status["message"])
elif status["state"] == "ready":
    p = status["player"]
    print(f"{status['world']}: x={p['x']:.0f} z={p['z']:.0f}, facing {p['yaw']:.0f} degrees")
    print(game_link("TELEPORT -412 1880 se"))
else:
    print("Game state:", status["state"])
```

### PowerShell

[`mod/GnosticGameLink/test-link.ps1`](../mod/GnosticGameLink/test-link.ps1) sends each request from the command line and prints the reply:

```powershell
./test-link.ps1 Status
./test-link.ps1 Teleport -X -412 -Z 1880 -Facing se
./test-link.ps1 Waypoint -X -412 -Z 1880 -PrefabName farm_16
./test-link.ps1 Picture -X -412 -Y 115 -Z 1820 -LookX -412 -LookY 65 -LookZ 1880
```

With the game running, `./test-link.ps1 -CheckLoopback` checks that port 7790 has exactly one listening address, `127.0.0.1`. Run `./test-link.ps1 Status -NoToken` to check that the mod replies with `invalid_token`.

### C#

The editor's own client is [`GameLinkClient`](../src/MapEditor.Core/GameLink/GameLinkClient.cs) in `MapEditor.Core`.

## Build the mod

The source is in [`mod/GnosticGameLink`](../mod/GnosticGameLink). It targets .NET Framework 4.8 and references the game's own assemblies. You need the .NET Framework 4.8 Developer Pack and the game installed. It shares [`GameLinkProtocol.cs`](../src/MapEditor.Core/GameLink/GameLinkProtocol.cs) with the editor, so both read requests the same way.

```powershell
mod/GnosticGameLink/build.ps1 -GamePath "C:\Program Files (x86)\Steam\steamapps\common\7 Days To Die"
```

Run the script with the game 3.4 install folder for the 3.x build and the vanilla game 2.6 install folder for the 2.x build. The script writes `GnosticGameLink-<version>.zip` or `GnosticGameLink-<version>-game2.zip` to `mod/GnosticGameLink/dist`. Add `-Install` to copy the selected build into `%AppData%\7DaysToDie\Mods`. The version comes from `ModInfo.xml`. The [README](../README.md#build-the-game-link-mod) tells how to keep the game folder in a local file instead of `-GamePath`.

## Licence

The mod is part of the editor's repository and is under the same licence, [GPL-3.0](../LICENSE).
