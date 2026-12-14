using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Clipard.Capture;
using Clipard.Capture.Audio;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using Clipard.Core.Services;
using Clipard.Encoding;

namespace Clipard.App
{
    /// <summary>
    /// The brain between the WinForms pages and the capture/encode engines.
    /// It owns the live state (armed, recording, exporting), marshals engine
    /// events back to the UI thread, and keeps every disposable in one place.
    /// </summary>
    public sealed class StudioController : IDisposable
    {
        private readonly SettingsService _settings;
        private readonly GraphicsCaptureService _capture = new GraphicsCaptureService();
        private readonly ReplayBuffer _replay = new ReplayBuffer();
        private readonly AudioCaptureService _audio = new AudioCaptureService();
        private readonly AudioReplayBuffer _audioReplay = new AudioReplayBuffer();
        private readonly ClipExporter _exporter = new ClipExporter();
        private readonly SynchronizationContext _ui;

        private ClipLibrary _library;
        private RecordingSession _recording;
        private EncoderConfiguration _recordingConfiguration;
        private string _recordingPath;
        private CaptureTargetInfo _target;
        private bool _exporting;
        private bool _disposed;

        private DateTime _recordingStarted;
        private DateTime _lastRecordingSample;
        private long _lastRecordingFrames;
        private double _encodeFps;

        public StudioController(SettingsService settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _ui = SynchronizationContext.Current ?? new SynchronizationContext();
            _library = new ClipLibrary(_settings.Current.Output.Folder);
            ConfigureReplay();

            _capture.FrameArrived += OnFrameArrived;
            _audio.BlockAvailable += OnAudioBlock;
            _capture.CaptureError += OnCaptureError;
            _capture.Stopped += OnCaptureStopped;
            _settings.SettingsChanged += OnSettingsChanged;
        }

        public event EventHandler StateChanged;
        public event EventHandler<ClipInfo> ClipSaved;
        public event EventHandler<StudioErrorEventArgs> Error;
        public event EventHandler<double> ExportProgress;

        public AppSettings Settings => _settings.Current;
        public ClipLibrary Library => _library;
        public CaptureTargetInfo Target => _target;
        public bool IsCapturing => _capture.IsRunning;
        public bool IsRecording => Volatile.Read(ref _recording) != null;
        public bool IsExporting => _exporting;

        public int CaptureWidth => _capture.FrameWidth;
        public int CaptureHeight => _capture.FrameHeight;

        public EncoderPlan CurrentPlan => EncoderPlan.Create(_settings.Current.Encoding);

        public void StartCapture(CaptureTargetInfo target)
        {
            if (_disposed) return;
            if (target == null)
            {
                Report("Choose a window or display to capture first.");
                return;
            }
            if (IsRecording)
            {
                Report("Stop recording before changing the capture target.");
                return;
            }

            try
            {
                // Colour conversion is fixed for the session from the Encoding
                // (Video) settings, so buffered frames always match the encoder.
                var captureSettings = new CaptureSettings
                {
                    SourceKind = _settings.Current.Capture.SourceKind,
                    SourceId = _settings.Current.Capture.SourceId,
                    CaptureCursor = _settings.Current.Capture.CaptureCursor,
                    CaptureBorder = _settings.Current.Capture.CaptureBorder,
                    TargetFrameRate = _settings.Current.Capture.TargetFrameRate,
                    ColorSpace = _settings.Current.Encoding.ColorSpace,
                    // Limited always: written files carry no range label, and
                    // players assume Limited. A saved Full setting from an
                    // older version must not crush colours on playback.
                    ColorRange = ColorRange.Limited,
                    ColorFormat = _settings.Current.Encoding.ColorFormat
                };
                _capture.Start(target, captureSettings);
                _target = target;
                _replay.Clear();
                _audioReplay.Clear();
                ConfigureReplay();
                StartAudio();
                RaiseState();
            }
            catch (Exception error)
            {
                Log.Error("Could not start capture.", error);
                Report("Could not start capture: " + error.Message, error);
            }
        }

        public void StopCapture()
        {
            if (_disposed) return;

            if (IsRecording)
            {
                // Finalising the recording can take a moment; the user asked to stop everything.
                try
                {
                    StopRecordingAsync().GetAwaiter().GetResult();
                }
                catch (Exception error)
                {
                    Log.Warning("Recording did not stop cleanly.", error);
                }
            }

            _audio.Stop();
            _capture.Stop();
            _replay.Clear();
            _audioReplay.Clear();
            _target = null;
            RaiseState();
        }

        public async Task<ClipInfo> SaveClipAsync()
        {
            if (_disposed) return null;
            if (_exporting)
            {
                Report("A clip is already being saved.");
                return null;
            }

            var frames = _replay.Drain();
            if (frames.Count < 2)
            {
                foreach (var frame in frames) frame.Dispose();
                Report("Not enough gameplay is buffered yet. Start capture and wait a moment.");
                return null;
            }

            _exporting = true;
            PlayClipSound();
            RaiseState();

            var settings = _settings.Current.Clone();
            var plan = EncoderPlan.Create(settings.Encoding);
            var configuration = BuildConfiguration(frames[0].Width, frames[0].Height, settings.Encoding, plan);
            var path = BuildOutputPath();

            // Sound for the same stretch of time as the drained frames. The
            // buffer pads with silence where it does not reach back far enough.
            byte[] clipAudio = null;
            var audioStart = frames[0].Timestamp;
            if (configuration.AudioEnabled && settings.Audio.AudioInClips)
            {
                var last = frames[frames.Count - 1];
                clipAudio = _audioReplay.Slice(frames[0].Timestamp, last.Timestamp + last.Duration);
                if (clipAudio == null || clipAudio.Length == 0)
                {
                    configuration.AudioEnabled = false;
                    clipAudio = null;
                }
            }
            else
            {
                configuration.AudioEnabled = false;
            }

            try
            {
                var progress = new Progress<double>(value => ExportProgress?.Invoke(this, value));
                var result = await _exporter.ExportAsync(
                    frames, path, configuration, plan.PreferHardware, progress, CancellationToken.None,
                    clipAudio, audioStart);

                var info = new ClipInfo
                {
                    FilePath = path,
                    FileName = Path.GetFileNameWithoutExtension(path),
                    CreatedAt = DateTime.Now,
                    SizeBytes = new FileInfo(path).Length,
                    DurationSeconds = result.Duration.TotalSeconds,
                    Width = configuration.Width,
                    Height = configuration.Height,
                    Codec = configuration.Codec
                };
                _library.WriteSidecar(info);
                ClipSaved?.Invoke(this, info);
                Log.Info("Clip saved: " + path + " (" + result.Frames + " frames).");
                return info;
            }
            catch (Exception error)
            {
                Log.Error("Clip export failed.", error);
                TryDelete(path);
                Report("Could not save the clip: " + error.Message, error);
                return null;
            }
            finally
            {
                foreach (var frame in frames) frame.Dispose();
                _exporting = false;
                RaiseState();
            }
        }

        public void StartRecording()
        {
            if (_disposed) return;
            if (!IsCapturing)
            {
                Report("Start capture before recording.");
                return;
            }
            if (IsRecording)
            {
                return;
            }

            var settings = _settings.Current.Clone();
            var plan = EncoderPlan.Create(settings.Encoding);
            var configuration = BuildConfiguration(_capture.FrameWidth, _capture.FrameHeight, settings.Encoding, plan);
            var path = BuildOutputPath();

            try
            {
                var session = new RecordingSession(path, configuration, plan.PreferHardware);
                _recordingConfiguration = configuration;
                _recordingPath = path;
                _recordingStarted = DateTime.UtcNow;
                _lastRecordingSample = _recordingStarted;
                _lastRecordingFrames = 0;
                _encodeFps = 0;
                Volatile.Write(ref _recording, session);
                _replay.Clear();
                _audioReplay.Clear();
                PlayClipSound();
                RaiseState();
                Log.Info("Recording started: " + path);
            }
            catch (Exception error)
            {
                Log.Error("Could not start recording.", error);
                Report("Could not start recording: " + error.Message, error);
            }
        }

        public async Task<ClipInfo> StopRecordingAsync()
        {
            var session = Interlocked.Exchange(ref _recording, null);
            if (session == null) return null;

            var path = _recordingPath;
            var configuration = _recordingConfiguration;

            try
            {
                var result = await Task.Run(() => session.Stop());
                session.Dispose();

                if (result.FramesWritten < 1)
                {
                    TryDelete(path);
                    Report("Nothing was recorded, so no file was kept.");
                    return null;
                }

                var info = new ClipInfo
                {
                    FilePath = path,
                    FileName = Path.GetFileNameWithoutExtension(path),
                    CreatedAt = DateTime.Now,
                    SizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0,
                    DurationSeconds = result.Duration.TotalSeconds,
                    Width = configuration?.Width ?? 0,
                    Height = configuration?.Height ?? 0,
                    Codec = configuration?.Codec ?? VideoCodec.H264
                };
                _library.WriteSidecar(info);
                ClipSaved?.Invoke(this, info);
                Log.Info("Recording saved: " + path);
                return info;
            }
            catch (Exception error)
            {
                session.Dispose();
                TryDelete(path);
                Log.Error("Recording failed.", error);
                Report("Recording failed: " + error.Message, error);
                return null;
            }
            finally
            {
                _recordingPath = null;
                _recordingConfiguration = null;
                RaiseState();
            }
        }

        public PerformanceSnapshot GetSnapshot()
        {
            var snapshot = _capture.GetSnapshot();
            var recording = Volatile.Read(ref _recording);

            snapshot.TargetFps = _settings.Current.Capture.TargetFrameRate;
            snapshot.BufferSeconds = recording != null
                ? recording.Duration.TotalSeconds
                : _replay.BufferedSeconds;
            snapshot.BufferMemoryMb = _replay.MemoryBytes / (1024.0 * 1024.0);
            snapshot.ProcessMemoryMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
            snapshot.EncodeFps = UpdateEncodeRate(recording);
            return snapshot;
        }

        private double UpdateEncodeRate(RecordingSession recording)
        {
            if (recording == null)
            {
                _encodeFps = 0;
                return 0;
            }

            var now = DateTime.UtcNow;
            var elapsed = (now - _lastRecordingSample).TotalSeconds;
            if (elapsed >= 0.75)
            {
                long frames = recording.FramesWritten;
                _encodeFps = (frames - _lastRecordingFrames) / elapsed;
                _lastRecordingFrames = frames;
                _lastRecordingSample = now;
            }
            return _encodeFps;
        }

        public string HotkeyText => Hotkeys.Format(_settings.Current.Ui.ClipHotkeyModifiers, _settings.Current.Ui.ClipHotkeyKey);
        public string RecordHotkeyText => Hotkeys.Format(_settings.Current.Ui.RecordHotkeyModifiers, _settings.Current.Ui.RecordHotkeyKey);

        /// <summary>Plays the configured clip sound. ClipSounds never throws.</summary>
        public void PlayClipSound()
        {
            var ui = _settings.Current.Ui;
            ClipSounds.Play(ui.ClipSound, ui.ClipSoundVolumePercent);
        }

        public void RememberTarget(CaptureTargetInfo target)
        {
            if (target == null) return;
            _settings.Update(settings =>
            {
                settings.Capture.SourceId = target.Id;
                settings.Capture.SourceKind = target.Kind;
            });
        }

        public void OpenOutputFolder()
        {
            try
            {
                Directory.CreateDirectory(_settings.Current.Output.Folder);
                Process.Start(new ProcessStartInfo
                {
                    FileName = _settings.Current.Output.Folder,
                    UseShellExecute = true
                });
            }
            catch (Exception error)
            {
                Report("Could not open the output folder: " + error.Message, error);
            }
        }

        public void DeleteClip(ClipInfo info)
        {
            try
            {
                _library.Delete(info);
                Log.Info("Clip deleted: " + info.FilePath);
            }
            catch (Exception error)
            {
                Report("Could not delete the clip: " + error.Message, error);
            }
        }

        private EncoderConfiguration BuildConfiguration(int sourceWidth, int sourceHeight, EncodingSettings settings, EncoderPlan plan)
        {
            int width, height;
            if (settings.OutputWidth > 0 && settings.OutputHeight > 0 && sourceWidth > 0 && sourceHeight > 0)
            {
                // OBS-style output resolution: fit the source inside the chosen
                // output box, keeping aspect ratio, never distorting it.
                // Never enlarge: if the box is bigger than the capture (say a
                // 720p game window with a 1920x1080 preset), output stays at
                // the native capture size. Enlarging adds no detail and just
                // makes the clip look soft/pixelly when played back.
                double fit = Math.Min(1.0, Math.Min(settings.OutputWidth / (double)sourceWidth,
                                      settings.OutputHeight / (double)sourceHeight));
                width = Even(Math.Max(2, (int)Math.Round(sourceWidth * fit)));
                height = Even(Math.Max(2, (int)Math.Round(sourceHeight * fit)));
            }
            else
            {
                int scale = Math.Max(25, Math.Min(100, settings.ResolutionScalePercent));
                width = Even(Math.Max(2, sourceWidth * scale / 100));
                height = Even(Math.Max(2, sourceHeight * scale / 100));
            }

            return new EncoderConfiguration
            {
                Width = width,
                Height = height,
                FrameRate = Math.Max(15, settings.FrameRate),
                BitrateKbps = settings.EffectiveBitrateKbps,
                KeyframeIntervalSeconds = settings.KeyframeIntervalSeconds,
                Codec = plan.Codec,
                ColorSpace = settings.ColorSpace,
                ColorRange = ColorRange.Limited, // see StartCapture: unlabelled files must be Limited
                ColorFormat = settings.ColorFormat,
                DownscaleFilter = settings.DownscaleFilter,
                AudioEnabled = AudioRequested,
                AudioBitrateKbps = _settings.Current.Audio.AudioBitrateKbps
            }.Validate();
        }

        /// <summary>One-line summary of the next clip's size, rate and colour, for the Home page.</summary>
        public string OutputSummary
        {
            get
            {
                var encoding = _settings.Current.Encoding;
                int sourceWidth = CaptureWidth > 0 ? CaptureWidth : 1920;
                int sourceHeight = CaptureHeight > 0 ? CaptureHeight : 1080;
                var config = BuildConfiguration(sourceWidth, sourceHeight, encoding, CurrentPlan);
                string space = encoding.ColorSpace == ColorSpace.BT601 ? "Rec.601" : "Rec.709";
                string range = "Limited";
                string format = encoding.ColorFormat == ColorFormat.I420 ? "I420" : "NV12";
                string audio = AudioRequested ? " · AAC audio" : " · no audio";
                return config.Width + " × " + config.Height + " · " + config.FrameRate + " fps · "
                    + space + " · " + range + " · " + format + audio;
            }
        }

        private static int Even(int value) => value % 2 == 0 ? value : value - 1;

        private string BuildOutputPath()
        {
            var output = _settings.Current.Output;
            try { Directory.CreateDirectory(output.Folder); } catch { }

            var name = (output.FileNamePattern ?? "Clipard {date} {time}")
                .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd"))
                .Replace("{time}", DateTime.Now.ToString("HH-mm-ss"));

            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '-');
            }
            if (string.IsNullOrWhiteSpace(name)) name = "Clipard " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");

            var path = Path.Combine(output.Folder, name + ".mp4");
            int suffix = 2;
            while (File.Exists(path))
            {
                path = Path.Combine(output.Folder, name + " (" + suffix++ + ").mp4");
            }
            return path;
        }

        private void ConfigureReplay()
        {
            var replay = _settings.Current.Replay;
            _replay.Configure(
                TimeSpan.FromSeconds(replay.BufferSeconds),
                replay.MemoryBudgetMb * 1024L * 1024L);
            _audioReplay.Configure(TimeSpan.FromSeconds(replay.BufferSeconds));
        }

        /// <summary>Whether the audio settings ask for a sound track at all.</summary>
        public bool AudioRequested
        {
            get
            {
                var audio = _settings.Current.Audio;
                return audio.Enabled && (audio.CaptureSystemAudio || audio.CaptureMicrophone);
            }
        }

        public bool IsAudioCapturing => _audio.IsRunning;

        private void StartAudio()
        {
            try
            {
                _audio.Stop();
                if (!AudioRequested) return;

                var audio = _settings.Current.Audio;
                var options = new AudioCaptureOptions
                {
                    Desktop = audio.CaptureSystemAudio,
                    Microphone = audio.CaptureMicrophone,
                    DesktopVolumePercent = audio.SystemVolumePercent,
                    MicrophoneVolumePercent = audio.MicrophoneVolumePercent,
                    DesktopDeviceId = audio.SystemAudioDevice,
                    MicrophoneDeviceId = audio.MicrophoneDevice
                };
                bool started = _audio.Start(options, () => _capture.ClockElapsed);
                Log.Info(started
                    ? "Audio capture started (system=" + options.Desktop + ", microphone=" + options.Microphone + ")."
                    : "Audio capture could not start; clips will be silent.");
            }
            catch (Exception error)
            {
                Log.Warning("Audio capture could not start; clips will be silent.", error);
            }
        }

        private void OnAudioBlock(object sender, AudioBlockEventArgs args)
        {
            var recording = Volatile.Read(ref _recording);
            if (recording != null)
            {
                recording.EnqueueAudio(args.Block);
            }
            else
            {
                _audioReplay.Push(args.Block);
            }
        }

        private void OnFrameArrived(object sender, VideoFrameEventArgs args)
        {
            var recording = Volatile.Read(ref _recording);
            if (recording != null)
            {
                recording.Enqueue(args.Frame);
            }
            else
            {
                _replay.Push(args.Frame);
            }
        }

        private void OnCaptureError(object sender, CaptureErrorEventArgs args)
        {
            Log.Error("Capture error.", args.Error);
            Report("Capture problem: " + args.Error.Message, args.Error);
        }

        private void OnCaptureStopped(object sender, EventArgs args)
        {
            _audio.Stop();
            _audioReplay.Clear();
            _target = null;
            RaiseState();
        }

        private void OnSettingsChanged(object sender, EventArgs args)
        {
            _library = new ClipLibrary(_settings.Current.Output.Folder);
            ConfigureReplay();
            // Audio toggles and volumes apply to the running capture at once.
            // While a recording is live, leave the running devices alone so
            // the file never gets a mid-stream format change.
            if (IsCapturing && !IsRecording) StartAudio();
            RaiseState();
        }

        private void Report(string message, Exception error = null)
        {
            Log.Warning(message, error);
            Raise(() => Error?.Invoke(this, new StudioErrorEventArgs(message, error)));
        }

        private void RaiseState()
        {
            Raise(() => StateChanged?.Invoke(this, EventArgs.Empty));
        }

        private void Raise(Action action)
        {
            if (_ui != null)
            {
                _ui.Post(_ => action(), null);
            }
            else
            {
                action();
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // A locked partial file is not worth another error dialog.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _settings.SettingsChanged -= OnSettingsChanged;
            _capture.FrameArrived -= OnFrameArrived;
            _audio.BlockAvailable -= OnAudioBlock;
            _capture.CaptureError -= OnCaptureError;
            _capture.Stopped -= OnCaptureStopped;

            var recording = Interlocked.Exchange(ref _recording, null);
            if (recording != null)
            {
                try { recording.Stop(); } catch { }
                recording.Dispose();
            }

            _audio.Dispose();
            _capture.Dispose();
            _replay.Clear();
            _audioReplay.Clear();
        }
    }

    public sealed class StudioErrorEventArgs : EventArgs
    {
        public StudioErrorEventArgs(string message, Exception error)
        {
            Message = message;
            Error = error;
        }

        public string Message { get; }
        public Exception Error { get; }
    }
}
