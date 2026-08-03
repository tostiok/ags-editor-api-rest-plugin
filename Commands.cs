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

namespace AgsRestApi
{
    // Every public method receives the args already deserialized from JSON
    //(Dictionary<string, object> with nested string/double/bool/null/List<object>/
    // Dictionary, which is how JavaScriptSerializer returns them) and returns an
    // object that RestApiServer serializes back to JSON.
    internal class CommandHandler
    {
        private readonly IAGSEditor _editor;

        public CommandHandler(IAGSEditor editor)
        {
            _editor = editor;
        }

        // FilesAddedOrRemoved is public in AGS.Types.Game (no reflection
        // needed): "If this is set, then the editor is more forceful about
        // making the user save the game on exit." The Editor itself uses it in
        // RoomsComponent.CreateNewRoom() after adding a room. Every mutation in
        // the bridge sets it: they go through Add/Remove/direct setters on the
        // IGame lists, not through the Editor's normal UI path, so without this
        // the Editor may not realize there is something to save and silently
        // discard it on exit.
        private void MarkModified()
        {
            Game game = _editor.CurrentGame as Game;
            if (game != null) game.FilesAddedOrRemoved = true;
        }

        // Used by RestApiServer to serve the exported assets via GET
        // /assets/... without that server having to know the game's internal
        // layout.
        public string GetExportRoot()
        {
            return Path.Combine(_editor.CurrentGame.DirectoryPath, "_RestApiExport");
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
                case "export_character_sprite": return ExportCharacterSprite(args);
                case "create_room": return CreateRoom(args);
                case "import_room_background": return ImportRoomBackground(args);
                case "fill_room_mask_rect": return FillRoomMaskRect(args);
                case "fill_room_mask": return FillRoomMask(args);
                case "draw_room_mask_line": return DrawRoomMaskLine(args);
                case "list_property_schema": return ListPropertySchema();
                case "create_property_schema_item": return CreatePropertySchemaItem(args);
                case "save_game": return SaveGame();
                default:
                    throw new BadRequestException("Unknown action: " + action);
            }
        }

        // ---------------------------------------------------------------
        // Diagnostics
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
        // Characters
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
                throw new ConflictException("A character with ScriptName '" + scriptName + "' already exists.");

            Character character = new Character();
            // The Editor assigns IDs sequentially; we replicate that criterion
            // (there is no public "next free ID" method).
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
                if (c == null) throw new NotFoundException("No character with id " + id);
                return c;
            }
            if (args.ContainsKey("scriptName"))
            {
                string name = RequireString(args, "scriptName");
                Character c = characters.FirstOrDefault(ch => string.Equals(ch.ScriptName, name, StringComparison.OrdinalIgnoreCase));
                if (c == null) throw new NotFoundException("No character named '" + name + "'");
                return c;
            }
            throw new BadRequestException("Either 'id' or 'scriptName' is required to identify the character.");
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
            if (sprite == null) throw new NotFoundException("No sprite " + spriteNumber);
            SpriteFolder folder = _editor.CurrentGame.Sprites.FindFolderThatContainsSprite(spriteNumber);

            return new Dictionary<string, object>
            {
                { "number", sprite.Number },
                { "width", sprite.Width },
                { "height", sprite.Height },
                { "alphaChannel", sprite.AlphaChannel },
                { "importAlphaChannel", sprite.ImportAlphaChannel },
                // Only the name of the immediate folder that contains it, not the full
                // path (for that use list_sprites, which builds the path recursively).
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
                throw new BadRequestException("Invalid transparency: " + value +
                    " (valores validos: " + string.Join(", ", Enum.GetNames(typeof(SpriteImportTransparency))) + ")");
            return result;
        }

        // ---------------------------------------------------------------
        // Views (loops/frames)
        // ---------------------------------------------------------------

        // Completely replaces the frames of a View's loop (View ID + loop ID).
        // If the loop does not exist yet, it is created with View.AddNewLoop()
        // (which assigns the next sequential ID) as many times as needed - AGS
        // expects loops with contiguous IDs starting at 0 (for example, to
        // enable diagonal loops via Character.DiagonalLoops all 8 are needed:
        // adding only 5/7 without 4/6 leaves holes).
        // Each element of "frames" is {"spriteNumber": N, "delay": 0,
        // "flipped": false, "sound": 0} - only "spriteNumber" is mandatory.
        // The ID of each ViewFrame is reassigned sequentially (0..N-1)
        // following the order of the list.
        private object SetViewLoopFrames(Dictionary<string, object> args)
        {
            int viewId = RequireInt(args, "viewId");
            int loopId = RequireInt(args, "loopId");

            View view = _editor.CurrentGame.Views.FindViewByID(viewId, true);
            if (view == null) throw new NotFoundException("No view " + viewId);

            while (view.Loops.Count <= loopId) view.AddNewLoop();
            ViewLoop loop = view.Loops.FirstOrDefault(l => l.ID == loopId);
            if (loop == null) throw new NotFoundException("View " + viewId + " has no loop " + loopId + " (AddNewLoop did not produce the expected ID).");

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
        // Script modules (.asc/.ash) of the project
        // ---------------------------------------------------------------

        // The order of this tree matters at runtime: see ags-pipeline-gotchas in
        // memory. A new module inserted at position 0 does not see the APIs of
        // any other module and loses any fight over a shared property against
        // the ones further down the tree. That is why AddAt uses -1 (= at the
        // end) as the default instead of inserting at the beginning.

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

        // Registers a .asc/.ash that is ALREADY on disk (in the game folder) as
        // a project module, without going through "Add Existing Item" by hand
        // in the Editor. "name" is the name without extension (e.g. "CL_Shadow"
        // for CL_Shadow.asc/CL_Shadow.ash). "index": -1 (default) = at the end
        // of the tree; 0 = at the beginning (avoid unless you know what you are
        // doing, see above).
        private object AddScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";
            string ashFileName = name + ".ash";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            if (scripts.GetScriptAndHeaderByFilename(ascFileName) != null)
                throw new ConflictException("A script module named '" + name + "' is already registered.");

            string gameDir = _editor.CurrentGame.DirectoryPath;
            string ascPath = Path.Combine(gameDir, ascFileName);
            string ashPath = Path.Combine(gameDir, ashFileName);
            if (!File.Exists(ascPath)) throw new NotFoundException("File not found: " + ascPath);
            if (!File.Exists(ashPath)) throw new NotFoundException("File not found: " + ashPath);

            Script header = new Script(ashFileName, File.ReadAllText(ashPath), true);
            Script script = new Script(ascFileName, File.ReadAllText(ascPath), false);
            ScriptAndHeader scriptAndHeader = new ScriptAndHeader(header, script);

            int index = GetInt(args, "index", -1);
            scripts.AddAt(scriptAndHeader, index);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "index", index == -1 ? scripts.Count - 1 : index } };
        }

        // Removes an ALREADY registered module from the project (from the list
        // the compiler uses). It does NOT delete the .asc/.ash from disk - it
        // only unregisters it, just like delete_character/delete_sprite do not
        // touch files. It can be added back later with add_script without
        // losing anything.
        private object RemoveScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            ScriptAndHeader sh = scripts.GetScriptAndHeaderByFilename(ascFileName);
            if (sh == null) throw new NotFoundException("No script module named '" + name + "' is registered.");

            scripts.Remove(sh);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "removed", true } };
        }

        // Moves an ALREADY registered module to an absolute position in the tree.
        // "index" is evaluated AFTER removing it from its old position: 0 =
        // first, -1 = at the end (recommended, see the note above this section).
        private object ReorderScript(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            string ascFileName = name + ".asc";

            ScriptsAndHeaders scripts = _editor.CurrentGame.ScriptsAndHeaders;
            ScriptAndHeader sh = scripts.GetScriptAndHeaderByFilename(ascFileName);
            if (sh == null) throw new NotFoundException("No script module named '" + name + "' is registered.");

            int index = RequireInt(args, "index");
            scripts.Remove(sh);
            scripts.AddAt(sh, index);
            MarkModified();

            return new Dictionary<string, object> { { "name", name }, { "index", index == -1 ? scripts.Count - 1 : index } };
        }

        // ---------------------------------------------------------------
        // Existing rooms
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
                throw new BadRequestException("No room is loaded. Call load_room first.");

            // Includes ALL slots (up to Room.MAX_HOTSPOTS/MAX_REGIONS), not only the
            // ones actually drawn in the room - the unused ones show up with their
            // default values (empty name, tint disabled, etc.).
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
                        // The game's own boolean property: Rellax.CL_ApplyFixScales
                        // reads it to decide which layers get scaled. Sent as the
                        // raw string the project stores ("0"/"1" for a Boolean,
                        // per the Editor) and left unparsed, same as pxPos/pyPos.
                        // To write it, use the generic "properties" argument of
                        // edit_room_object, which normalises the value.
                        { "fixScale", GetCustomProperty(o.Properties, "FixScale") },
                        // AGS's real draw order is decided by this, not by the
                        // order of this list: BaselineOverridden==false uses StartY
                        // as the baseline. WATCH OUT: EffectiveBaseline is a
                        // separate field that the Editor may not keep in sync
                        // (tested by reflection against the project's real
                        // AGS.Types.dll, not against the GitHub code - which is
                        // from another version) - that is why we send the raw
                        // Baseline, not EffectiveBaseline.
                        { "baseline", o.Baseline },
                        { "baselineOverridden", o.BaselineOverridden }
                    }).ToList() }
            };
        }

        // ---------------------------------------------------------------
        // Custom property schema (the definitions, not the per-object values)
        //
        // Worth having as a first-class resource because a custom property is
        // how the game stores anything AGS itself has no field for - the game
        // uses PxPos/PyPos for parallax and FixScale to mark which layers get
        // scaled. Without this, creating one meant clicking through Edit Schema
        // in the Editor, so no external tool could set up what it needs.
        // ---------------------------------------------------------------

        private object ListPropertySchema()
        {
            CustomPropertySchema schema = GetPropertySchema();
            return new Dictionary<string, object>
            {
                // Taken from the enum instead of hardcoded, so this endpoint
                // also answers "what types can I create?" - the AGS manual says
                // Boolean/Number/Text, but the enum is what actually validates.
                { "validTypes", Enum.GetNames(typeof(CustomPropertyType)) },
                { "properties", schema.PropertyDefinitions.Select(d => new Dictionary<string, object>
                    {
                        { "name", d.Name },
                        { "description", d.Description },
                        { "type", d.Type.ToString() },
                        // The raw string as the project stores it. For a Boolean
                        // this is the only reliable way to learn whether AGS
                        // writes "True"/"False" or "1"/"0".
                        { "defaultValue", d.DefaultValue },
                        { "appliesToCharacters", d.AppliesToCharacters },
                        { "appliesToObjects", d.AppliesToObjects },
                        { "appliesToHotspots", d.AppliesToHotspots },
                        { "appliesToRooms", d.AppliesToRooms },
                        { "appliesToInvItems", d.AppliesToInvItems }
                    }).ToList() }
            };
        }

        private object CreatePropertySchemaItem(Dictionary<string, object> args)
        {
            string name = RequireString(args, "name");
            CustomPropertySchema schema = GetPropertySchema();

            // Names are matched case-insensitively on purpose: two properties
            // differing only in case would be indistinguishable in the Editor's
            // schema list and a nightmare to tell apart from script.
            if (schema.PropertyDefinitions.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictException("A custom property named '" + name + "' already exists.");

            var item = new CustomPropertySchemaItem();
            item.Name = name;
            item.Description = GetString(args, "description", name);
            item.Type = ParsePropertyType(GetString(args, "type", "Number"));
            // Same normalisation as the per-object values (Boolean = "0"/"1"),
            // and the same implicit default the Editor uses when the field is
            // left alone: "0" for Boolean/Number, empty for Text.
            item.DefaultValue = args.ContainsKey("defaultValue")
                ? CustomPropertyValueToString(args["defaultValue"])
                : (item.Type == CustomPropertyType.Text ? "" : "0");
            item.AppliesToCharacters = GetBool(args, "appliesToCharacters", false);
            item.AppliesToObjects = GetBool(args, "appliesToObjects", false);
            item.AppliesToHotspots = GetBool(args, "appliesToHotspots", false);
            item.AppliesToRooms = GetBool(args, "appliesToRooms", false);
            item.AppliesToInvItems = GetBool(args, "appliesToInvItems", false);

            // A property that applies to nothing cannot be set anywhere, so it
            // is a silent no-op rather than a useful default.
            if (!item.AppliesToCharacters && !item.AppliesToObjects && !item.AppliesToHotspots &&
                !item.AppliesToRooms && !item.AppliesToInvItems)
                throw new BadRequestException(
                    "The property does not apply to anything. Set at least one of: " +
                    "appliesToCharacters, appliesToObjects, appliesToHotspots, appliesToRooms, appliesToInvItems.");

            schema.PropertyDefinitions.Add(item);
            MarkModified();

            return new Dictionary<string, object>
            {
                { "name", item.Name },
                { "type", item.Type.ToString() },
                { "defaultValue", item.DefaultValue }
            };
        }

        // PropertySchema lives on the concrete Game class, not on the IGame
        // interface the plugin API hands out - hence the cast. It is checked so
        // a future version that stops using AGS.Types.Game fails with a clear
        // message instead of a NullReferenceException.
        private CustomPropertySchema GetPropertySchema()
        {
            Game game = _editor.CurrentGame as Game;
            if (game == null)
                throw new InvalidOperationException(
                    "CurrentGame is not an AGS.Types.Game, so the property schema cannot be reached " +
                    "(AGS version change?).");
            return game.PropertySchema;
        }

        private static CustomPropertyType ParsePropertyType(string value)
        {
            try
            {
                return (CustomPropertyType)Enum.Parse(typeof(CustomPropertyType), value, true);
            }
            catch (ArgumentException)
            {
                throw new BadRequestException("Unknown property type '" + value + "'. Valid: " +
                    string.Join(", ", Enum.GetNames(typeof(CustomPropertyType))));
            }
        }

        // Returns the value of a custom property as a string, or null if the
        // object does not have it defined (the CustomProperties indexer throws
        // KeyNotFoundException when asked for a nonexistent key).
        private static string GetCustomProperty(CustomProperties properties, string name)
        {
            CustomProperty prop;
            return properties.PropertyValues.TryGetValue(name, out prop) ? prop.Value : null;
        }

        // Creates or updates a custom property (same reason as GetCustomProperty:
        // the indexer has no setter and throws if the key does not exist yet).
        // A custom property value is always a string in the project file, but
        // not any string: AGS stores a Boolean as "0"/"1" (the Editor's schema
        // editor rejects anything else, "default value must be 0 or 1"), so a
        // JSON true cannot go through Convert.ToString, which would write
        // "True" - a value the Editor does not recognise.
        private static string CustomPropertyValueToString(object value)
        {
            if (value is bool) return (bool)value ? "1" : "0";
            return Convert.ToString(value);
        }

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
            if (hotspot == null) throw new NotFoundException("The room has no hotspot " + hotspotId);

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
            if (region == null) throw new NotFoundException("The room has no region " + regionId);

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

        // "pxPos"/"pyPos" are the custom properties used by the rellax module
        // (see docs/parallax-tuner-brief.md) - they are stored as strings just
        // like the rest of the AGS custom properties.
        private object EditRoomObject(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            int objectId = RequireInt(args, "objectId");
            RoomObject obj = room.Objects.FirstOrDefault(o => o.ID == objectId);
            if (obj == null) throw new NotFoundException("The room has no object " + objectId);

            if (args.ContainsKey("x")) obj.StartX = GetInt(args, "x", obj.StartX);
            if (args.ContainsKey("y")) obj.StartY = GetInt(args, "y", obj.StartY);
            if (args.ContainsKey("visible")) obj.Visible = GetBool(args, "visible", obj.Visible);
            if (args.ContainsKey("pxPos")) SetCustomProperty(obj.Properties, "PxPos", GetInt(args, "pxPos", 0).ToString());
            if (args.ContainsKey("pyPos")) SetCustomProperty(obj.Properties, "PyPos", GetInt(args, "pyPos", 0).ToString());
            // Any other custom property, by name: {"properties": {"FixScale": true}}.
            // pxPos/pyPos above stay as they are so existing clients keep
            // working, but new properties do not need a line here anymore.
            Dictionary<string, object> extraProperties = GetDictionary(args, "properties");
            if (extraProperties != null)
                foreach (var kv in extraProperties)
                    SetCustomProperty(obj.Properties, kv.Key, CustomPropertyValueToString(kv.Value));
            // BaselineOverridden is an independent flag in this version (not
            // derived from Baseline>0 like in the GitHub code of another
            // version) - if an explicit baseline is sent, it is because it is
            // meant to be pinned, so the flag has to be turned on by hand.
            if (args.ContainsKey("baseline"))
            {
                obj.Baseline = GetInt(args, "baseline", obj.Baseline);
                obj.BaselineOverridden = true;
            }

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "objectId", objectId } };
        }

        // Every RoomAreaMaskType except None - the one every mask-related
        // action iterates over or validates against.
        private static readonly RoomAreaMaskType[] AllMaskTypes =
        {
            RoomAreaMaskType.Hotspots, RoomAreaMaskType.WalkBehinds,
            RoomAreaMaskType.WalkableAreas, RoomAreaMaskType.Regions
        };

        // Dumps to PNG the background, the sprites of the objects, and all 4
        // area masks of the loaded room, so an external tool (outside the
        // Editor) can use them without having to reimplement AGS's rendering.
        // Neither Sprite nor RoomObject expose a Bitmap through public API,
        // and masks have no public read path at all (IRoomController only
        // offers GetAreaMaskPixel, one pixel at a time) - see NativeInterop
        // for the why of the reflection here.
        private object ExportRoomAssets(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            // Relative to GetExportRoot() (which already points at
            // _RestApiExport), not to gameDir - it has to stay consistent with
            // how RestApiServer.ServeAsset resolves "/assets/<relativeDir>/...".
            string relativeDir = "room" + room.Number;
            string exportDir = Path.Combine(GetExportRoot(), relativeDir);
            Directory.CreateDirectory(exportDir);

            const string backgroundFile = "background.png";
            using (Bitmap bg = NativeInterop.ExportRoomBackground((Room)room, 0))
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

            var maskFiles = new Dictionary<string, string>();
            foreach (RoomAreaMaskType mask in AllMaskTypes)
            {
                string fileName = "mask_" + mask.ToString().ToLowerInvariant() + ".png";
                using (Bitmap maskBmp = NativeInterop.ExportAreaMask((Room)room, mask))
                {
                    maskBmp.Save(Path.Combine(exportDir, fileName), ImageFormat.Png);
                }
                maskFiles.Add(mask.ToString(), fileName);
            }

            return new Dictionary<string, object>
            {
                { "relativeDir", relativeDir.Replace('\\', '/') },
                { "background", backgroundFile },
                { "sprites", spriteFiles.Select(kv => new Dictionary<string, object>
                    {
                        { "spriteNumber", kv.Key },
                        { "file", kv.Value }
                    }).ToList() },
                { "masks", maskFiles.Select(kv => new Dictionary<string, object>
                    {
                        { "mask", kv.Key },
                        { "file", kv.Value }
                    }).ToList() }
            };
        }

        // Imports a new background image for an already loaded room, mirroring
        // RoomsComponent.ImportBackground(int) from the real Editor source
        // (verified, not assumed): Width/Height are set BEFORE the native call
        // when the image is a different size than the room's current one, and
        // the edges are reset to the full room AFTER it. sharePalette is not
        // exposed because the real Editor hardcodes it to false at this call
        // site too.
        private object ImportRoomBackground(Dictionary<string, object> args)
        {
            ILoadedRoom loadedRoom = RequireCurrentRoom(args);
            Room room = (Room)loadedRoom;
            int backgroundNumber = GetInt(args, "backgroundNumber", 0);
            string imagePath = RequireString(args, "imagePath");
            bool useExactPalette = GetBool(args, "useExactPalette", true);

            using (Bitmap bmp = new Bitmap(imagePath))
            {
                if (_editor.CurrentGame.Settings.ColorDepth == GameColorDepth.Palette
                    && Image.GetPixelFormatSize(bmp.PixelFormat) > 8)
                    throw new BadRequestException("Cannot import a hi-colour or true-colour image into a 256-colour game.");

                bool sizeChanged = bmp.Width != room.Width || bmp.Height != room.Height;
                if (sizeChanged)
                {
                    room.Width = bmp.Width;
                    room.Height = bmp.Height;
                }

                NativeInterop.ImportBackground(room, backgroundNumber, bmp, useExactPalette, false);

                if (sizeChanged)
                {
                    room.LeftEdgeX = 0;
                    room.RightEdgeX = room.Width - 1;
                    room.TopEdgeY = 0;
                    room.BottomEdgeY = room.Height - 1;
                }
            }

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object>
            {
                { "roomNumber", room.Number },
                { "backgroundNumber", backgroundNumber },
                { "width", room.Width },
                { "height", room.Height }
            };
        }

        // "mask" is the RoomAreaMaskType name (Hotspots/WalkBehinds/
        // WalkableAreas/Regions, case-insensitive); "area" is the ID being
        // painted (0 = erase). x/y are in ROOM-space, same scale as
        // Room.Width/Height - NativeInterop converts to mask-space internally.
        private object FillRoomMaskRect(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            RoomAreaMaskType mask = ParseMaskType(RequireString(args, "mask"));
            NativeInterop.DrawFilledRectOntoMask((Room)room, mask,
                RequireInt(args, "x1"), RequireInt(args, "y1"),
                RequireInt(args, "x2"), RequireInt(args, "y2"),
                RequireInt(args, "area"));

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "mask", mask.ToString() } };
        }

        // Flood fill starting at (x, y).
        private object FillRoomMask(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            RoomAreaMaskType mask = ParseMaskType(RequireString(args, "mask"));
            NativeInterop.DrawFillOntoMask((Room)room, mask,
                RequireInt(args, "x"), RequireInt(args, "y"),
                RequireInt(args, "area"));

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "mask", mask.ToString() } };
        }

        private object DrawRoomMaskLine(Dictionary<string, object> args)
        {
            ILoadedRoom room = RequireCurrentRoom(args);
            RoomAreaMaskType mask = ParseMaskType(RequireString(args, "mask"));
            NativeInterop.DrawLineOntoMask((Room)room, mask,
                RequireInt(args, "x1"), RequireInt(args, "y1"),
                RequireInt(args, "x2"), RequireInt(args, "y2"),
                RequireInt(args, "area"));

            room.Modified = true;
            MarkModified();
            return new Dictionary<string, object> { { "mask", mask.ToString() } };
        }

        private static RoomAreaMaskType ParseMaskType(string value)
        {
            RoomAreaMaskType result;
            if (!Enum.TryParse(value, true, out result) || result == RoomAreaMaskType.None)
                throw new BadRequestException("Invalid mask: " + value + " (valid: " +
                    string.Join(", ", AllMaskTypes.Select(m => m.ToString())) + ")");
            return result;
        }

        // Exports a single View/Loop/Frame sprite of a character to PNG, same
        // convention as ExportRoomAssets (files under GetExportRoot()).
        // Defaults to loop 0 / frame 0 of the character's NormalView, which is
        // the idle-facing-forward frame in AGS's usual 8-loop layout.
        private object ExportCharacterSprite(Dictionary<string, object> args)
        {
            Character character;
            if (args.ContainsKey("scriptName"))
            {
                string scriptName = RequireString(args, "scriptName");
                character = _editor.CurrentGame.Characters.FirstOrDefault(
                    c => string.Equals(c.ScriptName, scriptName, StringComparison.OrdinalIgnoreCase));
                if (character == null) throw new NotFoundException("No character '" + scriptName + "'");
            }
            else
            {
                int characterId = RequireInt(args, "characterId");
                character = _editor.CurrentGame.Characters.FirstOrDefault(c => c.ID == characterId);
                if (character == null) throw new NotFoundException("No character " + characterId);
            }

            int loopId = GetInt(args, "loopId", 0);
            int frameId = GetInt(args, "frameId", 0);

            View view = _editor.CurrentGame.Views.FindViewByID(character.NormalView, true);
            if (view == null) throw new NotFoundException("Character has no NormalView " + character.NormalView);

            ViewLoop loop = view.Loops.FirstOrDefault(l => l.ID == loopId);
            if (loop == null) throw new NotFoundException("View " + character.NormalView + " has no loop " + loopId);

            ViewFrame frame = loop.Frames.FirstOrDefault(f => f.ID == frameId);
            if (frame == null) throw new NotFoundException("Loop " + loopId + " has no frame " + frameId);

            string relativeDir = "characters/" + character.ScriptName;
            string exportDir = Path.Combine(GetExportRoot(), relativeDir);
            Directory.CreateDirectory(exportDir);

            string fileName = "sprite_" + frame.Image + ".png";
            using (Bitmap sprite = NativeInterop.GetSpriteBitmap(frame.Image))
            {
                sprite.Save(Path.Combine(exportDir, fileName), ImageFormat.Png);
            }

            return new Dictionary<string, object>
            {
                { "relativeDir", relativeDir },
                { "characterScriptName", character.ScriptName },
                { "viewId", character.NormalView },
                { "loopId", loopId },
                { "frameId", frameId },
                { "spriteNumber", frame.Image },
                { "file", fileName }
            };
        }

        private IRoom FindRoom(int roomNumber)
        {
            IRoom room = _editor.CurrentGame.Rooms.FirstOrDefault(r => r.Number == roomNumber);
            if (room == null) throw new NotFoundException("No room " + roomNumber);
            return room;
        }

        private ILoadedRoom RequireCurrentRoom(Dictionary<string, object> args)
        {
            ILoadedRoom current = _editor.RoomController.CurrentRoom;
            if (current == null)
                throw new BadRequestException("No room is loaded. Call load_room first.");
            if (args.ContainsKey("roomNumber") && RequireInt(args, "roomNumber") != current.Number)
                throw new BadRequestException("The loaded room is " + current.Number + ", not " + args["roomNumber"] + ". Call load_room first.");
            return current;
        }

        // ---------------------------------------------------------------
        // New rooms (EXPERIMENTAL: via reflection, see NativeInterop)
        // ---------------------------------------------------------------

        private object CreateRoom(Dictionary<string, object> args)
        {
            int roomNumber = RequireInt(args, "roomNumber");
            if (_editor.CurrentGame.Rooms.Any(r => r.Number == roomNumber))
                throw new ConflictException("Room " + roomNumber + " already exists");
            if (UnloadedRoom.DoRoomFilesExist(roomNumber))
                throw new ConflictException("room" + roomNumber + ".* files already exist on disk. Delete them by hand if you really want to reuse the number.");

            // Replicates CreateEmptyRoom() from RoomsComponent.cs (adventuregamestudio/ags),
            // using only public API.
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

            // The only step that really writes the .crm binary: the same
            // NativeProxy the Editor uses (by reflection, there is no public API).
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
                { "warning", saved ? null : "Could not save the game automatically (best-effort via reflection). Press Ctrl+S in the Editor before closing the project, or this room will not stay registered." }
            };
        }

        private object SaveGame()
        {
            bool saved = NativeInterop.TrySaveGame(_editor);
            return new Dictionary<string, object>
            {
                { "saved", saved },
                { "warning", saved ? null : "Could not find the internal save path (best-effort via reflection). Save by hand with Ctrl+S." }
            };
        }

        // ---------------------------------------------------------------
        // Generic (reflection over the AGS.Types graph, starting from
        // CurrentGame) - complements the specific actions above for what
        // does not have a dedicated action yet (GUIs, Dialogs, Fonts,
        // etc.). Syntax of "path":
        //
        //   segment ::= name ( "(" args ")" )? ( "[" selector "]" )?
        //   path    ::= segment ("." segment)*
        //
        // "name" is a public property/field or method (reflection,
        // case-insensitive), resolved starting from CurrentGame. A
        // "selector" is a numeric index ("3") or a "key=value" lookup
        // over a collection (e.g. "id=12", "scriptName=cTosti").
        // Method/selector args accept numbers, true/false, null, quoted
        // "strings", or bare words (taken as string). Examples:
        //
        //   generic_get  {"path": "Views.FindViewByID(12,true).Loops[3].RunNextLoop"}
        //   generic_set  {"path": "Characters[scriptName=cTosti].DiagonalLoops", "value": true}
        //   generic_call {"path": "Views.FindViewByID(12,true)", "method": "AddNewLoop"}
        //
        // For safety, generic_call only invokes methods declared in
        // AGS.Types or System.Collections* (never IO/reflection from the
        // rest of the framework, even if they were reachable through some
        // odd property). It does not support writing over an indexed
        // element directly (the last segment of a "set" has to be a simple
        // property, without "(" or "[" - set_view_loop_frames already
        // covers that).
        //
        // Watch out: the path is split by "." without escaping - a string
        // literal containing a dot (e.g. a Windows path) breaks the parser.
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
            if (!m.Success) throw new BadRequestException("Invalid path segment: '" + rawSegment + "'");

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
            if (!m.Success) throw new BadRequestException("Invalid path segment: '" + rawSegment + "'");
            if (m.Groups["callargs"].Success)
                throw new BadRequestException("Cannot 'set' on a method call.");
            if (m.Groups["index"].Success)
                throw new BadRequestException("Cannot 'set' directly on an indexed element - the path must end in a plain property.");

            string name = m.Groups["name"].Value;
            Type type = parent.GetType();
            PropertyInfo prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanWrite)
                throw new NotFoundException("No writable public property '" + name + "' on " + type.FullName);
            prop.SetValue(parent, CoerceValue(rawValue, prop.PropertyType), null);
        }

        private static object GetMember(object current, string name)
        {
            if (current == null) throw new BadRequestException("Cannot access '" + name + "' on null.");
            Type type = current.GetType();
            PropertyInfo prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop != null) return prop.GetValue(current, null);
            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field != null) return field.GetValue(current);
            throw new NotFoundException("No property or field '" + name + "' on " + type.FullName);
        }

        private static object InvokeMethodChecked(object target, string methodName, List<object> rawArgs)
        {
            if (target == null) throw new BadRequestException("Cannot invoke '" + methodName + "' on null.");
            Type type = target.GetType();

            MethodInfo method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(mi => string.Equals(mi.Name, methodName, StringComparison.OrdinalIgnoreCase)
                    && mi.GetParameters().Length == rawArgs.Count);
            if (method == null)
                throw new NotFoundException("No public method '" + methodName + "' taking " + rawArgs.Count + " argument(s) on " + type.FullName);

            string ns = method.DeclaringType.Namespace ?? "";
            if (!ns.StartsWith("AGS.Types") && !ns.StartsWith("System.Collections"))
                throw new BadRequestException("For safety, only methods declared in AGS.Types can be invoked (this one is " + method.DeclaringType.FullName + ").");

            ParameterInfo[] pars = method.GetParameters();
            object[] finalArgs = new object[pars.Length];
            for (int i = 0; i < pars.Length; i++)
                finalArgs[i] = CoerceValue(rawArgs[i], pars[i].ParameterType);

            return method.Invoke(target, finalArgs);
        }

        private static object ApplySelector(object collection, string selector)
        {
            if (collection == null) throw new BadRequestException("Cannot index null.");
            selector = selector.Trim();

            int eq = selector.IndexOf('=');
            if (eq >= 0)
            {
                string key = selector.Substring(0, eq).Trim();
                object wanted = ParseLiteral(selector.Substring(eq + 1).Trim());
                IEnumerable enumerable = collection as IEnumerable;
                if (enumerable == null) throw new BadRequestException("The value is not a collection to search '" + key + "=...' in.");
                foreach (object item in enumerable)
                {
                    if (ValuesMatch(GetMember(item, key), wanted)) return item;
                }
                throw new NotFoundException("No element found with " + key + "=" + wanted);
            }

            int index;
            if (!int.TryParse(selector, out index))
                throw new BadRequestException("Invalid index selector: '" + selector + "'");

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
            throw new BadRequestException("Index " + index + " is out of range or not indexable.");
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

        // Serializes an arbitrary value for the JSON response: primitives
        // as they are, enums as string, collections as a list (recursive),
        // and AGS.Types objects as a dict with their first-level scalar
        // properties (without recursing into complex sub-objects, so as not
        // to dump the whole graph nor loop).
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
        // Args helpers
        // ---------------------------------------------------------------

        private static string RequireString(Dictionary<string, object> args, string key)
        {
            string value = GetString(args, key, null);
            if (value == null) throw new BadRequestException("Missing required argument: " + key);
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
                throw new BadRequestException("Missing required argument: " + key);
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

        // JavaScriptSerializer.DeserializeObject represents a JSON array as an
        // ArrayList (not List<object>) - any non-string IEnumerable is accepted
        // instead of assuming the concrete type.
        private static List<object> RequireList(Dictionary<string, object> args, string key)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null)
                throw new BadRequestException("Missing required argument: " + key);
            System.Collections.IEnumerable enumerable = value as System.Collections.IEnumerable;
            if (enumerable == null || value is string)
                throw new BadRequestException("Argument '" + key + "' must be a list.");
            return enumerable.Cast<object>().ToList();
        }

        // Same reasoning as RequireList: a JSON object comes back as a
        // Dictionary<string, object> from JavaScriptSerializer, but the check is
        // made on the interface so nothing depends on the concrete type.
        private static Dictionary<string, object> GetDictionary(Dictionary<string, object> args, string key)
        {
            object value;
            if (!args.TryGetValue(key, out value) || value == null) return null;
            var dict = value as Dictionary<string, object>;
            if (dict == null)
                throw new BadRequestException("Argument '" + key + "' must be an object.");
            return dict;
        }
    }
}
