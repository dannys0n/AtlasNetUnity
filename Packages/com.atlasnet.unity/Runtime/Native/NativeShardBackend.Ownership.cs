using System;
using AtlasNet;
using AtlasNet.Native;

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

    // Direct commands and forwarded commands share the same final permission check.
    // Server-to-server interactions use a distinct, trusted entry point.
    internal static void DispatchClientRpc(NetworkObject target, byte index, uint method, byte[] payload, SessionId sender)
    {
        if (!target || !target.IsSpawned || target.AdmissionRevoked || index >= target.Behaviours.Length) return;
        var component = target.Behaviours[index];
        if (!component.CanReceiveClientRpc(method, sender)) return;
        component.ReceiveRpc(method, payload, sender, RpcDestination.Authority, default);
    }

    private void RouteOwnedCommand(NetworkObject admission, byte[] bytes)
    {
        var owner = admission.AdmissionSession;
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
                DispatchClientRpc(obj, behaviour, method, packet.ReadRawBytes(packet.Remaining), owner);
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
        DispatchClientRpc(target, behaviour, method, packet.ReadRawBytes(packet.Remaining), owner);
    }

    private void RouteOwnerVariable(NetworkObject admission, byte[] bytes)
    {
        var owner = admission.AdmissionSession;
        if (owner.Value == 0 || bytes == null || bytes.Length < sizeof(ulong) + sizeof(byte) + sizeof(ushort) + sizeof(int)) return;
        using var packet = new NetReader(bytes);
        var targetId = packet.ReadEntityId();
        byte behaviourIndex = packet.ReadByte();
        ushort variableId = packet.ReadUShort();
        byte[] payload = packet.ReadBytes();
        if (packet.HasRemaining || targetId.Value == 0) return;

        if (manager.TryGet(targetId, out var obj) && CanSimulate(obj))
        {
            ApplyOwnerVariable(obj, owner, behaviourIndex, variableId, payload);
            return;
        }
        using var forwarded = new NetWriter();
        forwarded.Write(owner);
        forwarded.Write(behaviourIndex);
        forwarded.Write(variableId);
        forwarded.WriteBytes(payload);
        SendRemoteAuthorityInteraction(admission, targetId, AdapterBehaviour, OwnerVariableMethod, forwarded.ToArray());
    }

    private void ReceiveOwnerVariable(NetworkObject target, byte[] bytes)
    {
        if (bytes == null || bytes.Length < sizeof(ulong) + sizeof(byte) + sizeof(ushort) + sizeof(int)) return;
        using var packet = new NetReader(bytes);
        var owner = packet.ReadSessionId();
        byte behaviourIndex = packet.ReadByte();
        ushort variableId = packet.ReadUShort();
        byte[] payload = packet.ReadBytes();
        if (packet.HasRemaining) return;
        ApplyOwnerVariable(target, owner, behaviourIndex, variableId, payload);
    }

    private void ApplyOwnerVariable(NetworkObject target, SessionId sender, byte behaviourIndex, ushort variableId, byte[] payload)
    {
        if (sender.Value == 0 || target == null || target.OwnerSession != sender || !CanSimulate(target)) return;
        if (behaviourIndex >= target.Behaviours.Length) return;
        var behaviour = target.Behaviours[behaviourIndex];
        var variable = behaviour.GetVariable(variableId);
        if (variable.WritePermission != NetworkVariableWritePermission.Owner) return;
        manager.DispatchBackendVariable(target.EntityId, behaviourIndex, variableId, payload);
        var recipient = variable.ReadPermission == NetworkVariableReadPermission.Owner ? target.OwnerSession : default;
        if (variable.ReadPermission == NetworkVariableReadPermission.Owner && recipient.Value == 0) return;
        using var writer = new NetWriter();
        WriteEntityHeader(writer, target);
        writer.Write(behaviourIndex);
        writer.Write(variableId);
        writer.WriteBytes(payload);
        var published = Publish(target, VariableSignal, writer, recipient);
        if (ghostHaloRadius > 0 && recipient.Value == 0 && connection != null)
            connection.Send(UnityShardBinaryCodec.OpGhostPublish,
                UnityShardBinaryCodec.EncodeGhostPublish(target.EntityId.Value, UnityShardBinaryCodec.GhostVariable, published));
    }
}
