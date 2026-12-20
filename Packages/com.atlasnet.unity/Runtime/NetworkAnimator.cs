using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    public enum AnimatorWriter { Server, Owner }

    /// <summary>Synchronizes one Animator's parameters and current states. Add one component per Animator.</summary>
    [AddComponentMenu("AtlasNet/Network Animator")]
    public sealed class NetworkAnimator : NetworkBehaviour
    {
        [SerializeField] private Animator animator;
        [SerializeField] private AnimatorWriter writer = AnimatorWriter.Server;

        [SerializeField, Range(1, 30), Tooltip("Check for animation state changes once per this many network ticks.")]
        private int sendIntervalTicks = 1;

        [SerializeField, Tooltip("Replicate the weights of additional Animator layers with state changes and snapshots.")]
        private bool synchronizeLayerWeights;
        [SerializeField] private string[] excludedParameters = Array.Empty<string>();

        // Reserved parameter record. Ordinary parameter and trigger frames keep their original layout.
        private const byte ResetTriggerRecord = 254;
        private const byte LayerWeight = 255;

        internal static bool IsTriggerEvent(ReadOnlySpan<byte> payload) =>
            payload.Length == 8 && payload[0] == 1 && payload[1] == 0 && payload[7] == 0 &&
            (payload[6] == (byte)AnimatorControllerParameterType.Trigger || payload[6] == ResetTriggerRecord);

        private float[] lastWeights;
        private HashSet<int> excluded;
        private void OnValidate() => excluded = null;

        public bool IsParameterSynchronized(int hash)
        {
            if (excluded == null)
            {
                excluded = new HashSet<int>();
                foreach (string parameter in excludedParameters)
                    if (!string.IsNullOrEmpty(parameter)) excluded.Add(Animator.StringToHash(parameter));
            }
            // Curve ownership can change as the controller transitions between clips.
            return !excluded.Contains(hash) &&
                (!animator || !animator.isInitialized || !animator.IsParameterControlledByCurve(hash));
        }

        private readonly Dictionary<int, object> lastValues = new Dictionary<int, object>();
        private int[] lastStates;

        public AnimatorWriter Writer => writer;

        private void EnsureAnimator()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (animator == null)
                throw new InvalidOperationException($"NetworkAnimator on {name} needs an Animator reference");
            if (lastStates == null || lastStates.Length != animator.layerCount)
            {
                lastStates = new int[animator.layerCount];
                lastWeights = new float[animator.layerCount];
            }
        }

        public override void OnNetworkSpawn()
        {
            EnsureAnimator();
            CacheCurrent();
        }

        public override void OnNetworkTick()
        {
            if (writer == AnimatorWriter.Server ? !HasAuthority : !IsOwner) return;
            if (NetworkManager.Tick % (uint)Mathf.Max(1, sendIntervalTicks) != 0) return;
            EnsureAnimator();
            using (var payload = new NetWriter())
            {
                var changed = new List<AnimatorControllerParameter>();
                foreach (var parameter in animator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Trigger) continue;
                    if (!IsParameterSynchronized(parameter.nameHash))
                    {
                        lastValues.Remove(parameter.nameHash);
                        continue;
                    }
                    object current = ReadParameter(parameter);
                    if (!lastValues.TryGetValue(parameter.nameHash, out var previous) || !Equals(current, previous))
                    {
                        changed.Add(parameter);
                        lastValues[parameter.nameHash] = current;
                    }
                }

                int weights = 0;
                if (synchronizeLayerWeights)
                    for (int i = 1; i < animator.layerCount; i++)
                        if (lastWeights[i] != animator.GetLayerWeight(i)) weights++;
                payload.Write(checked((ushort)(changed.Count + weights)));
                if (weights > 0) WriteWeights(payload, true);
                foreach (var parameter in changed) WriteParameter(payload, parameter);

                var changedLayers = new List<int>();
                for (int layer = 0; layer < animator.layerCount; layer++)
                {
                    int state = PresentState(layer).fullPathHash;
                    if (state == lastStates[layer]) continue;
                    changedLayers.Add(layer);
                    lastStates[layer] = state;
                }
                if (changedLayers.Count > byte.MaxValue)
                    throw new InvalidOperationException("NetworkAnimator supports at most 255 layers");
                payload.Write((byte)changedLayers.Count);
                foreach (int layer in changedLayers) WriteLayer(payload, layer);
                if (weights > 0 || changed.Count > 0 || changedLayers.Count > 0)
                    NetworkManager.SendAnimator(this, payload.ToArray());
            }
        }

        /// <summary>Use this for transient trigger events; Animator.SetTrigger alone cannot be sampled reliably.</summary>
        public void SetTrigger(string parameterName) => SetTrigger(Animator.StringToHash(parameterName));

        public void SetTrigger(int hash) => ChangeTrigger(hash, false);

        /// <summary>Clear a pending trigger. This does not rewind a transition already taken.</summary>
        public void ResetTrigger(string parameterName) => ResetTrigger(Animator.StringToHash(parameterName));
        public void ResetTrigger(int hash) => ChangeTrigger(hash, true);

        private void ChangeTrigger(int hash, bool reset)
        {
            if (!IsSpawned) throw new InvalidOperationException("NetworkAnimator is not spawned");
            if (writer == AnimatorWriter.Server ? !HasAuthority : !IsOwner)
                throw new InvalidOperationException("Only the configured Animator writer can change a network trigger");
            EnsureAnimator();
            bool found = false;
            foreach (var parameter in animator.parameters)
                if (parameter.nameHash == hash && parameter.type == AnimatorControllerParameterType.Trigger)
                    found = true;
            if (!found) throw new ArgumentException($"Animator has no trigger with hash {hash}", nameof(hash));
            if (reset) animator.ResetTrigger(hash);
            else animator.SetTrigger(hash);
            if (!IsParameterSynchronized(hash)) return;
            using (var payload = new NetWriter())
            {
                payload.Write((ushort)1);
                payload.Write(hash);
                payload.Write(reset ? ResetTriggerRecord : (byte)AnimatorControllerParameterType.Trigger);
                payload.Write((byte)0);
                NetworkManager.SendAnimator(this, payload.ToArray());
            }
        }

        public byte[] CaptureState()
        {
            using var state = new NetWriter();
            WriteExtraSnapshot(state);
            return state.ToArray();
        }

        protected override void WriteExtraSnapshot(NetWriter output)
        {
            EnsureAnimator();
            var parameters = animator.parameters;
            ushort count = 0;
            foreach (var parameter in parameters)
                if (parameter.type != AnimatorControllerParameterType.Trigger && IsParameterSynchronized(parameter.nameHash)) count++;
            output.Write(checked((ushort)(count + (synchronizeLayerWeights ? Math.Max(0, animator.layerCount - 1) : 0))));
            if (synchronizeLayerWeights) WriteWeights(output, false);
            foreach (var parameter in parameters)
                if (parameter.type != AnimatorControllerParameterType.Trigger && IsParameterSynchronized(parameter.nameHash)) WriteParameter(output, parameter);
            if (animator.layerCount > byte.MaxValue)
                throw new InvalidOperationException("NetworkAnimator supports at most 255 layers");
            output.Write((byte)animator.layerCount);
            for (int layer = 0; layer < animator.layerCount; layer++) WriteLayer(output, layer);
        }

        protected override void ReadExtraSnapshot(NetReader reader)
        {
            EnsureAnimator();
            if (NetworkObject.HasCompletedSpawn && IsOwner && writer == AnimatorWriter.Owner) return;
            bool initialize = !NetworkObject.HasCompletedSpawn;
            Apply(reader, snapshot: true, initialize: initialize);
            if (initialize && animator.isActiveAndEnabled) animator.Update(0f);
            CacheCurrent();
        }

        internal override void WriteExtraOwnerState(NetWriter output)
        {
            bool ownerWritten = writer == AnimatorWriter.Owner;
            output.Write(ownerWritten);
            if (ownerWritten) WriteExtraSnapshot(output);
        }

        internal override void ReadExtraOwnerState(NetReader reader)
        {
            bool ownerWritten = reader.ReadBool();
            if (ownerWritten != (writer == AnimatorWriter.Owner))
                throw new InvalidOperationException("Animator writer differs across workers");
            if (ownerWritten) ReadExtraSnapshot(reader);
        }

        internal void SendOwnerAnimation(byte[] payload) => SendRpc(nameof(SubmitAnimationRpc), payload);

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
        private void SubmitAnimationRpc(byte[] payload, SessionId sender)
        {
            if (!HasAuthority || !AcceptOwnerState(sender, payload)) return;
            NetworkManager.SendAnimator(this, payload);
        }

        internal bool AcceptOwnerState(SessionId sender, byte[] payload)
        {
            if (writer != AnimatorWriter.Owner || sender.Value == 0 || sender != OwnerSession) return false;
            using (var reader = new NetReader(payload))
            {
                Apply(reader);
                if (reader.HasRemaining) throw new InvalidOperationException("Extra NetworkAnimator data");
            }
            return true;
        }

        internal void AcceptServerState(byte[] payload)
        {
            if (IsOwner && writer == AnimatorWriter.Owner) return;
            using (var reader = new NetReader(payload))
            {
                Apply(reader);
                if (reader.HasRemaining) throw new InvalidOperationException("Extra NetworkAnimator data");
            }
        }

        private void Apply(NetReader reader, bool snapshot = false, bool initialize = false)
        {
            EnsureAnimator();
            var parameters = animator.parameters;
            int count = reader.ReadUShort();
            for (int i = 0; i < count; i++)
            {
                int hash = reader.ReadInt();
                byte record = reader.ReadByte();
                bool reset = record == ResetTriggerRecord;
                var type = reset ? AnimatorControllerParameterType.Trigger : (AnimatorControllerParameterType)record;
                if ((byte)type == LayerWeight)
                {
                    float weight = reader.ReadFloat();
                    if (!float.IsFinite(weight)) throw new InvalidOperationException("Invalid layer weight");
                    if (synchronizeLayerWeights && hash > 0 && hash < animator.layerCount)
                        animator.SetLayerWeight(hash, weight);
                    continue;
                }
                bool known = false;
                foreach (var parameter in parameters)
                    if (parameter.nameHash == hash && parameter.type == type) known = IsParameterSynchronized(hash);
                // A replica can receive state before its visual controller is ready. Consume the payload regardless.
                switch (type)
                {
                    case AnimatorControllerParameterType.Bool: { bool value = reader.ReadBool(); if (known) animator.SetBool(hash, value); break; }
                    case AnimatorControllerParameterType.Int: { int value = reader.ReadInt(); if (known) animator.SetInteger(hash, value); break; }
                    case AnimatorControllerParameterType.Float: { float value = reader.ReadFloat(); if (known) animator.SetFloat(hash, value); break; }
                    case AnimatorControllerParameterType.Trigger:
                        if (snapshot) throw new InvalidOperationException("A persistent animation snapshot cannot contain triggers.");
                        if (known)
                        {
                            if (reset) animator.ResetTrigger(hash);
                            else animator.SetTrigger(hash);
                        }
                        break;
                    default: throw new InvalidOperationException($"Unsupported Animator parameter type {type}");
                }
            }
            int layers = reader.ReadByte();
            for (int i = 0; i < layers; i++)
            {
                int layer = reader.ReadByte();
                int state = reader.ReadInt();
                float time = reader.ReadFloat();
                if (layer >= animator.layerCount) continue;
                if (state != 0 && (initialize || PresentState(layer).fullPathHash != state))
                    animator.Play(state, layer, time);
            }
        }

        private void CacheCurrent()
        {
            lastValues.Clear();
            foreach (var parameter in animator.parameters)
                if (parameter.type != AnimatorControllerParameterType.Trigger && IsParameterSynchronized(parameter.nameHash))
                    lastValues[parameter.nameHash] = ReadParameter(parameter);
            for (int layer = 0; layer < animator.layerCount; layer++)
            {
                lastStates[layer] = PresentState(layer).fullPathHash;
                if (synchronizeLayerWeights) lastWeights[layer] = animator.GetLayerWeight(layer);
            }
        }

        private void WriteWeights(NetWriter output, bool changedOnly)
        {
            for (int layer = 1; layer < animator.layerCount; layer++)
            {
                float weight = animator.GetLayerWeight(layer);
                if (changedOnly && weight == lastWeights[layer]) continue;
                output.Write(layer);
                output.Write(LayerWeight);
                output.Write(weight);
                if (changedOnly) lastWeights[layer] = weight;
            }
        }

        private object ReadParameter(AnimatorControllerParameter parameter)
        {
            int hash = parameter.nameHash;
            switch (parameter.type)
            {
                case AnimatorControllerParameterType.Bool: return animator.GetBool(hash);
                case AnimatorControllerParameterType.Int: return animator.GetInteger(hash);
                case AnimatorControllerParameterType.Float: return animator.GetFloat(hash);
                default: throw new InvalidOperationException($"Unsupported Animator parameter type {parameter.type}");
            }
        }

        private void WriteParameter(NetWriter output, AnimatorControllerParameter parameter)
        {
            output.Write(parameter.nameHash);
            output.Write((byte)parameter.type);
            switch (parameter.type)
            {
                case AnimatorControllerParameterType.Bool: output.Write(animator.GetBool(parameter.nameHash)); break;
                case AnimatorControllerParameterType.Int: output.Write(animator.GetInteger(parameter.nameHash)); break;
                case AnimatorControllerParameterType.Float: output.Write(animator.GetFloat(parameter.nameHash)); break;
            }
        }

        private AnimatorStateInfo PresentState(int layer)
        {
            if (animator.IsInTransition(layer))
            {
                var next = animator.GetNextAnimatorStateInfo(layer);
                if (next.fullPathHash != 0) return next;
            }
            return animator.GetCurrentAnimatorStateInfo(layer);
        }

        private void WriteLayer(NetWriter output, int layer)
        {
            // An exiting gesture is not a new gesture on a destination or observer.
            var state = PresentState(layer);
            output.Write((byte)layer);
            output.Write(state.fullPathHash);
            output.Write(state.normalizedTime);
        }
    }
}
