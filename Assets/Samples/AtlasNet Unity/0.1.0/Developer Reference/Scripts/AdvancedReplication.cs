using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public enum DamageKind : byte { Physical, Fire, Frost }

    public struct HitSummary : INetworkSerializable
    {
        public DamageKind Kind;
        public int Amount;
        public NetworkObjectReference Attacker;

        public void NetworkSerialize(NetBufferSerializer serializer)
        {
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref Amount);
            serializer.SerializeValue(ref Attacker);
        }
    }

    public sealed class AdvancedReplication : NetworkBehaviour
    {
        // Private inventory is written by the simulation. An owner may write cosmetic preferences.
        [SerializeField] private NetworkVariable<int> ammo = new(30,
            NetworkVariableReadPermission.Owner, NetworkVariableWritePermission.Server);
        [SerializeField] private NetworkVariable<bool> showBadge = new(true,
            NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private NetworkVariable<HitSummary> lastHit = new(default);

        public void ShowBadge(bool visible)
        {
            if (IsOwner) showBadge.Value = visible;
        }

        public bool TryConsumeRound()
        {
            if (!HasAuthority || ammo.Value <= 0) return false;
            ammo.Value--;
            return true;
        }

        public void RecordHit(HitSummary hit)
        {
            if (HasAuthority) lastHit.Value = hit;
        }

        // Reliable for an acknowledgement. Persistent state still belongs in a variable.
        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Reliable)]
        public void ConfirmReloadRpc() => Debug.Log("Reload confirmed");

        // Custom INetworkSerializable structs, enums, and NetworkObjectReference work directly in RPCs.
        [Rpc(SendTo.Observers, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Unreliable)]
        public void HitEffectRpc(HitSummary hit) => Debug.Log($"{hit.Kind} hit for {hit.Amount}");

        // A missed spark does not need to be replayed.
        [Rpc(SendTo.Observers, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Unreliable)]
        public void SparkRpc(Vector3 point) => Debug.Log($"Spark at {point}");

        // Newer samples supersede older ones when the transport supports sequencing.
        [Rpc(SendTo.Observers, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.UnreliableSequenced)]
        public void AimRpc(float yaw) => Debug.Log($"Aim: {yaw}");

        // Public snapshot data. Never copy owner-only fields into this shared payload.
        private int pattern;
        private float wear;

        public void SetAppearance(int id, float amount)
        {
            if (!HasAuthority) return;
            pattern = id;
            wear = Mathf.Clamp01(amount);
        }

        protected override void WriteExtraSnapshot(NetWriter writer)
        {
            writer.Write(pattern);
            writer.Write(wear);
        }

        protected override void ReadExtraSnapshot(NetReader reader)
        {
            pattern = reader.ReadInt();
            wear = reader.ReadFloat();
        }
    }
}
