# How to use the AGS REST API (for an agent)

Quick operational reference. For architecture/install/build, see `README.md`
in this same directory — this file is only what you need to *use* an
already-installed bridge, without having to reread the rest.

## 0. Precondition: find the port and bring up the SSH tunnel

If only one Editor is open, it is almost always on the base port `48765`. But
if **several Editor instances are open at once** (for example, one where a
person works by hand and another for this bridge to use), each instance tries
the next port (`48766`, `48767`, ...) when the previous one is already taken —
do not assume `48765` without checking.

Each instance leaves a file at
`%TEMP%\AgsRestApi\instances\<port>.json` (Windows) — reachable through
whatever mount you use to access that machine's filesystem from Linux (e.g.
an SSHFS mount of `C:\Users\<user>\AppData\Local\Temp\AgsRestApi\instances\`).
Each file has `{"port", "project", "pid", "startedAt"}`, where `project` is
the `DirectoryPath` of the game loaded in that instance. List those files to
find which port corresponds to the project/instance you want to control (a
file disappears only if that instance closed the Editor cleanly; if it was
orphaned by an abrupt shutdown, it only gets overwritten the next time
someone claims that same port).

Once you know the port, check/bring up the tunnel (same host as your mount):

```bash
curl -sS --max-time 3 http://localhost:PORT/api/ping \
  || ssh -f -N -L PORT:127.0.0.1:PORT user@windows-host.local
```

**The tunnel target is `127.0.0.1`, not `localhost`** (measured: with
`-L PORT:localhost:PORT` the `localhost` resolves on the Windows side and the
connection dies on the remote end). The symptom is misleading, because `curl`
connects fine to the local end of the tunnel and only then reports
`Empty reply from server`, which looks like a broken bridge but is not.

If the ping keeps failing after bringing up the tunnel, the AGS Editor is not
open on Windows (the plugin only runs while the Editor is open) — tell the
user, do not assume the Editor can be opened remotely. Watch for one edge
case: if the Editor is open but was reopened, `netstat` can show the port
`LISTENING` under PID 4 (`http.sys`, the kernel reservation) with nobody
actually listening, and the instance file is left with the old PID. Compare
the `pid` in the `.json` against `tasklist | findstr AGSEditor` before
declaring the bridge dead.

## 0.1 Access keys

The **REST API** panel in the Editor's project tree lets you create several
keys, each with `read` or `write` permission. By default a key **is
required**, so every request needs one:

```bash
curl -sS -H "Authorization: Bearer <key>" http://localhost:48765/api/rooms
# GETs for images/pages cannot send headers: use ?token=<key> instead
```

- `read` → `GET` only on the REST API. Any other verb gets **403** (not 401:
  the key is valid, it just lacks permission).
- `write` → everything.
- No key or an invalid key → **401**.
- With no key created at all, the API is **closed**: it answers 401 to
  everything, with a message saying to create one from the panel.
- If *"Require an access key to connect"* is unticked in the panel, the API
  answers **with no key and write permission** (existing keys are not even
  looked at). A 401 with a correct `Authorization` header and a 200 with no
  header at all are the two signals of which mode it is in.

`fine` (per-resource permissions) is reserved but **not implemented**: a key
with that scope in the config is treated as `read`.

## 1. Protocol: REST API (recommended)

Everything hangs off `/api/`. The HTTP status is the primary signal (200 OK,
201 created, 400 bad args, 404 not found, 405 method not allowed, 409
conflict, 500 internal error) and the body carries the resource directly, or
`{"error": "..."}` if something failed.

**`GET /api/doc`** (with a key) returns this same reference as JSON —
methods, paths, each body's args, and the known limitations (§5, §4) —
without having to read this file or the C# code. The table and notes below
still work as operational context (port gotchas, field names), but for "what
endpoints/args exist" prefer the endpoint itself.

```bash
curl -sS http://localhost:48765/api/rooms
curl -sS -X PUT http://localhost:48765/api/rooms/7/objects/1 -d '{"x":-200}'
```

| Resource | Endpoints |
|---|---|
| Status | `GET /api/ping` |
| Rooms | `GET/POST /api/rooms` · `GET /api/rooms/{n}` · `GET /api/rooms/current` |
| | `POST /api/rooms/{n}/export-assets` · `POST /api/rooms/{n}/background` (§5.1) |
| | `POST /api/rooms/{n}/masks/{mask}/{fill-rect\|fill\|line}` (§5.1) |
| Objects/hotspots/regions | `GET /api/rooms/{n}/{objects\|hotspots\|regions}` |
| | `GET/PUT /api/rooms/{n}/{objects\|hotspots\|regions}/{id}` |
| Characters | `GET/POST /api/characters` · `GET/PUT/DELETE /api/characters/{idOrScriptName}` |
| Sprites | `GET/POST /api/sprites` · `GET/PUT/DELETE /api/sprites/{n}` |
| Scripts | `GET/POST /api/scripts` · `PUT/DELETE /api/scripts/{name}` (PUT = reorder) |
| Views | `PUT /api/views/{id}/loops/{loopId}/frames` |
| Project | `POST /api/project/save` (`/api/game/*` stays reserved for the running game) |
| Escape hatch | `POST /api/generic/{get\|set\|call}` (reflection, see §7) |

Usage notes:

- **There is no `load_room`**: routes that need a room load it themselves, so
  the client carries no state. `GET /api/rooms/7/objects` works no matter
  which room the Editor had open. The one exception is
  `GET /api/rooms/current`, which returns whatever room is already loaded
  without changing it (for a client that does not know or care which room
  number is open).
- **CORS**: every response carries `Access-Control-Allow-Origin: *`, and
  `OPTIONS` is answered with no authentication required (preflight). Meant
  for clients served from a different origin, such as a companion web tool.
- Characters are identified by numeric ID **or** by `scriptName` in the same
  path slot (`/api/characters/0` and `/api/characters/cHero` are
  equivalent).
- **A POST with no body returns 411** (`Length Required`): `HttpListener`
  rejects it before it reaches the plugin. For action endpoints that take no
  body (`export-assets`, `project/save`) send `-d '{}'` or
  `-H "Content-Length: 0"`.
- `GET` on view frames **does not exist** (405): `CommandHandler` has no read
  action for that, and returning an empty list would be a lie.

## 1.1 Legacy RPC protocol (deprecated, still works)

POST to `http://localhost:48765/`, JSON body `{"action": "...", "args": {...}}`.
Response `{"ok": true, "result": ...}` or `{"ok": false, "error": "..."}`.
Always 200/400, regardless of the kind of error.

```bash
curl -sS -X POST http://localhost:48765/ -H "Content-Type: application/json" \
  -d '{"action":"ping"}'
```

Kept so older scripts that already use it keep working. **Use the REST API
above for anything new** — the action table in §3 is still the reference for
which arguments each operation takes, since REST ends up calling the same
actions.

## 2. Before writing: read, do not assume

`list_characters` and `list_rooms` are verified against a real project. Run
them before creating anything (character, sprite, room) to avoid clashing
with an existing `scriptName`/number — creation actions fail with a clear
`"error"` if it already exists, but checking first is cheaper.

## 3. Commands and minimum args

| Action | Required args | Notes |
|---|---|---|
| `ping` | — | health check + context (game, room/character counts, loaded room) |
| `list_characters` | — | |
| `create_character` | `scriptName` | fails if the `scriptName` already exists |
| `edit_character` | `id` or `scriptName` | identifies the character by either |
| `delete_character` | `id` or `scriptName` | same |
| `list_sprites` | — | walks every folder, returns an assembled `folderPath` (`"A/B/C"`) |
| `get_sprite_info` | `spriteNumber` | `folderName` is only the immediate folder, not the full path |
| `create_sprite` | `imagePath` | `imagePath` is a **Windows** path (`C:\...`), not the Linux mount path |
| `replace_sprite` | `spriteNumber`, `imagePath` | same |
| `delete_sprite` | `spriteNumber` | fails if the sprite is in use (exception carries the report) |
| `list_scripts` | — | real order of the script tree, with its `index` |
| `add_script` | `name` | the `.asc`/`.ash` files must ALREADY be on disk in the game folder; `index` optional (default `-1` = at the end) — see §5 |
| `reorder_script` | `name`, `index` | moves an already-registered module; `index` is evaluated after it is removed from its old position |
| `list_rooms` | — | |
| `load_room` | `roomNumber` | needed before `edit_room_*`/`get_room_details` |
| `get_room_details` | — | hotspots/regions/objects of the loaded room — includes ALL slots (up to AGS's maximum), not just the ones in use |
| `edit_room_hotspot` | `hotspotId` | requires `load_room` for that room first |
| `edit_room_region` | `regionId` | same — see property names below |
| `edit_room_object` | `objectId` | `x`/`y` → `StartX`/`StartY`; `pxPos`/`pyPos` → custom properties `PxPos`/`PyPos` (used by parallax-scrolling modules) |
| `export_room_assets` | — | dumps the background and the loaded room's object sprites to PNG, in `<gameDir>/_RestApiExport/room<N>/` |
| `create_room` | `roomNumber` | **experimental**, see §5 |
| `save_game` | — | best-effort, can return `"saved": false` |

## 4. Naming gotcha: design-time vs. runtime

`edit_room_region` uses the **design-time** API's names
(`AGS.Types.RoomRegion`), which are **not** the same as in AGScript (runtime):

| Here (`edit_room_region`) | Do NOT use (that is AGScript) |
|---|---|
| `tintEnabled` → `UseColourTint` | `TintEnabled` |
| `tintRed` → `RedTint` | `TintRed` |
| `tintGreen` → `GreenTint` | `TintGreen` |
| `tintBlue` → `BlueTint` | `TintBlue` |
| `tintSaturation` / `tintLuminance` / `lightLevel` | (these do match) |

In `edit_room_hotspot` the short name field is `name` (maps to
`RoomHotspot.Name`), not `scriptName`.

## 5. `create_room`: read this before calling it

There is no public AGS API to create rooms - this action reimplements the
Editor's internal logic by hand and uses reflection for the step that writes
the `.crm`. After calling it:

1. Check `result.gameSaved`. If it is `false`, the files (`.crm`/`.asc`) are
   already on disk but the room **was not registered in `Game.agf`** — tell
   the user to open the Editor and save with Ctrl+S before closing the
   project, or the reference is lost (the files would become orphaned).
2. This action does NOT paint masks (walkable areas/regions/hotspots) or
   import a background — the room is born with blank masks. Visual room
   design still needs the AGS Editor by hand.
3. If it fails with a reflection exception (member not found), something
   changed internally in the installed AGS version — do not retry with
   different args, it is a compatibility problem, not a usage one.

## 5.1 `background`/`masks`: same level of caution as `create_room`

Like `create_room`, these reimplement by hand what the Editor does
(`RoomsComponent.ImportBackground`/`BaseAreasEditorFilter`) using reflection
over `NativeProxy` because there is no public API for this — verified
against the real AGS source, but **not yet exercised against a real Editor**.

- `fill-rect`/`fill`/`line` coordinates are in ROOM space (the same scale as
  `width`/`height`), not mask space — `NativeProxy` does the conversion
  internally.
- `mask` is one of `Hotspots`/`WalkBehinds`/`WalkableAreas`/`Regions`
  (case-insensitive). `area` is the ID being painted (0 = erase). To create a
  new region (not just edit an existing one's tint, see §4): paint first with
  `POST .../masks/regions/fill-rect` and **then** `PUT
  /api/rooms/{n}/regions/{id}` for the tint/lightLevel.
- If the new background has a different size than the room, the room gets
  **resized** to match (width/height and all 4 edges reset to the full size)
  - there is no option to scale the image instead of resizing the room.
- After painting, `POST /api/rooms/{n}/export-assets` now also dumps
  `mask_hotspots.png`/`mask_walkbehinds.png`/`mask_walkableareas.png`/
  `mask_regions.png` - it is the only way to visually verify the result
  without opening the Editor.

## 6. What to do when something fails

- `{"ok": false, "error": "..."}` with a clear message → a usage error
  (missing arg, duplicate `scriptName`/number, room not loaded). Fix and
  retry.
- Timeout / connection refused → the tunnel dropped or the Editor closed, go
  back to step 0.
- An exception with internal `AGS.Editor` class/method names in the message
  → comes from `NativeInterop.cs` (reflection), typically in `create_room` or
  `save_game`. Not recoverable from here; report it, do not retry in a loop.
