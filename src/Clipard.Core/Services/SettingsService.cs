using System;
using System.IO;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using Newtonsoft.Json;

namespace Clipard.Core.Services
{
    /// <summary>
    /// Loads and saves settings. Writes are atomic (temp file + replace) so a
    /// crash mid-save can never leave a half-written configuration.
    /// </summary>
    public sealed class SettingsService
    {
        private readonly object _gate = new object();
        private readonly string _path;
        private AppSettings _current;

        public SettingsService(string path = null)
        {
            _path = path ?? AppInfo.SettingsFile;
        }

        public event EventHandler SettingsChanged;

        public AppSettings Current
        {
            get
            {
                lock (_gate)
                {
                    return _current ?? (_current = new AppSettings().Normalize());
                }
            }
        }

        public AppSettings Load()
        {
            lock (_gate)
            {
                if (!File.Exists(_path))
                {
                    _current = new AppSettings().Normalize();
                    return _current;
                }

                try
                {
                    var json = File.ReadAllText(_path);
                    var loaded = JsonConvert.DeserializeObject<AppSettings>(json) ?? new AppSettings();
                    _current = loaded.Normalize();
                    return _current;
                }
                catch (Exception error)
                {
                    Log.Warning("Settings file could not be read; starting from defaults.", error);
                    TryBackUpBrokenFile();
                    _current = new AppSettings().Normalize();
                    return _current;
                }
            }
        }

        public void Update(Action<AppSettings> change, bool save = true)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));

            AppSettings snapshot;
            lock (_gate)
            {
                var settings = Current.Normalize();
                change(settings);
                settings.Normalize();
                snapshot = settings;
            }

            if (save)
            {
                Save(snapshot);
            }
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Save(AppSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            lock (_gate)
            {
                settings.Normalize();
                var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var temp = _path + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(_path))
                {
                    File.Replace(temp, _path, _path + ".bak", true);
                }
                else
                {
                    File.Move(temp, _path);
                }
                _current = settings;
            }
        }

        private void TryBackUpBrokenFile()
        {
            try
            {
                if (File.Exists(_path))
                {
                    File.Copy(_path, _path + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
                }
            }
            catch
            {
                // Best effort only.
            }
        }
    }
}
