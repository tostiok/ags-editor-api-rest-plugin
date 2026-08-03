# AGS REST API — control an AGS Editor project over HTTP

An **Editor plugin** for [Adventure Game Studio](https://www.adventuregamestudio.co.uk/)
(not an engine/runtime plugin) that exposes a local REST API for reading and
editing the currently open game: rooms and their objects/hotspots/regions,
characters, sprites, script modules and view frames.

It runs inside `AGSEditor.exe` and operates on the same in-memory project the
Editor UI shows, so anything the API changes appears in the Editor immediately
(and, like any other change, needs saving to reach disk).

Typical uses: scripting bulk edits, driving the Editor from another machine or
another OS, building external tools, or letting an AI agent inspect and modify
a project.

---

## Install

1. Build (see [Building](#building)) or grab `ags.plugin.restapi.dll`.
2. Drop it into the AGS Editor installation folder, next to `AGSEditor.exe`
   (e.g. `C:\Program Files (x86)\Adventure Game Studio 3.6.2\`).
3. Restart the Editor. A **REST API** node appears in the project tree.

The Editor only scans for plugins at startup, so a new build needs an Editor
restart. Windows also locks the DLL while the Editor is running — close it
before overwriting the file.

### Why the file name matters

The Editor scans `ags*.dll` in its own install folder at startup
([`PluginsComponent.cs`](https://github.com/adventuregamestudio/ags/blob/master/Editor/AGS.Editor/Components/PluginsComponent.cs)):

- a name starting with `ags.plugin.` is loaded as a **.NET Editor plugin**: it
  looks for a class implementing `AGS.Types.IAGSEditorPlugin` with an
  `(IAGSEditor)` constructor, and instantiates it;
- any other `ags*.dll` is treated as a **native engine plugin** and will fail
  to load.

So the assembly name must keep the `ags.plugin.` prefix.

---

## Access keys

**A key is required by default, and the API is closed until you create one.**
With the requirement on and no keys configured it answers `401` to everything,
so there is no window where the port is open by accident.

In the Editor, open the **REST API** node in the project tree:

- **Generate** a key with a name and a permission.
- **read** — `GET` requests only. Anything else returns `403`.
- **write** — read and modify the project.
- Deleting every key closes the API again.
- **Require an access key to connect** — ticked by default. Untick it (it asks
  for confirmation) and the API answers **without any key, with write
  permission**; existing keys are then ignored. Only worth it on a machine
  where you trust every local process; the state label turns red as a reminder.

Keys and the requirement live in `%APPDATA%\AgsRestApi\config.json`, outside the
game folder, so they never end up committed next to `Game.agf`. The flag is
stored as `requireKey` and defaults to `true` when the file does not have it —
including files written by the older version, which used a `requireToken` flag
that defaulted to *off*; that old name is ignored so an upgrade never reopens a
bridge on its own.

Send the key as a header:

```bash
curl -H "Authorization: Bearer YOUR_KEY" http://localhost:48765/api/rooms
```

Requests that cannot set headers (an `<img src>` pointing at the API, for
example) may pass it as `?token=YOUR_KEY` instead.

### Security model

The listener binds to **loopback only** and cannot be reached from another
machine unless you tunnel the port yourself. Keys are a second layer, useful
against other local processes and against web pages that try to reach
`localhost`. Token comparison is constant-time.

---

## Port

The plugin listens on `http://localhost:48765/`. If that port is taken — most
often by a second Editor instance — it tries the following ports, up to 15
attempts.

Each instance writes `%TEMP%\AgsRestApi\instances\<port>.json` with its port,
PID and the project it has open, so a client can tell which instance is which:

```json
{"port":48765,"project":"C:\\...\\MyGame","pid":1234,"startedAt":"..."}
```

The file is removed on a clean shutdown; a crash can leave it orphaned until
another instance claims the same port.

---

## API

All endpoints live under `/api/`. The HTTP status is the primary signal
(`200` OK, `201` created, `400` bad arguments, `401` missing/invalid key,
`403` key lacks permission, `404` not found, `405` wrong verb, `409` conflict,
`500` internal error) and the body is the resource itself, or
`{"error": "..."}` on failure.

**`GET /api/doc`** (or plain `GET /api`) returns this same reference as JSON —
methods, paths, body parameters and the known limitations below — from a
single source (`Documentation.cs`) instead of this table. Prefer it over
reading this file if you are calling the API from a script or an agent.

| Resource | Endpoints |
|---|---|
| Status | `GET /api/ping` |
| Rooms | `GET/POST /api/rooms` · `GET /api/rooms/{n}` |
| | `POST /api/rooms/{n}/export-assets` · `POST /api/rooms/{n}/background` |
| | `POST /api/rooms/{n}/masks/{mask}/{fill-rect\|fill\|line}` |
| Room contents | `GET /api/rooms/{n}/{objects\|hotspots\|regions}` |
| | `GET/PUT /api/rooms/{n}/{objects\|hotspots\|regions}/{id}` |
| Characters | `GET/POST /api/characters` |
| | `GET/PUT/DELETE /api/characters/{idOrScriptName}` |
| Sprites | `GET/POST /api/sprites` · `GET/PUT/DELETE /api/sprites/{n}` |
| Scripts | `GET/POST /api/scripts` · `PUT/DELETE /api/scripts/{name}` |
| Views | `PUT /api/views/{id}/loops/{loopId}/frames` |
| Project | `POST /api/project/save` |
| Escape hatch | `POST /api/generic/{get\|set\|call}` |

```bash
# List rooms
curl -H "Authorization: Bearer $KEY" http://localhost:48765/api/rooms

# Move a room object
curl -X PUT -H "Authorization: Bearer $KEY" \
     http://localhost:48765/api/rooms/7/objects/1 -d '{"x":120,"y":540}'

# Save the project
curl -X POST -H "Authorization: Bearer $KEY" \
     http://localhost:48765/api/project/save -d '{}'
```

Characters accept either the numeric ID or the script name in the same slot:
`/api/characters/0` and `/api/characters/cEgo` are equivalent.

### Things worth knowing

- **There is no `load_room` endpoint.** Routes that need a room load it
  themselves, so clients never carry that state.
- **A POST with no body returns `411`.** `HttpListener` rejects it before the
  plugin sees it; send `-d '{}'` for endpoints that take no arguments
  (`export-assets`, `project/save`).
- **Reading view frames is not supported** (`405`). The underlying Editor API
  offers no read path for them, and returning an empty list would be a lie.
- **Nothing reaches disk on its own.** Every write mutates the Editor's
  in-memory project only. Call `POST /api/project/save` (or press Ctrl+S in the
  Editor) or the changes are lost when the Editor closes.

### `/api/game/*` is reserved

Nothing is served under `/api/game/*` today, and saving the project lives under
`/api/project/save` on purpose: `/api/game/*` is kept for controlling a
**running** game.

That is not hypothetical. When the game is launched from the Editor, both
processes talk over a named pipe (`DebugController` / `IEngineCommunication` in
`AGS.Editor`), which supports `START`, `SETBREAK`, `DELBREAK`, `RESUME`, `STEP`
and `EXIT`, and reports the call stack back when execution breaks. So a future
`POST /api/game/pause` or `/api/game/breakpoints` would belong on this same
server.

Two limits worth knowing before counting on it: the channel only exists when the
game was started from the Editor, and it offers no variable inspection — it is
debugger control, not game-state manipulation.

### What the AGS API does not allow

Verified against the AGS source, not assumed:

- There is no public `CreateNewRoom()` on any interface (unlike
  `CreateNewView()`), so `POST /api/rooms` reproduces what the Editor does
  internally and calls the one binary-writing step through reflection. Treat it
  as **experimental**: if the game cannot be saved automatically afterwards, the
  room files exist on disk but are not registered in `Game.agf` until you press
  Ctrl+S.
- `IRoomController` only exposes `GetAreaMaskPixel` (read) - there is no public
  way to import a background or paint masks through it. `AGS.Editor.NativeProxy`
  (internal, reached via reflection the same way `export-assets` already does)
  **does** have public `ImportBackground`/`ImportAreaMask`/`DrawFilledRectOntoMask`/
  `DrawFillOntoMask`/`DrawLineOntoMask` methods, which is what `POST
  /api/rooms/{n}/background` and `POST /api/rooms/{n}/masks/{mask}/...` call.
  Both are **experimental** in the same sense as `create_room`: verified against
  the real Editor source (`RoomSettingsEditor.cs`, `BaseAreasEditorFilter.cs`),
  not yet exercised against the real Editor at runtime.
- Neither `Sprite` nor `RoomObject` exposes a `Bitmap`, and masks have no public
  read path beyond one pixel at a time. `POST /api/rooms/{n}/export-assets`
  dumps the background, the room's object sprites, and all 4 area masks to PNG
  via reflection so external tools can display them.

---

## Building

Requires the .NET SDK; the project targets `net46` through
`Microsoft.NETFramework.ReferenceAssemblies`, so it also builds on Linux.

```bash
dotnet build -c Release
# -> bin/Release/net46/ags.plugin.restapi.dll
```

Only `AGS.Types.dll` is referenced at compile time (copy it from your AGS
install into `lib/`). The Editor's internal classes — `NativeProxy` and friends,
which live in `AGSEditor.exe` — are reached by reflection at runtime, where they
are already loaded in the same process.

---

## Legacy RPC protocol (deprecated)

Before the REST API, everything went through a single endpoint:

```bash
curl -X POST http://localhost:48765/ -d '{"action":"list_rooms","args":{}}'
```

It still works and honours the same keys and permissions, but it always answers
`200`/`400` regardless of the kind of error. **Use the REST API for anything
new**; this endpoint will be removed.

---

## Compatibility

Developed and tested against **AGS 3.6.2**. It relies on a handful of internal
Editor members through reflection, so a future AGS release could break those
specific calls — they fail with an explicit error rather than silently.
