using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AgsRestApi
{
    // Minimal HTTP server on localhost. Protocol: POST with JSON body
    // {"action": "...", "args": {...}} -> JSON response {"ok": true, "result": ...}
    // or {"ok": false, "error": "..."}.
    internal class RestApiServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly CommandHandler _handler;
        private readonly RestRouter _restRouter;
        private readonly TokenStore _tokenStore;
        private readonly Thread _thread;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private volatile bool _stopping;

        // Actual port it ended up listening on (may not be basePort if that one
        // was already taken by another Editor instance - see RestApiPlugin).
        public int Port { get; private set; }

        public RestApiServer(CommandHandler handler, int basePort, int maxAttempts, TokenStore tokenStore)
        {
            _handler = handler;
            _restRouter = new RestRouter(handler);
            _tokenStore = tokenStore;

            // "localhost" (not "127.0.0.1", not "+") is the prefix HttpListener
            // lets you listen on without a URL ACL reservation / admin rights.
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
                    // Port taken by another Editor instance - try the next one.
                    lastError = ex;
                    listener.Close();
                }
            }

            if (_listener == null)
            {
                throw new InvalidOperationException(string.Format(
                    "Could not open the API on any port between {0} and {1}: {2}",
                    basePort, basePort + maxAttempts - 1,
                    lastError != null ? lastError.Message : "unknown error"));
            }

            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "AgsRestApi";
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
                    // the listener was stopped (Dispose) or the process is closing
                    break;
                }

                try
                {
                    HandleRequest(context);
                }
                catch (Exception)
                {
                    // a single broken request must not bring down the server thread
                }
            }
        }

        private void HandleRequest(HttpListenerContext context)
        {
            // CORS: clients of the REST API (e.g. the parallax tuner app) are
            // served from a different origin than this bridge (a dev server,
            // or file://), so every response needs Access-Control-Allow-Origin,
            // and preflight OPTIONS must be answered without authentication -
            // browsers never send the real headers (Authorization included) on
            // a preflight request.
            context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
            if (context.Request.HttpMethod == "OPTIONS")
            {
                HandleCorsPreflight(context);
                return;
            }

            // /api/* is the REST API (see RestRouter) - it is checked before
            // anything else because it uses every verb, GET included.
            if (RestRouter.IsApiPath(context.Request.Url.AbsolutePath))
            {
                HandleRest(context);
                return;
            }

            // GET serves the PNGs dumped by export_room_assets - kept apart
            // from the action/args JSON protocol that POST uses.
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
                    throw new InvalidOperationException("Missing 'action' in the request.");

                if (!auth.CanWrite && IsWriteAction(action))
                {
                    RejectForbidden(context, "Action '" + action + "' modifies the project.");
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

        // Unlike the RPC (which always answers 200/400 with {"ok":...}), REST
        // uses the HTTP status as the main signal and returns the resource
        // directly in the body (or {"error": "..."} if something failed).
        private void HandleRest(HttpListenerContext context)
        {
            AuthResult auth = Authenticate(context);
            if (!auth.Allowed)
            {
                RejectUnauthorized(context, auth.Reason);
                return;
            }

            // In REST the verb already says whether the request mutates
            // anything, no need to look at the path: GET reads, the rest writes.
            if (!auth.CanWrite && !string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                RejectForbidden(context, context.Request.HttpMethod + " modifies the project.");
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
                    new Dictionary<string, object> { { "error", "Invalid JSON body: " + ex.Message } });
            }

            byte[] buffer = Encoding.UTF8.GetBytes(_json.Serialize(response.Body));
            context.Response.StatusCode = response.StatusCode;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // Preflight is answered before Authenticate() on purpose: a CORS
        // preflight never carries the real Authorization header, so it would
        // always fail the auth check and the browser would treat that as a
        // CORS failure rather than trying the real request.
        private static void HandleCorsPreflight(HttpListenerContext context)
        {
            context.Response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, PUT, DELETE, OPTIONS");
            context.Response.Headers.Add("Access-Control-Allow-Headers", "Authorization, Content-Type");
            context.Response.StatusCode = 204;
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
                if (path.StartsWith("/assets/"))
                {
                    ServeAsset(context, path.Substring("/assets/".Length));
                    return;
                }

                WriteResponse(context, 404, "text/plain", Encoding.UTF8.GetBytes("Not found: " + path));
            }
            catch (Exception ex)
            {
                WriteResponse(context, 500, "text/plain", Encoding.UTF8.GetBytes(ex.Message));
            }
        }

        // "relative" comes from the URL (after /assets/), so it can carry
        // anything - it is resolved against the export root and the result is
        // checked to still be inside it before reading, so that arbitrary
        // files on disk cannot be served via "../../".
        private void ServeAsset(HttpListenerContext context, string relative)
        {
            string root = Path.GetFullPath(_handler.GetExportRoot());
            string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                WriteResponse(context, 404, "text/plain", Encoding.UTF8.GetBytes("Asset not found: " + relative));
                return;
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            string contentType = fullPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "application/octet-stream";
            WriteResponse(context, 200, contentType, bytes);
        }

        // Result of authenticating a request. Key null with Allowed=true means
        // the key requirement is off: in that case everything is allowed, so
        // CanWrite is a field of its own instead of being derived from the key.
        private class AuthResult
        {
            public bool Allowed;
            public bool CanWrite;
            public ApiKey Key;
            public string Reason;
        }

        // With the key requirement on (the default) and no keys created, the
        // bridge answers nothing: it is the only way to keep it from being left
        // open by accident. It is unlocked by creating a key from the Editor's
        // REST API panel (not over HTTP, so there is no circular bootstrap), or
        // by turning the requirement off there.
        private AuthResult Authenticate(HttpListenerContext context)
        {
            // Requirement off: full permissions, and any key that happens to be
            // configured is not even looked at.
            if (!_tokenStore.RequireKey)
                return new AuthResult { Allowed = true, CanWrite = true };

            if (!_tokenStore.HasKeys)
                return new AuthResult
                {
                    Allowed = false,
                    Reason = "The API is closed: no access keys have been created. " +
                             "Create one in the 'REST API' panel of the project tree in the Editor."
                };

            string candidate = null;
            string header = context.Request.Headers["Authorization"];
            if (!string.IsNullOrEmpty(header) && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                candidate = header.Substring("Bearer ".Length).Trim();
            else
                // The image/page GETs are requested from <img src>/<script>,
                // where headers cannot be sent - that is why the token is also
                // accepted in the query string.
                candidate = context.Request.QueryString["token"];

            ApiKey key = _tokenStore.Match(candidate);
            return new AuthResult
            {
                Allowed = key != null,
                CanWrite = key != null && key.CanWrite,
                Key = key
            };
        }

        // reason makes it possible to tell "there is no key created at all, the
        // bridge is closed" (with the instructions to unlock it) apart from
        // "you sent a key that is no good" - both are 401, but fixed differently.
        private void RejectUnauthorized(HttpListenerContext context, string reason = null)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(
                _json.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", string.IsNullOrEmpty(reason) ? "Missing or invalid access key." : reason },
                    { "docs", "Once authenticated, GET /api/doc has the full endpoint reference." }
                }));
            context.Response.StatusCode = 401;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // 403, not 401: the key is valid, what is missing is permission. Mixing
        // them up would make a client retry asking for credentials when the
        // problem is a different one.
        private void RejectForbidden(HttpListenerContext context, string detail)
        {
            byte[] buffer = Encoding.UTF8.GetBytes(
                _json.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", "The access key is read-only. " + detail }
                }));
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }

        // Classification of the old RPC actions. In REST the verb is enough
        // (GET = read), but the RPC puts everything in a POST, so the name has
        // to be looked at. Default: if an action is not listed here it is
        // treated as a write - a new unclassified action should fail on the
        // restrictive side, not be left open by oversight.
        private static readonly HashSet<string> ReadOnlyActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ping",
            "list_characters", "list_sprites", "get_sprite_info",
            "list_scripts", "list_rooms", "get_room_details",
            // load_room changes which room the Editor has open, but does not
            // modify the game - and it is needed in order to read one specific
            // room, so it counts as a read.
            "load_room",
            // The export_* ones do write to disk, but only PNGs derived from
            // what is already in the game, into _RestApiExport (never Game.agf,
            // scripts or rooms). They are the only way to actually see a
            // background or a sprite, so a read key that could not call them
            // would be unable to read half the project.
            "export_room_assets", "export_character_sprite",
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
