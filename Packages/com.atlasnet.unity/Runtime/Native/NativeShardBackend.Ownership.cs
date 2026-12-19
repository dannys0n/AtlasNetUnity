using System;
using AtlasNet;

// Ingress routes client commands to the admission entity. Resolve any additional
// owned object there, then check ownership again on the current simulation shard.
public partial class NativeShardBackend
{
    private const int OwnedHeaderSize = sizeof(ulong) + sizeof(byte) + sizeof(uint);

    private void SendOwnedCommand(EntityId target, byte behaviour, uint method,
        Action<NetWriter> write, NetworkDelivery delivery)
    {
        if (!routesOwnedObjects)
            throw new InvalidOperationException("The connected shard does not support RPCs on additional owned objects.");
        using var payload = new NetWriter();
        payload.Write(target);
        payload.Write(behaviour);
        payload.Write(method);
        write?.Invoke(payload);
        if (payload.Length > 4096) throw new ArgumentException("Owned RPC exceeds the authority interaction limit.");
        // Independent sequencing for identical RPCs on different entities.
        uint stream = unchecked(((uint)target.GetHashCode() * 16777619u ^ behaviour) * 16777619u ^ method);
        QueueClientCommand(AdapterBehaviour, OwnedObjectCommand, payload.ToArray(), delivery, stream);
    }

    private void RouteOwnedCommand(NetworkObject admission, byte[] bytes)
    {
        var owner = admission.OwnerSession;
        if (owner.Value == 0 || bytes.Length < OwnedHeaderSize || bytes.Length > 4096) return;
        using var packet = new NetReader(bytes);
        var target = packet.ReadEntityId();
        byte behaviour = packet.ReadByte();
        uint method = packet.ReadUInt();
        if (behaviour == AdapterBehaviour || target.Value == 0 || target == admission.EntityId) return;
        if (manager.TryGet(target, out var obj))
        {
            if (obj.OwnerSession != owner) return;
            if (CanSimulate(obj))
            {
                manager.DispatchBackendRpc(target, behaviour, method, packet.ReadRawBytes(packet.Remaining),
                    owner, RpcDestination.Authority);
                return;
            }
        }
        // Replace the client-provided target ID with the authenticated session.
        using var forwarded = new NetWriter();
        forwarded.Write(owner);
        forwarded.WriteRaw(bytes.AsSpan(sizeof(ulong)).ToArray());
        SendRemoteAuthorityInteraction(admission, target, AdapterBehaviour, OwnedObjectCommand, forwarded.ToArray());
    }

    private void ReceiveOwnedCommand(NetworkObject target, byte[] bytes)
    {
        if (bytes.Length < OwnedHeaderSize || bytes.Length > 4096) return;
        using var packet = new NetReader(bytes);
        var owner = packet.ReadSessionId();
        byte behaviour = packet.ReadByte();
        uint method = packet.ReadUInt();
        if (owner.Value == 0 || target.OwnerSession != owner || behaviour == AdapterBehaviour) return;
        manager.DispatchBackendRpc(target.EntityId, behaviour, method, packet.ReadRawBytes(packet.Remaining),
            owner, RpcDestination.Authority);
    }
}
