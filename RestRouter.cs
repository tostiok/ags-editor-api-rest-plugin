using System;
using System.Collections.Generic;
using System.Linq;

namespace ClaudeBridge
{
    // Capa REST sobre el CommandHandler. Traduce metodo+path a las mismas
    // acciones que expone el RPC historico (POST / con {action, args}), sin
    // duplicar logica de dominio: todo termina en _handler.Dispatch(). Vive en
    // su propio archivo a proposito - asi agregar/mover rutas no toca
    // Commands.cs, que es el archivo mas compartido del plugin.
    //
    // Convenciones:
    // - Todo cuelga de /api/.
    // - El numero de room va en el path; la room se carga sola (load_room) en
    //   las rutas que la necesitan, asi el cliente no arrastra estado.
    // - Codigos: 200 OK, 201 al crear, 400 args invalidos, 404 no existe,
    //   409 conflicto (ya existe), 500 error interno.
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
            // seg[0] siempre es "api" (IsApiPath lo garantiza).

            try
            {
                return Route(method.ToUpperInvariant(), seg, body);
            }
            catch (InvalidOperationException ex)
            {
                // CommandHandler comunica los errores de dominio como
                // InvalidOperationException con mensaje en castellano. No hay
                // tipos de excepcion distintos por caso, asi que el status se
                // infiere del texto - si algun dia Commands.cs usa excepciones
                // tipadas, esto deberia mirar el tipo en vez del mensaje.
                int status = 400;
                string msg = ex.Message ?? "";
                if (msg.IndexOf("No existe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("no tiene", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("No hay un modulo", StringComparison.OrdinalIgnoreCase) >= 0)
                    status = 404;
                else if (msg.IndexOf("Ya existe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         msg.IndexOf("Ya hay", StringComparison.OrdinalIgnoreCase) >= 0)
                    status = 409;
                return Error(status, ex.Message);
            }
            catch (Exception ex)
            {
                return Error(500, ex.Message);
            }
        }

        private RestResponse Route(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length < 2) return Error(404, "Ruta no encontrada. Ver GET /api para el indice.");

            switch (seg[1].ToLowerInvariant())
            {
                case "ping": return RouteSimple(method, "GET", "ping", null);
                case "rooms": return RouteRooms(method, seg, body);
                case "characters": return RouteCharacters(method, seg, body);
                case "sprites": return RouteSprites(method, seg, body);
                case "scripts": return RouteScripts(method, seg, body);
                case "views": return RouteViews(method, seg, body);
                case "game": return RouteGame(method, seg, body);
                case "generic": return RouteGeneric(method, seg, body);
                default:
                    return Error(404, "Recurso desconocido: /" + seg[1]);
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

            int roomNumber;
            if (!int.TryParse(seg[2], out roomNumber))
                return Error(400, "Numero de room invalido: " + seg[2]);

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

            // /api/rooms/{n}/{objects|hotspots|regions}[/{id}]
            string collectionKey, editAction, idArgName;
            switch (sub)
            {
                case "objects": collectionKey = "objects"; editAction = "edit_room_object"; idArgName = "objectId"; break;
                case "hotspots": collectionKey = "hotspots"; editAction = "edit_room_hotspot"; idArgName = "hotspotId"; break;
                case "regions": collectionKey = "regions"; editAction = "edit_room_region"; idArgName = "regionId"; break;
                default: return Error(404, "Sub-recurso desconocido de room: /" + sub);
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
                    return Error(400, "Id invalido: " + seg[4]);

                if (method == "GET")
                {
                    object item = FindById(GetRoomCollection(roomNumber, collectionKey), itemId);
                    if (item == null) return Error(404, "La room " + roomNumber + " no tiene " + sub + " con id " + itemId);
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

            return Error(404, "Ruta no encontrada.");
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
                // Se identifica por ID numerico o por ScriptName, igual que el
                // RPC (FindCharacter acepta cualquiera de los dos).
                var idArgs = IdentityArgs(seg[2], "id", "scriptName");

                if (method == "GET")
                {
                    var all = _handler.Dispatch("list_characters", null) as IEnumerable<object>;
                    object found = FindCharacter(all, seg[2]);
                    if (found == null) return Error(404, "No existe el personaje '" + seg[2] + "'");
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

            return Error(404, "Ruta no encontrada.");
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
                    return Error(400, "Numero de sprite invalido: " + seg[2]);

                var args = new Dictionary<string, object>(body);
                args["spriteNumber"] = spriteNumber;

                if (method == "GET") return Ok(_handler.Dispatch("get_sprite_info", args));
                if (method == "PUT") return Ok(_handler.Dispatch("replace_sprite", args));
                if (method == "DELETE") return Ok(_handler.Dispatch("delete_sprite", args));
                return MethodNotAllowed(method, "GET, PUT, DELETE");
            }

            return Error(404, "Ruta no encontrada.");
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

                // PUT sobre un modulo ya registrado = reordenarlo (es lo unico
                // mutable de un script desde el bridge; el contenido se edita
                // en disco, no por aca).
                if (method == "PUT") return Ok(_handler.Dispatch("reorder_script", args));
                if (method == "DELETE") return Ok(_handler.Dispatch("remove_script", args));
                return MethodNotAllowed(method, "PUT, DELETE");
            }

            return Error(404, "Ruta no encontrada.");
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
                if (!int.TryParse(seg[2], out viewId)) return Error(400, "Id de view invalido: " + seg[2]);
                if (!int.TryParse(seg[4], out loopId)) return Error(400, "Id de loop invalido: " + seg[4]);

                if (method == "PUT")
                {
                    var args = new Dictionary<string, object>(body);
                    args["viewId"] = viewId;
                    args["loopId"] = loopId;
                    return Ok(_handler.Dispatch("set_view_loop_frames", args));
                }
                // No hay accion de lectura de frames en CommandHandler, asi que
                // GET no se puede servir todavia (seria mentir con una lista vacia).
                return MethodNotAllowed(method, "PUT");
            }

            return Error(404, "Ruta no encontrada. Formato: /api/views/{id}/loops/{loopId}/frames");
        }

        // ---------------------------------------------------------------
        // /api/game
        // ---------------------------------------------------------------

        private RestResponse RouteGame(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length == 3 && string.Equals(seg[2], "save", StringComparison.OrdinalIgnoreCase))
            {
                if (method != "POST") return MethodNotAllowed(method, "POST");
                return Ok(_handler.Dispatch("save_game", null));
            }
            return Error(404, "Ruta no encontrada.");
        }

        // ---------------------------------------------------------------
        // /api/generic - escape hatch por reflection, no encaja en REST pero
        // se expone igual para no obligar a volver al RPC viejo.
        // ---------------------------------------------------------------

        private RestResponse RouteGeneric(string method, string[] seg, Dictionary<string, object> body)
        {
            if (seg.Length != 3) return Error(404, "Ruta no encontrada. Formato: /api/generic/{get|set|call}");
            if (method != "POST") return MethodNotAllowed(method, "POST");

            switch (seg[2].ToLowerInvariant())
            {
                case "get": return Ok(_handler.Dispatch("generic_get", body));
                case "set": return Ok(_handler.Dispatch("generic_set", body));
                case "call": return Ok(_handler.Dispatch("generic_call", body));
                default: return Error(404, "Operacion generica desconocida: " + seg[2]);
            }
        }

        // ---------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------

        private RestResponse RouteSimple(string method, string allowed, string action, Dictionary<string, object> args)
        {
            if (method != allowed) return MethodNotAllowed(method, allowed);
            return Ok(_handler.Dispatch(action, args));
        }

        // Un segmento de path que puede ser un ID numerico o un nombre: se
        // manda con la clave que corresponda para que el CommandHandler lo
        // resuelva como siempre.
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
                { "error", method + " no permitido en esta ruta." },
                { "allowed", allowed }
            });
        }
    }
}
