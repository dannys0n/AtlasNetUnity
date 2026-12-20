using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using AtlasNet.Native;

// The socket reader and writer own Binary IPC v3 framing and I/O. Unity lifecycle code runs on the main thread.
internal sealed class UnityShardConnection : IDisposable
{
    private const int MaxFrame = UnityShardBinaryCodec.MaxFrameBody;
    private const int MaxQueuedFrames = 128;
    private const int MaxOutgoingFrames = 4096;
    private readonly Socket socket;
    private readonly NetworkStream stream;
    private readonly Thread reader;
    private readonly Thread writer;
    private readonly ConcurrentQueue<UnityShardBinaryCodec.Frame> inbox = new();
    private readonly ConcurrentQueue<byte[]> outbox = new();
    private readonly AutoResetEvent outboxReady = new(false);
    private readonly SemaphoreSlim inboxSlots = new(MaxQueuedFrames, MaxQueuedFrames);
    private readonly CancellationTokenSource shutdown = new();
    private int outboxCount;
    private Exception failure;
    private int disposed;

    public UnityShardConnection(string path)
    {
        socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));
            stream = new NetworkStream(socket, ownsSocket: true) { WriteTimeout = 750 };
            reader = new Thread(ReadFrames) { IsBackground = true, Name = "AtlasNet shard IPC read" };
            writer = new Thread(WriteFrames) { IsBackground = true, Name = "AtlasNet shard IPC write" };
            reader.Start();
            writer.Start();
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public void Send(byte opcode, byte[] payload)
    {
        var error = Volatile.Read(ref failure);
        if (error != null) throw new IOException("AtlasNet shard IPC failed.", error);
        if (Volatile.Read(ref disposed) != 0) throw new ObjectDisposedException(nameof(UnityShardConnection));
        byte[] bytes = UnityShardBinaryCodec.BuildFrame(opcode, payload);
        if (Interlocked.Increment(ref outboxCount) > MaxOutgoingFrames)
        {
            Interlocked.Decrement(ref outboxCount);
            throw new IOException("AtlasNet shard IPC outgoing queue is full.");
        }
        outbox.Enqueue(bytes);
        outboxReady.Set();
    }

    public bool TryReceive(out UnityShardBinaryCodec.Frame frame)
    {
        var error = Volatile.Read(ref failure);
        if (error != null) throw new IOException("AtlasNet shard IPC failed.", error);
        if (!inbox.TryDequeue(out frame)) return false;
        inboxSlots.Release();
        return true;
    }

    private void WriteFrames()
    {
        try
        {
            for (;;)
            {
                while (outbox.TryDequeue(out byte[] bytes))
                {
                    Interlocked.Decrement(ref outboxCount);
                    stream.Write(bytes, 0, bytes.Length);
                }
                if (Volatile.Read(ref disposed) != 0) return;
                outboxReady.WaitOne(10);
            }
        }
        catch (Exception error)
        {
            if (Volatile.Read(ref disposed) == 0) Volatile.Write(ref failure, error);
        }
    }

    private void ReadExact(byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read <= 0) throw new EndOfStreamException("AtlasNet worker closed the shard socket.");
            offset += read;
        }
    }

    private void ReadFrames()
    {
        try
        {
            var header = new byte[UnityShardBinaryCodec.HeaderSize];
            for (;;)
            {
                ReadExact(header, header.Length);
                if (header[0] != UnityShardBinaryCodec.Magic)
                    throw new InvalidDataException($"Invalid AtlasNet binary IPC magic byte 0x{header[0]:X2}.");
                uint bodyLength = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1, 4));
                if (bodyLength == 0 || bodyLength > MaxFrame)
                    throw new InvalidDataException($"AtlasNet binary IPC body length {bodyLength} is out of range.");
                var body = new byte[bodyLength];
                ReadExact(body, body.Length);
                byte opcode = body[0];
                byte[] payload;
                if (bodyLength == 1)
                {
                    payload = Array.Empty<byte>();
                }
                else
                {
                    payload = new byte[bodyLength - 1];
                    Buffer.BlockCopy(body, 1, payload, 0, payload.Length);
                }
                inboxSlots.Wait(shutdown.Token);
                inbox.Enqueue(new UnityShardBinaryCodec.Frame(opcode, payload));
            }
        }
        catch (Exception error)
        {
            if (Volatile.Read(ref disposed) == 0) Volatile.Write(ref failure, error);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        outboxReady.Set();
        writer.Join(1000);
        shutdown.Cancel();
        try { socket.Shutdown(SocketShutdown.Both); }
        catch (SocketException) { } // Worker may already have closed the socket.
        stream.Dispose();
        reader.Join();
        inboxSlots.Dispose();
        outboxReady.Dispose();
        shutdown.Dispose();
    }
}
