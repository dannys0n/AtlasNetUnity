using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AtlasNet
{
    public readonly struct WorldStateReadResult
    {
        public bool Found { get; }
        public byte[] Value { get; }

        public WorldStateReadResult(bool found, byte[] value)
        {
            Found = found;
            Value = value;
        }
    }

    public readonly struct WorldStateWriteResult
    {
        public bool Succeeded { get; }
        public string Error { get; }

        public WorldStateWriteResult(bool succeeded, string error = null)
        {
            Succeeded = succeeded;
            Error = error;
        }
    }

    /// <summary>Non-spatial key-value world state backed by AtlasNet StateStore on native shards and in memory in loopback/local backends.</summary>
    public interface IWorldStateStore
    {
        Task<WorldStateReadResult> GetAsync(string key, CancellationToken cancellationToken = default);
        Task<WorldStateWriteResult> SetAsync(string key, byte[] value, TimeSpan? ttl = null, CancellationToken cancellationToken = default);
        /// <summary>Writes <paramref name="value"/> only if the stored value matches <paramref name="expectedValue"/>, or only if absent when <paramref name="expectedValue"/> is null.</summary>
        Task<WorldStateWriteResult> CompareAndSetAsync(string key, byte[] value, byte[] expectedValue, TimeSpan? ttl = null, CancellationToken cancellationToken = default);
        Task<long> IncrementAsync(string key, long amount = 1, CancellationToken cancellationToken = default);
        Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default);
    }

    public static class WorldStateStoreExtensions
    {
        public static async Task<string> GetStringAsync(this IWorldStateStore store, string key, CancellationToken cancellationToken = default)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            var result = await store.GetAsync(key, cancellationToken).ConfigureAwait(false);
            if (!result.Found || result.Value == null) return null;
            return Encoding.UTF8.GetString(result.Value);
        }

        public static Task<WorldStateWriteResult> SetStringAsync(this IWorldStateStore store, string key, string value, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (value == null) throw new ArgumentNullException(nameof(value));
            return store.SetAsync(key, Encoding.UTF8.GetBytes(value), ttl, cancellationToken);
        }

        public static async Task<(bool Found, T Value)> GetValueAsync<T>(this IWorldStateStore store, string key, CancellationToken cancellationToken = default)
            where T : INetworkSerializable, new()
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            var result = await store.GetAsync(key, cancellationToken).ConfigureAwait(false);
            if (!result.Found || result.Value == null) return (false, default);
            using var reader = new NetReader(result.Value);
            var value = new T();
            value.NetworkSerialize(new NetBufferSerializer(reader));
            return (true, value);
        }

        public static Task<WorldStateWriteResult> SetValueAsync<T>(this IWorldStateStore store, string key, T value, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
            where T : INetworkSerializable
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (value == null) throw new ArgumentNullException(nameof(value));
            using var writer = new NetWriter();
            value.NetworkSerialize(new NetBufferSerializer(writer));
            return store.SetAsync(key, writer.ToArray(), ttl, cancellationToken);
        }
    }

    public sealed class InMemoryWorldStateStore : IWorldStateStore
    {
        private readonly struct Entry
        {
            public readonly byte[] Value;
            public readonly long ExpiresUtcTicks;

            public Entry(byte[] value, long expiresUtcTicks)
            {
                Value = value;
                ExpiresUtcTicks = expiresUtcTicks;
            }

            public bool IsExpired(long nowTicks) => ExpiresUtcTicks != 0 && nowTicks >= ExpiresUtcTicks;
        }

        private readonly object gate = new object();
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Func<long> clockUtcTicks;

        public InMemoryWorldStateStore() : this(() => DateTime.UtcNow.Ticks) { }

        internal InMemoryWorldStateStore(Func<long> clockUtcTicks)
        {
            this.clockUtcTicks = clockUtcTicks ?? throw new ArgumentNullException(nameof(clockUtcTicks));
        }

        public Task<WorldStateReadResult> GetAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<WorldStateReadResult>(cancellationToken);

            lock (gate)
            {
                long now = clockUtcTicks();
                if (!entries.TryGetValue(key, out var entry))
                    return Task.FromResult(new WorldStateReadResult(false, null));
                if (entry.IsExpired(now))
                {
                    entries.Remove(key);
                    return Task.FromResult(new WorldStateReadResult(false, null));
                }
                var copy = new byte[entry.Value.Length];
                Buffer.BlockCopy(entry.Value, 0, copy, 0, copy.Length);
                return Task.FromResult(new WorldStateReadResult(true, copy));
            }
        }

        public Task<WorldStateWriteResult> SetAsync(string key, byte[] value, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<WorldStateWriteResult>(cancellationToken);

            var copy = new byte[value.Length];
            Buffer.BlockCopy(value, 0, copy, 0, copy.Length);
            lock (gate)
            {
                entries[key] = new Entry(copy, ComputeExpiry(clockUtcTicks(), ttl));
            }
            return Task.FromResult(new WorldStateWriteResult(true));
        }

        public Task<WorldStateWriteResult> CompareAndSetAsync(string key, byte[] value, byte[] expectedValue, TimeSpan? ttl = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<WorldStateWriteResult>(cancellationToken);

            lock (gate)
            {
                long now = clockUtcTicks();
                bool exists = entries.TryGetValue(key, out var current);
                if (exists && current.IsExpired(now))
                {
                    entries.Remove(key);
                    exists = false;
                }

                if (expectedValue == null)
                {
                    if (exists) return Task.FromResult(new WorldStateWriteResult(false));
                }
                else
                {
                    if (!exists || !current.Value.AsSpan().SequenceEqual(expectedValue))
                        return Task.FromResult(new WorldStateWriteResult(false));
                }

                var copy = new byte[value.Length];
                Buffer.BlockCopy(value, 0, copy, 0, copy.Length);
                entries[key] = new Entry(copy, ComputeExpiry(now, ttl));
                return Task.FromResult(new WorldStateWriteResult(true));
            }
        }

        public Task<long> IncrementAsync(string key, long amount = 1, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<long>(cancellationToken);

            lock (gate)
            {
                long now = clockUtcTicks();
                long current = 0;
                if (entries.TryGetValue(key, out var entry))
                {
                    if (entry.IsExpired(now))
                    {
                        entries.Remove(key);
                    }
                    else if (entry.Value.Length == sizeof(long))
                    {
                        current = BinaryPrimitives.ReadInt64LittleEndian(entry.Value);
                    }
                    else
                    {
                        return Task.FromException<long>(new FormatException($"WorldState key '{key}' does not contain a valid 64-bit integer."));
                    }
                }
                long next = unchecked(current + amount);
                var bytes = new byte[sizeof(long)];
                BinaryPrimitives.WriteInt64LittleEndian(bytes, next);
                entries[key] = new Entry(bytes, 0);
                return Task.FromResult(next);
            }
        }

        public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<bool>(cancellationToken);

            lock (gate)
            {
                long now = clockUtcTicks();
                if (!entries.TryGetValue(key, out var entry)) return Task.FromResult(false);
                entries.Remove(key);
                return Task.FromResult(!entry.IsExpired(now));
            }
        }

        public void Clear()
        {
            lock (gate) entries.Clear();
        }

        private static long ComputeExpiry(long nowTicks, TimeSpan? ttl)
        {
            if (!ttl.HasValue) return 0;
            if (ttl.Value <= TimeSpan.Zero) return nowTicks;
            long remaining = long.MaxValue - nowTicks;
            return ttl.Value.Ticks >= remaining ? long.MaxValue : nowTicks + ttl.Value.Ticks;
        }
    }
}
