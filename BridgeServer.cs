using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ClaudeBridge
{
    // Servidor HTTP minimo en localhost. Protocolo: POST con body JSON
    // {"action": "...", "args": {...}} -> respuesta JSON {"ok": true, "result": ...}
    // o {"ok": false, "error": "..."}.
    internal class BridgeServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly CommandHandler _handler;
        private readonly RestRouter _restRouter;
        private readonly TokenStore _tokenStore;
        private readonly Thread _thread;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private volatile bool _stopping;

        // Puerto real en el que quedo escuchando (puede no ser basePort si ya
        // estaba tomado por otra instancia del Editor - ver ClaudeBridgePlugin).
        public int Port { get; private set; }

        public BridgeServer(CommandHandler handler, int basePort, int maxAttempts, TokenStore tokenStore)
        {
            _handler = handler;
            _restRouter = new RestRouter(handler);
            _tokenStore = tokenStore;

            // "localhost" (ni "127.0.0.1" ni "+") es el prefijo que HttpListener
            // deja escuchar sin reserva de URL ACL / privilegios de administrador.
            HttpListenerException lastError = null;
            for (int i = 0; i < maxAttempts; i++)
            {
                int candidatePort = basePort + i;
                HttpListener listener = new HttpListener();
                listener.Prefixes.Add(string.Format("http://localhost:{0}/", candidatePort));
                try
                {
                    listener.Start();
                    _listener = listener;
                    Port = candidatePort;
                    lastError = null;
                    break;
                }
                catch (HttpListenerException ex)
                {
                    // Puerto tomado por otra instancia del Editor - probar el siguiente.
                    lastError = ex;
                    listener.Close();
                }
            }

            if (_listener == null)
            {
                throw new InvalidOperationException(string.Format(
                    "No se pudo abrir el bridge en ningun puerto entre {0} y {1}: {2}",
                    basePort, basePort + maxAttempts - 1,
                    lastError != null ? lastError.Message : "error desconocido"));
            }

            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "ClaudeBridge";
            _thread.Start();
        }

        private void Loop()
        {
            while (!_stopping)
            {
                HttpListenerContext context;
                try
                {
                    context = _listener.GetContext();
                }
                catch (Exception)
                {
                    // el listener se detuvo (Dispose) o el proceso esta cerrando
                    break;
                }

                try
                {
                    HandleRequest(context);
                }
                catch (Exception)
                {
                    // un request individual roto no debe tirar abajo el hilo del servidor
                }
            }
        }

        private void HandleRequest(HttpListenerContext context)
        {
            // /api/* es la API REST (ver RestRouter) - se chequea antes que
            // nada porque usa todos los verbos, incluido GET.
            if (RestRouter.IsApiPath(context.Request.Url.AbsolutePath))
            {
                HandleRest(context);
                return;
            }

            // GET sirve la pagina del afinador de capas y los PNG que vuelca
            // export_room_assets - separado del protocolo JSON de accion/args
            // que usan POST, y sin CORS porque todo queda en el mismo origen
            // (la pagina se abre desde este mismo bridge).
            if (context.Request.HttpMethod == "GET")
            {
                HandleGet(context);
                return;
            }

            string responseBody;
            int statusCode = 200;

            AuthResult auth = Authenticate(context);
            if (!auth.Allowed)
            {
                RejectUnauthorized(context, auth.Reason);
                return;
            }

            try
            {
                string requestBody;
                using (StreamReader reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
                {
                    requestBody = reader.ReadToEnd();
                }

                Dictionary<string, object> request = string.IsNullOrEmpty(requestBody)
                    ? new Dictionary<string, object>()
                    : (Dictionary<string, object>)_json.DeserializeObject(requestBody);

                object actionObj = null;
                request.TryGetValue("action", out actionObj);
                string action = actionObj as string;
                if (string.IsNullOrEmpty(action))
                    throw new InvalidOperationException("Falta 'action' en el request.");

                if (!auth.CanWrite && IsWriteAction(action))
                {
                    RejectForbidden(context, "La accion '" + action + "' modifica el proyecto.");
                    return;
                }

                object argsObj = null;
                request.TryGetValue("args", out argsObj);
                Dictionary<string, object> args = argsObj as Dictionary<string, object>;

                object result = _handler.Dispatch(action, args);
                responseBody = _json.Serialize(new Dictionary<string, object> { { "ok", true }, { "result", result } });
            }
            catch (Exception ex)
            {
                statusCode = 400;
                responseBody = _json.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } });
            }

            byte[] buffer = Encoding.UTF8.GetBytes(responseBody);
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // A diferencia del RPC (que siempre responde 200/400 con {"ok":...}),
        // REST usa el status HTTP como senal principal y devuelve el recurso
        // directamente en el body (o {"error": "..."} si algo fallo).
        private void HandleRest(HttpListenerContext context)
        {
            AuthResult auth = Authenticate(context);
            if (!auth.Allowed)
            {
                RejectUnauthorized(context, auth.Reason);
                return;
            }

            // En REST el verbo ya dice si el request muta algo, no hace falta
            // mirar la ruta: GET lee, todo lo demas escribe.
            if (!auth.CanWrite && !string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                RejectForbidden(context, context.Request.HttpMethod + " modifica el proyecto.");
                return;
            }

            RestRouter.RestResponse response;
            try
            {
                Dictionary<string, object> body = null;
                if (context.Request.HasEntityBody)
                {
                    string raw;
                    using (StreamReader reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
                    {
                        raw = reader.ReadToEnd();
                    }
                    if (!string.IsNullOrEmpty(raw))
                        body = _json.DeserializeObject(raw) as Dictionary<string, object>;
                }

                response = _restRouter.Handle(context.Request.HttpMethod, context.Request.Url.AbsolutePath, body);
            }
            catch (Exception ex)
            {
                response = new RestRouter.RestResponse(400,
                    new Dictionary<string, object> { { "error", "Body JSON invalido: " + ex.Message } });
            }

            byte[] buffer = Encoding.UTF8.GetBytes(_json.Serialize(response.Body));
            context.Response.StatusCode = response.StatusCode;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        private void HandleGet(HttpListenerContext context)
        {
            AuthResult auth = Authenticate(context);
            if (!auth.Allowed)
            {
                RejectUnauthorized(context, auth.Reason);
                return;
            }

            string path = context.Request.Url.AbsolutePath;
            try
            {
                if (path == "/" || path == "/tuner" || path == "/tuner.html")
                {
                    WriteResponse(context, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(TunerPage.Html));
                    return;
                }

                if (path.StartsWith("/assets/"))
                {
                    ServeAsset(context, path.Substring("/assets/".Length));
                    return;
                }

                WriteResponse(context, 404, "text/plain", Encoding.UTF8.GetBytes("No encontrado: " + path));
            }
            catch (Exception ex)
            {
                WriteResponse(context, 500, "text/plain", Encoding.UTF8.GetBytes(ex.Message));
            }
        }

        // "relative" viene de la URL (despues de /assets/), asi que puede traer
        // cualquier cosa - se resuelve contra la raiz de export y se verifica
        // que el resultado siga adentro antes de leerlo, para no servir
        // archivos arbitrarios del disco via "../../".
        private void ServeAsset(HttpListenerContext context, string relative)
        {
            string root = Path.GetFullPath(_handler.GetExportRoot());
            string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                WriteResponse(context, 404, "text/plain", Encoding.UTF8.GetBytes("Asset no encontrado: " + relative));
                return;
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            string contentType = fullPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "application/octet-stream";
            WriteResponse(context, 200, contentType, bytes);
        }

        // Sin token configurado ("Requerir token" apagado, el default), no se
        // exige nada - mismo comportamiento de siempre. Con el requisito
        // activo, acepta el token por header ("Authorization: Bearer X",
        // para el protocolo JSON) o por query string ("?token=X", para poder
        // abrir la pagina del afinador pegando la URL en el navegador; su JS
        // reenvia ese mismo token como header en sus propios fetch).
        // Resultado de autenticar un request. Key en null con Allowed=true
        // significa "no hace falta token" (RequireToken apagado): en ese caso
        // se permite todo, igual que antes de existir las claves.
        private class AuthResult
        {
            public bool Allowed;
            public ApiKey Key;
            public string Reason;

            public bool CanWrite { get { return Key != null && Key.CanWrite; } }
        }

        // Sin claves creadas el bridge no responde nada: es la unica forma de
        // que quede abierto por accidente. Se destraba creando una clave desde
        // el panel ClaudeBridge del Editor (no via HTTP, asi que no hay
        // bootstrap circular).
        private AuthResult Authenticate(HttpListenerContext context)
        {
            if (!_tokenStore.HasKeys)
                return new AuthResult
                {
                    Allowed = false,
                    Reason = "El bridge esta cerrado: no hay claves de acceso creadas. " +
                             "Crea una en el panel ClaudeBridge del arbol del proyecto en el Editor."
                };

            string candidate = null;
            string header = context.Request.Headers["Authorization"];
            if (!string.IsNullOrEmpty(header) && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                candidate = header.Substring("Bearer ".Length).Trim();
            else
                // Los GET de imagenes/pagina se piden desde <img src>/<script>,
                // donde no se pueden mandar headers - por eso tambien se acepta
                // el token en la query string.
                candidate = context.Request.QueryString["token"];

            ApiKey key = _tokenStore.Match(candidate);
            return new AuthResult { Allowed = key != null, Key = key };
        }

        // reason permite distinguir "no hay ninguna clave creada, el bridge
        // esta cerrado" (con las instrucciones para destrabarlo) de "mandaste
        // una clave que no sirve" - los dos son 401, pero se arreglan distinto.
        private void RejectUnauthorized(HttpListenerContext context, string reason = null)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(
                _json.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", string.IsNullOrEmpty(reason) ? "Token invalido o faltante." : reason }
                }));
            context.Response.StatusCode = 401;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // 403, no 401: la clave es valida, lo que falta es permiso. Mezclarlos
        // haria que un cliente reintente pidiendo credenciales cuando el
        // problema es otro.
        private void RejectForbidden(HttpListenerContext context, string detail)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(
                _json.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", "La clave usada es de solo lectura. " + detail }
                }));
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // Clasificacion de las acciones del RPC viejo. En REST alcanza con el
        // verbo (GET = lectura), pero el RPC mete todo en un POST, asi que hay
        // que mirar el nombre. Default: si una accion no esta listada aca se
        // trata como escritura - una accion nueva sin clasificar deberia fallar
        // del lado restrictivo, no quedar abierta por olvido.
        private static readonly HashSet<string> ReadOnlyActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ping",
            "list_characters", "list_sprites", "get_sprite_info",
            "list_scripts", "list_rooms", "get_room_details",
            // load_room cambia que room tiene abierta el Editor, pero no
            // modifica el juego - y es necesaria para poder leer una room
            // puntual, asi que cuenta como lectura.
            "load_room",
            "generic_get"
        };

        private static bool IsWriteAction(string action)
        {
            return !ReadOnlyActions.Contains(action ?? "");
        }

        private static void WriteResponse(HttpListenerContext context, int statusCode, string contentType, byte[] body)
        {
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = contentType;
            context.Response.ContentLength64 = body.Length;
            context.Response.OutputStream.Write(body, 0, body.Length);
            context.Response.OutputStream.Close();
        }

        public void Dispose()
        {
            _stopping = true;
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
        }
    }
}
