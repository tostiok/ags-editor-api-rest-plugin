using System;
using System.Drawing;
using System.Windows.Forms;
using AGS.Types;

namespace AgsRestApi
{
    // Panel shown when clicking the "AgsRestApi" node in the project tree
    // (see RestApiComponent.CommandClick). It only reads/writes TokenStore -
    // the bridge itself (RestApiServer) is what enforces the key requirement
    // and its permissions on every request.
    internal class RestApiSettingsPanel : EditorContentPanel
    {
        private readonly TokenStore _tokenStore;
        private readonly Func<int> _getPort;
        private Label _portLabel;
        private ListView _keysList;
        private TextBox _newKeyNameBox;
        private ComboBox _newKeyScopeBox;
        private Label _stateLabel;

        public RestApiSettingsPanel(TokenStore tokenStore, Func<int> getPort)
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
                Text = "REST API",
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
                Text = "Access keys",
                AutoSize = true,
                Location = new Point(16, 86)
            };

            _keysList = new ListView
            {
                Location = new Point(16, 106),
                Size = new Size(560, 160),
                // Fully qualified: AGS.Types also defines View (the game's
                // animation views), same as it happens with Font.
                View = System.Windows.Forms.View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false
            };
            _keysList.Columns.Add("Name", 150);
            _keysList.Columns.Add("Permission", 70);
            _keysList.Columns.Add("Key", 240);
            _keysList.Columns.Add("Created", 90);

            Button copyButton = new Button
            {
                Text = "Copy key",
                Location = new Point(16, 276),
                AutoSize = true
            };
            copyButton.Click += (s, e) => CopySelectedKey();

            Button deleteButton = new Button
            {
                Text = "Delete",
                Location = new Point(126, 276),
                AutoSize = true
            };
            deleteButton.Click += (s, e) => DeleteSelectedKey();

            Label newKeyLabel = new Label
            {
                Text = "New key",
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
            // "fine" is left for later: today TokenStore interprets it as
            // read, so it is not offered here to avoid promising something
            // that does not work.
            _newKeyScopeBox.Items.Add("read");
            _newKeyScopeBox.Items.Add("write");
            _newKeyScopeBox.SelectedIndex = 0;

            Button createButton = new Button
            {
                Text = "Generate",
                Location = new Point(356, 338),
                AutoSize = true
            };
            createButton.Click += (s, e) => CreateKey();

            _stateLabel = new Label
            {
                AutoSize = true,
                Location = new Point(16, 384)
            };

            Label hint = new Label
            {
                Text =
                    "The API is CLOSED while there are no keys: it answers nothing.\n" +
                    "Creating a key opens it; deleting them all closes it again.\n" +
                    "\n" +
                    "read  = read-only (GET requests; list_*/get_*/ping on the legacy protocol).\n" +
                    "write = read and modify the project.",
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
            Controls.Add(_stateLabel);
            Controls.Add(hint);
        }

        private void CreateKey()
        {
            string name = _newKeyNameBox.Text.Trim();
            ApiKeyScope scope = TokenStore.ParseScope(_newKeyScopeBox.SelectedItem as string);
            ApiKey key = _tokenStore.CreateKey(name, scope);
            _newKeyNameBox.Text = "";
            RefreshFromStore();

            // The key is shown in full in the grid (it is not hashed), so the
            // classic "copy it now or you lose it" is not needed - but
            // offering to copy it on creation saves the manual step.
            DialogResult result = MessageBox.Show(
                "Key '" + key.Name + "' (" + key.ScopeName + ") created:\n\n" + key.Token +
                "\n\nCopy to clipboard?",
                "REST API", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (result == DialogResult.Yes) SetClipboard(key.Token);
        }

        private void DeleteSelectedKey()
        {
            ApiKey key = SelectedKey();
            if (key == null)
            {
                MessageBox.Show("Select a key from the list.", "REST API");
                return;
            }

            DialogResult result = MessageBox.Show(
                "Delete key '" + key.Name + "'? Any client using it will be locked out.",
                "REST API", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result != DialogResult.Yes) return;

            _tokenStore.DeleteKey(key.Id);
            RefreshFromStore();
        }

        private void CopySelectedKey()
        {
            ApiKey key = SelectedKey();
            if (key == null)
            {
                MessageBox.Show("Select a key from the list.", "REST API");
                return;
            }
            SetClipboard(key.Token);
        }

        private static void SetClipboard(string text)
        {
            try { Clipboard.SetText(text); }
            catch (Exception ex)
            {
                MessageBox.Show("Could not copy to clipboard: " + ex.Message, "REST API");
            }
        }

        private ApiKey SelectedKey()
        {
            if (_keysList.SelectedItems.Count == 0) return null;
            return _keysList.SelectedItems[0].Tag as ApiKey;
        }

        private void RefreshFromStore()
        {
            _portLabel.Text = "Active port: " + _getPort();
            _stateLabel.Text = _tokenStore.HasKeys
                ? "Status: OPEN - answers any request with a valid key."
                : "Status: CLOSED - no keys, every request is rejected.";
            _stateLabel.ForeColor = _tokenStore.HasKeys ? Color.DarkGreen : Color.DimGray;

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
