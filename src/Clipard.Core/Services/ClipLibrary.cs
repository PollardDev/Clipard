using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using Newtonsoft.Json;

namespace Clipard.Core.Services
{
    /// <summary>
    /// The on-disk clip library. Each video can have a tiny JSON sidecar with
    /// metadata so the list stays instant even with hundreds of clips.
    /// </summary>
    public sealed class ClipLibrary
    {
        private readonly string _folder;

        public ClipLibrary(string folder)
        {
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        }

        public string Folder => _folder;

        public IReadOnlyList<ClipInfo> List(int max = 100)
        {
            try
            {
                if (!Directory.Exists(_folder)) return Array.Empty<ClipInfo>();

                return Directory.EnumerateFiles(_folder, "*.mp4")
                    .Select(ReadInfo)
                    .Where(info => info != null)
                    .OrderByDescending(info => info.CreatedAt)
                    .Take(max)
                    .ToList();
            }
            catch (Exception error)
            {
                Log.Warning("Could not read the clip library.", error);
                return Array.Empty<ClipInfo>();
            }
        }

        public ClipInfo ReadInfo(string filePath)
        {
            try
            {
                var file = new FileInfo(filePath);
                if (!file.Exists) return null;

                var info = new ClipInfo
                {
                    FilePath = file.FullName,
                    FileName = Path.GetFileNameWithoutExtension(file.Name),
                    CreatedAt = file.CreationTime,
                    SizeBytes = file.Length
                };

                var sidecar = Path.ChangeExtension(filePath, ".clipard.json");
                if (File.Exists(sidecar))
                {
                    var meta = JsonConvert.DeserializeObject<ClipInfo>(File.ReadAllText(sidecar));
                    if (meta != null)
                    {
                        info.DurationSeconds = meta.DurationSeconds;
                        info.Width = meta.Width;
                        info.Height = meta.Height;
                        info.Codec = meta.Codec;
                    }
                }
                return info;
            }
            catch (Exception error)
            {
                Log.Warning("Could not read clip metadata for " + filePath, error);
                return null;
            }
        }

        public void WriteSidecar(ClipInfo info)
        {
            if (info == null) return;
            try
            {
                var sidecar = Path.ChangeExtension(info.FilePath, ".clipard.json");
                File.WriteAllText(sidecar, JsonConvert.SerializeObject(info, Formatting.Indented));
            }
            catch (Exception error)
            {
                Log.Warning("Could not write clip metadata.", error);
            }
        }

        public void Delete(ClipInfo info)
        {
            if (info == null) return;
            try
            {
                if (File.Exists(info.FilePath)) File.Delete(info.FilePath);
                var sidecar = Path.ChangeExtension(info.FilePath, ".clipard.json");
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }
            catch (Exception error)
            {
                Log.Error("Could not delete clip " + info.FilePath, error);
                throw;
            }
        }
    }
}
