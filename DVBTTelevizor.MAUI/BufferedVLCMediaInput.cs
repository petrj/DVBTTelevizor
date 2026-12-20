using LibVLCSharp.Shared;
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace DVBTTelevizor.MAUI
{
    /// <summary>
    /// Drop-in replacement for RTLSDR.Audio.VLCMediaInput that preserves partial-chunk
    /// remainders across Read calls, returns available data immediately without blocking
    /// for a full buffer, supports frame alignment for raw PCM, and signals clean EOF.
    /// </summary>
    public sealed class BufferedVLCMediaInput : MediaInput
    {
        private readonly ConcurrentQueue<byte[]> _queue = new ConcurrentQueue<byte[]>();
        private readonly AutoResetEvent _dataAvailable = new AutoResetEvent(false);
        private readonly object _readLock = new object();
        private readonly object _stateLock = new object();

        private byte[]? _leftover;
        private int _leftoverOffset;
        private int _queuedChunks;
        private volatile bool _stopped;
        private bool _disposed;

        /// <summary>Maximum number of bytes returned from a single Read call.</summary>
        public uint MaxDataRequestSize { get; set; } = 32768u;

        /// <summary>Byte alignment for Read size (e.g. channels * bytesPerSample for PCM).</summary>
        public int FrameAlignment { get; set; } = 1;

        /// <summary>Upper bound on queued chunks to prevent unbounded memory growth.</summary>
        public int MaxQueuedChunks { get; set; } = 128;

        public BufferedVLCMediaInput()
        {
            CanSeek = false;
        }

        public override bool Open(out ulong size)
        {
            lock (_stateLock)
            {
                _stopped = false;
            }
            size = 0;
            return true;
        }

        public override void Close()
        {
            lock (_stateLock)
            {
                _stopped = true;
            }
            _dataAvailable.Set();
        }

        public override bool Seek(ulong offset) => false;

        public void PushData(byte[] data)
        {
            if (data == null || data.Length == 0 || _disposed || _stopped)
                return;

            _queue.Enqueue(data);
            var count = Interlocked.Increment(ref _queuedChunks);

            // Drop oldest chunks if consumer stalls badly to keep memory bounded.
            while (count > MaxQueuedChunks && _queue.TryDequeue(out _))
            {
                count = Interlocked.Decrement(ref _queuedChunks);
            }

            _dataAvailable.Set();
        }

        public void ClearBuffer()
        {
            lock (_readLock)
            {
                _leftover = null;
                _leftoverOffset = 0;
                while (_queue.TryDequeue(out _))
                {
                    Interlocked.Decrement(ref _queuedChunks);
                }
            }
        }

        public override int Read(IntPtr buf, uint len)
        {
            if (_stopped || _disposed || len == 0)
                return 0;

            if (len > MaxDataRequestSize)
                len = MaxDataRequestSize;

            var align = FrameAlignment > 1 ? FrameAlignment : 1;
            if (len >= (uint)align)
                len -= len % (uint)align;

            int totalRead = 0;

            try
            {
                lock (_readLock)
                {
                    // 1. Always drain any leftover bytes from the previous partial chunk first.
                    totalRead += CopyFromLeftover(buf, totalRead, (int)len);

                    // 2. If nothing was available yet, wait until data arrives or Close() is called.
                    while (totalRead == 0 && !_stopped && !_disposed)
                    {
                        if (_queue.TryDequeue(out var chunk))
                        {
                            Interlocked.Decrement(ref _queuedChunks);
                            if (chunk == null || chunk.Length == 0)
                                continue;

                            totalRead += CopyChunk(chunk, buf, totalRead, (int)len);
                            break;
                        }

                        _dataAvailable.WaitOne(50);
                    }

                    // 3. Append any already-queued chunks without blocking to reduce syscall overhead.
                    while (totalRead < (int)len && !_stopped && !_disposed && _queue.TryDequeue(out var extra))
                    {
                        Interlocked.Decrement(ref _queuedChunks);
                        if (extra == null || extra.Length == 0)
                            continue;

                        totalRead += CopyChunk(extra, buf, totalRead, (int)len);
                        if (_leftover != null)
                            break;
                    }
                }

                return (_stopped && totalRead == 0) ? 0 : totalRead;
            }
            catch
            {
                return 0;
            }
        }

        private int CopyFromLeftover(IntPtr buf, int offset, int maxLen)
        {
            if (_leftover == null)
                return 0;

            var remaining = _leftover.Length - _leftoverOffset;
            var toCopy = Math.Min(remaining, maxLen - offset);
            if (toCopy <= 0)
                return 0;

            Marshal.Copy(_leftover, _leftoverOffset, IntPtr.Add(buf, offset), toCopy);
            _leftoverOffset += toCopy;

            if (_leftoverOffset >= _leftover.Length)
            {
                _leftover = null;
                _leftoverOffset = 0;
            }

            return toCopy;
        }

        private int CopyChunk(byte[] chunk, IntPtr buf, int offset, int maxLen)
        {
            var toCopy = Math.Min(chunk.Length, maxLen - offset);
            if (toCopy <= 0)
            {
                _leftover = chunk;
                _leftoverOffset = 0;
                return 0;
            }

            Marshal.Copy(chunk, 0, IntPtr.Add(buf, offset), toCopy);

            if (toCopy < chunk.Length)
            {
                _leftover = chunk;
                _leftoverOffset = toCopy;
            }

            return toCopy;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                _stopped = true;
                _dataAvailable.Set();
                ClearBuffer();
                if (disposing)
                {
                    _dataAvailable.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
