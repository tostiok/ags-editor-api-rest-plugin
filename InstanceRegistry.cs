using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace ClaudeBridge
{
    // Deja un archivo por instancia en %TEMP%\ClaudeBridge\instances\<port>.json
    // para que, con varios Editores abiertos a la vez (cada uno en un puerto
    // distinto - ver BridgeServer), se pueda listar desde Linux (via el mismo
    // mount SSHFS que ya se usa para el proyecto) que puerto corresponde a que
    // proyecto antes de levantar el tunel SSH.
    internal class InstanceRegistry : IDisposable
    {
        private readonly string _filePath;
        private readonly int _port;
        private readonly string _startedAt;
        private readonly Func<string> _getProjectDirectory;
        private readonly Timer _timer;
        private volatile bool _disposed;

        public InstanceRegistry(int port, Func<string> getProjectDirectory)
        {
            _port = port;
            _getProjectDirectory = getProjectDirectory;
            _startedAt = DateTime.Now.ToString("s");

            string dir = Path.Combine(Path.GetTempPath(), "ClaudeBridge", "instances");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, port + ".json");

            Write(null);

            // IAGSEditor no expone ningun evento publico de "proyecto cargado":
            // en el momento en que el Editor instancia el plugin, CurrentGame
            // todavia puede no tener DirectoryPath poblado. Reintentar hasta
            // que deje de ser null/vacio y recien ahi reescribir el archivo -
            // se frena solo apenas lo consigue.
            _timer = new Timer(_ => TryRefreshProject(), null, 500, 500);
        }

        private void TryRefreshProject()
        {
            if (_disposed) return;

            string project;
            try { project = _getProjectDirectory(); }
            catch { return; }

            if (string.IsNullOrEmpty(project)) return;

            Write(project);
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        private void Write(string project)
        {
            var data = new Dictionary<string, object>
            {
                { "port", _port },
                { "project", project },
                { "pid", Process.GetCurrentProcess().Id },
                { "startedAt", _startedAt }
            };
            try { File.WriteAllText(_filePath, new JavaScriptSerializer().Serialize(data)); }
            catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            try { _timer.Dispose(); } catch { }
            try { File.Delete(_filePath); } catch { }
        }
    }
}
