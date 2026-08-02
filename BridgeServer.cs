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

            if (!IsAuthorized(context))
            {
                RejectUnauthorized(context);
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
            if (!IsAuthorized(context))
            {
                RejectUnauthorized(context);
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
            if (!IsAuthorized(context))
            {
                RejectUnauthorized(context);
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
        private bool IsAuthorized(HttpListenerContext context)
        {
            if (!_tokenStore.RequireToken)
                return true;

            string header = context.Request.Headers["Authorization"];
            if (!string.IsNullOrEmpty(header) && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return _tokenStore.Matches(header.Substring("Bearer ".Length).Trim());

            string queryToken = context.Request.QueryString["token"];
            return _tokenStore.Matches(queryToken);
        }

        private void RejectUnauthorized(HttpListenerContext context)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(
                _json.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", "Token invalido o faltante." } }));
            context.Response.StatusCode = 401;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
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
