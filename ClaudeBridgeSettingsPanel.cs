using System;
using System.Drawing;
using System.Windows.Forms;
using AGS.Types;

namespace ClaudeBridge
{
    // Panel mostrado al hacer click en el nodo "ClaudeBridge" del arbol del
    // proyecto (ver ClaudeBridgeComponent.CommandClick). Solo lee/escribe
    // TokenStore - el propio bridge (BridgeServer) es quien hace cumplir el
    // requisito de clave y sus permisos en cada request.
    internal class ClaudeBridgeSettingsPanel : EditorContentPanel
    {
        private readonly TokenStore _tokenStore;
        private readonly Func<int> _getPort;
        private Label _portLabel;
        private ListView _keysList;
        private TextBox _newKeyNameBox;
        private ComboBox _newKeyScopeBox;
        private CheckBox _requireTokenBox;

        public ClaudeBridgeSettingsPanel(TokenStore tokenStore, Func<int> getPort)
        {
            _tokenStore = tokenStore;
            _getPort = getPort;
            BuildUi();
            RefreshFromStore();
        }

        private void BuildUi()
        {
            Padding = new Padding(16);
            AutoScroll = true;

            Label title = new Label
            {
                Text = "ClaudeBridge",
                Font = new System.Drawing.Font(Font.FontFamily, 14f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(16, 16)
            };

            _portLabel = new Label
            {
                AutoSize = true,
                Location = new Point(16, 50)
            };

            Label keysLabel = new Label
            {
                Text = "Claves de acceso",
                AutoSize = true,
                Location = new Point(16, 86)
            };

            _keysList = new ListView
            {
                Location = new Point(16, 106),
                Size = new Size(560, 160),
                // Calificado: AGS.Types tambien define View (las views de
                // animacion del juego), igual que pasa con Font.
                View = System.Windows.Forms.View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false
            };
            _keysList.Columns.Add("Nombre", 150);
            _keysList.Columns.Add("Permiso", 70);
            _keysList.Columns.Add("Clave", 240);
            _keysList.Columns.Add("Creada", 90);

            Button copyButton = new Button
            {
                Text = "Copiar clave",
                Location = new Point(16, 276),
                AutoSize = true
            };
            copyButton.Click += (s, e) => CopySelectedKey();

            Button deleteButton = new Button
            {
                Text = "Eliminar",
                Location = new Point(126, 276),
                AutoSize = true
            };
            deleteButton.Click += (s, e) => DeleteSelectedKey();

            Label newKeyLabel = new Label
            {
                Text = "Nueva clave",
                AutoSize = true,
                Location = new Point(16, 320)
            };

            _newKeyNameBox = new TextBox
            {
                Location = new Point(16, 340),
                Width = 200
            };

            _newKeyScopeBox = new ComboBox
            {
                Location = new Point(226, 340),
                Width = 120,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            // "fine" queda para mas adelante: hoy TokenStore lo interpreta como
            // read, asi que no se ofrece para no prometer algo que no hace.
            _newKeyScopeBox.Items.Add("read");
            _newKeyScopeBox.Items.Add("write");
            _newKeyScopeBox.SelectedIndex = 0;

            Button createButton = new Button
            {
                Text = "Generar",
                Location = new Point(356, 338),
                AutoSize = true
            };
            createButton.Click += (s, e) => CreateKey();

            _requireTokenBox = new CheckBox
            {
                Text = "Requerir clave para conectarse",
                Location = new Point(16, 384),
                AutoSize = true
            };
            _requireTokenBox.CheckedChanged += (s, e) => { _tokenStore.RequireToken = _requireTokenBox.Checked; };

            Label hint = new Label
            {
                Text =
                    "Sin claves configuradas (o con el chequeo desactivado), cualquier proceso en\n" +
                    "esta Windows puede hablarle al bridge por loopback. Genera una clave y activa\n" +
                    "\"Requerir clave\" antes de tunelear el puerto para otro usuario.\n" +
                    "\n" +
                    "read  = solo lectura (GET en la API REST; list_*/get_*/ping en el protocolo viejo).\n" +
                    "write = lectura y modificacion del proyecto.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Location = new Point(16, 416)
            };

            Controls.Add(title);
            Controls.Add(_portLabel);
            Controls.Add(keysLabel);
            Controls.Add(_keysList);
            Controls.Add(copyButton);
            Controls.Add(deleteButton);
            Controls.Add(newKeyLabel);
            Controls.Add(_newKeyNameBox);
            Controls.Add(_newKeyScopeBox);
            Controls.Add(createButton);
            Controls.Add(_requireTokenBox);
            Controls.Add(hint);
        }

        private void CreateKey()
        {
            string name = _newKeyNameBox.Text.Trim();
            ApiKeyScope scope = TokenStore.ParseScope(_newKeyScopeBox.SelectedItem as string);
            ApiKey key = _tokenStore.CreateKey(name, scope);
            _newKeyNameBox.Text = "";
            RefreshFromStore();

            // La clave se muestra completa en la grilla (no se hashea), asi que
            // no hace falta el clasico "copiala ahora o la perdes" - pero
            // ofrecer copiarla al crearla ahorra el paso manual.
            DialogResult result = MessageBox.Show(
                "Clave '" + key.Name + "' (" + key.ScopeName + ") creada:\n\n" + key.Token +
                "\n\nCopiar al portapapeles?",
                "ClaudeBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (result == DialogResult.Yes) SetClipboard(key.Token);
        }

        private void DeleteSelectedKey()
        {
            ApiKey key = SelectedKey();
            if (key == null)
            {
                MessageBox.Show("Elegi una clave de la lista.", "ClaudeBridge");
                return;
            }

            DialogResult result = MessageBox.Show(
                "Eliminar la clave '" + key.Name + "'? Cualquier cliente que la use se queda afuera.",
                "ClaudeBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result != DialogResult.Yes) return;

            _tokenStore.DeleteKey(key.Id);
            RefreshFromStore();
        }

        private void CopySelectedKey()
        {
            ApiKey key = SelectedKey();
            if (key == null)
            {
                MessageBox.Show("Elegi una clave de la lista.", "ClaudeBridge");
                return;
            }
            SetClipboard(key.Token);
        }

        private static void SetClipboard(string text)
        {
            try { Clipboard.SetText(text); }
            catch (Exception ex)
            {
                MessageBox.Show("No se pudo copiar al portapapeles: " + ex.Message, "ClaudeBridge");
            }
        }

        private ApiKey SelectedKey()
        {
            if (_keysList.SelectedItems.Count == 0) return null;
            return _keysList.SelectedItems[0].Tag as ApiKey;
        }

        private void RefreshFromStore()
        {
            _portLabel.Text = "Puerto activo: " + _getPort();
            _requireTokenBox.Checked = _tokenStore.RequireToken;

            _keysList.Items.Clear();
            foreach (ApiKey key in _tokenStore.Keys)
            {
                ListViewItem item = new ListViewItem(key.Name);
                item.SubItems.Add(key.ScopeName);
                item.SubItems.Add(key.Token);
                item.SubItems.Add(key.CreatedAt);
                item.Tag = key;
                _keysList.Items.Add(item);
            }
        }
    }
}
