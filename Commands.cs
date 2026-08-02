using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AGS.Types;

namespace ClaudeBridge
{
    // Cada metodo publico recibe los args ya deserializados de JSON (Dictionary
    //<string, object> con string/double/bool/null/List<object>/Dictionary anidados,
    // que es como los devuelve JavaScriptSerializer) y devuelve un objeto que
    // BridgeServer vuelve a serializar a JSON.
    internal class CommandHandler
    {
        private readonly IAGSEditor _editor;

        public CommandHandler(IAGSEditor editor)
        {
            _editor = editor;
        }

        // FilesAddedOrRemoved es publica en AGS.Types.Game (no hace falta
        // reflection): "If this is set, then the editor is more forceful about
        // making the user save the game on exit." El Editor la usa el mismo en
        // RoomsComponent.CreateNewRoom() despues de agregar una room. Todas las
        // mutaciones del bridge la marcan: pasan por Add/Remove/setters
        // directos sobre las listas de IGame, no por el camino normal de la UI
        // del Editor, asi que sin esto el Editor puede no darse cuenta de que
        // hay algo para guardar y descartarlo en silencio al cerrar.
        private void MarkModified()
        {
            Game game = _editor.CurrentGame as Game;
            if (game != null) game.FilesAddedOrRemoved = true;
        }

        // Usado por BridgeServer para servir los assets exportados via GET
        // /assets/... sin que ese servidor tenga que conocer el layout interno
        // del juego.
        public string GetExportRoot()
        {
            return Path.Combine(_editor.CurrentGame.DirectoryPath, "_ClaudeBridgeExport");
        }

        public object Dispatch(string action, Dictionary<string, object> args)
        {
            args = args ?? new Dictionary<string, object>();
            switch (action)
            {
                case "ping": return Ping();
                case "list_characters": return ListCharacters();
                case "create_character": return CreateCharacter(args);
                case "edit_character": return EditCharacter(args);
                case "delete_character": return DeleteCharacter(args);
                case "list_sprites": return ListSprites();
                case "get_sprite_info": return GetSpriteInfo(args);
                case "create_sprite": return CreateSprite(args);
                case "replace_sprite": return ReplaceSprite(args);
                case "delete_sprite": return DeleteSprite(args);
                case "list_scripts": return ListScripts();
                case "add_script": return AddScript(args);
                case "remove_script": return RemoveScript(args);
                case "reorder_script": return ReorderScript(args);
                case "set_view_loop_frames": return SetViewLoopFrames(args);
                case "generic_get": return GenericGet(args);
                case "generic_set": return GenericSet(args);
                case "generic_call": return GenericCall(args);
                case "list_rooms": return ListRooms();
                case "load_room": return LoadRoom(args);
                case "get_room_details": return GetRoomDetails();
                case "edit_room_hotspot": return EditRoomHotspot(args);
                case "edit_room_region": return EditRoomRegion(args);
                case "edit_room_object": return EditRoomObject(args);
                case "export_room_assets": return ExportRoomAssets(args);
                case "create_room": return CreateRoom(args);
                case "save_game": return SaveGame();
                default:
                    throw new InvalidOperationException("Accion desconocida: " + action);
            }
        }

        // ---------------------------------------------------------------
        // Diagnostico
        // ---------------------------------------------------------------

        private object Ping()
        {
            ILoadedRoom current = _editor.RoomController.CurrentRoom;
            return new Dictionary<string, object>
            {
                { "editorVersion", _editor.Version },
                { "gameDirectory", _editor.CurrentGame.DirectoryPath },
                { "characterCount", _editor.CurrentGame.Characters.Count },
                { "roomCount", _editor.CurrentGame.Rooms.Count },
                { "currentRoomNumber", current != null ? (object)current.Number : null }
            };
        }

        // ---------------------------------------------------------------
        // Personajes
        // ---------------------------------------------------------------

        private object ListCharacters()
        {
            return _editor.CurrentGame.Characters.Select(c => new Dictionary<string, object>
            {
                { "id", c.ID },
                { "scriptName", c.ScriptName },
                { "realName", c.RealName },
                { "startingRoom", c.StartingRoom },
                { "startX", c.StartX },
                { "startY", c.StartY },
                { "normalView", c.NormalView },
                { "diagonalLoops", c.DiagonalLoops }
            }).ToList();
        }

        private object CreateCharacter(Dictionary<string, object> args)
        {
            IList<Character> characters = _editor.CurrentGame.Characters;

            string scriptName = RequireString(args, "scriptName");
            if (characters.Any(c => string.Equals(c.ScriptName, scriptName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Ya existe un personaje con ScriptName '" + scriptName + "'.");

            Character character = new Character();
            // Los IDs los asigna el Editor de forma secuencial; replicamos ese
            // criterio (no hay un metodo publico "next free ID").
            character.ID = characters.Count == 0 ? 0 : characters.Max(c => c.ID) + 1;
            character.ScriptName = scriptName;
            character.RealName = GetString(args, "realName", scriptName);
            character.NormalView = GetInt(args, "normalView", 0);
            character.StartingRoom = GetInt(args, "startingRoom", 0);
            character.StartX = GetInt(args, "startX", 0);
            character.StartY = GetInt(args, "startY", 0);
            if (args.ContainsKey("speechView")) character.SpeechView = GetInt(args, "speechView", 0);
            if (args.ContainsKey("idleView")) character.IdleView = GetInt(args, "idleView", 0);

            characters.Add(character);
            MarkModified();

            return new Dictionary<string, object> { { "id", character.ID }, { "scriptName", character.ScriptName } };
        }

        private Character FindCharacter(Dictionary<string, object> args)
        {
            IList<Character> characters = _editor.CurrentGame.Characters;
            if (args.ContainsKey("id"))
            {
                int id = RequireInt(args, "id");
                Character c = characters.FirstOrDefault(ch => ch.ID == id);
                if (c == null) throw new InvalidOperationException("No existe el personaje con id " + id);
                return c;
            }
            if (args.ContainsKey("scriptName"))
            {
                string name = RequireString(args, "scriptName");
                Character c = characters.FirstOrDefault(ch => string.Equals(ch.ScriptName, name, StringComparison.OrdinalIgnoreCase));
                if (c == null) throw new InvalidOperationException("No existe el personaje '" + name + "'");
                return c;
            }
            throw new InvalidOperationException("Hace falta 'id' o 'scriptName' para identificar el personaje.");
        }

        private object EditCharacter(Dictionary<string, object> args)
        {
            Character c = FindCharacter(args);
            if (args.ContainsKey("realName")) c.RealName = GetString(args, "realName", c.RealName);
            if (args.ContainsKey("normalView")) c.NormalView = GetInt(args, "normalView", c.NormalView);
            if (args.ContainsKey("speechView")) c.SpeechView = GetInt(args, "speechView", c.SpeechView);
            if (args.ContainsKey("idleView")) c.IdleView = GetInt(args, "idleView", c.IdleView);
            if (args.ContainsKey("startingRoom")) c.StartingRoom = GetInt(args, "startingRoom", c.StartingRoom);
            if (args.ContainsKey("startX")) c.StartX = GetInt(args, "startX", c.StartX);
            if (args.ContainsKey("startY")) c.StartY = GetInt(args, "startY", c.StartY);
            if (args.ContainsKey("diagonalLoops")) c.DiagonalLoops = GetBool(args, "diagonalLoops", c.DiagonalLoops);
            MarkModified();
            return new Dictionary<string, object> { { "id", c.ID }, { "scriptName", c.ScriptName } };
        }

        private object DeleteCharacter(Dictionary<string, object> args)
        {
            Character c = FindCharacter(args);
            _editor.CurrentGame.Characters.Remove(c);
            MarkModified();
            return new Dictionary<string, object> { { "deleted", true }, { "id", c.ID }, { "scriptName", c.ScriptName } };
        }

        // ---------------------------------------------------------------
        // Sprites
        // ---------------------------------------------------------------

        private object ListSprites()
        {
            List<object> result = new List<object>();
            CollectSprites(_editor.CurrentGame.Sprites, "", result);
            return result;
        }

        private static void CollectSprites(ISpriteFolder folder, string path, List<object> result)
        {
            foreach (Sprite s in folder.Sprites)
            {
                result.Add(new Dictionary<string, object>
                {
                    { "number", s.Number },
                    { "folderPath", path },
                    { "width", s.Width },
                    { "height", s.Height }
                });
            }
            foreach (ISpriteFolder sub in folder.SubFolders)
            {
                string subPath = string.IsNullOrEmpty(path) ? sub.Name : path + "/" + sub.Name;
                CollectSprites(sub, subPath, result);
            }
        }

        private object GetSpriteInfo(Dictionary<string, object> args)
        {
            int spriteNumber = RequireInt(args, "spriteNumber");
            Sprite sprite = _editor.CurrentGame.Sprites.FindSpriteByID(spriteNumber, true);
            if (sprite == null) throw new InvalidOperationException("No existe el sprite " + spriteNumber);
            SpriteFolder folder = _editor.CurrentGame.Sprites.FindFolderThatContainsSprite(spriteNumber);

            return new Dictionary<string, object>
            {
                { "number", sprite.Number },
                { "width", sprite.Width },
                { "height", sprite.Height },
                { "alphaChannel", sprite.AlphaChannel },
                { "importAlphaChannel", sprite.ImportAlphaChannel },
                // Solo el nombre de la carpeta inmediata que lo contiene, no el path
                // completo (para eso usar list_sprites, que arma el path recursivamente).
                { "folderName", folder != null ? folder.Name : null }
            };
        }

        private object CreateSprite(Dictionary<string, object> args)
        {
            string imagePath = RequireString(args, "imagePath");
            ISpriteFolder folder = FindOrCreateSpriteFolder(GetString(args, "folderPath", null));
            SpriteImportTransparency transparency = ParseTransparency(GetString(args, "transparency", "LeaveAsIs"));
            bool useAlpha = GetBool(args, "useAlphaChannel", true);

            using (Bitmap bitmap = new Bitmap(imagePath))
            {
                Sprite sprite = _editor.CreateNewSprite(folder, bitmap, transparency, useAlpha);
                MarkModified();
                return new Dictionary<string, object> { { "spriteNumber", sprite.Number } };
            }
        }

        private object ReplaceSprite(Dictionary<string, object> args)
        {
            int spriteNumber = RequireInt(args, "spriteNumber");
            string imagePath = RequireString(args, "imagePath");
            SpriteImportTransparency transparency = ParseTransparency(GetString(args, "transparency", "LeaveAsIs"));
            bool useAlpha = GetBool(args, "useAlphaChannel", true);

            using (Bitmap bitmap = new Bitmap(imagePath))
            {
                _editor.ChangeSpriteImage(spriteNumber, bitmap, transparency, useAlpha);
            }
            MarkModified();
            return new Dictionary<string, object> { { "spriteNumber", spriteNumber } };
        }

        private object DeleteSprite(Dictionary<string, object> args)
        {
            int spriteNumber = RequireInt(args, "spriteNumber");
            _editor.DeleteSprite(spriteNumber);
            MarkModified();
            return new Dictionary<string, object> { { "deleted", true }, { "spriteNumber", spriteNumber } };
        }

        private ISpriteFolder FindOrCreateSpriteFolder(string path)
        {
            ISpriteFolder folder = _editor.CurrentGame.Sprites;
            if (string.IsNullOrEmpty(path)) return folder;

            foreach (string part in path.Split('/').Where(p => p.Length > 0))
            {
                ISpriteFolder next = folder.SubFolders.FirstOrDefault(f => string.Equals(f.Name, part, StringComparison.OrdinalIgnoreCase));
                if (next == null)
                {
                    next = new SpriteFolder(part);
                    folder.SubFolders.Add(next);
                }
                folder = next;
            }
            return folder;
        }

        private static SpriteImportTransparency ParseTransparency(string value)
        {
            SpriteImportTransparency result;
            if (!Enum.TryParse(value, true, out result))
                throw new InvalidOperationException("transparency invalida: " + value +
                    " (valores validos: " + string.Join(", ", Enum.GetNames(typeof(SpriteImportTransparency))) + ")");
            return result;
        }

        // ---------------------------------------------------------------
        // Views (loops/frames)
        // ---------------------------------------------------------------

        // Reemplaza por completo los frames de un loop de una View (ID de la
        // View + ID del loop). Si el loop todavia no existe, se crea con
        // View.AddNewLoop() (que asigna el siguiente ID secuencial) las veces
        // que haga falta - AGS espera loops con ID contiguos desde 0 (por
        // ejemplo, para habilitar diagonal loops via Character.DiagonalLoops
        // hacen falta los 8: agregar solo el 5/7 sin el 4/6 deja huecos).
        // Cada elemento de "frames" es {"spriteNumber": N, "delay": 0,
        // "flipped": false, "sound": 0} - solo "spriteNumber" es obligatorio.
        // El ID de cada ViewFrame se reasigna secuencialmente (0..N-1) segun
        // el orden de la lista.
        private object SetViewLoopFrames(Dictionary<string, object> args)
        {
            int viewId = RequireInt(args, "viewId");
            int loopId = RequireInt(args, "loopId");

            View view = _editor.CurrentGame.Views.FindViewByID(viewId, true);
            if (view == null) throw new InvalidOperationException("No existe la View " + viewId);

            while (view.Loops.Count <= loopId) view.AddNewLoop();
            ViewLoop loop = view.Loops.FirstOrDefault(l => l.ID == loopId);
            if (loop == null) throw new InvalidOperationException("La View " + viewId + " no tiene loop " + loopId + " (AddNewLoop no genero el ID esperado).");

            List<object> framesArg = RequireList(args, "frames");

            loop.Frames.Clear();
            for (int i = 0; i < framesArg.Count; i++)
            {
                Dictionary<string, object> frameArg = (Dictionary<string, object>)framesArg[i];
                ViewFrame frame = new ViewFrame(i);
                frame.Image = RequireInt(frameArg, "spriteNumber");
                frame.Delay = GetInt(frameArg, "delay", 0);
                frame.Flipped = GetBool(frameArg, "flipped", false);
                frame.Sound = GetInt(frameArg, "sound", 0);
                loop.Frames.Add(frame);
            }

            if (args.ContainsKey("runNextLoop")) loop.RunNextLoop = GetBool(args, "runNextLoop", loop.RunNextLoop);

            view.NotifyClientsOfUpdate();
            MarkModified();

            return new Dictionary<string, object> { { "viewId", viewId }, { "loopId", loopId }, { "frameCount", loop.Frames.Count } };
        }

        // ---------------------------------------------------------------
        // Modulos de script (.asc/.ash) del proyecto
        // ---------------------------------------------------------------

        // El orden de este arbol importa en runtime: ver ags-pipeline-gotchas en
        // memoria. Un modulo nuevo insertado en la posicion 0 no ve las APIs de
        // ningun otro modulo y pierde cualquier pelea por una propiedad
        // compartida con los que estan mas abajo en el arbol. Por eso AddAt usa
        // -1 (= al final) como default en vez de insertar al principio.

        private object ListScripts()
        {
            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            List<object> result = new List<object>();
            for (int i = 0; i < scripts.Count; i++)
            {
                ScriptAndHeader sh = scripts[i];
                result.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "name", sh.Name },
                    { "scriptFile", sh.Script != null ? sh.Script.FileName : null },
                    { "headerFile", sh.Header != null ? sh.Header.FileName : null }
                });
            }
            return result;
        }

        // Registra un .asc/.ash que YA esta en disco (en la carpeta del juego)
        // como modulo del proyecto, sin pasar por "Add Existing Item" a mano en
        // el Editor. "name" es el nombre sin extension (ej. "CL_Shadow" para
        // CL_Shadow.asc/CL_Shadow.ash). "index": -1 (default) = al final del
        // arbol; 0 = al principio (evitar salvo que sepas lo que haces, ver
        // arriba).
        private object AddScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";
            string ashFileName = name + ".ash";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            if (scripts.GetScriptAndHeaderByFilename(ascFileName) != null)
                throw new InvalidOperationException("Ya hay un modulo de script '" + name + "' registrado.");

            string gameDir = _editor.CurrentGame.DirectoryPath;
            string ascPath = Path.Combine(gameDir, ascFileName);
            string ashPath = Path.Combine(gameDir, ashFileName);
            if (!File.Exists(ascPath)) throw new InvalidOperationException("No existe " + ascPath);
            if (!File.Exists(ashPath)) throw new InvalidOperationException("No existe " + ashPath);

            Script header = new Script(ashFileName, File.ReadAllText(ashPath), true);
            Script script = new Script(ascFileName, File.ReadAllText(ascPath), false);
            ScriptAndHeader scriptAndHeader = new ScriptAndHeader(header, script);

            int index = GetInt(args, "index", -1);
            scripts.AddAt(scriptAndHeader, index);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "index", index == -1 ? scripts.Count - 1 : index } };
        }

        // Saca un modulo YA registrado del proyecto (de la lista que usa el
        // compilador). NO borra el .asc/.ash del disco - solo lo desregistra,
        // igual que delete_character/delete_sprite no tocan archivos. Se puede
        // volver a agregar despues con add_script sin perder nada.
        private object RemoveScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            ScriptAndHeader sh = scripts.GetScriptAndHeaderByFilename(ascFileName);
            if (sh == null) throw new InvalidOperationException("No hay un modulo de script '" + name + "' registrado.");

            scripts.Remove(sh);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "removed", true } };
        }

        // Mueve un modulo YA registrado a una posicion absoluta del arbol.
        // "index" se evalua DESPUES de sacarlo de su posicion vieja: 0 = primero,
        // -1 = al final (recomendado, ver nota arriba de esta seccion).
        private object ReorderScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            ScriptAndHeader sh = scripts.GetScriptAndHeaderByFilename(ascFileName);
            if (sh == null) throw new InvalidOperationException("No hay un modulo de script '" + name + "' registrado.");

            int index = RequireInt(args, "index");
            scripts.Remove(sh);
            scripts.AddAt(sh, index);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "index", index == -1 ? scripts.Count - 1 : index } };
        }

        // ---------------------------------------------------------------
        // Rooms existentes
        // ---------------------------------------------------------------

        private object ListRooms()
        {
            return _editor.CurrentGame.Rooms.Select(r => new Dictionary<string, object>
            {
                { "number", r.Number },
                { "description", r.Description }
            }).ToList();
        }

        private object LoadRoom(Dictionary<string, object> args)
        {
            int roomNumber = RequireInt(args, "roomNumber");
            IRoom room = FindRoom(roomNumber);
            bool loaded = _editor.RoomController.LoadRoom(room);
            return new Dictionary<string, object> { { "loaded", loaded }, { "roomNumber", roomNumber } };
        }

        private object GetRoomDetails()
        {
            ILoadedRoom room = _editor.RoomController.CurrentRoom;
            if (room == null)
                throw new InvalidOperationException("No hay ninguna room cargada. Llama a load_room primero.");

            // Incluye TODOS los slots (hasta Room.MAX_HOTSPOTS/MAX_REGIONS), no solo
            // los que estan realmente dibujados en la sala - los no usados aparecen
            // con sus valores default (nombre vacio, tinte apagado, etc.).
            return new Dictionary<string, object>
            {
                { "roomNumber", room.Number },
                { "width", room.Width },
                { "height", room.Height },
                { "hotspots", room.Hotspots.Select(h => new Dictionary<string, object>
                    {
                        { "id", h.ID },
                        { "name", h.Name },
                        { "description", h.Description },
                        { "walkToX", h.WalkToPoint.X },
                        { "walkToY", h.WalkToPoint.Y }
                    }).ToList() },
                { "regions", room.Regions.Select(r => new Dictionary<string, object>
                    {
                        { "id", r.ID },
                        { "tintEnabled", r.UseColourTint },
                        { "redTint", r.RedTint },
                        { "greenTint", r.GreenTint },
                        { "blueTint", r.BlueTint },
                        { "tintSaturation", r.TintSaturation },
                        { "tintLuminance", r.TintLuminance },
                        { "lightLevel", r.LightLevel }
                    }).ToList() },
                { "objects", room.Objects.Select(o => new Dictionary<string, object>
                    {
                        { "id", o.ID },
                        { "name", o.Name },
                        { "description", o.Description },
                        { "x", o.StartX },
                        { "y", o.StartY },
                        { "image", o.Image },
                        { "visible", o.Visible },
                        { "pxPos", GetCustomProperty(o.Properties, "PxPos") },
                        { "pyPos", GetCustomProperty(o.Properties, "PyPos") },
                        // El orden de dibujado real de AGS lo decide esto, no el
                        // orden de esta lista: BaselineOverridden==false usa StartY
                        // como baseline. OJO: EffectiveBaseline es un campo aparte
                        // que el Editor puede no mantener sincronizado (probado por
                        // reflection contra el AGS.Types.dll real del proyecto, no
                        // contra el codigo de GitHub - que es de otra version) - por
                        // eso mandamos el Baseline crudo, no EffectiveBaseline.
                        { "baseline", o.Baseline },
                        { "baselineOverridden", o.BaselineOverridden }
                    }).ToList() }
            };
        }

        // Devuelve el valor de una custom property como string, o null si el
        // objeto no la tiene definida (el indexador de CustomProperties tira
        // KeyNotFoundException si se le pide una clave inexistente).
        private static string GetCustomProperty(CustomProperties properties, string name)
        {
            CustomProperty prop;
            return properties.PropertyValues.TryGetValue(name, out prop) ? prop.Value : null;
        }

        // Crea o actualiza una custom property (mismo motivo que GetCustomProperty:
        // el indexador no tiene setter y tira si la clave no existe todavia).
        private static void SetCustomProperty(CustomProperties properties, string name, string value)
        {
            if (properties.PropertyValues.ContainsKey(name))
                properties[name].Value = value;
            else
                properties.PropertyValues.Add(name, new CustomProperty(name, value));
        }

        private object EditRoomHotspot(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            int hotspotId = RequireInt(args, "hotspotId");
            RoomHotspot hotspot = room.Hotspots.FirstOrDefault(h => h.ID == hotspotId);
            if (hotspot == null) throw new InvalidOperationException("La room no tiene hotspot " + hotspotId);

            if (args.ContainsKey("description")) hotspot.Description = GetString(args, "description", hotspot.Description);
            if (args.ContainsKey("name")) hotspot.Name = GetString(args, "name", hotspot.Name);
            if (args.ContainsKey("walkToX")) hotspot.WalkToPoint = new Point(GetInt(args, "walkToX", hotspot.WalkToPoint.X), hotspot.WalkToPoint.Y);
            if (args.ContainsKey("walkToY")) hotspot.WalkToPoint = new Point(hotspot.WalkToPoint.X, GetInt(args, "walkToY", hotspot.WalkToPoint.Y));

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "hotspotId", hotspotId } };
        }

        private object EditRoomRegion(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            int regionId = RequireInt(args, "regionId");
            RoomRegion region = room.Regions.FirstOrDefault(r => r.ID == regionId);
            if (region == null) throw new InvalidOperationException("La room no tiene region " + regionId);

            if (args.ContainsKey("tintEnabled")) region.UseColourTint = GetBool(args, "tintEnabled", region.UseColourTint);
            if (args.ContainsKey("tintRed")) region.RedTint = GetInt(args, "tintRed", region.RedTint);
            if (args.ContainsKey("tintGreen")) region.GreenTint = GetInt(args, "tintGreen", region.GreenTint);
            if (args.ContainsKey("tintBlue")) region.BlueTint = GetInt(args, "tintBlue", region.BlueTint);
            if (args.ContainsKey("tintSaturation")) region.TintSaturation = GetInt(args, "tintSaturation", region.TintSaturation);
            if (args.ContainsKey("tintLuminance")) region.TintLuminance = GetInt(args, "tintLuminance", region.TintLuminance);
            if (args.ContainsKey("lightLevel")) region.LightLevel = GetInt(args, "lightLevel", region.LightLevel);

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "regionId", regionId } };
        }

        // "pxPos"/"pyPos" son las custom properties que usa el modulo rellax
        // (ver docs/parallax-tuner-brief.md) - se guardan como string igual que
        // el resto de las custom properties de AGS.
        private object EditRoomObject(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            int objectId = RequireInt(args, "objectId");
            RoomObject obj = room.Objects.FirstOrDefault(o => o.ID == objectId);
            if (obj == null) throw new InvalidOperationException("La room no tiene objeto " + objectId);

            if (args.ContainsKey("x")) obj.StartX = GetInt(args, "x", obj.StartX);
            if (args.ContainsKey("y")) obj.StartY = GetInt(args, "y", obj.StartY);
            if (args.ContainsKey("visible")) obj.Visible = GetBool(args, "visible", obj.Visible);
            if (args.ContainsKey("pxPos")) SetCustomProperty(obj.Properties, "PxPos", GetInt(args, "pxPos", 0).ToString());
            if (args.ContainsKey("pyPos")) SetCustomProperty(obj.Properties, "PyPos", GetInt(args, "pyPos", 0).ToString());
            // BaselineOverridden es un flag independiente en esta version (no
            // derivado de Baseline>0 como en el codigo de GitHub de otra
            // version) - si se manda un baseline explicito, es porque se
            // quiere pinnear, asi que hay que prender el flag a mano.
            if (args.ContainsKey("baseline"))
            {
                obj.Baseline = GetInt(args, "baseline", obj.Baseline);
                obj.BaselineOverridden = true;
            }

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "objectId", objectId } };
        }

        // Vuelca a PNG el background y los sprites de los objetos de la room
        // cargada, para que una herramienta externa (fuera del Editor) los
        // pueda usar sin tener que reimplementar el renderizado de AGS.
        // Ni Sprite ni RoomObject exponen un Bitmap por API publica - ver
        // NativeInterop para el porque de la reflection ac.
        private object ExportRoomAssets(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            // Relativo a GetExportRoot() (que ya apunta a _ClaudeBridgeExport),
            // no al gameDir - tiene que quedar consistente con como
            // BridgeServer.ServeAsset resuelve "/assets/<relativeDir>/...".
            string relativeDir = "room" + room.Number;
            string exportDir = Path.Combine(GetExportRoot(), relativeDir);
            Directory.CreateDirectory(exportDir);

            const string backgroundFile = "background.png";
            using (Bitmap bg = NativeInterop.GetRoomBackgroundForPreview((Room)room, 0))
            {
                bg.Save(Path.Combine(exportDir, backgroundFile), ImageFormat.Png);
            }

            var spriteFiles = new Dictionary<int, string>();
            foreach (RoomObject obj in room.Objects)
            {
                if (spriteFiles.ContainsKey(obj.Image)) continue;
                string fileName = "sprite_" + obj.Image + ".png";
                using (Bitmap sprite = NativeInterop.GetSpriteBitmap(obj.Image))
                {
                    sprite.Save(Path.Combine(exportDir, fileName), ImageFormat.Png);
                }
                spriteFiles.Add(obj.Image, fileName);
            }

            return new Dictionary<string, object>
            {
                { "relativeDir", relativeDir.Replace('\\', '/') },
                { "background", backgroundFile },
                { "sprites", spriteFiles.Select(kv => new Dictionary<string, object>
                    {
                        { "spriteNumber", kv.Key },
                        { "file", kv.Value }
                    }).ToList() }
            };
        }

        private IRoom FindRoom(int roomNumber)
        {
            IRoom room = _editor.CurrentGame.Rooms.FirstOrDefault(r => r.Number == roomNumber);
            if (room == null) throw new InvalidOperationException("No existe la room " + roomNumber);
            return room;
        }

        private ILoadedRoom RequireCurrentRoom(Dictionary<string, object> args)
        {
            ILoadedRoom current = _editor.RoomController.CurrentRoom;
            if (current == null)
                throw new InvalidOperationException("No hay ninguna room cargada. Llama a load_room primero.");
            if (args.ContainsKey("roomNumber") && RequireInt(args, "roomNumber") != current.Number)
                throw new InvalidOperationException("La room cargada es " + current.Number + ", no " + args["roomNumber"] + ". Llama a load_room primero.");
            return current;
        }

        // ---------------------------------------------------------------
        // Rooms nuevas (EXPERIMENTAL: via reflection, ver NativeInterop)
        // ---------------------------------------------------------------

        private object CreateRoom(Dictionary<string, object> args)
        {
            int roomNumber = RequireInt(args, "roomNumber");
            if (_editor.CurrentGame.Rooms.Any(r => r.Number == roomNumber))
                throw new InvalidOperationException("Ya existe la room " + roomNumber);
            if (UnloadedRoom.DoRoomFilesExist(roomNumber))
                throw new InvalidOperationException("Ya hay archivos room" + roomNumber + ".* en el disco. Borralos a mano si de verdad queres reusar el numero.");

            // Replica CreateEmptyRoom() de RoomsComponent.cs (adventuregamestudio/ags),
            // usando solo API publica.
            Settings settings = _editor.CurrentGame.Settings;
            Room room = new Room(roomNumber);
            room.GameID = settings.UniqueID;
            room.Width = GetInt(args, "width", settings.CustomResolution.Width);
            room.Height = GetInt(args, "height", settings.CustomResolution.Height);
            room.MaskResolution = settings.DefaultRoomMaskResolution;
            room.ColorDepth = (int)settings.ColorDepth * 8;
            room.BackgroundCount = 1;
            room.RightEdgeX = room.Width - 1;
            room.BottomEdgeY = room.Height - 1;
            room.Interactions.ScriptModule = room.ScriptFileName;
            foreach (var hotspot in room.Hotspots) hotspot.Interactions.ScriptModule = room.Interactions.ScriptModule;
            foreach (var region in room.Regions) region.Interactions.ScriptModule = room.Interactions.ScriptModule;

            // Unico paso que de verdad escribe el binario .crm: el mismo
            // NativeProxy que usa el Editor (por reflection, no hay API publica).
            NativeInterop.SaveDefaultRoom(room);

            UnloadedRoom newRoom = new UnloadedRoom(roomNumber);
            File.WriteAllText(newRoom.ScriptFileName, "// room script file" + Environment.NewLine);

            _editor.CurrentGame.Rooms.Add(newRoom);
            MarkModified();

            NativeInterop.TryRefreshRoomsTree(_editor);
            bool saved = NativeInterop.TrySaveGame(_editor);

            return new Dictionary<string, object>
            {
                { "roomNumber", roomNumber },
                { "crmFile", newRoom.FileName },
                { "scriptFile", newRoom.ScriptFileName },
                { "gameSaved", saved },
                { "warning", saved ? null : "No se pudo guardar el juego automaticamente (best-effort via reflection). Hace Ctrl+S en el Editor antes de cerrar el proyecto, o el registro de esta room se pierde." }
            };
        }

        private object SaveGame()
        {
            bool saved = NativeInterop.TrySaveGame(_editor);
            return new Dictionary<string, object>
            {
                { "saved", saved },
                { "warning", saved ? null : "No se encontro el camino interno para guardar (best-effort via reflection). Guarda a mano con Ctrl+S." }
            };
        }

        // ---------------------------------------------------------------
        // Generico (reflection sobre el grafo de AGS.Types, partiendo de
        // CurrentGame) - complementa las acciones puntuales de arriba para
        // lo que no tiene una accion dedicada todavia (GUIs, Dialogs,
        // Fonts, etc.). Sintaxis de "path":
        //
        //   segmento ::= nombre ( "(" args ")" )? ( "[" selector "]" )?
        //   path     ::= segmento ("." segmento)*
        //
        // "nombre" es una propiedad/campo o metodo publico (reflection,
        // case-insensitive), resuelto empezando desde CurrentGame. Un
        // "selector" es un indice numerico ("3") o una busqueda
        // "clave=valor" sobre una coleccion (ej. "id=12",
        // "scriptName=cTosti"). Args de metodo/selector aceptan numeros,
        // true/false, null, "strings" con comillas, o palabras sueltas
        // (se toman como string). Ejemplos:
        //
        //   generic_get  {"path": "Views.FindViewByID(12,true).Loops[3].RunNextLoop"}
        //   generic_set  {"path": "Characters[scriptName=cTosti].DiagonalLoops", "value": true}
        //   generic_call {"path": "Views.FindViewByID(12,true)", "method": "AddNewLoop"}
        //
        // Por seguridad, generic_call solo invoca metodos declarados en
        // AGS.Types o System.Collections* (nunca IO/reflection del resto
        // del framework, aunque fueran alcanzables por una propiedad rara).
        // No soporta escribir sobre un elemento indexado directamente (el
        // ultimo segmento de un "set" tiene que ser una propiedad simple,
        // sin "(" ni "[" - para eso ya esta set_view_loop_frames).
        //
        // Ojo: el path se separa por "." sin escapar - un string literal
        // que contenga un punto (ej. un path de Windows) rompe el parser.
        // ---------------------------------------------------------------

        private static readonly Regex PathSegmentRegex = new Regex(
            @"^(?<name>\w+)(\((?<callargs>[^)]*)\))?(\[(?<index>[^\]]*)\])?$");

        private object GenericGet(Dictionary<string, object> args)
        {
            string path = RequireString(args, "path");
            return DescribeValue(ResolvePath(path));
        }

        private object GenericSet(Dictionary<string, object> args)
        {
            string path = RequireString(args, "path");
            object rawValue;
            args.TryGetValue("value", out rawValue);

            string[] parts = path.Split('.');
            object parent = parts.Length == 1
                ? _editor.CurrentGame
                : ResolvePath(string.Join(".", parts.Take(parts.Length - 1)));

            SetLeafSegment(parent, parts[parts.Length - 1], rawValue);
            MarkModified();

            return new Dictionary<string, object> { { "path", path }, { "set", true } };
        }

        private object GenericCall(Dictionary<string, object> args)
        {
            string path = GetString(args, "path", null);
            object target = string.IsNullOrEmpty(path) ? (object)_editor.CurrentGame : ResolvePath(path);
            string method = RequireString(args, "method");
            List<object> callArgs = args.ContainsKey("args") ? RequireList(args, "args") : new List<object>();

            object result = InvokeMethodChecked(target, method, callArgs);
            MarkModified();

            return new Dictionary<string, object> { { "result", DescribeValue(result) } };
        }

        private object ResolvePath(string path)
        {
            object current = _editor.CurrentGame;
            foreach (string rawSegment in path.Split('.'))
                current = ResolveSegment(current, rawSegment);
            return current;
        }

        private object ResolveSegment(object current, string rawSegment)
        {
            Match m = PathSegmentRegex.Match(rawSegment.Trim());
            if (!m.Success) throw new InvalidOperationException("Segmento de path invalido: '" + rawSegment + "'");

            string name = m.Groups["name"].Value;
            object value = m.Groups["callargs"].Success
                ? InvokeMethodChecked(current, name, ParseArgTokens(m.Groups["callargs"].Value))
                : GetMember(current, name);

            if (m.Groups["index"].Success)
                value = ApplySelector(value, m.Groups["index"].Value);

            return value;
        }

        private void SetLeafSegment(object parent, string rawSegment, object rawValue)
        {
            Match m = PathSegmentRegex.Match(rawSegment.Trim());
            if (!m.Success) throw new InvalidOperationException("Segmento de path invalido: '" + rawSegment + "'");
            if (m.Groups["callargs"].Success)
                throw new InvalidOperationException("No se puede hacer 'set' sobre una llamada a metodo.");
            if (m.Groups["index"].Success)
                throw new InvalidOperationException("No se puede hacer 'set' directo sobre un elemento indexado - el path tiene que terminar en una propiedad simple.");

            string name = m.Groups["name"].Value;
            Type type = parent.GetType();
            PropertyInfo prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanWrite)
                throw new InvalidOperationException("No existe una propiedad publica escribible '" + name + "' en " + type.FullName);
            prop.SetValue(parent, CoerceValue(rawValue, prop.PropertyType), null);
        }

        private static object GetMember(object current, string name)
        {
            if (current == null) throw new InvalidOperationException("No se puede acceder a '" + name + "' sobre null.");
            Type type = current.GetType();
            PropertyInfo prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop != null) return prop.GetValue(current, null);
            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field != null) return field.GetValue(current);
            throw new InvalidOperationException("No existe la propiedad/campo '" + name + "' en " + type.FullName);
        }

        private static object InvokeMethodChecked(object target, string methodName, List<object> rawArgs)
        {
            if (target == null) throw new InvalidOperationException("No se puede invocar '" + methodName + "' sobre null.");
            Type type = target.GetType();

            MethodInfo method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(mi => string.Equals(mi.Name, methodName, StringComparison.OrdinalIgnoreCase)
                    && mi.GetParameters().Length == rawArgs.Count);
            if (method == null)
                throw new InvalidOperationException("No existe el metodo publico '" + methodName + "' con " + rawArgs.Count + " argumento(s) en " + type.FullName);

            string ns = method.DeclaringType.Namespace ?? "";
            if (!ns.StartsWith("AGS.Types") && !ns.StartsWith("System.Collections"))
                throw new InvalidOperationException("Por seguridad, solo se pueden invocar metodos declarados en AGS.Types (este es " + method.DeclaringType.FullName + ").");

            ParameterInfo[] pars = method.GetParameters();
            object[] finalArgs = new object[pars.Length];
            for (int i = 0; i < pars.Length; i++)
                finalArgs[i] = CoerceValue(rawArgs[i], pars[i].ParameterType);

            return method.Invoke(target, finalArgs);
        }

        private static object ApplySelector(object collection, string selector)
        {
            if (collection == null) throw new InvalidOperationException("No se puede indexar null.");
            selector = selector.Trim();

            int eq = selector.IndexOf('=');
            if (eq >= 0)
            {
                string key = selector.Substring(0, eq).Trim();
                object wanted = ParseLiteral(selector.Substring(eq + 1).Trim());
                IEnumerable enumerable = collection as IEnumerable;
                if (enumerable == null) throw new InvalidOperationException("El valor no es una coleccion para buscar '" + key + "=...'.");
                foreach (object item in enumerable)
                {
                    if (ValuesMatch(GetMember(item, key), wanted)) return item;
                }
                throw new InvalidOperationException("No se encontro ningun elemento con " + key + "=" + wanted);
            }

            int index;
            if (!int.TryParse(selector, out index))
                throw new InvalidOperationException("Selector de indice invalido: '" + selector + "'");

            IList list = collection as IList;
            if (list != null) return list[index];

            IEnumerable enumerable2 = collection as IEnumerable;
            if (enumerable2 != null)
            {
                int i = 0;
                foreach (object item in enumerable2)
                {
                    if (i == index) return item;
                    i++;
                }
            }
            throw new InvalidOperationException("Indice " + index + " fuera de rango o no indexable.");
        }

        private static bool ValuesMatch(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is string || b is string) return string.Equals(Convert.ToString(a), Convert.ToString(b), StringComparison.OrdinalIgnoreCase);
            if (a.GetType().IsEnum) return string.Equals(a.ToString(), Convert.ToString(b), StringComparison.OrdinalIgnoreCase);
            try { return Convert.ToDouble(a) == Convert.ToDouble(b); } catch { return a.Equals(b); }
        }

        private static List<object> ParseArgTokens(string raw)
        {
            List<object> result = new List<object>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            foreach (string token in raw.Split(','))
                result.Add(ParseLiteral(token.Trim()));
            return result;
        }

        private static object ParseLiteral(string token)
        {
            if (token.Length == 0) return null;
            if (string.Equals(token, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(token, "false", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(token, "null", StringComparison.OrdinalIgnoreCase)) return null;
            if (token.Length >= 2 && ((token[0] == '"' && token[token.Length - 1] == '"') || (token[0] == '\'' && token[token.Length - 1] == '\'')))
                return token.Substring(1, token.Length - 2);
            int i;
            if (int.TryParse(token, out i)) return i;
            double d;
            if (double.TryParse(token, out d)) return d;
            return token;
        }

        private static object CoerceValue(object raw, Type targetType)
        {
            if (raw == null) return null;
            if (targetType.IsInstanceOfType(raw)) return raw;
            if (targetType.IsEnum) return Enum.Parse(targetType, Convert.ToString(raw), true);
            if (targetType == typeof(string)) return Convert.ToString(raw);
            if (targetType == typeof(bool)) return Convert.ToBoolean(raw);
            if (targetType == typeof(int)) return Convert.ToInt32(raw);
            if (targetType == typeof(double)) return Convert.ToDouble(raw);
            if (targetType == typeof(float)) return Convert.ToSingle(raw);
            return Convert.ChangeType(raw, targetType);
        }

        // Serializa un valor arbitrario para la respuesta JSON: primitivos
        // tal cual, enums como string, colecciones como lista (recursivo),
        // y objetos de AGS.Types como un dict con sus propiedades escalares
        // de primer nivel (sin recursar en sub-objetos complejos, para no
        // volcar el grafo entero ni loopear).
        private static object DescribeValue(object value)
        {
            if (value == null) return null;
            if (value is string || value is bool || value is int || value is long || value is double || value is float)
                return value;
            if (value.GetType().IsEnum) return value.ToString();

            if (value is IEnumerable enumerable && !(value is string))
            {
                List<object> items = new List<object>();
                foreach (object item in enumerable) items.Add(DescribeValue(item));
                return items;
            }

            Type type = value.GetType();
            if ((type.Namespace ?? "").StartsWith("AGS.Types"))
            {
                Dictionary<string, object> result = new Dictionary<string, object> { { "$type", type.Name } };
                foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (prop.GetIndexParameters().Length > 0) continue;
                    object propValue;
                    try { propValue = prop.GetValue(value, null); }
                    catch { continue; }
                    bool isScalar = propValue == null || propValue is string || propValue is bool || propValue is int
                        || propValue is long || propValue is double || propValue is float || propValue.GetType().IsEnum;
                    if (isScalar) result[prop.Name] = DescribeValue(propValue);
                }
                return result;
            }

            return value.ToString();
        }

        // ---------------------------------------------------------------
        // Helpers de args
        // ---------------------------------------------------------------

        private static string RequireString(Dictionary<string, object> args, string key)
        {
            string value = GetString(args, key, null);
            if (value == null) throw new InvalidOperationException("Falta el argumento requerido: " + key);
            return value;
        }

        private static string GetString(Dictionary<string, object> args, string key, string defaultValue)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null) return defaultValue;
            return value.ToString();
        }

        private static int RequireInt(Dictionary<string, object> args, string key)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null)
                throw new InvalidOperationException("Falta el argumento requerido: " + key);
            return Convert.ToInt32(value);
        }

        private static int GetInt(Dictionary<string, object> args, string key, int defaultValue)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null) return defaultValue;
            return Convert.ToInt32(value);
        }

        private static bool GetBool(Dictionary<string, object> args, string key, bool defaultValue)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null) return defaultValue;
            return Convert.ToBoolean(value);
        }

        // JavaScriptSerializer.DeserializeObject representa un array JSON como
        // ArrayList (no List<object>) - se acepta cualquier IEnumerable no-string
        // en vez de asumir el tipo concreto.
        private static List<object> RequireList(Dictionary<string, object> args, string key)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null)
                throw new InvalidOperationException("Falta el argumento requerido: " + key);
            System.Collections.IEnumerable enumerable = value as System.Collections.IEnumerable;
            if (enumerable == null || value is string)
                throw new InvalidOperationException("El argumento '" + key + "' debe ser una lista.");
            return enumerable.Cast<object>().ToList();
        }
    }
}
