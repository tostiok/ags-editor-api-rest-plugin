using System;
using System.Drawing;
using System.Windows.Forms;
using AGS.Types;

namespace ClaudeBridge
{
    // Panel mostrado al hacer click en el nodo "ClaudeBridge" del arbol del
    // proyecto (ver ClaudeBridgeComponent.CommandClick). Solo lee/escribe
    // TokenStore - el propio bridge (BridgeServer) es quien hace cumplir el
    // requisito de token en cada request.
    internal class ClaudeBridgeSettingsPanel : EditorContentPanel
    {
        private readonly TokenStore _tokenStore;
        private readonly Func<int> _getPort;
        private Label _portLabel;
        private TextBox _tokenBox;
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

            Label tokenLabel = new Label
            {
                Text = "Token de acceso",
                AutoSize = true,
                Location = new Point(16, 86)
            };

            _tokenBox = new TextBox
            {
                ReadOnly = true,
                Location = new Point(16, 106),
                Width = 360
            };

            Button generateButton = new Button
            {
                Text = "Generar nuevo token",
                Location = new Point(16, 136),
                AutoSize = true
            };
            generateButton.Click += (s, e) => GenerateNewToken();

            _requireTokenBox = new CheckBox
            {
                Text = "Requerir token para conectarse",
                Location = new Point(16, 176),
                AutoSize = true
            };
            _requireTokenBox.CheckedChanged += (s, e) => { _tokenStore.RequireToken = _requireTokenBox.Checked; };

            Label hint = new Label
            {
                Text =
                    "Sin token configurado, cualquier proceso en esta Windows puede\n" +
                    "hablarle al bridge por loopback. Genera un token y activa\n" +
                    "\"Requerir token\" antes de tunelear el puerto para otro usuario.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Location = new Point(16, 208)
            };

            Controls.Add(title);
            Controls.Add(_portLabel);
            Controls.Add(tokenLabel);
            Controls.Add(_tokenBox);
            Controls.Add(generateButton);
            Controls.Add(_requireTokenBox);
            Controls.Add(hint);
        }

        private void GenerateNewToken()
        {
            if (!string.IsNullOrEmpty(_tokenStore.Token))
            {
                DialogResult result = MessageBox.Show(
                    "Esto invalida el token actual - cualquier cliente conectado va a tener que actualizarlo. Continuar?",
                    "ClaudeBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (result != DialogResult.Yes) return;
            }

            _tokenStore.GenerateNewToken();
            RefreshFromStore();
        }

        private void RefreshFromStore()
        {
            _portLabel.Text = "Puerto activo: " + _getPort();
            _tokenBox.Text = string.IsNullOrEmpty(_tokenStore.Token) ? "(sin generar)" : _tokenStore.Token;
            _requireTokenBox.Checked = _tokenStore.RequireToken;
        }
    }
}
