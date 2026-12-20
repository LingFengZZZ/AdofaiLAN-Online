using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AdofaiLANOnline
{
    // Single ordered writer per socket. Work queues are bounded; a slow or flooding peer is closed.
    internal sealed class RoomConnection
    {
        private readonly TcpClient _tcp;
        private readonly BlockingCollection<byte[]> _outbox = new BlockingCollection<byte[]>(64);
        private readonly AutoResetEvent _available = new AutoResetEvent(false);
        private readonly BlockingCollection<byte[]> _realtimeOutbox = new BlockingCollection<byte[]>(8);
        private int _closed, _closeQueued;
        internal NetworkStream Stream { get; }
        internal IPAddress Address { get; }
        internal bool Closed => Volatile.Read(ref _closed) != 0;

        internal RoomConnection(TcpClient tcp)
        {
            _tcp = tcp;
            Address = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address;
            _tcp.NoDelay = true;
            Stream = _tcp.GetStream();
        }

        internal void StartWriter() => new Thread(WriteLoop) { IsBackground = true }.Start();

        internal bool Queue(byte[] bytes)
        {
            if (Closed) return false;
            try
            {
                if (_outbox.TryAdd(bytes))
                {
                    _available.Set();
                    return true;
                }
            }
            catch (InvalidOperationException) { return false; }
            // Caller must not close sockets while holding the room state lock.
            if (Interlocked.Exchange(ref _closeQueued, 1) == 0)
                ThreadPool.QueueUserWorkItem(_ => Close());
            return false;
        }

        internal bool Queue(JObject msg) => Queue(Wire.Encode(msg));

        // Preserve short batches of key edges. Sustained congestion drops stale history,
        // and the resulting sequence gap makes the spectator seek to the newest state.
        internal bool QueueRealtime(byte[] bytes)
        {
            if (Closed) return false;
            if (!_realtimeOutbox.TryAdd(bytes))
            {
                while (_realtimeOutbox.TryTake(out _)) { }
                if (!_realtimeOutbox.TryAdd(bytes)) return false;
            }
            _available.Set();
            return !Closed;
        }

        internal void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _outbox.CompleteAdding();
            _available.Set();
            _tcp.Close();
        }

        private void WriteLoop()
        {
            try
            {
                while (!Closed)
                {
                    if (_outbox.TryTake(out byte[] control))
                    {
                        Wire.Write(Stream, control);
                        continue;
                    }
                    if (_realtimeOutbox.TryTake(out byte[] realtime))
                    {
                        Wire.Write(Stream, realtime);
                        continue;
                    }
                    if (_outbox.IsCompleted) return;
                    _available.WaitOne(1000);
                }
            }
            catch (Exception) { Close(); }
        }
    }
}
