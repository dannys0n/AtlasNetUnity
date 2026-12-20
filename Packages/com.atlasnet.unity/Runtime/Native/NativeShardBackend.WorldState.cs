using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AtlasNet;
using AtlasNet.Native;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EntityId = AtlasNet.EntityId;

public partial class NativeShardBackend
{
    private sealed class NativeWorldStateStore : IWorldStateStore
    {
        private readonly NativeShardBackend owner;
        private readonly object gate = new();
        private readonly Dictionary<ulong, TaskCompletionSource<UnityShardBinaryCodec.StateStoreReplyPacket>> pending = new();
        private long nextOpId;

        public NativeWorldStateStore(NativeShardBackend owner) => this.owner = owner;

        public Task<WorldStateReadResult> GetAsync(string key, CancellationToken cancellationToken = default)
            => SendAsync(UnityShardBinaryCodec.StateActionGet, key, null, false, null, null, cancellationToken)
                .ContinueWith(t =>
                {
                    var reply = t.GetAwaiter().GetResult();
                    if (!reply.Ok) throw new IOException(string.IsNullOrEmpty(reply.Error) ? "WorldState Get failed." : reply.Error);
                    return new WorldStateReadResult(reply.Found, reply.Found ? reply.Value : null);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        public Task<WorldStateWriteResult> SetAsync(string key, byte[] value, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            return SendAsync(UnityShardBinaryCodec.StateActionPut, key, value, false, null, ttl, cancellationToken)
                .ContinueWith(t =>
                {
                    var reply = t.GetAwaiter().GetResult();
                    return new WorldStateWriteResult(reply.Ok, reply.Error);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public Task<WorldStateWriteResult> CompareAndSetAsync(string key, byte[] value, byte[] expectedValue, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            return SendAsync(UnityShardBinaryCodec.StateActionCas, key, value, expectedValue != null, expectedValue, ttl, cancellationToken)
                .ContinueWith(t =>
                {
                    var reply = t.GetAwaiter().GetResult();
                    if (!reply.Ok) return new WorldStateWriteResult(false, reply.Error);
                    return new WorldStateWriteResult(reply.Found, reply.Error);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public Task<long> IncrementAsync(string key, long amount = 1, CancellationToken cancellationToken = default)
            => SendAsync(UnityShardBinaryCodec.StateActionIncrement, key, null, false, null, null, cancellationToken, rawAmount: amount)
                .ContinueWith(t =>
                {
                    var reply = t.GetAwaiter().GetResult();
                    if (!reply.Ok || reply.Value == null || reply.Value.Length != sizeof(long))
                        throw new IOException(string.IsNullOrEmpty(reply.Error) ? "WorldState Increment failed." : reply.Error);
                    return System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(reply.Value);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
            => SendAsync(UnityShardBinaryCodec.StateActionDelete, key, null, false, null, null, cancellationToken)
                .ContinueWith(t =>
                {
                    var reply = t.GetAwaiter().GetResult();
                    if (!reply.Ok) throw new IOException(string.IsNullOrEmpty(reply.Error) ? "WorldState Delete failed." : reply.Error);
                    return reply.Found;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        private Task<UnityShardBinaryCodec.StateStoreReplyPacket> SendAsync(byte action, string key, byte[] value,
            bool hasExpected, byte[] expected, TimeSpan? ttl, CancellationToken cancellationToken, long? rawAmount = null)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<UnityShardBinaryCodec.StateStoreReplyPacket>(cancellationToken);
            if (owner.IsClient)
                return Task.FromException<UnityShardBinaryCodec.StateStoreReplyPacket>(
                    new InvalidOperationException("NetworkManager.WorldState is only available on authoritative servers and hosts."));
            var conn = owner.connection;
            if (conn == null)
                return Task.FromException<UnityShardBinaryCodec.StateStoreReplyPacket>(
                    new InvalidOperationException("WorldState requires an active native shard connection."));

            ulong opId = unchecked((ulong)Interlocked.Increment(ref nextOpId));
            long ttlOrAmount = rawAmount ?? (ttl.HasValue && ttl.Value > TimeSpan.Zero ? (long)ttl.Value.TotalMilliseconds : 0L);
            var tcs = new TaskCompletionSource<UnityShardBinaryCodec.StateStoreReplyPacket>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate) pending.Add(opId, tcs);

            return AwaitReply();

            async Task<UnityShardBinaryCodec.StateStoreReplyPacket> AwaitReply()
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var deadline = timeout.Token.Register(() =>
                    tcs.TrySetException(new TimeoutException("AtlasNet WorldState reply timed out. The operation may have completed.")));
                using var cancellation = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var payload = UnityShardBinaryCodec.EncodeStateStoreRequest(opId, action, key, value, hasExpected, expected, ttlOrAmount);
                    conn.Send(UnityShardBinaryCodec.OpStateStoreRequest, payload);
                    return await tcs.Task.ConfigureAwait(false);
                }
                finally
                {
                    lock (gate) pending.Remove(opId);
                }
            }
        }

        public void Complete(UnityShardBinaryCodec.StateStoreReplyPacket reply)
        {
            TaskCompletionSource<UnityShardBinaryCodec.StateStoreReplyPacket> tcs;
            lock (gate)
            {
                if (!pending.TryGetValue(reply.OpId, out tcs)) return;
                pending.Remove(reply.OpId);
            }
            tcs.TrySetResult(reply);
        }

        public void CancelAll(string reason)
        {
            List<TaskCompletionSource<UnityShardBinaryCodec.StateStoreReplyPacket>> toCancel;
            lock (gate)
            {
                if (pending.Count == 0) return;
                toCancel = new List<TaskCompletionSource<UnityShardBinaryCodec.StateStoreReplyPacket>>(pending.Values);
                pending.Clear();
            }
            var error = new IOException(reason);
            foreach (var tcs in toCancel) tcs.TrySetException(error);
        }
    }
}
