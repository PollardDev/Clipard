using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Clipard.Capture.Interop;
using Clipard.Core.Diagnostics;
using Clipard.Core.Models;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using D3D11Device = SharpDX.Direct3D11.Device;

namespace Clipard.Capture
{
    /// <summary>
    /// Owns one Windows.Graphics.Capture session. Frames arrive on a
    /// free-threaded WinRT callback, are copied to a staging texture, converted
    /// to NV12, and handed to the subscriber. All GPU and WinRT objects live
    /// and die under one lock.
    /// </summary>
    public sealed class GraphicsCaptureService : IDisposable
    {
        private readonly object _gate = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private D3D11Device _device;
        private DeviceContext _context;
        private IDirect3DDevice _winRtDevice;
        private GraphicsCaptureItem _item;
        private Direct3D11CaptureFramePool _framePool;
        private GraphicsCaptureSession _session;
        private Texture2D _staging;
        private FrameBufferPool _bufferPool;
        private CaptureTargetInfo _target;
        private int _width;
        private int _height;
        private bool _running;
        private bool _disposed;

        private TimeSpan _lastTimestamp = TimeSpan.MinValue;
        private long _frameCount;
        private double _latencyEmaMs;
        private long _droppedFrames;

        // Capture cadence + colour conversion, fixed when the session starts.
        private int _targetFrameRate;
        private ColorSpace _colorSpace = ColorSpace.BT709;
        private ColorRange _colorRange = ColorRange.Limited;
        private ColorFormat _colorFormat = ColorFormat.NV12;
        private double _lastMediaSeconds = double.NegativeInfinity;
        // Media-time deadline for the next frame we keep. Advancing this by
        // exactly one target interval (instead of measuring from the last kept
        // frame) keeps the average on target on non-60 Hz displays: on a
        // 99 Hz source the old 0.9 x interval rule locked onto every second
        // frame and delivered 49.5 fps instead of 60.
        private double _nextDueMediaSeconds = double.NegativeInfinity;

        // Rolling two-second window of emitted-frame arrival times. The old
        // one-second block counter only updated when a frame arrived, so the
        // meter froze at a stale value and then jumped when frames resumed;
        // computing from this window in GetSnapshot decays smoothly instead.
        private readonly System.Collections.Generic.Queue<double> _arrivalTimes =
            new System.Collections.Generic.Queue<double>();
        private double _fpsWindowStart;

        public event EventHandler<VideoFrameEventArgs> FrameArrived;
        public event EventHandler<CaptureErrorEventArgs> CaptureError;
        public event EventHandler Stopped;

        public bool IsRunning
        {
            get { lock (_gate) return _running; }
        }

        public CaptureTargetInfo Target
        {
            get { lock (_gate) return _target; }
        }

        /// <summary>Elapsed time on the capture clock; video frame timestamps use this.</summary>
        public TimeSpan ClockElapsed => _clock.Elapsed;

        public int FrameWidth { get { lock (_gate) return _width; } }
        public int FrameHeight { get { lock (_gate) return _height; } }

        public static bool IsSupported()
        {
            try
            {
                return GraphicsCaptureSession.IsSupported();
            }
            catch (Exception error)
            {
                Log.Warning("Windows.Graphics.Capture support check failed.", error);
                return false;
            }
        }

        public void Start(CaptureTargetInfo target, CaptureSettings settings)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (settings == null) settings = new CaptureSettings();

            lock (_gate)
            {
                ThrowIfDisposed();
                if (_running) StopCore(raiseEvent: false);

                _target = target;
                try
                {
                    if (!GraphicsCaptureSession.IsSupported())
                    {
                        throw new PlatformNotSupportedException(
                            "Windows.Graphics.Capture is not available on this Windows version.");
                    }

                    _device = CreateDevice();
                    _context = _device.ImmediateContext;

                    using (var dxgiDevice = _device.QueryInterface<SharpDX.DXGI.Device>())
                    {
                        _winRtDevice = WinRtInterop.CreateWinRtDevice(dxgiDevice);
                    }

                    _item = target.Kind == CaptureSourceKind.Monitor
                        ? WinRtInterop.CreateItemForMonitor(new IntPtr(long.Parse(target.Id)))
                        : WinRtInterop.CreateItemForWindow(new IntPtr(long.Parse(target.Id)));

                    _item.Closed += OnItemClosed;

                    var size = _item.Size;
                    _width = Math.Max(2, size.Width & ~1);
                    _height = Math.Max(2, size.Height & ~1);
                    _bufferPool = new FrameBufferPool(VideoFrame.Nv12Size(_width, _height));

                    // The frame pool must be created with the even, processed size
                    // so frame content sizes line up with the buffer/frame dims.
                    var poolSize = new Windows.Graphics.SizeInt32 { Width = _width, Height = _height };

                    // Six buffers (was three): under game load the callback
                    // can be delayed past a vsync, and a deeper pool absorbs
                    // that instead of Windows dropping frames at the source.
                    _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                        _winRtDevice,
                        DirectXPixelFormat.B8G8R8A8UIntNormalized,
                        6,
                        poolSize);
                    _framePool.FrameArrived += OnFrameArrived;

                    _session = _framePool.CreateCaptureSession(_item);
                    TryApplySessionOptions(settings);

                    _targetFrameRate = settings.TargetFrameRate;
                    _colorSpace = settings.ColorSpace;
                    _colorRange = settings.ColorRange;
                    _colorFormat = settings.ColorFormat;
                    _lastMediaSeconds = double.NegativeInfinity;
                    _nextDueMediaSeconds = double.NegativeInfinity;

                    _lastTimestamp = TimeSpan.MinValue;
                    _arrivalTimes.Clear();
                    _fpsWindowStart = _clock.Elapsed.TotalSeconds;
                    _frameCount = 0;
                    _droppedFrames = 0;

                    _session.StartCapture();
                    _running = true;
                    Log.Info("Capture started: " + target.Title + " (" + _width + "x" + _height + ").");
                }
                catch
                {
                    StopCore(raiseEvent: false);
                    throw;
                }
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (_running) StopCore(raiseEvent: true);
            }
        }

        private void StopCore(bool raiseEvent)
        {
            _running = false;

            try
            {
                if (_session != null)
                {
                    _session.Dispose();
                    _session = null;
                }
            }
            catch (Exception error) { Log.Debug("Capture session dispose: " + error.Message); }

            try
            {
                if (_framePool != null)
                {
                    _framePool.FrameArrived -= OnFrameArrived;
                    _framePool.Dispose();
                    _framePool = null;
                }
            }
            catch (Exception error) { Log.Debug("Frame pool dispose: " + error.Message); }

            try
            {
                if (_item != null)
                {
                    _item.Closed -= OnItemClosed;
                    _item = null;
                }
            }
            catch (Exception error) { Log.Debug("Capture item dispose: " + error.Message); }

            try
            {
                _staging?.Dispose();
                _staging = null;
            }
            catch (Exception error) { Log.Debug("Staging texture dispose: " + error.Message); }

            try
            {
                _context?.Dispose();
                _context = null;
            }
            catch (Exception error) { Log.Debug("Device context dispose: " + error.Message); }

            try
            {
                _device?.Dispose();
                _device = null;
            }
            catch (Exception error) { Log.Debug("D3D device dispose: " + error.Message); }

            if (_winRtDevice != null)
            {
                try { Marshal.ReleaseComObject(_winRtDevice); }
                catch { /* The RCW may already be gone. */ }
                _winRtDevice = null;
            }

            _bufferPool = null;
            _target = null;

            if (raiseEvent)
            {
                Log.Info("Capture stopped.");
            }
        }

        private static D3D11Device CreateDevice()
        {
            try
            {
                return new D3D11Device(
                    SharpDX.Direct3D.DriverType.Hardware,
                    DeviceCreationFlags.BgraSupport,
                    SharpDX.Direct3D.FeatureLevel.Level_11_1,
                    SharpDX.Direct3D.FeatureLevel.Level_11_0,
                    SharpDX.Direct3D.FeatureLevel.Level_10_1,
                    SharpDX.Direct3D.FeatureLevel.Level_10_0);
            }
            catch (SharpDX.SharpDXException)
            {
                // Windows 7 and some drivers do not expose feature level 11.1.
                return new D3D11Device(
                    SharpDX.Direct3D.DriverType.Hardware,
                    DeviceCreationFlags.BgraSupport,
                    SharpDX.Direct3D.FeatureLevel.Level_11_0,
                    SharpDX.Direct3D.FeatureLevel.Level_10_1,
                    SharpDX.Direct3D.FeatureLevel.Level_10_0);
            }
        }

        private void TryApplySessionOptions(CaptureSettings settings)
        {
            try { _session.IsCursorCaptureEnabled = settings.CaptureCursor; }
            catch (Exception error) { Log.Debug("Cursor capture option not supported: " + error.Message); }

            try { _session.IsBorderRequired = settings.CaptureBorder; }
            catch (Exception error) { Log.Debug("Border option not supported: " + error.Message); }
        }

        private void OnItemClosed(GraphicsCaptureItem sender, object args)
        {
            try
            {
                Stop();
                Stopped?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception error)
            {
                Log.Warning("Capture item closed with an error.", error);
            }
        }

        private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            VideoFrame output = null;
            Exception failure = null;

            lock (_gate)
            {
                if (!_running || _disposed) return;

                var started = _clock.Elapsed;
                try
                {
                    using (var frame = sender.TryGetNextFrame())
                    {
                        if (frame == null) return;

                        var content = frame.ContentSize;
                        if (content.Width <= 0 || content.Height <= 0) return;
                        if (content.Width % 2 != 0 || content.Height % 2 != 0) return; // NV12 needs even dimensions

                        int width = content.Width & ~1;
                        int height = content.Height & ~1;
                        if (width != _width || height != _height)
                        {
                            RecreatePool(content);
                            // Adopt the new size and keep this frame: dropping
                            // every frame of a resized capture starved the
                            // replay buffer and collapsed the frame rate.
                            if (_width != width || _height != height) return;
                        }

                        // Cadence cap (OBS-style FPS): when the source runs faster
                        // than the target rate, skip the frame before any GPU
                        // readback or colour conversion. A deadline scheduler
                        // that advances one interval per kept frame averages the
                        // exact target rate on any refresh rate (60 Hz, 99 Hz,
                        // 120 Hz, 144 Hz); the old "since the last kept frame"
                        // check quantised a 99 Hz source down to 49.5 fps.
                        if (_targetFrameRate > 0)
                        {
                            double mediaSeconds = frame.SystemRelativeTime.TotalSeconds;
                            // A missing or frozen source timestamp must not
                            // starve capture; only pace monotonically rising time.
                            if (double.IsNegativeInfinity(_lastMediaSeconds) || mediaSeconds > _lastMediaSeconds)
                            {
                                double interval = 1.0 / _targetFrameRate;
                                if (double.IsNegativeInfinity(_nextDueMediaSeconds))
                                {
                                    _nextDueMediaSeconds = mediaSeconds;
                                }
                                // A small early tolerance absorbs compositor
                                // jitter without letting a fast source pass two
                                // frames back to back.
                                if (mediaSeconds < _nextDueMediaSeconds - interval * 0.35)
                                {
                                    _lastMediaSeconds = mediaSeconds;
                                    return;
                                }
                                _nextDueMediaSeconds += interval;
                                // After a stall, resynchronise instead of trying
                                // to catch up with a burst of frames.
                                if (mediaSeconds > _nextDueMediaSeconds + interval)
                                {
                                    _nextDueMediaSeconds = mediaSeconds + interval;
                                }
                            }
                            _lastMediaSeconds = mediaSeconds;
                        }

                        IntPtr texturePtr = WinRtInterop.GetDxgiInterface(
                            frame.Surface,
                            DxgiInterfaceIds.Texture2D);
                        using (var texture = new Texture2D(texturePtr))
                        {
                            EnsureStaging(texture.Description);
                            _context.CopyResource(texture, _staging);

                                var box = _context.MapSubresource(
                                    _staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                                try
                                {
                                    var buffer = _bufferPool.Rent();
                                    Nv12Converter.ConvertBgraToFrame(
                                        box.DataPointer,
                                        box.RowPitch,
                                        buffer,
                                        _width,
                                        _height,
                                        _colorSpace,
                                        _colorRange,
                                        _colorFormat);

                                    var now = _clock.Elapsed;
                                    var duration = _lastTimestamp == TimeSpan.MinValue
                                        ? TimeSpan.FromMilliseconds(16.7)
                                        : now - _lastTimestamp;
                                    if (duration < TimeSpan.FromMilliseconds(1)) duration = TimeSpan.FromMilliseconds(1);
                                    if (duration > TimeSpan.FromMilliseconds(500)) duration = TimeSpan.FromMilliseconds(500);
                                    _lastTimestamp = now;

                                    output = new VideoFrame(buffer, _width, _height, now, duration, _bufferPool, _colorFormat);
                                }
                                finally
                                {
                                    _context.UnmapSubresource(_staging, 0);
                                }
                        }
                    }

                    _frameCount++;
                    var latency = (_clock.Elapsed - started).TotalMilliseconds;
                    _latencyEmaMs = _latencyEmaMs == 0 ? latency : _latencyEmaMs * 0.9 + latency * 0.1;

                    var seconds = _clock.Elapsed.TotalSeconds;
                    _arrivalTimes.Enqueue(seconds);
                    while (_arrivalTimes.Count > 0 && seconds - _arrivalTimes.Peek() > 2.0)
                    {
                        _arrivalTimes.Dequeue();
                    }
                    while (_arrivalTimes.Count > 480)
                    {
                        _arrivalTimes.Dequeue();
                    }
                }
                catch (Exception error)
                {
                    failure = error;
                    _droppedFrames++;
                }
            }

            if (output != null)
            {
                try
                {
                    FrameArrived?.Invoke(this, new VideoFrameEventArgs(output));
                }
                catch (Exception error)
                {
                    output.Dispose();
                    failure = failure ?? error;
                }
            }

            if (failure != null)
            {
                Log.Error("Capture frame failed.", failure);
                CaptureError?.Invoke(this, new CaptureErrorEventArgs(failure));
            }
        }

        private void RecreatePool(Windows.Graphics.SizeInt32 content)
        {
            try
            {
                int width = Math.Max(2, content.Width & ~1);
                int height = Math.Max(2, content.Height & ~1);
                if (width == _width && height == _height) return;

                Log.Info("Capture size changed to " + width + "x" + height + ".");

                _staging?.Dispose();
                _staging = null;

                _width = width;
                _height = height;
                _bufferPool = new FrameBufferPool(VideoFrame.Nv12Size(_width, _height));
                _framePool.Recreate(
                    _winRtDevice,
                    DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    6,
                    content);
            }
            catch (Exception error)
            {
                Log.Warning("Could not resize the capture pool.", error);
            }
        }

        private void EnsureStaging(Texture2DDescription source)
        {
            if (_staging != null &&
                _staging.Description.Width == source.Width &&
                _staging.Description.Height == source.Height)
            {
                return;
            }

            _staging?.Dispose();
            // NV12 needs even dimensions; use the source size as given.
            _staging = new Texture2D(_device, new Texture2DDescription
            {
                Width = source.Width,
                Height = source.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                BindFlags = BindFlags.None,
                CpuAccessFlags = CpuAccessFlags.Read,
                OptionFlags = ResourceOptionFlags.None
            });
        }

        public PerformanceSnapshot GetSnapshot()
        {
            lock (_gate)
            {
                return new PerformanceSnapshot
                {
                    TargetFps = _targetFrameRate,
                    CaptureFps = Math.Round(ComputeCaptureFps(), 1),
                    DroppedFrames = _droppedFrames,
                    AverageFrameLatencyMs = Math.Round(_latencyEmaMs, 2)
                };
            }
        }

        // Caller holds _gate. Frames in the trailing two-second window divided
        // by the window length actually observed, so the value decays toward
        // zero during a stall instead of freezing at the last block average.
        private double ComputeCaptureFps()
        {
            if (_arrivalTimes.Count < 2) return 0;
            double now = _clock.Elapsed.TotalSeconds;
            while (_arrivalTimes.Count > 0 && now - _arrivalTimes.Peek() > 2.0)
            {
                _arrivalTimes.Dequeue();
            }
            if (_arrivalTimes.Count < 2) return 0;

            double window = Math.Min(2.0, now - _fpsWindowStart);
            if (window < 0.25)
            {
                double span = _arrivalTimes.Peek() == 0 ? 0 : now - _arrivalTimes.Peek();
                return span > 0 ? (_arrivalTimes.Count - 1) / span : 0;
            }
            return _arrivalTimes.Count / window;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                StopCore(raiseEvent: false);
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GraphicsCaptureService));
        }
    }

    public sealed class VideoFrameEventArgs : EventArgs
    {
        public VideoFrameEventArgs(VideoFrame frame)
        {
            Frame = frame;
        }

        /// <summary>The subscriber owns this frame and must dispose it.</summary>
        public VideoFrame Frame { get; }
    }

    public sealed class CaptureErrorEventArgs : EventArgs
    {
        public CaptureErrorEventArgs(Exception error)
        {
            Error = error;
        }

        public Exception Error { get; }
    }
}
