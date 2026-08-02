using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Xml;
using AGS.Types;

namespace AgsRestApi
{
    // Our own node in the project tree (via IAGSEditor.AddComponent +
    // IProjectTree.AddTreeRoot) that opens the bridge settings panel (active
    // port, access token). Not to be confused with the tree's native
    // "Plugins" node: that one is for engine/runtime plugins
    // (AGS.Types.Plugin), a completely different mechanism - see README.
    internal class RestApiComponent : IEditorComponent
    {
        private const string TreeNodeId = "AgsRestApi";
        private const string IconKey = "RestApiIcon";
        // Visible label. The IDs above are left as they are on purpose: AGS
        // persists the pane layout by ComponentID/TreeNodeId, not by the
        // text, so renaming them would move the panel around for no reason.
        private const string DisplayName = "REST API";

        private readonly IAGSEditor _editor;
        private readonly TokenStore _tokenStore;
        private readonly Func<int> _getPort;
        private ContentDocument _document;

        public RestApiComponent(IAGSEditor editor, TokenStore tokenStore, Func<int> getPort)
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
            get { return "AgsRestApi"; }
        }

        public void CommandClick(string controlID)
        {
            if (_document == null)
            {
                RestApiSettingsPanel panel = new RestApiSettingsPanel(_tokenStore, _getPort);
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

        // Icon generated in code (a circle with a "C") so we do not depend on
        // an embedded .ico resource - Icon.FromHandle does not take ownership
        // of the native HICON, so it is cloned into a managed Icon and the
        // original is destroyed.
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
