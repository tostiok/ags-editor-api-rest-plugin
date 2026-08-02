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
        // Puerto base en loopback para el bridge HTTP (ver BridgeServer). Si
        // hay otra instancia del Editor abierta y ya lo tiene tomado, se
        // prueban los siguientes puertos hasta MaxPortAttempts en vez de
        // fallar - asi se puede tener varios Editores abiertos a la vez, cada
        // uno con su propio bridge (ver InstanceRegistry para como saber que
        // puerto le toco a cada uno).
        private const int BasePort = 48765;
        private const int MaxPortAttempts = 15;

        private BridgeServer _server;
        private InstanceRegistry _registry;
        private ClaudeBridgeComponent _component;

        public ClaudeBridgePlugin(IAGSEditor editor)
        {
            CommandHandler handler = new CommandHandler(editor);
            TokenStore tokenStore = new TokenStore();
            _server = new BridgeServer(handler, BasePort, MaxPortAttempts, tokenStore);
            _registry = new InstanceRegistry(_server.Port, () => editor.CurrentGame != null ? editor.CurrentGame.DirectoryPath : null);
            _component = new ClaudeBridgeComponent(editor, tokenStore, () => _server.Port);
        }

        public void Dispose()
        {
            if (_registry != null)
            {
                _registry.Dispose();
                _registry = null;
            }
            if (_server != null)
            {
                _server.Dispose();
                _server = null;
            }
        }
    }
}
