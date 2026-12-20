using Android.Media;
using System;
using System.Collections.Concurrent;
using System.Threading;

namespace DVBTTelevizor.MAUI.Platforms.Android
{
    /// <summary>
    /// Low-overhead native Android AudioTrack player for raw 16-bit PCM audio streams,
    /// avoiding LibVLC rawaud demuxer/resampler overhead on slower Android TV devices.
    /// </summary>
    public sealed class AndroidAudioTrackPlayer : IRawPcmPlayer
    {
        public bool IsSupported => true;
        private readonly ConcurrentQueue<byte[]> _queue = new ConcurrentQueue<byte[]>();
        private readonly AutoResetEvent _dataAvailable = new AutoResetEvent(false);
        private readonly object _lifecycleLock = new object();

        private AudioTrack? _audioTrack;
        private Thread? _writerThread;
        private int _sampleRate;
        private int _channels;
        private int _queuedChunks;
        private volatile bool _stopped;
        private bool _disposed;

        private const int MaxQueuedChunks = 128;

        public void EnsureStarted(int sampleRate, int channels)
        {
            lock (_lifecycleLock)
            {
                if (_disposed)
                    return;

                if (_audioTrack != null && !_stopped && _sampleRate == sampleRate && _channels == channels)
                    return;

                Start(sampleRate, channels);
            }
        }

        public void Start(int sampleRate, int channels)
        {
            lock (_lifecycleLock)
            {
                if (_disposed)
                    return;

                StopInternal();

                var channelMask = channels == 1 ? ChannelOut.Mono : ChannelOut.Stereo;
                var bytesPerFrame = (channels == 1 ? 1 : 2) * 2;
                var minBufSize = AudioTrack.GetMinBufferSize(sampleRate, channelMask, Encoding.Pcm16bit);
                if (minBufSize <= 0)
                    minBufSize = sampleRate * bytesPerFrame / 10;

                // Use at least ~350 ms or 6x min buffer to absorb USB/demodulator jitter on slow CPUs.
                var targetBufSize = Math.Max(minBufSize * 6, (sampleRate * bytesPerFrame * 35) / 100);
                targetBufSize -= targetBufSize % bytesPerFrame;

                var attributes = new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.Media)!
                    .SetContentType(AudioContentType.Music)!
                    .Build()!;

                var format = new AudioFormat.Builder()
                    .SetEncoding(Encoding.Pcm16bit)!
                    .SetSampleRate(sampleRate)!
                    .SetChannelMask(channelMask)!
                    .Build()!;

                _audioTrack = new AudioTrack.Builder()
                    .SetAudioAttributes(attributes)
                    .SetAudioFormat(format)
                    .SetBufferSizeInBytes(targetBufSize)
                    .SetTransferMode(AudioTrackMode.Stream)
                    .Build();

                _sampleRate = sampleRate;
                _channels = channels;
                _stopped = false;
                _audioTrack.Play();

                _writerThread = new Thread(WriteLoop)
                {
                    Name = "AndroidAudioTrackWriter",
                    IsBackground = true,
                    Priority = System.Threading.ThreadPriority.AboveNormal
                };
                _writerThread.Start();
            }
        }

        public void PushData(byte[] data)
        {
            if (data == null || data.Length == 0 || _disposed || _stopped)
                return;

            _queue.Enqueue(data);
            var count = Interlocked.Increment(ref _queuedChunks);

            while (count > MaxQueuedChunks && _queue.TryDequeue(out _))
            {
                count = Interlocked.Decrement(ref _queuedChunks);
            }

            _dataAvailable.Set();
        }

        private void WriteLoop()
        {
            while (!_stopped && !_disposed)
            {
                if (_queue.TryDequeue(out var chunk))
                {
                    Interlocked.Decrement(ref _queuedChunks);
                    if (chunk == null || chunk.Length == 0)
                        continue;

                    var track = _audioTrack;
                    if (track == null || _stopped || _disposed)
                        break;

                    try
                    {
                        track.Write(chunk, 0, chunk.Length);
                    }
                    catch
                    {
                        if (_stopped || _disposed)
                            break;
                    }
                }
                else
                {
                    _dataAvailable.WaitOne(50);
                }
            }
        }

        public void Stop()
        {
            lock (_lifecycleLock)
            {
                StopInternal();
            }
        }

        private void StopInternal()
        {
            _stopped = true;
            _dataAvailable.Set();

            var thread = _writerThread;
            _writerThread = null;
            if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                thread.Join(200);
            }

            var track = _audioTrack;
            _audioTrack = null;
            if (track != null)
            {
                try
                {
                    if (track.PlayState == PlayState.Playing)
                    {
                        track.Pause();
                        track.Flush();
                        track.Stop();
                    }
                }
                catch
                {
                    // Ignore state errors during teardown.
                }
                finally
                {
                    track.Release();
                    track.Dispose();
                }
            }

            while (_queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _queuedChunks);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Stop();
            _dataAvailable.Dispose();
        }
    }
}
