using AGS.Types;

namespace ClaudeBridge
{
    // Punto de entrada que carga PluginsComponent (Editor/AGS.Editor/Components/
    // PluginsComponent.cs en adventuregamestudio/ags): busca, entre los *.dll de
    // la carpeta del Editor, una unica clase que implemente IAGSEditorPlugin con
    // un constructor (IAGSEditor), y la instancia. El nombre del ensamblado tiene
    // que empezar con "ags.plugin." (ver ClaudeBridge.csproj).
    [RequiredAGSVersion("3.0.2.40")]
    public class ClaudeBridgePlugin : IAGSEditorPlugin
    {
        // Puerto fijo en loopback para el bridge HTTP (ver BridgeServer).
        private const int Port = 48765;

        private BridgeServer _server;

        public ClaudeBridgePlugin(IAGSEditor editor)
        {
            CommandHandler handler = new CommandHandler(editor);
            _server = new BridgeServer(handler, Port);
        }

        public void Dispose()
        {
            if (_server != null)
            {
                _server.Dispose();
                _server = null;
            }
        }
    }
}
