using System;
using System.Collections.Generic;
using System.Linq;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using SharpDX.MediaFoundation;

namespace Clipard.Encoding
{
    /// <summary>
    /// Installs and removes Media Foundation for a scope. MFStartup is
    /// reference counted, so overlapping calls are safe.
    /// </summary>
    public sealed class MediaFoundationScope : IDisposable
    {
        private bool _started;

        public MediaFoundationScope()
        {
            MediaFactory.Startup(MediaFactory.Version, 0);
            _started = true;
        }

        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            try { MediaFactory.Shutdown(); }
            catch (Exception error) { Log.Debug("Media Foundation shutdown: " + error.Message); }
        }
    }

    /// <summary>
    /// Asks Media Foundation which video encoders this machine actually has,
    /// split into hardware (NVENC / AMF / Quick Sync) and software.
    /// </summary>
    public static class EncoderCapabilities
    {
        private static IReadOnlyList<EncoderCapability> _cached;

        public static IReadOnlyList<EncoderCapability> Probe(bool force = false)
        {
            if (_cached != null && !force) return _cached;

            var results = new List<EncoderCapability>();
            try
            {
                using (new MediaFoundationScope())
                {
                    var hardwareH264 = EnumerateHardware(VideoCodec.H264);
                    var hardwareHevc = EnumerateHardware(VideoCodec.Hevc);

                    var vendors = new Dictionary<EncoderVendor, Tuple<bool, bool>>();
                    foreach (var item in hardwareH264)
                    {
                        var vendor = ClassifyVendor(item);
                        vendors[vendor] = Tuple.Create(true, vendors.ContainsKey(vendor) && vendors[vendor].Item2);
                    }
                    foreach (var item in hardwareHevc)
                    {
                        var vendor = ClassifyVendor(item);
                        bool h264 = vendors.ContainsKey(vendor) && vendors[vendor].Item1;
                        vendors[vendor] = Tuple.Create(h264, true);
                    }

                    foreach (var pair in OrderVendors(vendors.Keys))
                    {
                        var flags = vendors[pair];
                        results.Add(new EncoderCapability(
                            VendorName(pair),
                            VendorBackend(pair),
                            pair,
                            true,
                            flags.Item1,
                            flags.Item2));
                    }
                }
            }
            catch (Exception error)
            {
                Log.Warning("Hardware encoder probe failed; software encoding remains available.", error);
            }

            // Windows always ships the Microsoft H.264 encoder. HEVC software
            // encoding is not guaranteed, so it is only offered as hardware.
            if (!results.Any(c => c.SupportsH264))
            {
                results.Add(new EncoderCapability(
                    "Microsoft H.264 Encoder",
                    EncoderBackend.Software,
                    EncoderVendor.Microsoft,
                    false,
                    true,
                    false));
            }
            else
            {
                results.Add(new EncoderCapability(
                    "Software (Media Foundation)",
                    EncoderBackend.Software,
                    EncoderVendor.Microsoft,
                    false,
                    true,
                    false));
            }

            _cached = results
                .GroupBy(c => c.Backend)
                .Select(g => g.First())
                .OrderBy(c => c.IsHardware ? 0 : 1)
                .ToList();
            return _cached;
        }

        public static EncoderCapability ResolveBackend(EncoderBackend requested)
        {
            var all = Probe();
            if (requested == EncoderBackend.Auto)
            {
                return all.FirstOrDefault(c => c.IsHardware) ?? all.First(c => c.Backend == EncoderBackend.Software);
            }

            var match = all.FirstOrDefault(c => c.Backend == requested);
            if (match != null) return match;
            return all.FirstOrDefault(c => c.IsHardware) ?? all.First(c => c.Backend == EncoderBackend.Software);
        }

        private static List<Activate> EnumerateHardware(VideoCodec codec)
        {
            var found = new List<Activate>();
            int size = 32;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var buffer = new Activate[size];
                MediaFactory.TEnum2(
                    TransformCategoryGuids.VideoEncoder,
                    (int)TransformEnumFlag.Hardware,
                    new TRegisterTypeInformation
                    {
                        GuidMajorType = MediaTypeGuids.Video,
                        GuidSubtype = VideoFormatGuids.NV12
                    },
                    new TRegisterTypeInformation
                    {
                        GuidMajorType = MediaTypeGuids.Video,
                        GuidSubtype = codec == VideoCodec.Hevc ? VideoFormatGuids.Hevc : VideoFormatGuids.H264
                    },
                    null,
                    buffer,
                    out int count);

                if (count > size)
                {
                    foreach (var activate in buffer) activate?.Dispose();
                    size = count + 8;
                    continue;
                }

                for (int i = 0; i < count; i++) found.Add(buffer[i]);
                for (int i = count; i < buffer.Length; i++) buffer[i]?.Dispose();
                break;
            }
            return found;
        }

        private static EncoderVendor ClassifyVendor(Activate activate)
        {
            try
            {
                // Reading MFT attributes through the raw activation array can
                // crash inside some vendor drivers, so the GPU adapter list is
                // used to name the encoder instead.
                return DetectPrimaryGpuVendor();
            }
            finally
            {
                activate.Dispose();
            }
        }

        private static EncoderVendor _gpuVendor;
        private static bool _gpuVendorKnown;

        private static EncoderVendor DetectPrimaryGpuVendor()
        {
            if (_gpuVendorKnown) return _gpuVendor;

            try
            {
                using (var factory = new SharpDX.DXGI.Factory1())
                {
                    long bestMemory = -1;
                    var best = EncoderVendor.Unknown;
                    foreach (var adapter in factory.Adapters1)
                    {
                        using (adapter)
                        {
                            var description = adapter.Description1;
                            if ((description.Flags & SharpDX.DXGI.AdapterFlags.Software) != 0) continue;
                            if (description.DedicatedVideoMemory > bestMemory)
                            {
                                bestMemory = description.DedicatedVideoMemory;
                                best = VendorFromId(description.VendorId);
                            }
                        }
                    }
                    _gpuVendor = best;
                }
            }
            catch
            {
                _gpuVendor = EncoderVendor.Unknown;
            }

            _gpuVendorKnown = true;
            return _gpuVendor;
        }

        private static EncoderVendor VendorFromId(int vendorId)
        {
            switch (vendorId)
            {
                case 0x10DE: return EncoderVendor.Nvidia;
                case 0x1002: return EncoderVendor.Amd;
                case 0x8086: return EncoderVendor.Intel;
                default: return EncoderVendor.Unknown;
            }
        }

        private static IEnumerable<EncoderVendor> OrderVendors(IEnumerable<EncoderVendor> vendors)
        {
            return vendors.OrderBy(v =>
                v == EncoderVendor.Nvidia ? 0 :
                v == EncoderVendor.Amd ? 1 :
                v == EncoderVendor.Intel ? 2 : 3);
        }

        private static string VendorName(EncoderVendor vendor)
        {
            switch (vendor)
            {
                case EncoderVendor.Nvidia: return "NVIDIA NVENC";
                case EncoderVendor.Amd: return "AMD AMF";
                case EncoderVendor.Intel: return "Intel Quick Sync";
                case EncoderVendor.Microsoft: return "Media Foundation hardware";
                default: return "Hardware encoder";
            }
        }

        private static EncoderBackend VendorBackend(EncoderVendor vendor)
        {
            switch (vendor)
            {
                case EncoderVendor.Nvidia: return EncoderBackend.Nvenc;
                case EncoderVendor.Amd: return EncoderBackend.Amf;
                case EncoderVendor.Intel: return EncoderBackend.QuickSync;
                default: return EncoderBackend.Software;
            }
        }
    }
}
