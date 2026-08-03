using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using AGS.Types;

namespace AgsRestApi
{
    // Reflection bridge into the internal classes of the AGS.Editor namespace
    // (they live inside AGSEditor.exe, they are not part of AGS.Types, which is
    // the only thing we reference at compile time). There is no public API to
    // create a new room (there is no IGame.CreateNewRoom() the way there is a
    // CreateNewView()), so this reproduces by hand what
    // RoomsComponent.CreateNewRoom() does in the real Editor, calling the same
    // NativeProxy the Editor uses so we do not reinvent the binary format of
    // the .crm. Fragile by nature: if a future version of AGS renames these
    // members, this stops working (an explicit failure, not a silent one).
    internal static class NativeInterop
    {
        private static Assembly _editorAssembly;

        private static Assembly EditorAssembly
        {
            get
            {
                if (_editorAssembly == null)
                {
                    _editorAssembly = AppDomain.CurrentDomain.GetAssemblies()
                        .FirstOrDefault(a => a.GetName().Name == "AGSEditor");
                    if (_editorAssembly == null)
                        throw new InvalidOperationException("No se encontro el ensamblado AGSEditor cargado en el proceso.");
                }
                return _editorAssembly;
            }
        }

        private static object GetNativeProxyInstance()
        {
            Type nativeProxyType = EditorAssembly.GetType("AGS.Editor.NativeProxy");
            if (nativeProxyType == null)
                throw new InvalidOperationException("No se encontro el tipo AGS.Editor.NativeProxy (¿cambio de version de AGS?).");

            PropertyInfo instanceProp = nativeProxyType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            if (instanceProp == null)
                throw new InvalidOperationException("NativeProxy no tiene una propiedad estatica publica 'Instance'.");

            return instanceProp.GetValue(null, null);
        }

        // Writes the blank .crm for a new room, exactly the way
        // RoomsComponent.CreateNewRoom() does it for the "no template" case
        // (Factory.NativeProxy.SaveDefaultRoom(room)). The Room object must
        // already come populated (see Commands.CreateRoom).
        public static void SaveDefaultRoom(Room room)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("SaveDefaultRoom", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'SaveDefaultRoom(Room)'.");

            method.Invoke(nativeProxy, new object[] { room });
        }

        // Tries to force a save of the game (Game.agf + whatever else applies),
        // just like Ctrl+S in the Editor. Best-effort: if the internal path is
        // not found, the caller must tell the user to save by hand.
        public static bool TrySaveGame(IAGSEditor editor)
        {
            try
            {
                // AGSEditorController (what actually implements IAGSEditor) has
                // an internal field/property pointing at the real AGSEditor,
                // which is the one with the public SaveGameFiles() method.
                object controller = editor;
                Type controllerType = controller.GetType();

                object agsEditor = FindMemberOfType(controller, controllerType, "AGSEditor")
                    ?? FindMemberOfType(controller, controllerType, "AGS.Editor.AGSEditor");

                if (agsEditor == null) return false;

                MethodInfo saveMethod = agsEditor.GetType().GetMethod("SaveGameFiles", BindingFlags.Public | BindingFlags.Instance);
                if (saveMethod == null) return false;

                object result = saveMethod.Invoke(agsEditor, null);
                return !(result is bool) || (bool)result;
            }
            catch
            {
                return false;
            }
        }

        // GetSpriteBitmap/GetRoomBackgroundForPreview ARE public on
        // NativeProxy (unlike SaveDefaultRoom/SaveGameFiles) - the only reason
        // to use reflection here is that AGS.Editor.NativeProxy lives in
        // AGSEditor.exe, an assembly we do not reference at compile time (only
        // AGS.Types). They are used to export to PNG what the public AGS.Types
        // API does not expose anywhere else (confirmed against the real source
        // code, not assumed): neither Sprite nor RoomObject has an accessible
        // Bitmap.
        public static Bitmap GetSpriteBitmap(int spriteNumber)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("GetSpriteBitmap", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'GetSpriteBitmap(int)'.");

            return (Bitmap)method.Invoke(nativeProxy, new object[] { spriteNumber });
        }

        public static Bitmap GetRoomBackgroundForPreview(Room room, int backgroundNumber)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("GetRoomBackgroundForPreview", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'GetRoomBackgroundForPreview(Room, int)'.");

            return (Bitmap)method.Invoke(nativeProxy, new object[] { room, backgroundNumber });
        }

        // "Gets current Room's background in its native colour depth" (doc of
        // the real method) - unlike GetRoomBackgroundForPreview, which is
        // explicitly "for preview" and could apply some adjustment (not
        // confirmed which) that makes it diverge from what the Editor shows.
        public static Bitmap ExportRoomBackground(Room room, int backgroundNumber)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("ExportRoomBackground", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'ExportRoomBackground(Room, int)'.");

            return (Bitmap)method.Invoke(nativeProxy, new object[] { room, backgroundNumber });
        }

        // Unlike SaveDefaultRoom/SaveGameFiles, these ARE public on
        // NativeProxy - reflection is only needed because AGS.Editor.NativeProxy
        // itself lives in AGSEditor.exe (not referenced at compile time).
        // Verified against the real Editor source (RoomSettingsEditor.cs,
        // BaseAreasEditorFilter.cs): the Editor sets Room.Width/Height BEFORE
        // this call when the incoming bitmap is a different size, then resets
        // the edges afterwards (see Commands.ImportRoomBackground) - this
        // wrapper does not do that itself, callers must replicate that order.
        public static void ImportBackground(Room room, int backgroundNumber, Bitmap bmp, bool useExactPalette, bool sharePalette)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("ImportBackground", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy has no public method 'ImportBackground(Room, int, Bitmap, bool, bool)'.");

            method.Invoke(nativeProxy, new object[] { room, backgroundNumber, bmp, useExactPalette, sharePalette });
        }

        // x1,y1,x2,y2 are in ROOM-space coordinates (same scale as Room.Width/
        // Height), NOT mask-space - NativeProxy converts internally using
        // Room.MaskResolution. "color" is the area/hotspot/region ID being
        // painted (0 = erase). Verified against BaseAreasEditorFilter.cs,
        // which passes state.WindowXToRoom()/WindowYToRoom() straight through
        // with no extra conversion.
        public static void DrawFilledRectOntoMask(Room room, RoomAreaMaskType mask, int x1, int y1, int x2, int y2, int color)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("DrawFilledRectOntoMask", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy has no public method 'DrawFilledRectOntoMask(Room, RoomAreaMaskType, int, int, int, int, int)'.");

            method.Invoke(nativeProxy, new object[] { room, mask, x1, y1, x2, y2, color });
        }

        // Flood fill starting at (x, y) - same coordinate space as
        // DrawFilledRectOntoMask above.
        public static void DrawFillOntoMask(Room room, RoomAreaMaskType mask, int x, int y, int color)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("DrawFillOntoMask", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy has no public method 'DrawFillOntoMask(Room, RoomAreaMaskType, int, int, int)'.");

            method.Invoke(nativeProxy, new object[] { room, mask, x, y, color });
        }

        public static void DrawLineOntoMask(Room room, RoomAreaMaskType mask, int x1, int y1, int x2, int y2, int color)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("DrawLineOntoMask", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy has no public method 'DrawLineOntoMask(Room, RoomAreaMaskType, int, int, int, int, int)'.");

            method.Invoke(nativeProxy, new object[] { room, mask, x1, y1, x2, y2, color });
        }

        // Dumps a full area mask (hotspots/walk-behinds/walkable areas/regions)
        // to a Bitmap, same idea as ExportRoomBackground - lets a client verify
        // what got painted without the Editor UI.
        public static Bitmap ExportAreaMask(Room room, RoomAreaMaskType mask)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("ExportAreaMask", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy has no public method 'ExportAreaMask(Room, RoomAreaMaskType)'.");

            return (Bitmap)method.Invoke(nativeProxy, new object[] { room, mask });
        }

        // Looks, among the fields and properties (public or not) of the given
        // object, for the first one whose type is named as requested (without
        // namespace or with the full AGS.Editor.X namespace).
        private static object FindMemberOfType(object instance, Type type, string typeName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            foreach (PropertyInfo prop in type.GetProperties(flags))
            {
                if (prop.PropertyType.Name == typeName || prop.PropertyType.FullName == typeName)
                {
                    try { return prop.GetValue(instance, null); } catch { }
                }
            }
            foreach (FieldInfo field in type.GetFields(flags))
            {
                if (field.FieldType.Name == typeName || field.FieldType.FullName == typeName)
                {
                    try { return field.GetValue(instance); } catch { }
                }
            }
            return null;
        }

        // Tries to refresh the project tree for the Rooms component, so the
        // new room shows up without having to close and reopen the game.
        // Best-effort: if RoomsComponent cannot be cast to IEditorComponent
        // because of some version change, it does not break the rest of the
        // operation.
        public static void TryRefreshRoomsTree(IAGSEditor editor)
        {
            try
            {
                IEditorComponent component = editor.RoomController as IEditorComponent;
                if (component != null)
                {
                    editor.GUIController.RePopulateTreeView(component);
                }
            }
            catch
            {
                // best-effort
            }
        }
    }
}
