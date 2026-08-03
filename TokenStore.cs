using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace AgsRestApi
{
    // Permissions of a key. "fine" (per resource/action permissions) is
    // reserved but not implemented yet: if it shows up in a config.json it
    // is treated as Read, which is the safe interpretation.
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

    // Bridge config (access keys + whether they are mandatory) persisted in
    // %APPDATA%\AgsRestApi\config.json - outside the project folder
    // (Game.agf is versioned along with the game; a secret should not travel
    // in there). A single file shared by every Editor instance open on the
    // same Windows machine (unlike InstanceRegistry, which is per port).
    //
    // Current format:
    //   { "requireKey": true, "keys": [ {id, name, token, scope, createdAt} ] }
    // The old single-key format ({ "token": "...", "requireToken": ... }) is
    // migrated automatically on load - see Load().
    //
    // With requireKey on (the DEFAULT, and what an absent flag means) the
    // bridge is CLOSED while there are no keys: with no key created it answers
    // nothing (401), and the only way to open it is to create a key from the
    // Editor panel (WinForms, in-process, not over HTTP - no circular
    // bootstrap). Turning requireKey off opens the bridge to anyone who can
    // reach the port, with write permission; it is a deliberate opt-out for a
    // machine where the loopback port is trusted on its own.
    //
    // The flag is stored under a NEW name ("requireKey", not the old
    // "requireToken"): configs from the version that had requireToken defaulted
    // it to false, and reading that key would silently reopen a bridge whose
    // owner never asked for it.
    internal class TokenStore
    {
        private readonly string _filePath;
        private readonly object _lock = new object();
        private readonly List<ApiKey> _keys = new List<ApiKey>();
        private bool _requireKey = true;

        public TokenStore()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AgsRestApi");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, "config.json");
            Load();
        }

        // With no keys the bridge accepts no request at all.
        public bool HasKeys
        {
            get { lock (_lock) { return _keys.Count > 0; } }
        }

        // On (default): every request needs a valid key. Off: the bridge
        // answers anyone with full permissions, keys and all, and the keys that
        // may already exist are simply not checked.
        public bool RequireKey
        {
            get { lock (_lock) { return _requireKey; } }
            set
            {
                lock (_lock)
                {
                    if (_requireKey == value) return;
                    _requireKey = value;
                    Save();
                }
            }
        }

        // A copy: the caller (the Editor panel) should not be able to mutate
        // the internal list without going through CreateKey/DeleteKey.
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

        // Returns the matching key (so its scope can be inspected), or null.
        // Constant-time comparison so the token is not leaked through timing
        // differences (a cheap defence, since this is only reachable over
        // loopback / an SSH tunnel controlled by the user themselves). ALL
        // keys are walked even after one has matched, for the same reason.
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
            // Anything that is not explicitly "write" falls back to Read -
            // including "fine", which is reserved but not implemented. That
            // is the safe interpretation: when in doubt, fewer permissions.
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

                // "requireToken" from old configs is ignored on purpose (see
                // the class comment): only an explicit "requireKey": false
                // opens the bridge, anything else - missing, garbage, another
                // type - leaves the requirement on.
                object requireObj;
                if (data.TryGetValue("requireKey", out requireObj))
                    _requireKey = !(requireObj is bool) || (bool)requireObj;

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

                // Migration of the old format (a single loose "token"): it
                // becomes a key with write permission, which is what that
                // token used to allow. Without migrating it, turning on
                // "require token" would leave the user with no valid key.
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
                // corrupt or unreadable config - start with no keys configured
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
                { "requireKey", _requireKey },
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
