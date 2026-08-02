using AGS.Types;

namespace AgsRestApi
{
    // Entry point loaded by PluginsComponent (Editor/AGS.Editor/Components/
    // PluginsComponent.cs in adventuregamestudio/ags): among the *.dll files in
    // the Editor folder, it looks for a single class implementing
    // IAGSEditorPlugin with an (IAGSEditor) constructor, and instantiates it.
    // The assembly name has to start with "ags.plugin." (see
    // AgsRestApi.csproj).
    [RequiredAGSVersion("3.0.2.40")]
    public class RestApiPlugin : IAGSEditorPlugin
    {
        // Base loopback port for the HTTP bridge (see RestApiServer). If
        // another Editor instance is open and already holds it, the following
        // ports are tried up to MaxPortAttempts instead of failing - that way
        // several Editors can be open at once, each with its own bridge (see
        // InstanceRegistry for how to find out which port each one got).
        private const int BasePort = 48765;
        private const int MaxPortAttempts = 15;

        private RestApiServer _server;
        private InstanceRegistry _registry;
        private RestApiComponent _component;

        public RestApiPlugin(IAGSEditor editor)
        {
            CommandHandler handler = new CommandHandler(editor);
            TokenStore tokenStore = new TokenStore();
            _server = new RestApiServer(handler, BasePort, MaxPortAttempts, tokenStore);
            _registry = new InstanceRegistry(_server.Port, () => editor.CurrentGame != null ? editor.CurrentGame.DirectoryPath : null);
            _component = new RestApiComponent(editor, tokenStore, () => _server.Port);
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
