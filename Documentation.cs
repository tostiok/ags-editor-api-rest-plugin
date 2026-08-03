using System.Collections.Generic;
using System.Linq;

namespace AgsRestApi
{
    // Machine-readable reference served at GET /api and GET /api/doc (same
    // content - "/api" is the index RestRouter already promised in its
    // "Route not found" message). Static data on purpose: routing here is a
    // handwritten switch (RestRouter/CommandHandler), not attribute-based, so
    // generating this by reflection would be just as fragile as writing it by
    // hand while pretending otherwise. Keep it in sync with RestRouter.cs and
    // Commands.cs - the same discipline the tables in README.md/AGENT_USAGE.md
    // already require.
    internal static class ApiDocumentation
    {
        public static Dictionary<string, object> Build()
        {
            return new Dictionary<string, object>
            {
                { "name", "AGS REST API" },
                { "description", "Local REST API exposed by the AGS Editor plugin. Controls the project currently open in the Editor - not a running game." },
                { "auth", new Dictionary<string, object>
                    {
                        { "required", "By default. Closed (401 to everything) until a key is created in the 'REST API' panel of the Editor's project tree." },
                        { "header", "Authorization: Bearer <key>" },
                        { "queryParam", "?token=<key> (for requests that cannot set headers, e.g. <img src>)" },
                        { "permissions", new[] { "read (GET only, 403 on anything else)", "write (read and modify)" } }
                    }
                },
                { "statusCodes", new Dictionary<string, object>
                    {
                        { "200", "OK" },
                        { "201", "Created" },
                        { "400", "Invalid arguments" },
                        { "401", "Missing or invalid key" },
                        { "403", "Key lacks permission" },
                        { "404", "Not found" },
                        { "405", "Method not allowed on this route" },
                        { "409", "Conflict (already exists)" },
                        { "500", "Internal error" }
                    }
                },
                { "knownLimitations", new[]
                    {
                        "POST /api/rooms creates an EMPTY room: no background, no painted masks. Use POST /api/rooms/{n}/background and /api/rooms/{n}/masks/{mask}/{fill|fill-rect|line} afterwards - IRoomController itself has no write path for either, but AGS.Editor.NativeProxy (internal, reached via reflection) does. Both are EXPERIMENTAL and untested against the real Editor - verified only against the AGS source (RoomSettingsEditor.cs, BaseAreasEditorFilter.cs), not runtime.",
                        "PUT /api/rooms/{n}/regions/{id} can only edit tint/lightLevel of a region - it does not paint the region's mask. Use POST /api/rooms/{n}/masks/regions/fill-rect (or fill/line) first to give the region actual pixels, then PUT to set its tint/lightLevel.",
                        "Reading view frames is not supported (405) - the Editor API offers no read path for them.",
                        "Nothing reaches disk on its own. Every write is in-memory only; call POST /api/project/save (or Ctrl+S in the Editor) or changes are lost when it closes.",
                        "POST /api/rooms is EXPERIMENTAL: no public CreateNewRoom() exists on any Editor interface, so it replicates RoomsComponent.CreateNewRoom() by hand and writes the .crm via reflection. Tested against AGS 3.6.2 only."
                    }
                },
                { "maskTypes", new[] { "Hotspots", "WalkBehinds", "WalkableAreas", "Regions" } },
                { "endpoints", Endpoints() },
                { "seeAlso", new[] { "README.md (architecture/install/build, in this same directory)", "AGENT_USAGE.md (operational gotchas: port discovery, region field names, create_room checklist)" } }
            };
        }

        private static List<object> Endpoints()
        {
            return new List<object>
            {
                Endpoint("GET", "/api", "This index. Same content as /api/doc."),
                Endpoint("GET", "/api/doc", "This index."),
                Endpoint("GET", "/api/ping", "Editor/game diagnostics: editorVersion, gameDirectory, characterCount, roomCount, currentRoomNumber."),

                Endpoint("GET", "/api/rooms", "List rooms: [{number, description}]."),
                Endpoint("POST", "/api/rooms", "Create an EMPTY room - see knownLimitations.",
                    Param("roomNumber", "int", true, null),
                    Param("width", "int", false, "defaults to the game's custom resolution width"),
                    Param("height", "int", false, "defaults to the game's custom resolution height")),
                Endpoint("GET", "/api/rooms/current", "The room already loaded in the Editor, without switching rooms."),
                Endpoint("GET", "/api/rooms/{n}", "Loads room n and returns roomNumber, width, height, hotspots[], regions[], objects[]."),
                Endpoint("POST", "/api/rooms/{n}/export-assets", "Dumps the room's background, object sprites and all 4 area masks to PNG under _RestApiExport/room{n}/, served back at GET /assets/room{n}/... Body must be present, even empty: -d '{}'."),
                Endpoint("POST", "/api/rooms/{n}/background", "EXPERIMENTAL. Import a new background image, resizing the room to match if the image is a different size (mirrors RoomsComponent.ImportBackground, see knownLimitations).",
                    Param("imagePath", "string", true, "path on the machine running the Editor"),
                    Param("backgroundNumber", "int", false, "default 0 (the main background)"),
                    Param("useExactPalette", "bool", false, "default true; only matters for 256-colour games")),
                Endpoint("POST", "/api/rooms/{n}/masks/{mask}/fill-rect", "EXPERIMENTAL. Paint a filled rectangle onto an area mask - see knownLimitations.",
                    Param("x1", "int", true, "room-space coordinates, not mask-space"),
                    Param("y1", "int", true, null),
                    Param("x2", "int", true, null),
                    Param("y2", "int", true, null),
                    Param("area", "int", true, "the hotspot/walkable area/region/walk-behind ID to paint; 0 erases")),
                Endpoint("POST", "/api/rooms/{n}/masks/{mask}/fill", "EXPERIMENTAL. Flood fill an area mask starting at (x, y) - see knownLimitations.",
                    Param("x", "int", true, "room-space coordinates"),
                    Param("y", "int", true, null),
                    Param("area", "int", true, "0 erases")),
                Endpoint("POST", "/api/rooms/{n}/masks/{mask}/line", "EXPERIMENTAL. Draw a line onto an area mask - see knownLimitations.",
                    Param("x1", "int", true, "room-space coordinates"),
                    Param("y1", "int", true, null),
                    Param("x2", "int", true, null),
                    Param("y2", "int", true, null),
                    Param("area", "int", true, "0 erases")),

                Endpoint("GET", "/api/rooms/{n}/objects", "List room objects (all painted objects)."),
                Endpoint("GET", "/api/rooms/{n}/objects/{id}", "One room object."),
                Endpoint("PUT", "/api/rooms/{n}/objects/{id}", "Edit a room object.",
                    Param("x", "int", false, null),
                    Param("y", "int", false, null),
                    Param("visible", "bool", false, null),
                    Param("pxPos", "int", false, "parallax custom property PxPos"),
                    Param("pyPos", "int", false, "parallax custom property PyPos"),
                    Param("baseline", "int", false, "also sets BaselineOverridden=true"),
                    Param("properties", "object", false, "any other custom property, by name: {\"FixScale\": true}")),

                Endpoint("GET", "/api/rooms/{n}/hotspots", "List room hotspots (all MAX_HOTSPOTS slots, painted or not)."),
                Endpoint("GET", "/api/rooms/{n}/hotspots/{id}", "One room hotspot."),
                Endpoint("PUT", "/api/rooms/{n}/hotspots/{id}", "Edit a room hotspot.",
                    Param("name", "string", false, null),
                    Param("description", "string", false, null),
                    Param("walkToX", "int", false, null),
                    Param("walkToY", "int", false, null)),

                Endpoint("GET", "/api/rooms/{n}/regions", "List room light regions (all MAX_REGIONS slots, painted or not)."),
                Endpoint("GET", "/api/rooms/{n}/regions/{id}", "One room region."),
                Endpoint("PUT", "/api/rooms/{n}/regions/{id}", "Edit tint/light of an EXISTING region - cannot create one, see knownLimitations.",
                    Param("tintEnabled", "bool", false, null),
                    Param("tintRed", "int", false, "0-255"),
                    Param("tintGreen", "int", false, "0-255"),
                    Param("tintBlue", "int", false, "0-255"),
                    Param("tintSaturation", "int", false, "0-100"),
                    Param("tintLuminance", "int", false, "0-100"),
                    Param("lightLevel", "int", false, "-100 to 100")),

                Endpoint("GET", "/api/characters", "List characters."),
                Endpoint("POST", "/api/characters", "Create a character.",
                    Param("scriptName", "string", true, null),
                    Param("realName", "string", false, "defaults to scriptName"),
                    Param("normalView", "int", false, null),
                    Param("startingRoom", "int", false, null),
                    Param("startX", "int", false, null),
                    Param("startY", "int", false, null),
                    Param("speechView", "int", false, null),
                    Param("idleView", "int", false, null)),
                Endpoint("GET", "/api/characters/{idOrScriptName}", "One character, by numeric id or ScriptName."),
                Endpoint("PUT", "/api/characters/{idOrScriptName}", "Edit a character.",
                    Param("realName", "string", false, null),
                    Param("normalView", "int", false, null),
                    Param("speechView", "int", false, null),
                    Param("idleView", "int", false, null),
                    Param("startingRoom", "int", false, null),
                    Param("startX", "int", false, null),
                    Param("startY", "int", false, null),
                    Param("diagonalLoops", "bool", false, null)),
                Endpoint("DELETE", "/api/characters/{idOrScriptName}", "Delete a character."),

                Endpoint("GET", "/api/sprites", "List sprites, with their recursive folder path."),
                Endpoint("POST", "/api/sprites", "Import a new sprite from an image file already on disk.",
                    Param("imagePath", "string", true, "path on the machine running the Editor, not the client's machine"),
                    Param("folderPath", "string", false, "created if missing, e.g. \"Characters/Ego\""),
                    Param("transparency", "string", false, "LeaveAsIs|TopLeft|BottomLeft|TopRight|BottomRight (default LeaveAsIs)"),
                    Param("useAlphaChannel", "bool", false, "default true")),
                Endpoint("GET", "/api/sprites/{n}", "Sprite info: number, width, height, alphaChannel, importAlphaChannel, folderName."),
                Endpoint("PUT", "/api/sprites/{n}", "Replace a sprite's image in place (keeps its number).",
                    Param("imagePath", "string", true, "path on the machine running the Editor"),
                    Param("transparency", "string", false, "see POST /api/sprites"),
                    Param("useAlphaChannel", "bool", false, "default true")),
                Endpoint("DELETE", "/api/sprites/{n}", "Delete a sprite (fails if it is in use)."),

                Endpoint("GET", "/api/scripts", "List registered script modules, in real tree order (order matters, see Commands.cs)."),
                Endpoint("POST", "/api/scripts", "Register a .asc/.ash file ALREADY on disk in the game folder as a project module.",
                    Param("name", "string", true, "without extension, e.g. \"CL_Shadow\" for CL_Shadow.asc/.ash"),
                    Param("index", "int", false, "-1 (default) = at the end of the tree; 0 = at the beginning (avoid, breaks load order)")),
                Endpoint("PUT", "/api/scripts/{name}", "Move an already registered module to an absolute position.",
                    Param("index", "int", true, "evaluated after removing it from its old position; -1 = at the end")),
                Endpoint("DELETE", "/api/scripts/{name}", "Unregister a module (does not delete the .asc/.ash from disk)."),

                Endpoint("PUT", "/api/views/{id}/loops/{loopId}/frames", "Replace all frames of a view loop. Creates the loop (and any missing loop before it) if needed.",
                    Param("frames", "array", true, "each item: {spriteNumber (required), delay, flipped, sound}"),
                    Param("runNextLoop", "bool", false, null)),

                Endpoint("POST", "/api/project/save", "Save the project to disk. Body must be present, even empty: -d '{}'."),

                Endpoint("GET", "/api/property-schema", "List the game-wide custom property DEFINITIONS (not per-object values), plus validTypes."),
                Endpoint("POST", "/api/property-schema", "Create a new custom property definition.",
                    Param("name", "string", true, null),
                    Param("description", "string", false, "defaults to name"),
                    Param("type", "string", false, "Boolean|Number|Text (default Number)"),
                    Param("defaultValue", "any", false, "a Boolean is stored as \"0\"/\"1\""),
                    Param("appliesToCharacters", "bool", false, "default false"),
                    Param("appliesToObjects", "bool", false, "default false"),
                    Param("appliesToHotspots", "bool", false, "default false"),
                    Param("appliesToRooms", "bool", false, "default false"),
                    Param("appliesToInvItems", "bool", false, "default false; at least one applies* must be true")),

                Endpoint("POST", "/api/generic/get", "Reflection escape hatch: read anything reachable from CurrentGame. See AGENT_USAGE.md for the path syntax.",
                    Param("path", "string", true, "e.g. \"Views.FindViewByID(12,true).Loops[3].RunNextLoop\"")),
                Endpoint("POST", "/api/generic/set", "Reflection escape hatch: set a public writable property reachable from CurrentGame.",
                    Param("path", "string", true, null),
                    Param("value", "any", false, null)),
                Endpoint("POST", "/api/generic/call", "Reflection escape hatch: invoke a public AGS.Types method reachable from CurrentGame.",
                    Param("path", "string", false, "target object; omit to call on CurrentGame itself"),
                    Param("method", "string", true, null),
                    Param("args", "array", false, "positional arguments"))
            };
        }

        private static Dictionary<string, object> Endpoint(string method, string path, string description, params Dictionary<string, object>[] parameters)
        {
            var entry = new Dictionary<string, object> { { "method", method }, { "path", path }, { "description", description } };
            if (parameters.Length > 0) entry["body"] = parameters.Cast<object>().ToList();
            return entry;
        }

        private static Dictionary<string, object> Param(string name, string type, bool required, string note)
        {
            var p = new Dictionary<string, object> { { "name", name }, { "type", type }, { "required", required } };
            if (note != null) p["note"] = note;
            return p;
        }
    }
}
