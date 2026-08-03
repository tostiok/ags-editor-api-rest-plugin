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
        private CheckBox _requireKeyBox;
        private Label _stateLabel;
        private bool _updatingRequireKey;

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

            _requireKeyBox = new CheckBox
            {
                Text = "Require an access key to connect",
                AutoSize = true,
                Location = new Point(16, 74)
            };
            _requireKeyBox.CheckedChanged += (s, e) => RequireKeyChanged();

            Label keysLabel = new Label
            {
                Text = "Access keys",
                AutoSize = true,
                Location = new Point(16, 112)
            };

            _keysList = new ListView
            {
                Location = new Point(16, 132),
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
                Location = new Point(16, 302),
                AutoSize = true
            };
            copyButton.Click += (s, e) => CopySelectedKey();

            Button deleteButton = new Button
            {
                Text = "Delete",
                Location = new Point(126, 302),
                AutoSize = true
            };
            deleteButton.Click += (s, e) => DeleteSelectedKey();

            Label newKeyLabel = new Label
            {
                Text = "New key",
                AutoSize = true,
                Location = new Point(16, 346)
            };

            _newKeyNameBox = new TextBox
            {
                Location = new Point(16, 366),
                Width = 200
            };

            _newKeyScopeBox = new ComboBox
            {
                Location = new Point(226, 366),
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
                Location = new Point(356, 364),
                AutoSize = true
            };
            createButton.Click += (s, e) => CreateKey();

            _stateLabel = new Label
            {
                AutoSize = true,
                Location = new Point(16, 410)
            };

            Label hint = new Label
            {
                Text =
                    "With the key required (the default), the API is CLOSED while there are\n" +
                    "no keys: it answers nothing. Creating a key opens it; deleting them all\n" +
                    "closes it again.\n" +
                    "\n" +
                    "Unticking the requirement opens the API to anyone who reaches the port,\n" +
                    "with write permission and no key at all.\n" +
                    "\n" +
                    "read  = read-only (GET requests; list_*/get_*/export_*/ping on the\n" +
                    "        legacy protocol).\n" +
                    "write = read and modify the project.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Location = new Point(16, 442)
            };

            Controls.Add(title);
            Controls.Add(_portLabel);
            Controls.Add(_requireKeyBox);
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

        // Turning the requirement off leaves the bridge wide open, so it asks
        // first. Refusing puts the tick back, which fires CheckedChanged again -
        // hence the guard, also used by RefreshFromStore when it loads the
        // stored value into the checkbox.
        private void RequireKeyChanged()
        {
            if (_updatingRequireKey) return;

            if (!_requireKeyBox.Checked)
            {
                DialogResult result = MessageBox.Show(
                    "Without a required key, ANY program that can reach port " + _getPort() +
                    " will be able to read and modify the project, with no key.\n\n" +
                    "Leave the API open?",
                    "REST API", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (result != DialogResult.Yes)
                {
                    _updatingRequireKey = true;
                    _requireKeyBox.Checked = true;
                    _updatingRequireKey = false;
                    return;
                }
            }

            _tokenStore.RequireKey = _requireKeyBox.Checked;
            RefreshFromStore();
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

            _updatingRequireKey = true;
            _requireKeyBox.Checked = _tokenStore.RequireKey;
            _updatingRequireKey = false;

            if (!_tokenStore.RequireKey)
            {
                _stateLabel.Text = "Status: OPEN WITHOUT A KEY - anyone reaching the port can write.";
                _stateLabel.ForeColor = Color.Firebrick;
            }
            else
            {
                _stateLabel.Text = _tokenStore.HasKeys
                    ? "Status: OPEN - answers any request with a valid key."
                    : "Status: CLOSED - no keys, every request is rejected.";
                _stateLabel.ForeColor = _tokenStore.HasKeys ? Color.DarkGreen : Color.DimGray;
            }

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
