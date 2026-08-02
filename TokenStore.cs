using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace ClaudeBridge
{
    // Config del bridge (token de acceso + si es obligatorio) persistida en
    // %APPDATA%\ClaudeBridge\config.json - fuera de la carpeta del proyecto
    // (Game.agf se versiona con el juego; un secreto no deberia viajar ahi).
    // Un solo archivo compartido por todas las instancias del Editor abiertas
    // en la misma Windows (a diferencia de InstanceRegistry, que es por puerto).
    internal class TokenStore
    {
        private readonly string _filePath;
        private readonly object _lock = new object();
        private string _token;
        private bool _requireToken;

        public TokenStore()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ClaudeBridge");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, "config.json");
            Load();
        }

        public string Token
        {
            get { lock (_lock) { return _token; } }
        }

        public bool RequireToken
        {
            get { lock (_lock) { return _requireToken; } }
            set
            {
                lock (_lock)
                {
                    _requireToken = value;
                    Save();
                }
            }
        }

        public string GenerateNewToken()
        {
            byte[] bytes = new byte[24];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            string token = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

            lock (_lock)
            {
                _token = token;
                Save();
                return _token;
            }
        }

        // Comparacion en tiempo constante para no filtrar el token por
        // diferencias de timing (defensa barata, ya que igual solo se llega
        // aca via loopback/tunel SSH controlado por el propio usuario).
        public bool Matches(string candidate)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(_token) || string.IsNullOrEmpty(candidate))
                    return false;

                if (candidate.Length != _token.Length)
                    return false;

                int diff = 0;
                for (int i = 0; i < _token.Length; i++)
                    diff |= _token[i] ^ candidate[i];
                return diff == 0;
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_filePath)) return;
                string json = File.ReadAllText(_filePath);
                var data = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);

                object tokenObj;
                if (data.TryGetValue("token", out tokenObj))
                    _token = tokenObj as string;

                object requireObj;
                if (data.TryGetValue("requireToken", out requireObj) && requireObj is bool)
                    _requireToken = (bool)requireObj;
            }
            catch
            {
                // config corrupta o ilegible - arrancar sin token configurado
            }
        }

        private void Save()
        {
            var data = new Dictionary<string, object>
            {
                { "token", _token },
                { "requireToken", _requireToken }
            };
            try { File.WriteAllText(_filePath, new JavaScriptSerializer().Serialize(data)); }
            catch { }
        }
    }
}
