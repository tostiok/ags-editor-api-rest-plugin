using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace ClaudeBridge
{
    // Permisos de una clave. "fine" (permisos por recurso/accion) esta
    // reservado pero todavia no implementado: si aparece en un config.json
    // se trata como Read, que es la interpretacion segura.
    internal enum ApiKeyScope
    {
        Read,
        Write
    }

    internal class ApiKey
    {
        public string Id;
        public string Name;
        public string Token;
        public ApiKeyScope Scope;
        public string CreatedAt;

        public bool CanWrite { get { return Scope == ApiKeyScope.Write; } }

        public string ScopeName { get { return Scope == ApiKeyScope.Write ? "write" : "read"; } }
    }

    // Config del bridge (claves de acceso + si son obligatorias) persistida en
    // %APPDATA%\ClaudeBridge\config.json - fuera de la carpeta del proyecto
    // (Game.agf se versiona con el juego; un secreto no deberia viajar ahi).
    // Un solo archivo compartido por todas las instancias del Editor abiertas
    // en la misma Windows (a diferencia de InstanceRegistry, que es por puerto).
    //
    // Formato actual:
    //   { "keys": [ {id, name, token, scope, createdAt} ] }
    // El formato viejo de una sola clave ({ "token": "...", "requireToken": ... })
    // se migra solo al cargar - ver Load().
    //
    // El bridge esta CERRADO mientras no haya claves: sin ninguna clave creada
    // no responde nada (401). Antes habia un flag "requireToken" que por
    // default dejaba todo abierto, y era facil generar una clave y olvidarse de
    // activarlo, quedando expuesto sin aviso. Ya no existe ese flag: la unica
    // forma de abrir el bridge es crear una clave, y la unica de cerrarlo es
    // borrarlas todas. Se puede hacer porque las claves se crean desde el panel
    // del Editor (WinForms, en proceso), no via HTTP - no hay bootstrap
    // circular.
    internal class TokenStore
    {
        private readonly string _filePath;
        private readonly object _lock = new object();
        private readonly List<ApiKey> _keys = new List<ApiKey>();

        public TokenStore()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ClaudeBridge");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, "config.json");
            Load();
        }

        // Sin claves el bridge no acepta ningun request.
        public bool HasKeys
        {
            get { lock (_lock) { return _keys.Count > 0; } }
        }

        // Copia: el llamador (el panel del Editor) no deberia poder mutar la
        // lista interna sin pasar por CreateKey/DeleteKey.
        public List<ApiKey> Keys
        {
            get { lock (_lock) { return _keys.ToList(); } }
        }

        public ApiKey CreateKey(string name, ApiKeyScope scope)
        {
            byte[] bytes = new byte[24];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            ApiKey key = new ApiKey
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = string.IsNullOrEmpty(name) ? "Sin nombre" : name,
                Token = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('='),
                Scope = scope,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            lock (_lock)
            {
                _keys.Add(key);
                Save();
            }
            return key;
        }

        public bool DeleteKey(string id)
        {
            lock (_lock)
            {
                int removed = _keys.RemoveAll(k => k.Id == id);
                if (removed > 0) Save();
                return removed > 0;
            }
        }

        // Devuelve la clave que coincide (para poder mirar su scope), o null.
        // Comparacion en tiempo constante para no filtrar el token por
        // diferencias de timing (defensa barata, ya que igual solo se llega
        // aca via loopback/tunel SSH controlado por el propio usuario). Se
        // recorren TODAS las claves aunque una haya coincidido, por el mismo
        // motivo.
        public ApiKey Match(string candidate)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(candidate)) return null;

                ApiKey found = null;
                foreach (ApiKey key in _keys)
                {
                    if (ConstantTimeEquals(key.Token, candidate) && found == null)
                        found = key;
                }
                return found;
            }
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            if (a.Length != b.Length) return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static ApiKeyScope ParseScope(string value)
        {
            // Cualquier cosa que no sea explicitamente "write" cae en Read -
            // incluido "fine", que esta reservado pero sin implementar. Es la
            // interpretacion segura: ante la duda, menos permisos.
            return string.Equals(value, "write", StringComparison.OrdinalIgnoreCase)
                ? ApiKeyScope.Write
                : ApiKeyScope.Read;
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_filePath)) return;
                string json = File.ReadAllText(_filePath);
                var data = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);

                // "requireToken" de configs viejas se ignora a proposito: ahora
                // el bridge esta cerrado si no hay claves y abierto (con clave)
                // si las hay, sin flag intermedio que se pueda olvidar.

                object keysObj;
                if (data.TryGetValue("keys", out keysObj))
                {
                    var list = keysObj as System.Collections.IEnumerable;
                    if (list != null)
                    {
                        foreach (object item in list)
                        {
                            var entry = item as Dictionary<string, object>;
                            if (entry == null) continue;
                            string token = GetString(entry, "token");
                            if (string.IsNullOrEmpty(token)) continue;

                            _keys.Add(new ApiKey
                            {
                                Id = GetString(entry, "id") ?? Guid.NewGuid().ToString("N").Substring(0, 8),
                                Name = GetString(entry, "name") ?? "Sin nombre",
                                Token = token,
                                Scope = ParseScope(GetString(entry, "scope")),
                                CreatedAt = GetString(entry, "createdAt") ?? ""
                            });
                        }
                    }
                    return;
                }

                // Migracion del formato viejo (un unico "token" suelto): se
                // convierte en una clave con permiso de escritura, que es lo
                // que ese token permitia hacer. Si no se migrara, activar
                // "requerir token" dejaria al usuario sin ninguna clave valida.
                string legacyToken = GetString(data, "token");
                if (!string.IsNullOrEmpty(legacyToken))
                {
                    _keys.Add(new ApiKey
                    {
                        Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                        Name = "Clave migrada",
                        Token = legacyToken,
                        Scope = ApiKeyScope.Write,
                        CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                    });
                    Save();
                }
            }
            catch
            {
                // config corrupta o ilegible - arrancar sin claves configuradas
            }
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object value;
            return dict.TryGetValue(key, out value) ? value as string : null;
        }

        private void Save()
        {
            var data = new Dictionary<string, object>
            {
                { "keys", _keys.Select(k => new Dictionary<string, object>
                    {
                        { "id", k.Id },
                        { "name", k.Name },
                        { "token", k.Token },
                        { "scope", k.ScopeName },
                        { "createdAt", k.CreatedAt }
                    }).ToList() }
            };
            try { File.WriteAllText(_filePath, new JavaScriptSerializer().Serialize(data)); }
            catch { }
        }
    }
}
