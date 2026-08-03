using System;
using System.Collections.Generic;
using System.Linq;

namespace AgsRestApi
{
    // REST layer on top of the CommandHandler. Translates method+path into the
    // same actions the historical RPC exposes (POST / with {action, args}),
    // without duplicating domain logic: everything ends up in
    // _handler.Dispatch(). It lives in its own file on purpose - that way
    // adding/moving routes does not touch Commands.cs, the most shared file of
    // the plugin.
    //
    // Conventions:
    // - Everything hangs off /api/.
    // - The room number goes in the path; the room loads itself (load_room) on
    //   the routes that need it, so the client carries no state around.
    // - Codes: 200 OK, 201 on create, 400 invalid args, 404 does not exist,
    //   409 conflict (already exists), 500 internal error.
    internal class RestRouter
    {
        private readonly CommandHandler _handler;

        public RestRouter(CommandHandler handler)
        {
            _handler = handler;
        }

        internal class RestResponse
        {
            public int StatusCode;
            public object Body;

            public RestResponse(int statusCode, object body)
            {
                StatusCode = statusCode;
                Body = body;
            }
        }

        public static bool IsApiPath(string path)
        {
            return path != null && (path == "/api" || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase));
        }

        public RestResponse Handle(string method, string path, Dictionary<string, object> body)
        {
            body = body ?? new Dictionary<string, object>();
            string[] seg = path.Trim('/').Split('/');
            // seg[0] is always "api" (IsApiPath guarantees it).

            try
            {
                return Route(method.ToUpperInvariant(), seg, body);
            }
            catch (NotFoundException ex)
            {
                return Error(404, ex.Message);
            }
            catch (ConflictException ex)
            {
                return Error(409, ex.Message);
            }
            catch (BadRequestException ex)
            {
                return Error(400, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                // Domain error that predates the typed exceptions, or one that
                // was not worth classifying: treat it as a bad request. The
                // catches above must stay ahead of this one, since all three
                // derive from InvalidOperationException.
                return Error(400, ex.Message);
            }
            catch (Exception ex)
            {
                return Error(500, ex.Message);
            }
        }

        private RestResponse Route(string method, string[] seg, Dictionary<string, object> body)
        {
            // GET /api itself: the index promised by every "Route not found"
            // error, and by the RejectUnauthorized hint in RestApiServer.
            if (seg.Length < 2) return RouteDoc(method);

            switch (seg[1].ToLowerInvariant())
            {
                case "doc": return RouteDoc(method);
                case "ping": return RouteSimple(method, "GET", "ping", null);
                case "rooms": return RouteRooms(method, seg, body);
                case "characters": return RouteCharacters(method, seg, body);
                case "sprites": return RouteSprites(method, seg, body);
                case "scripts": return RouteScripts(method, seg, body);
                case "views": return RouteViews(method, seg, body);
                case "project": return RouteProject(method, seg, body);
                case "property-schema": return RoutePropertySchema(method, seg, body);
                case "generic": return RouteGeneric(method, seg, body);
                default:
                    return Error(404, "Unknown resource: /" + seg[1]);
            }
        }

        // ---------------------------------------------------------------
        // /api/rooms
        // ---------------------------------------------------------------

        private RestResponse RouteRooms(string method, string[] seg, Dictionary<string, object> body)
        {
            // /api/rooms
            if (seg.Length == 2)
            {
                if (method == "GET") return Ok(_handler.Dispatch("list_rooms", null));
                if (method == "POST") return Created(_handler.Dispatch("create_room", body));
                return MethodNotAllowed(method, "GET, POST");
            }

            // /api/rooms/current - whichever room is already loaded in the
            // Editor, without switching rooms. Useful for a client that does
            // not track room numbers itself (e.g. it just wants to reflect
            // whatever the user has open right now).
            if (seg.Length == 3 && string.Equals(seg[2], "current", StringComparison.OrdinalIgnoreCase))
            {
                if (method != "GET") return MethodNotAllowed(method, "GET");
                return Ok(_handler.Dispatch("get_room_details", null));
            }

            int roomNumber;
            if (!int.TryParse(seg[2], out roomNumber))
                return Error(400, "Invalid room number: " + seg[2]);

            // /api/rooms/{n}
            if (seg.Length == 3)
            {
                if (method == "GET") return Ok(LoadAndGetRoom(roomNumber));
                return MethodNotAllowed(method, "GET");
            }

            string sub = seg[3].ToLowerInvariant();

            // /api/rooms/{n}/export-assets
            if (sub == "export-assets" && seg.Length == 4)
            {
                if (method != "POST") return MethodNotAllowed(method, "POST");
                LoadRoom(roomNumber);
                return Ok(_handler.Dispatch("export_room_assets", new Dictionary<string, object>()));
            }

            // /api/rooms/{n}/background - import a new background image.
            // EXPERIMENTAL (NativeProxy via reflection, see NativeInterop).
            if (sub == "background" && seg.Length == 4)
            {
                if (method != "POST") return MethodNotAllowed(method, "POST");
                LoadRoom(roomNumber);
                var args = new Dictionary<string, object>(body);
                args["roomNumber"] = roomNumber;
                return Ok(_handler.Dispatch("import_room_background", args));
            }

            // /api/rooms/{n}/masks/{mask}/{fill-rect|fill|line} - paint an area
            // mask (walkable areas/hotspots/regions/walk-behinds).
            // EXPERIMENTAL (NativeProxy via reflection, see NativeInterop).
            if (sub == "masks")
            {
                if (seg.Length != 6)
                    return Error(404, "Route not found. Expected: /api/rooms/{n}/masks/{mask}/{fill-rect|fill|line}");

                string maskAction;
                switch (seg[5].ToLowerInvariant())
                {
                    case "fill-rect": maskAction = "fill_room_mask_rect"; break;
                    case "fill": maskAction = "fill_room_mask"; break;
                    case "line": maskAction = "draw_room_mask_line"; break;
                    default: return Error(404, "Unknown mask operation: " + seg[5]);
                }

                if (method != "POST") return MethodNotAllowed(method, "POST");
                LoadRoom(roomNumber);
                var args = new Dictionary<string, object>(body);
                args["roomNumber"] = roomNumber;
                args["mask"] = seg[4];
                return Ok(_handler.Dispatch(maskAction, args));
            }

            // /api/rooms/{n}/{objects|hotspots|regions}[/{id}]
            string collectionKey, editAction, idArgName;
            switch (sub)
            {
                case "objects": collectionKey = "objects"; editAction = "edit_room_object"; idArgName = "objectId"; break;
                case "hotspots": collectionKey = "hotspots"; editAction = "edit_room_hotspot"; idArgName = "hotspotId"; break;
                case "regions": collectionKey = "regions"; editAction = "edit_room_region"; idArgName = "regionId"; break;
                default: return Error(404, "Unknown room sub-resource: /" + sub);
            }

            if (seg.Length == 4)
            {
                if (method != "GET") return MethodNotAllowed(method, "GET");
                return Ok(GetRoomCollection(roomNumber, collectionKey));
            }

            if (seg.Length == 5)
            {
                int itemId;
                if (!int.TryParse(seg[4], out itemId))
                    return Error(400, "Invalid id: " + seg[4]);

                if (method == "GET")
                {
                    object item = FindById(GetRoomCollection(roomNumber, collectionKey), itemId);
                    if (item == null) return Error(404, "Room " + roomNumber + " has no " + sub + " with id " + itemId);
                    return Ok(item);
                }
                if (method == "PUT")
                {
                    LoadRoom(roomNumber);
                    var args = new Dictionary<string, object>(body);
                    args[idArgName] = itemId;
                    args["roomNumber"] = roomNumber;
                    return Ok(_handler.Dispatch(editAction, args));
                }
                return MethodNotAllowed(method, "GET, PUT");
            }

            return Error(404, "Route not found.");
        }

        private void LoadRoom(int roomNumber)
        {
            _handler.Dispatch("load_room", new Dictionary<string, object> { { "roomNumber", roomNumber } });
        }

        private object LoadAndGetRoom(int roomNumber)
        {
            LoadRoom(roomNumber);
            return _handler.Dispatch("get_room_details", null);
        }

        private List<object> GetRoomCollection(int roomNumber, string key)
        {
            var details = LoadAndGetRoom(roomNumber) as Dictionary<string, object>;
            if (details == null) return new List<object>();
            object collection;
            if (!details.TryGetValue(key, out collection)) return new List<object>();
            return (collection as IEnumerable<object>) != null
                ? ((IEnumerable<object>)collection).ToList()
                : new List<object>();
        }

        private static object FindById(IEnumerable<object> items, int id)
        {
            foreach (object item in items)
            {
                var dict = item as Dictionary<string, object>;
                if (dict == null) continue;
                object value;
                if (dict.TryGetValue("id", out value) && Convert.ToInt32(value) == id) return item;
            }
            return null;
        }

        // ---------------------------------------------------------------
        // /api/characters
        // ---------------------------------------------------------------

        private RestResponse RouteCharacters(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 2)
            {
                if (method == "GET") return Ok(_handler.Dispatch("list_characters", null));
                if (method == "POST") return Created(_handler.Dispatch("create_character", body));
                return MethodNotAllowed(method, "GET, POST");
            }

            if (seg.Length == 3)
            {
                // Identified by numeric ID or by ScriptName, same as the RPC
                // (FindCharacter accepts either of the two).
                var idArgs = IdentityArgs(seg[2], "id", "scriptName");

                if (method == "GET")
                {
                    var all = _handler.Dispatch("list_characters", null) as IEnumerable<object>;
                    object found = FindCharacter(all, seg[2]);
                    if (found == null) return Error(404, "No character named '" + seg[2] + "'");
                    return Ok(found);
                }
                if (method == "PUT")
                {
                    var args = new Dictionary<string, object>(body);
                    foreach (var kv in idArgs) args[kv.Key] = kv.Value;
                    return Ok(_handler.Dispatch("edit_character", args));
                }
                if (method == "DELETE") return Ok(_handler.Dispatch("delete_character", idArgs));
                return MethodNotAllowed(method, "GET, PUT, DELETE");
            }

            return Error(404, "Route not found.");
        }

        private static object FindCharacter(IEnumerable<object> characters, string idOrName)
        {
            if (characters == null) return null;
            int numericId;
            bool isNumeric = int.TryParse(idOrName, out numericId);
            foreach (object c in characters)
            {
                var dict = c as Dictionary<string, object>;
                if (dict == null) continue;
                object idValue, nameValue;
                if (isNumeric && dict.TryGetValue("id", out idValue) && Convert.ToInt32(idValue) == numericId) return c;
                if (dict.TryGetValue("scriptName", out nameValue) &&
                    string.Equals(Convert.ToString(nameValue), idOrName, StringComparison.OrdinalIgnoreCase)) return c;
            }
            return null;
        }

        // ---------------------------------------------------------------
        // /api/sprites
        // ---------------------------------------------------------------

        private RestResponse RouteSprites(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 2)
            {
                if (method == "GET") return Ok(_handler.Dispatch("list_sprites", null));
                if (method == "POST") return Created(_handler.Dispatch("create_sprite", body));
                return MethodNotAllowed(method, "GET, POST");
            }

            if (seg.Length == 3)
            {
                int spriteNumber;
                if (!int.TryParse(seg[2], out spriteNumber))
                    return Error(400, "Invalid sprite number: " + seg[2]);

                var args = new Dictionary<string, object>(body);
                args["spriteNumber"] = spriteNumber;

                if (method == "GET") return Ok(_handler.Dispatch("get_sprite_info", args));
                if (method == "PUT") return Ok(_handler.Dispatch("replace_sprite", args));
                if (method == "DELETE") return Ok(_handler.Dispatch("delete_sprite", args));
                return MethodNotAllowed(method, "GET, PUT, DELETE");
            }

            return Error(404, "Route not found.");
        }

        // ---------------------------------------------------------------
        // /api/scripts
        // ---------------------------------------------------------------

        private RestResponse RouteScripts(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 2)
            {
                if (method == "GET") return Ok(_handler.Dispatch("list_scripts", null));
                if (method == "POST") return Created(_handler.Dispatch("add_script", body));
                return MethodNotAllowed(method, "GET, POST");
            }

            if (seg.Length == 3)
            {
                var args = new Dictionary<string, object>(body);
                args["name"] = Uri.UnescapeDataString(seg[2]);

                // PUT on an already registered module = reorder it (it is the
                // only mutable thing about a script from the bridge; the
                // contents are edited on disk, not through here).
                if (method == "PUT") return Ok(_handler.Dispatch("reorder_script", args));
                if (method == "DELETE") return Ok(_handler.Dispatch("remove_script", args));
                return MethodNotAllowed(method, "PUT, DELETE");
            }

            return Error(404, "Route not found.");
        }

        // ---------------------------------------------------------------
        // /api/views/{id}/loops/{loopId}/frames
        // ---------------------------------------------------------------

        private RestResponse RouteViews(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 6 &&
                string.Equals(seg[3], "loops", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(seg[5], "frames", StringComparison.OrdinalIgnoreCase))
            {
                int viewId, loopId;
                if (!int.TryParse(seg[2], out viewId)) return Error(400, "Invalid view id: " + seg[2]);
                if (!int.TryParse(seg[4], out loopId)) return Error(400, "Invalid loop id: " + seg[4]);

                if (method == "PUT")
                {
                    var args = new Dictionary<string, object>(body);
                    args["viewId"] = viewId;
                    args["loopId"] = loopId;
                    return Ok(_handler.Dispatch("set_view_loop_frames", args));
                }
                // There is no frame read action in CommandHandler, so GET
                // cannot be served yet (it would lie with an empty list).
                return MethodNotAllowed(method, "PUT");
            }

            return Error(404, "Route not found. Expected: /api/views/{id}/loops/{loopId}/frames");
        }

        // ---------------------------------------------------------------
        // /api/project - the project files the Editor has open.
        //
        // /api/game/* is deliberately NOT used for this, and stays reserved for
        // controlling a RUNNING game. That is not hypothetical: when the game is
        // launched from the Editor, the two processes talk over a named pipe
        // (AGS.Editor.DebugController / IEngineCommunication), which supports
        // START, SETBREAK, DELBREAK, RESUME, STEP and EXIT. Saving the project
        // has nothing to do with that, so it lives here instead.
        // ---------------------------------------------------------------

        private RestResponse RouteProject(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 3 && string.Equals(seg[2], "save", StringComparison.OrdinalIgnoreCase))
            {
                if (method != "POST") return MethodNotAllowed(method, "POST");
                return Ok(_handler.Dispatch("save_game", null));
            }
            return Error(404, "Route not found.");
        }

        // ---------------------------------------------------------------
        // /api/property-schema - the DEFINITIONS of the custom properties
        // (game-wide), not the per-object values. Those travel with their owner
        // (e.g. PUT /api/rooms/{n}/objects/{id} with {"properties": {...}}).
        //
        // The GET also reports the valid types, which is the only trustworthy
        // way to know how AGS names them and how it serialises a Boolean's
        // default value.
        // ---------------------------------------------------------------

        private RestResponse RoutePropertySchema(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length != 2) return Error(404, "Route not found. Expected: /api/property-schema");
            if (method == "GET") return Ok(_handler.Dispatch("list_property_schema", null));
            if (method == "POST") return Created(_handler.Dispatch("create_property_schema_item", body));
            return MethodNotAllowed(method, "GET, POST");
        }

        // ---------------------------------------------------------------
        // /api/generic - reflection escape hatch, it does not fit REST but is
        // exposed anyway so nobody is forced back to the old RPC.
        // ---------------------------------------------------------------

        private RestResponse RouteGeneric(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length != 3) return Error(404, "Route not found. Expected: /api/generic/{get|set|call}");
            if (method != "POST") return MethodNotAllowed(method, "POST");

            switch (seg[2].ToLowerInvariant())
            {
                case "get": return Ok(_handler.Dispatch("generic_get", body));
                case "set": return Ok(_handler.Dispatch("generic_set", body));
                case "call": return Ok(_handler.Dispatch("generic_call", body));
                default: return Error(404, "Unknown generic operation: " + seg[2]);
            }
        }

        // ---------------------------------------------------------------
        // /api and /api/doc - machine-readable endpoint reference. See
        // ApiDocumentation for why this is static data, not reflection.
        // ---------------------------------------------------------------

        private RestResponse RouteDoc(string method)
        {
            if (method != "GET") return MethodNotAllowed(method, "GET");
            return Ok(ApiDocumentation.Build());
        }

        // ---------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------

        private RestResponse RouteSimple(string method, string allowed, string action, Dictionary<string, object> args)
        {
            if (method != allowed) return MethodNotAllowed(method, allowed);
            return Ok(_handler.Dispatch(action, args));
        }

        // A path segment that can be a numeric ID or a name: it is sent under
        // whichever key applies so the CommandHandler resolves it the way it
        // always does.
        private static Dictionary<string, object> IdentityArgs(string segment, string numericKey, string nameKey)
        {
            int numericId;
            var args = new Dictionary<string, object>();
            if (int.TryParse(segment, out numericId)) args[numericKey] = numericId;
            else args[nameKey] = Uri.UnescapeDataString(segment);
            return args;
        }

        private static RestResponse Ok(object result) { return new RestResponse(200, result); }
        private static RestResponse Created(object result) { return new RestResponse(201, result); }

        private static RestResponse Error(int status, string message)
        {
            return new RestResponse(status, new Dictionary<string, object> { { "error", message } });
        }

        private static RestResponse MethodNotAllowed(string method, string allowed)
        {
            return new RestResponse(405, new Dictionary<string, object>
            {
                { "error", method + " is not allowed on this route." },
                { "allowed", allowed }
            });
        }
    }
}
