using System;
using System.IO;
using UnityEngine;

namespace AtlasNet
{
    public readonly struct NetworkTime
    {
        public readonly uint Tick;
        public readonly double Time;
        internal NetworkTime(uint tick, int rate)
        {
            Tick = tick;
            Time = tick / (double)rate;
        }
    }

    public sealed partial class NetworkManager
    {
        [SerializeField, Min(0), Tooltip("Application protocol revision checked by joining clients.")]
        private int protocolVersion;
        [SerializeField, Tooltip("Reject sessions with a different registered prefab set.")]
        private bool forceSamePrefabs = true;
        [SerializeField, Tooltip("Require a ConnectionApproval callback before spawning any player or spectator.")]
        private bool connectionApproval;
        public int ProtocolVersion => protocolVersion;
        public bool ForceSamePrefabs => forceSamePrefabs;
        public NetworkTime LocalTime => new(Tick, TickRate);
        // The last admission shard clock, advanced by locally simulated ticks.
        public NetworkTime ServerTime => new(IsServer || !clockReceived ? Tick : unchecked(Tick + serverOffset), TickRate);

        private bool clockReceived;
        private uint serverOffset;
        private ulong registryFingerprint;

        internal bool Approve(SessionId session, byte[] data)
        {
            var approve = ConnectionApproval;
            if (approve == null) return !connectionApproval;
            try { return approve(session, data); }
            catch (Exception error)
            {
                Log(LogType.Error, $"Connection approval failed: {error.Message}");
                return false;
            }
        }

        private void FingerprintRegistry()
        {
            var keys = new string[prefabRegistry.Count];
            prefabRegistry.Keys.CopyTo(keys, 0);
            Array.Sort(keys, StringComparer.Ordinal);
            // Stable FNV-1a over the ordered prefab IDs. This is a compatibility check only.
            ulong hash = 14695981039346656037UL;
            foreach (var key in keys)
            {
                foreach (char ch in key) hash = unchecked((hash ^ ch) * 1099511628211UL);
                hash = unchecked(hash * 1099511628211UL);
            }
            registryFingerprint = hash;
        }

        internal void WriteSessionSettings(NetWriter writer)
        {
            writer.Write(protocolVersion);
            writer.Write(forceSamePrefabs);
            writer.Write(registryFingerprint);
            writer.Write(TickRate);
            writer.Write(Tick);
        }

        internal void ReadSessionSettings(NetReader reader)
        {
            if (!reader.HasRemaining)
            {
                if (forceSamePrefabs || protocolVersion != 0)
                    throw new IOException("Server does not advertise package compatibility. Update its Unity build.");
                return;
            }
            if (reader.ReadInt() != protocolVersion) throw new IOException("AtlasNet protocol version mismatch.");
            bool strict = reader.ReadBool();
            if (reader.ReadULong() != registryFingerprint && (strict || forceSamePrefabs))
                throw new IOException("AtlasNet Network Prefabs Lists differ from the server.");
            if (reader.ReadInt() != TickRate) throw new IOException("AtlasNet tick rates differ.");
            serverOffset = unchecked(reader.ReadUInt() - Tick);
            clockReceived = true;
        }
    }
}
