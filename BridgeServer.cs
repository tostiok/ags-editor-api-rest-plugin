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
        private readonly Thread _thread;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private volatile bool _stopping;

        public BridgeServer(CommandHandler handler, int port)
        {
            _handler = handler;

            // "localhost" (ni "127.0.0.1" ni "+") es el prefijo que HttpListener
            // deja escuchar sin reserva de URL ACL / privilegios de administrador.
            _listener = new HttpListener();
            _listener.Prefixes.Add(string.Format("http://localhost:{0}/", port));
            _listener.Start();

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
            string responseBody;
            int statusCode = 200;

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

        public void Dispose()
        {
            _stopping = true;
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
        }
    }
}
