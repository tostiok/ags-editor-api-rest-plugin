using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Xml;
using AGS.Types;

namespace ClaudeBridge
{
    // Nodo propio en el arbol del proyecto (via IAGSEditor.AddComponent +
    // IProjectTree.AddTreeRoot) que abre el panel de configuracion del bridge
    // (puerto activo, token de acceso). No confundir con el nodo nativo
    // "Plugins" del arbol: ese es para plugins de motor/runtime
    // (AGS.Types.Plugin), un mecanismo completamente distinto - ver README.
    internal class ClaudeBridgeComponent : IEditorComponent
    {
        private const string TreeNodeId = "ClaudeBridge";
        private const string IconKey = "ClaudeBridgeIcon";
        // Etiqueta visible. Los IDs de arriba quedan como estan a proposito:
        // AGS persiste el layout de paneles por ComponentID/TreeNodeId, no por
        // el texto, asi que renombrarlos moveria el panel de lugar sin motivo.
        private const string DisplayName = "REST API";

        private readonly IAGSEditor _editor;
        private readonly TokenStore _tokenStore;
        private readonly Func<int> _getPort;
        private ContentDocument _document;

        public ClaudeBridgeComponent(IAGSEditor editor, TokenStore tokenStore, Func<int> getPort)
        {
            _editor = editor;
            _tokenStore = tokenStore;
            _getPort = getPort;

            editor.AddComponent(this);
            editor.GUIController.RegisterIcon(IconKey, CreateIcon());
            editor.GUIController.ProjectTree.AddTreeRoot(this, TreeNodeId, DisplayName, IconKey);
        }

        public string ComponentID
        {
            get { return "ClaudeBridge"; }
        }

        public void CommandClick(string controlID)
        {
            if (_document == null)
            {
                ClaudeBridgeSettingsPanel panel = new ClaudeBridgeSettingsPanel(_tokenStore, _getPort);
                _document = new ContentDocument(panel, DisplayName, this, IconKey);
            }
            _document.TreeNodeID = controlID;
            _editor.GUIController.AddOrShowPane(_document);
        }

        public IList<MenuCommand> GetContextMenu(string controlID)
        {
            return null;
        }

        public void PropertyChanged(string propertyName, object oldValue)
        {
        }

        public void BeforeSaveGame()
        {
        }

        public void RefreshDataFromGame()
        {
        }

        public void GameSettingsChanged()
        {
        }

        public void ToXml(XmlTextWriter writer)
        {
        }

        public void FromXml(XmlNode node)
        {
        }

        public void EditorShutdown()
        {
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        // Icono generado en codigo (un circulo con "C") para no depender de un
        // recurso .ico embebido - Icon.FromHandle no toma posesion del HICON
        // nativo, asi que se clona a un Icon manejado y se destruye el original.
        private static Icon CreateIcon()
        {
            using (Bitmap bitmap = new Bitmap(16, 16))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    using (Brush brush = new SolidBrush(Color.FromArgb(91, 157, 255)))
                        g.FillEllipse(brush, 1, 1, 14, 14);
                    using (System.Drawing.Font font = new System.Drawing.Font("Segoe UI", 8f, FontStyle.Bold))
                    using (Brush textBrush = new SolidBrush(Color.White))
                        g.DrawString("C", font, textBrush, 2.5f, 1.5f);
                }

                IntPtr hIcon = bitmap.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                        return (Icon)temp.Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
