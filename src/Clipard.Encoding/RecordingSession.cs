using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Clipard.Capture;
using Clipard.Capture.Audio;
using Clipard.Core.Diagnostics;

namespace Clipard.Encoding
{
    public sealed class RecordingResult
    {
        public string Path { get; set; }
        public long FramesWritten { get; set; }
        public long FramesDropped { get; set; }
        public TimeSpan Duration { get; set; }
        public bool HasAudio { get; set; }
        public long AudioBlocksWritten { get; set; }
    }

    /// <summary>
    /// Live recording: the capture callback only enqueues a frame, while a
    /// dedicated writer thread feeds the encoder. The queue is deliberately
    /// small; under overload the oldest incoming frames are dropped and
    /// counted rather than letting memory grow.
    /// </summary>
    public sealed class RecordingSession : IDisposable
    {
        private readonly BlockingCollection<VideoFrame> _queue;
        private readonly BlockingCollection<AudioBlock> _audioQueue;
        private readonly Task _audioWriterTask;

        // Live recording must hold MFStartup for its whole lifetime. The clip
        // exporter wraps its own scope, but this path never did, so creating
        // the Sink Writer failed with MF_E_INVALIDREQUEST ("Shutdown() has
        // been called") and Record could never start. Verified live.
        private readonly MediaFoundationScope _mfScope;
        private readonly Mp4Encoder _encoder;
        private readonly EncoderConfiguration _configuration;
        private readonly Task _writerTask;
        private readonly string _path;
        private readonly object _gate = new object();

        private long _written;
        private long _dropped;
        private long _audioDropped;
        private Exception _failure;
        private bool _stopping;
        private bool _disposed;

        public RecordingSession(string path, EncoderConfiguration configuration, bool preferHardware)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _mfScope = new MediaFoundationScope();
            // 32 frames of slack (was 16) so a brief encoder stall under
            // game/GPU load does not immediately drop captured frames.
            _queue = new BlockingCollection<VideoFrame>(new ConcurrentQueue<VideoFrame>(), 32);
            _audioQueue = new BlockingCollection<AudioBlock>(new ConcurrentQueue<AudioBlock>(), 300);
            // Live recording is saved to a file, not played live, so use the
            // encoder's full-quality mode (like clip export). The previous
            // low-latency default trades sharpness for latency nobody needs
            // here, which contributed to blocky-looking recordings.
            _encoder = new Mp4Encoder(path, configuration, preferHardware, lowLatency: false);
            _writerTask = Task.Factory.StartNew(WriteLoop, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _audioWriterTask = Task.Factory.StartNew(WriteAudioLoop, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public string Path => _path;
        public bool HasAudio => _encoder.HasAudio;
        public long AudioBlocksWritten => _encoder.AudioBlocksWritten;
        public long FramesWritten => Interlocked.Read(ref _written);
        public long FramesDropped => Interlocked.Read(ref _dropped);

        public TimeSpan Duration
        {
            get
            {
                try { return _encoder.Duration; }
                catch { return TimeSpan.Zero; }
            }
        }

        public void Enqueue(VideoFrame frame)
        {
            if (frame == null) return;

            lock (_gate)
            {
                if (_stopping || _disposed)
                {
                    frame.Dispose();
                    return;
                }

                if (!_queue.TryAdd(frame))
                {
                    Interlocked.Increment(ref _dropped);
                    frame.Dispose();
                }
            }
        }

        /// <summary>Queues one mixed audio block. Dropped silently when the queue is full.</summary>
        public void EnqueueAudio(AudioBlock block)
        {
            if (block == null || !_encoder.HasAudio) return;

            lock (_gate)
            {
                if (_stopping || _disposed) return;
                if (!_audioQueue.TryAdd(block))
                {
                    Interlocked.Increment(ref _audioDropped);
                }
            }
        }

        private void WriteLoop()
        {
            try
            {
                byte[] scratch = null;
                int targetWidth = _configuration.Width;
                int targetHeight = _configuration.Height;

                foreach (var frame in _queue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (_failure == null)
                        {
                            if (frame.Width != targetWidth || frame.Height != targetHeight
                                || frame.ColorFormat != _configuration.ColorFormat)
                            {
                                if (scratch == null) scratch = new byte[targetWidth * targetHeight * 3 / 2];
                                Nv12Scaler.Resize(frame.Data, frame.Width, frame.Height, frame.ColorFormat,
                                    scratch, targetWidth, targetHeight,
                                    _configuration.ColorFormat, _configuration.DownscaleFilter);
                                _encoder.WriteFrame(scratch, targetWidth, targetHeight,
                                    frame.Timestamp, frame.Duration);
                            }
                            else
                            {
                                _encoder.WriteFrame(frame);
                            }
                            Interlocked.Increment(ref _written);
                        }
                    }
                    catch (Exception error)
                    {
                        _failure = error;
                        Log.Error("Recording writer failed.", error);
                    }
                    finally
                    {
                        frame.Dispose();
                    }
                }
            }
            catch (Exception error)
            {
                _failure = _failure ?? error;
            }
        }

        private void WriteAudioLoop()
        {
            try
            {
                foreach (var block in _audioQueue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (_failure == null)
                        {
                            _encoder.WriteAudio(block);
                        }
                    }
                    catch (Exception error)
                    {
                        _failure = _failure ?? error;
                        Log.Error("Recording audio writer failed.", error);
                    }
                }
            }
            catch (Exception error)
            {
                _failure = _failure ?? error;
            }
        }

        public RecordingResult Stop()
        {
            lock (_gate)
            {
                if (_stopping) throw new InvalidOperationException("Recording is already stopping.");
                _stopping = true;
                _queue.CompleteAdding();
                _audioQueue.CompleteAdding();
            }

            _writerTask.Wait();
            try { _audioWriterTask.Wait(); } catch (Exception error) { _failure = _failure ?? error; }

            if (_failure != null)
            {
                _encoder.Dispose();
                throw new InvalidOperationException("Recording failed: " + _failure.Message, _failure);
            }

            _encoder.FinalizeFile();
            Log.Info("Recording finished: " + FramesWritten + " frames written, " + FramesDropped + " dropped, " +
                     AudioBlocksWritten + " audio blocks (" + _audioDropped + " dropped), " +
                     _encoder.Duration.TotalSeconds.ToString("0.0") + " s.");
            return new RecordingResult
            {
                Path = _path,
                FramesWritten = FramesWritten,
                FramesDropped = FramesDropped,
                Duration = _encoder.Duration,
                HasAudio = _encoder.HasAudio,
                AudioBlocksWritten = AudioBlocksWritten
            };
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                if (!_stopping)
                {
                    _stopping = true;
                    try { _queue.CompleteAdding(); } catch { }
                    try { _audioQueue.CompleteAdding(); } catch { }
                }
            }

            try { _writerTask.Wait(TimeSpan.FromSeconds(3)); } catch { }
            try { _audioWriterTask.Wait(TimeSpan.FromSeconds(3)); } catch { }

            while (_queue.TryTake(out var frame))
            {
                frame.Dispose();
            }

            _encoder.Dispose();
            _mfScope.Dispose();
            _queue.Dispose();
            _audioQueue.Dispose();
        }
    }
}
