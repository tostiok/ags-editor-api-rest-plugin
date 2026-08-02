using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using AGS.Types;

namespace ClaudeBridge
{
    // Puente por reflection hacia las clases internas del namespace AGS.Editor
    // (viven adentro de AGSEditor.exe, no son parte de AGS.Types que es lo unico
    // que referenciamos en tiempo de compilacion). No hay API publica para crear
    // una room nueva (no existe un IGame.CreateNewRoom() como si existe
    // CreateNewView()), asi que esto reproduce a mano lo que hace
    // RoomsComponent.CreateNewRoom() en el Editor real, llamando al mismo
    // NativeProxy que usa el Editor para no reinventar el formato binario del
    // .crm. Fragil por naturaleza: si una versión futura de AGS renombra estos
    // miembros, esto deja de funcionar (fallo explicito, no silencioso).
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

        // Escribe el .crm en blanco para una room nueva, exactamente como lo hace
        // RoomsComponent.CreateNewRoom() para el caso "sin template" (Factory.
        // NativeProxy.SaveDefaultRoom(room)). El objeto Room debe venir ya
        // poblado (ver Commands.CreateRoom).
        public static void SaveDefaultRoom(Room room)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("SaveDefaultRoom", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'SaveDefaultRoom(Room)'.");

            method.Invoke(nativeProxy, new object[] { room });
        }

        // Intenta forzar el guardado del juego (Game.agf + lo que corresponda),
        // igual que Ctrl+S en el Editor. Best-effort: si no se encuentra el
        // camino interno, el llamador debe avisarle al usuario que guarde a mano.
        public static bool TrySaveGame(IAGSEditor editor)
        {
            try
            {
                // AGSEditorController (lo que en verdad implementa IAGSEditor) tiene
                // un campo/propiedad interna que apunta al AGSEditor real, que es
                // quien tiene el metodo publico SaveGameFiles().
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

        // GetSpriteBitmap/GetRoomBackgroundForPreview SI son publicos en
        // NativeProxy (a diferencia de SaveDefaultRoom/SaveGameFiles) - la unica
        // razon para usar reflection ac es que AGS.Editor.NativeProxy vive en
        // AGSEditor.exe, ensamblado que no referenciamos en tiempo de
        // compilacion (solo AGS.Types). Sirven para exportar a PNG lo que la
        // API publica de AGS.Types no expone en ningun otro lado (confirmado
        // contra el codigo fuente real, ver ags-editor-claude-bridge en
        // memoria): ni Sprite ni RoomObject tienen un Bitmap accesible.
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

        // "Gets current Room's background in its native colour depth" (doc del
        // metodo real) - a diferencia de GetRoomBackgroundForPreview, que es
        // explicitamente "para preview" y podria aplicar algun ajuste (no
        // confirmado cual) que lo haga divergir de lo que se ve en el Editor.
        public static Bitmap ExportRoomBackground(Room room, int backgroundNumber)
        {
            object nativeProxy = GetNativeProxyInstance();
            MethodInfo method = nativeProxy.GetType().GetMethod("ExportRoomBackground", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
                throw new InvalidOperationException("NativeProxy no tiene un metodo publico 'ExportRoomBackground(Room, int)'.");

            return (Bitmap)method.Invoke(nativeProxy, new object[] { room, backgroundNumber });
        }

        // Busca, entre campos y propiedades (publicos o no) del objeto dado, el
        // primero cuyo tipo se llame como se pide (sin namespace o con el
        // namespace completo AGS.Editor.X).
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

        // Intenta refrescar el arbol del proyecto para el componente de Rooms,
        // asi la room nueva aparece sin tener que cerrar y reabrir el juego.
        // Best-effort: si RoomsComponent no se puede castear a IEditorComponent
        // por algun cambio de version, no rompe el resto de la operacion.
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
