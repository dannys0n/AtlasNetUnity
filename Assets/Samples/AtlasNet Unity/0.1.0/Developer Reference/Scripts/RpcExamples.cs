using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class RpcExamples : NetworkBehaviour
    {
        public void RequestEmote()
        {
            if (IsOwner) RequestEmoteRpc();
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestEmoteRpc()
        {
            // Validate cooldowns and game rules on the authority before broadcasting.
            PlayEmoteRpc();
            ConfirmRpc();
        }

        [Rpc(SendTo.Observers, InvokePermission = RpcInvokePermission.Server)]
        private void PlayEmoteRpc() => Debug.Log("Play the emote on observers.");

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ConfirmRpc() => Debug.Log("Update the owner's UI.");

        // The first argument selects the recipient.
        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        public void ReplyRpc(SessionId target, string message) => Debug.Log(message);

        // Pass NetworkObjectReference directly; try/using blocks are supported inside RPC bodies.
        [Rpc(SendTo.Observers, InvokePermission = RpcInvokePermission.Server)]
        public void PingTargetRpc(NetworkObjectReference target)
        {
            using (var writer = new NetWriter())
            {
                writer.Write(target);
                if (target.TryGet(out var obj, NetworkManager))
                    Debug.Log($"Target {obj.EntityId} is resident here.");
            }
        }

        // Use only for harmless, client-authored effects.
        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
        public void CosmeticRpc() => Debug.Log("Show a cosmetic effect.");
    }
}
