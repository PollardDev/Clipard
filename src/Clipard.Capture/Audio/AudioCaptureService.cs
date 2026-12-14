using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Clipard.Core.Diagnostics;

namespace Clipard.Capture.Audio
{
    public sealed class AudioCaptureOptions
    {
        public bool Desktop { get; set; } = true;
        public bool Microphone { get; set; }
        public int DesktopVolumePercent { get; set; } = 100;
        public int MicrophoneVolumePercent { get; set; } = 100;

        /// <summary>WASAPI endpoint id for desktop/game sound. Empty means the Windows default output device.</summary>
        public string DesktopDeviceId { get; set; } = string.Empty;

        /// <summary>WASAPI endpoint id for the microphone. Empty means the Windows default input device.</summary>
        public string MicrophoneDeviceId { get; set; } = string.Empty;
    }

    public sealed class AudioBlockEventArgs : EventArgs
    {
        public AudioBlockEventArgs(AudioBlock block)
        {
            Block = block;
        }

        public AudioBlock Block { get; }
    }

    /// <summary>
    /// Captures the PC's own sound (WASAPI loopback of the default speakers)
    /// and, optionally, the default microphone, mixes them to 48 kHz stereo
    /// 16-bit PCM, and raises one block roughly every ten milliseconds.
    ///
    /// Timestamps come from the caller's clock (the capture clock) plus the
    /// device packet's QPC delta, so audio lines up with video frames instead
    /// of drifting by the read latency.
    /// </summary>
    public sealed class AudioCaptureService : IDisposable
    {
        /// <summary>Output format: 48 kHz stereo 16-bit PCM.</summary>
        public const int SampleRate = AudioBlock.SampleRate;
        public const int Channels = AudioBlock.Channels;
        public const int BitsPerSample = AudioBlock.BitsPerSample;
        public const int BlockAlign = Channels * (BitsPerSample / 8);

        private readonly List<Source> _sources = new List<Source>();
        private readonly object _gate = new object();
        private Thread _mixerThread;
        private volatile bool _stopping;
        private bool _disposed;

        public event EventHandler<AudioBlockEventArgs> BlockAvailable;

        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _sources.Exists(s => s.Thread != null && s.Thread.IsAlive);
                }
            }
        }

        /// <summary>Starts the requested sources. Returns false when none could start.</summary>
        public bool Start(AudioCaptureOptions options, Func<TimeSpan> clock)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            if (_disposed) throw new ObjectDisposedException(nameof(AudioCaptureService));

            Stop();

            lock (_gate)
            {
                _stopping = false;
                if (options.Desktop)
                {
                    AddSource(new Source(true, options.DesktopVolumePercent / 100.0, clock, options.DesktopDeviceId));
                }
                if (options.Microphone)
                {
                    AddSource(new Source(false, options.MicrophoneVolumePercent / 100.0, clock, options.MicrophoneDeviceId));
                }

                foreach (var source in _sources)
                {
                    try
                    {
                        var thread = new Thread(() => Run(source))
                        {
                            IsBackground = true,
                            Name = source.Loopback ? "Clipard audio (speakers)" : "Clipard audio (microphone)"
                        };
                        source.Thread = thread;
                        thread.Start();
                    }
                    catch (Exception error)
                    {
                        Log.Warning("Audio capture thread could not start.", error);
                    }
                }
                if (_sources.Count == 0) return false;

                _mixerThread = new Thread(MixLoop)
                {
                    IsBackground = true,
                    Name = "Clipard audio (mixer)"
                };
                _mixerThread.Start();
                return true;
            }
        }

        public void Stop()
        {
            List<Source> sources;
            lock (_gate)
            {
                _stopping = true;
                sources = new List<Source>(_sources);
                _sources.Clear();
            }

            foreach (var source in sources)
            {
                try
                {
                    if (source.Thread != null && source.Thread.IsAlive)
                    {
                        source.Thread.Join(TimeSpan.FromSeconds(2));
                    }
                }
                catch (Exception error)
                {
                    Log.Warning("Audio capture thread did not stop cleanly.", error);
                }
            }

            try
            {
                if (_mixerThread != null && _mixerThread.IsAlive)
                {
                    _mixerThread.Join(TimeSpan.FromSeconds(2));
                }
            }
            catch (Exception error)
            {
                Log.Warning("Audio mixer thread did not stop cleanly.", error);
            }
            _mixerThread = null;
        }

        private void AddSource(Source source)
        {
            _sources.Add(source);
        }

        private void Run(Source source)
        {
            WasapiInterop.IAudioClient client = null;
            WasapiInterop.IAudioCaptureClient capture = null;
            bool comInitialized = false;

            try
            {
                int hr = WasapiInterop.CoInitializeEx(IntPtr.Zero, WasapiInterop.CoInitMultithreaded);
                comInitialized = hr >= 0;
                if (hr < 0)
                {
                    Log.Warning("Audio capture could not initialise COM: " + WasapiInterop.Describe(hr));
                    return;
                }

                var enumerator = WasapiInterop.CreateEnumerator();
                WasapiInterop.IMMDevice device;
                if (!string.IsNullOrEmpty(source.DeviceId))
                {
                    // The user picked a specific device in Settings. If that
                    // device has gone (unplugged), fall back to the default
                    // rather than recording silence.
                    hr = enumerator.GetDevice(source.DeviceId, out device);
                    if (hr < 0 || device == null)
                    {
                        Log.Warning("Chosen audio device is unavailable (" + WasapiInterop.Describe(hr) +
                                    "); using the Windows default instead.");
                        device = null;
                    }
                }
                else
                {
                    device = null;
                    hr = -1;
                }
                if (device == null)
                {
                    hr = enumerator.GetDefaultAudioEndpoint(
                        source.Loopback ? 0 : 1, // eRender for loopback, eCapture for a microphone
                        0,                      // eConsole
                        out device);
                }
                if (hr < 0 || device == null)
                {
                    Log.Warning("No default audio device for " + (source.Loopback ? "speakers" : "microphone") +
                                ": " + WasapiInterop.Describe(hr));
                    return;
                }

                var iid = WasapiInterop.IidAudioClient;
                object instance;
                hr = device.Activate(ref iid, WasapiInterop.ClsCtxAll, IntPtr.Zero, out instance);
                if (hr < 0 || instance == null)
                {
                    Log.Warning("Audio device could not be opened: " + WasapiInterop.Describe(hr));
                    return;
                }

                client = (WasapiInterop.IAudioClient)instance;
                IntPtr formatPointer;
                hr = client.GetMixFormat(out formatPointer);
                if (hr < 0 || formatPointer == IntPtr.Zero)
                {
                    Log.Warning("Audio device format could not be read: " + WasapiInterop.Describe(hr));
                    return;
                }

                int inputRate;
                int channels;
                int bits;
                Guid? subFormat;
                int flags = source.Loopback ? WasapiInterop.StreamFlagsLoopback : 0;
                try
                {
                    var format = (WasapiInterop.WaveFormatEx)Marshal.PtrToStructure(
                        formatPointer, typeof(WasapiInterop.WaveFormatEx));
                    inputRate = format.SamplesPerSecond;
                    channels = format.Channels;
                    bits = format.BitsPerSample;
                    subFormat = null;
                    if ((ushort)format.FormatTag == 0xFFFE)
                    {
                        var extensible = (WasapiInterop.WaveFormatExtensible)Marshal.PtrToStructure(
                            formatPointer, typeof(WasapiInterop.WaveFormatExtensible));
                        subFormat = extensible.SubFormat;
                    }
                    else if (format.FormatTag == 3)
                    {
                        subFormat = WasapiInterop.SubtypeFloat;
                    }
                    else if (format.FormatTag == 1)
                    {
                        subFormat = WasapiInterop.SubtypePcm;
                    }

                    // 100 ms shared-mode buffer: enough headroom for a busy game,
                    // short enough that instant clips stay in sync. The format
                    // pointer must stay alive until Initialize has copied it.
                    hr = client.Initialize(WasapiInterop.ShareModeShared, flags, 1000000, 0,
                        formatPointer, IntPtr.Zero);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(formatPointer);
                }

                if (hr < 0)
                {
                    Log.Warning("Audio device could not start in shared mode: " + WasapiInterop.Describe(hr));
                    return;
                }

                var captureIid = WasapiInterop.IidAudioCaptureClient;
                object captureInstance;
                hr = client.GetService(ref captureIid, out captureInstance);
                if (hr < 0 || captureInstance == null)
                {
                    Log.Warning("Audio capture service could not be created: " + WasapiInterop.Describe(hr));
                    return;
                }

                capture = (WasapiInterop.IAudioCaptureClient)captureInstance;
                var converter = new PcmConverter(inputRate, channels, subFormat, bits, source.Gain);
                if (!converter.IsSupported)
                {
                    Log.Warning("Audio device format is not supported (rate=" + inputRate +
                                ", channels=" + channels + ", bits=" + bits + ").");
                    return;
                }

                hr = client.Start();
                if (hr < 0)
                {
                    Log.Warning("Audio capture did not start: " + WasapiInterop.Describe(hr));
                    return;
                }

                bool anchored = false;
                TimeSpan clockAnchor = TimeSpan.Zero;
                long qpcAnchor = 0;
                TimeSpan lastTimestamp = TimeSpan.MinValue;

                while (!_stopping)
                {
                    uint packet;
                    hr = capture.GetNextPacketSize(out packet);
                    if (hr < 0)
                    {
                        Log.Warning("Audio capture read failed: " + WasapiInterop.Describe(hr));
                        break;
                    }
                    if (packet == 0)
                    {
                        Thread.Sleep(4);
                        continue;
                    }

                    IntPtr data;
                    uint frames;
                    int bufferFlags;
                    long devicePosition;
                    long qpcPosition;
                    hr = capture.GetBuffer(out data, out frames, out bufferFlags,
                        out devicePosition, out qpcPosition);
                    if (hr < 0)
                    {
                        Log.Warning("Audio capture buffer failed: " + WasapiInterop.Describe(hr));
                        break;
                    }

                    try
                    {
                        if (frames > 0)
                        {
                            bool silent = (bufferFlags & WasapiInterop.BufferFlagsSilent) != 0;
                            var pcm = converter.Convert(data, (int)frames, silent);
                            if (pcm.Length > 0)
                            {
                                if (!anchored || qpcPosition <= 0)
                                {
                                    clockAnchor = source.Clock();
                                    qpcAnchor = qpcPosition;
                                    anchored = true;
                                }

                                TimeSpan timestamp = qpcPosition > 0 && qpcAnchor > 0
                                    ? clockAnchor + TimeSpan.FromTicks(qpcPosition - qpcAnchor)
                                    : clockAnchor;
                                if (lastTimestamp != TimeSpan.MinValue && timestamp < lastTimestamp)
                                {
                                    timestamp = lastTimestamp;
                                }

                                var block = new AudioBlock(pcm, timestamp, AudioBlock.DurationFor(pcm.Length));
                                lastTimestamp = timestamp + block.Duration;
                                // Hand off to the mixer so desktop sound and a
                                // microphone recorded at the same time land in
                                // one mixed block instead of two overlapping ones.
                                while (source.Pending.Count > 300 && source.Pending.TryDequeue(out _))
                                {
                                    // Consumer fell behind; drop the oldest
                                    // slice rather than growing memory without bound.
                                }
                                source.Pending.Enqueue(block);
                            }
                        }
                    }
                    finally
                    {
                        capture.ReleaseBuffer(frames);
                    }
                }

                try { client.Stop(); } catch { }
            }
            catch (Exception error)
            {
                Log.Warning("Audio capture failed (" + (source.Loopback ? "speakers" : "microphone") + ").", error);
            }
            finally
            {
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (comInitialized) WasapiInterop.CoUninitialize();
            }
        }

        private void RaiseBlock(AudioBlock block)
        {
            try
            {
                BlockAvailable?.Invoke(this, new AudioBlockEventArgs(block));
            }
            catch (Exception error)
            {
                Log.Warning("An audio block handler failed.", error);
            }
        }

        // Sums whatever sources are running into one 10 ms block at a time.
        // A source with nothing covering the current window contributes
        // silence; a source whose device died is treated the same way so a
        // broken microphone can never stall desktop recording.
        private void MixLoop()
        {
            List<Source> snapshot;
            lock (_gate) snapshot = new List<Source>(_sources);
            if (snapshot.Count == 0) return;

            var states = new List<MixState>();
            foreach (var source in snapshot) states.Add(new MixState(source));

            const int framesPerBlock = AudioBlock.SampleRate / 100; // 10 ms
            var window = TimeSpan.FromSeconds(0.010);
            TimeSpan nextOutput = TimeSpan.MinValue;

            while (!_stopping)
            {
                bool anyReady = false;
                bool waiting = false;
                TimeSpan earliest = TimeSpan.MaxValue;

                foreach (var state in states)
                {
                    if (state.EnsureCurrent())
                    {
                        anyReady = true;
                        var start = state.Current.Timestamp + TimeSpan.FromSeconds(state.OffsetBytes / (double)AudioBlock.BytesPerSecond);
                        if (start < earliest) earliest = start;
                    }
                    else if (state.SourceAlive())
                    {
                        waiting = true;
                    }
                }

                if (!anyReady)
                {
                    if (states.TrueForAll(s => !s.SourceAlive())) break;
                    Thread.Sleep(4);
                    continue;
                }
                if (waiting)
                {
                    Thread.Sleep(4);
                    continue;
                }

                var outputStart = nextOutput == TimeSpan.MinValue ? earliest : nextOutput;
                if (outputStart < earliest) outputStart = earliest;
                var outputEnd = outputStart + window;

                var mixed = new short[framesPerBlock * AudioBlock.Channels];

                foreach (var state in states)
                {
                    while (state.Current != null)
                    {
                        var blockStart = state.Current.Timestamp;
                        var blockEnd = blockStart + state.Current.Duration;
                        if (blockEnd <= outputStart)
                        {
                            state.Advance();
                            continue;
                        }
                        if (blockStart >= outputEnd) break;

                        var overlapStart = blockStart > outputStart ? blockStart : outputStart;
                        var overlapEnd = blockEnd < outputEnd ? blockEnd : outputEnd;
                        int byteOffset = state.OffsetBytes +
                            (int)Math.Round((overlapStart - blockStart).TotalSeconds * AudioBlock.BytesPerSecond);
                        int byteCount = (int)Math.Round((overlapEnd - overlapStart).TotalSeconds * AudioBlock.BytesPerSecond);
                        byteOffset &= ~3;
                        byteCount &= ~3;
                        byteCount = Math.Min(byteCount, state.Current.Data.Length - byteOffset);
                        if (byteCount > 0)
                        {
                            int targetFrame = (int)Math.Round((overlapStart - outputStart).TotalSeconds * AudioBlock.SampleRate);
                            int targetSample = targetFrame * AudioBlock.Channels;
                            int samples = byteCount / 2;
                            for (int i = 0; i < samples; i++)
                            {
                                int target = targetSample + i;
                                if (target < 0 || target >= mixed.Length) break;
                                int value = BitConverter.ToInt16(state.Current.Data, byteOffset + i * 2);
                                int sum = mixed[target] + value;
                                if (sum > short.MaxValue) sum = short.MaxValue;
                                if (sum < short.MinValue) sum = short.MinValue;
                                mixed[target] = (short)sum;
                            }
                        }

                        state.ConsumeUntil(overlapEnd);
                        break;
                    }
                }

                var pcm = new byte[mixed.Length * 2];
                Buffer.BlockCopy(mixed, 0, pcm, 0, pcm.Length);
                RaiseBlock(new AudioBlock(pcm, outputStart, window));
                nextOutput = outputEnd;
            }
        }

        private sealed class MixState
        {
            public MixState(Source source)
            {
                Source = source;
            }

            public Source Source { get; }
            public AudioBlock Current { get; private set; }
            public int OffsetBytes { get; private set; }

            public bool SourceAlive()
            {
                return Source.Thread != null && Source.Thread.IsAlive;
            }

            public bool EnsureCurrent()
            {
                if (Current != null) return true;
                if (Source.Pending.TryDequeue(out var block))
                {
                    Current = block;
                    OffsetBytes = 0;
                    return true;
                }
                return false;
            }

            public void Advance()
            {
                Current = null;
                OffsetBytes = 0;
                EnsureCurrent();
            }

            public void ConsumeUntil(TimeSpan when)
            {
                if (Current == null) return;
                var blockEnd = Current.Timestamp + Current.Duration;
                if (when >= blockEnd)
                {
                    Advance();
                    return;
                }
                OffsetBytes = (int)Math.Round((when - Current.Timestamp).TotalSeconds * AudioBlock.BytesPerSecond) & ~3;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private sealed class Source
        {
            public Source(bool loopback, double gain, Func<TimeSpan> clock, string deviceId)
            {
                Loopback = loopback;
                Gain = gain;
                Clock = clock;
                DeviceId = deviceId ?? string.Empty;
            }

            public bool Loopback { get; }
            public string DeviceId { get; }
            public double Gain { get; }
            public Func<TimeSpan> Clock { get; }
            public Thread Thread { get; set; }
            public ConcurrentQueue<AudioBlock> Pending { get; } = new ConcurrentQueue<AudioBlock>();
        }
    }
}
