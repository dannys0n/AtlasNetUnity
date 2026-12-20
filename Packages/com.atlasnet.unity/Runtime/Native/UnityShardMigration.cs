using System;
using System.Collections.Generic;
using AtlasNet;
using AtlasNet.Native;
using EntityId = AtlasNet.EntityId;

// Owned by the dedicated server adapter and called on Unity's simulation thread.
internal sealed class UnityShardMigration
{
    private const int MaxSnapshotBytes = 48 * 1024;

    private enum Phase { Prepared, Committed, Aborted }
    private sealed class Transfer
    {
        public EntityId Entity;
        public bool Extract;
        public byte[] Snapshot;
        public Phase Phase;
    }

    private readonly NetworkManager manager;
    private readonly Func<EntityId, byte[]> capture;
    private readonly Action<EntityId, bool> setFrozen;
    private readonly Action<EntityId, byte[]> restore;
    private readonly Func<EntityId, bool> isGhost;
    private readonly Dictionary<Guid, Transfer> transfers = new();
    private readonly HashSet<EntityId> pending = new();

    public UnityShardMigration(NetworkManager manager, Func<EntityId, byte[]> capture,
        Action<EntityId, bool> setFrozen,
        Action<EntityId, byte[]> restore,
        Func<EntityId, bool> isGhost = null)
    {
        this.manager = manager;
        this.capture = capture;
        this.setFrozen = setFrozen;
        this.restore = restore;
        this.isGhost = isGhost ?? (_ => false);
    }

    public bool Handle(UnityShardBinaryCodec.MigrationPacket request, out byte[] replySnapshot)
    {
        replySnapshot = null;
        Phase operation;
        bool extract;
        switch (request.Operation)
        {
            case UnityShardBinaryCodec.MigPrepareExtract: operation = Phase.Prepared; extract = true; break;
            case UnityShardBinaryCodec.MigPrepareRestore: operation = Phase.Prepared; extract = false; break;
            case UnityShardBinaryCodec.MigCommitExtract: operation = Phase.Committed; extract = true; break;
            case UnityShardBinaryCodec.MigCommitRestore: operation = Phase.Committed; extract = false; break;
            case UnityShardBinaryCodec.MigAbortExtract: operation = Phase.Aborted; extract = true; break;
            case UnityShardBinaryCodec.MigAbortRestore: operation = Phase.Aborted; extract = false; break;
            default: return false;
        }

        var entity = new EntityId(request.Entity);
        if (entity.Value == 0 || !Guid.TryParse(request.TransferUuid, out var id) || id == Guid.Empty)
            return false;

        if (!transfers.TryGetValue(id, out var transfer))
        {
            if (operation == Phase.Aborted)
            {
                transfers.Add(id, new Transfer { Entity = entity, Extract = extract, Phase = Phase.Aborted });
                return true;
            }

            bool hasAuthoritative = manager.TryGet(entity, out _) && !isGhost(entity);
            if (operation != Phase.Prepared || pending.Contains(entity) || hasAuthoritative != extract)
                return false;

            byte[] snapshot = extract ? capture(entity) : request.Snapshot;
            if (snapshot == null || snapshot.Length > MaxSnapshotBytes) return false;
            if (extract) setFrozen(entity, true);
            transfer = new Transfer { Entity = entity, Extract = extract, Snapshot = snapshot };
            transfers.Add(id, transfer);
            pending.Add(entity);
        }
        else if (transfer.Entity != entity || transfer.Extract != extract)
        {
            return false;
        }

        if (operation == Phase.Prepared && transfer.Phase == Phase.Prepared)
        {
            if (extract)
            {
                replySnapshot = transfer.Snapshot;
            }
            else if (request.Snapshot == null || !request.Snapshot.AsSpan().SequenceEqual(transfer.Snapshot))
            {
                return false;
            }
            return true;
        }

        if (transfer.Phase == operation) return true;
        if (transfer.Phase != Phase.Prepared) return false;

        if (operation == Phase.Committed)
        {
            if (extract) manager.RemoveReplica(entity);
            else restore(entity, transfer.Snapshot);
        }

        if (extract) setFrozen(entity, false);
        transfer.Phase = operation;
        transfer.Snapshot = null;
        pending.Remove(entity);
        return true;
    }
}
