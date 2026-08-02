using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace AgsRestApi
{
    // Drops one file per instance in %TEMP%\AgsRestApi\instances\<port>.json
    // so that, with several Editors open at once (each on a different port -
    // see RestApiServer), it is possible to list from Linux (over the same
    // SSHFS mount already used for the project) which port belongs to which
    // project before bringing up the SSH tunnel.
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

            string dir = Path.Combine(Path.GetTempPath(), "AgsRestApi", "instances");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, port + ".json");

            Write(null);

            // IAGSEditor exposes no public "project loaded" event: by the time
            // the Editor instantiates the plugin, CurrentGame may still not
            // have DirectoryPath populated. Retry until it stops being
            // null/empty and only then rewrite the file - it stops itself as
            // soon as it gets it.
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
