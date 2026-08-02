using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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

        public object Dispatch(string action, Dictionary<string, object> args)
        {
            args = args ?? new Dictionary<string, object>();
            switch (action)
            {
                case "ping": return Ping();
                case "list_characters": return ListCharacters();
                case "create_character": return CreateCharacter(args);
                case "create_sprite": return CreateSprite(args);
                case "replace_sprite": return ReplaceSprite(args);
                case "list_rooms": return ListRooms();
                case "load_room": return LoadRoom(args);
                case "edit_room_hotspot": return EditRoomHotspot(args);
                case "edit_room_region": return EditRoomRegion(args);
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
                { "normalView", c.NormalView }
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

            return new Dictionary<string, object> { { "id", character.ID }, { "scriptName", character.ScriptName } };
        }

        // ---------------------------------------------------------------
        // Sprites
        // ---------------------------------------------------------------

        private object CreateSprite(Dictionary<string, object> args)
        {
            string imagePath = RequireString(args, "imagePath");
            ISpriteFolder folder = FindOrCreateSpriteFolder(GetString(args, "folderPath", null));
            SpriteImportTransparency transparency = ParseTransparency(GetString(args, "transparency", "LeaveAsIs"));
            bool useAlpha = GetBool(args, "useAlphaChannel", true);

            using (Bitmap bitmap = new Bitmap(imagePath))
            {
                Sprite sprite = _editor.CreateNewSprite(folder, bitmap, transparency, useAlpha);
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
            return new Dictionary<string, object> { { "spriteNumber", spriteNumber } };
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
            return new Dictionary<string, object> { { "regionId", regionId } };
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
    }
}
