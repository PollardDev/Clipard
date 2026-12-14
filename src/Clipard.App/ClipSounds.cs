using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Reflection;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;

namespace Clipard.App
{
    /// <summary>
    /// Plays the short clip sounds embedded in this assembly
    /// (Assets\Sounds\*.wav, converted from the supplied MP3/WAV files to
    /// 44.1 kHz mono PCM so one player handles every sound).
    ///
    /// SoundPlayer has no volume control, so the volume is applied by
    /// scaling the PCM samples before playback and caching each
    /// sound+volume result. A failure here must never break clipping,
    /// so Play swallows every error and only logs it.
    /// </summary>
    public static class ClipSounds
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, byte[]> Originals = new Dictionary<string, byte[]>();
        private static readonly Dictionary<string, SoundPlayer> Players = new Dictionary<string, SoundPlayer>();

        // File name per kind, in ClipSoundKind order. Names are matched by
        // manifest-resource suffix, so hyphens and folder casing are safe.
        private static string FileNameFor(ClipSoundKind kind)
        {
            switch (kind)
            {
                case ClipSoundKind.SoapBubble: return "soap-bubble.wav";
                case ClipSoundKind.BubblePopping: return "bubble-popping.wav";
                case ClipSoundKind.DigitalQuickTone: return "digital-quick-tone.wav";
                case ClipSoundKind.ConfirmationTone: return "confirmation-tone.wav";
                case ClipSoundKind.DingSmallBell: return "ding-small-bell.wav";
                case ClipSoundKind.Ding: return "ding.wav";
                default: return null; // None
            }
        }

        public static void Play(ClipSoundKind kind, int volumePercent)
        {
            if (kind == ClipSoundKind.None) return;
            var fileName = FileNameFor(kind);
            if (fileName == null) return;

            int volume = Math.Max(0, Math.Min(100, volumePercent));
            if (volume == 0) return;

            try
            {
                SoundPlayer player;
                lock (Gate)
                {
                    string key = fileName + "|" + volume;
                    if (!Players.TryGetValue(key, out player))
                    {
                        var bytes = LoadOriginal(fileName);
                        if (bytes == null) return;
                        var scaled = volume >= 100 ? bytes : ScaleVolume(bytes, volume / 100.0);
                        // The stream must outlive playback; the cached player owns it.
                        var stream = new MemoryStream(scaled, false);
                        player = new SoundPlayer(stream);
                        Players[key] = player;
                    }
                    player.Stop();
                    player.Play();
                }
            }
            catch (Exception error)
            {
                Log.Warning("Clip sound could not be played: " + fileName, error);
            }
        }

        private static byte[] LoadOriginal(string fileName)
        {
            byte[] cached;
            if (Originals.TryGetValue(fileName, out cached)) return cached;

            var assembly = Assembly.GetExecutingAssembly();
            string resource = null;
            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase))
                {
                    resource = name;
                    break;
                }
            }
            if (resource == null)
            {
                Log.Warning("Clip sound is missing from the app: " + fileName, null);
                return null;
            }

            using (var source = assembly.GetManifestResourceStream(resource))
            using (var copy = new MemoryStream())
            {
                source.CopyTo(copy);
                cached = copy.ToArray();
            }
            Originals[fileName] = cached;
            return cached;
        }

        /// <summary>Scales 16-bit PCM samples in a WAV file; anything else is returned unchanged.</summary>
        private static byte[] ScaleVolume(byte[] wav, double gain)
        {
            try
            {
                // Walk the RIFF chunks to find the fmt and data chunks.
                int dataStart = -1;
                int dataLength = 0;
                bool isPcm16 = false;

                int pos = 12; // skip "RIFF", size, "WAVE"
                while (pos + 8 <= wav.Length)
                {
                    string chunk = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
                    int size = BitConverter.ToInt32(wav, pos + 4);
                    if (size < 0 || pos + 8 + size > wav.Length + 8) break;

                    if (chunk == "fmt " && size >= 16 && pos + 8 + 16 <= wav.Length)
                    {
                        short format = BitConverter.ToInt16(wav, pos + 8);
                        short bits = BitConverter.ToInt16(wav, pos + 8 + 14);
                        isPcm16 = format == 1 && bits == 16;
                    }
                    else if (chunk == "data")
                    {
                        dataStart = pos + 8;
                        dataLength = Math.Min(size, wav.Length - dataStart);
                        break;
                    }
                    pos += 8 + size + (size & 1);
                }

                if (dataStart < 0 || !isPcm16) return wav;

                var scaled = (byte[])wav.Clone();
                int samples = dataLength / 2;
                for (int i = 0; i < samples; i++)
                {
                    int offset = dataStart + i * 2;
                    short sample = BitConverter.ToInt16(scaled, offset);
                    double value = Math.Round(sample * gain);
                    if (value > short.MaxValue) value = short.MaxValue;
                    if (value < short.MinValue) value = short.MinValue;
                    byte[] bytes = BitConverter.GetBytes((short)value);
                    scaled[offset] = bytes[0];
                    scaled[offset + 1] = bytes[1];
                }
                return scaled;
            }
            catch
            {
                return wav;
            }
        }
    }
}
