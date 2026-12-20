using System.Collections.Generic;
using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.Soccer
{
    // Handles soccer input, team, animation, and ball contact on the authoritative shard.
    public class SoccerPlayer : NetworkBehaviour
    {
        public const float Speed = 16f;
        public const float Size = 1.6f * 4f / 3f;
        public Vector3 AttackingGoal => new Vector3(Team == 0 ? 52 : -52, 0, 0);
        public Vector2 MoveInput { get; protected set; }
        public readonly NetworkVariable<int> TeamIndex = new(-1);
        public int Team => Mathf.Max(0, TeamIndex.Value);
        Renderer[] renderers;
        SampleWaveLayer wave;
        SoccerNetworkIndicator indicator;
        public static int RosterIndex(NetworkManager manager, SessionId owner)
        {
            int index = 0;
            foreach (var session in manager.ConnectedClientsIds)
                if (session.Value < owner.Value) index++;
            return index;
        }
        bool wasSimulating;
        protected Rigidbody body;
        protected virtual bool SimulatesMovement => HasAuthority;
        protected Animator animator;
        NetworkAnimator networkAnimator;
        float inputReceived, nextInput;
        public bool WaveKeyEnabled { get; set; } = true;
        public System.Func<Vector2> KeyboardInput { private get; set; }
        Vector2 lastSent;
        readonly Dictionary<ulong,float> kickedBalls = new();
        public override void OnNetworkSpawn()
        {
            body = GetComponent<Rigidbody>();
            animator = GetComponentInChildren<Animator>();
            networkAnimator = GetComponent<NetworkAnimator>();
            wave = animator.GetComponent<SampleWaveLayer>();
            renderers = GetComponentsInChildren<Renderer>();
            indicator = GetComponent<SoccerNetworkIndicator>();
            TeamIndex.Changed += TeamChanged;
            ApplyAuthority();
            if (HasAuthority && TeamIndex.Value < 0) TeamIndex.Value = RosterIndex(NetworkManager, OwnerSession) & 1;
            ApplyTeamColor();
        }
        public override void OnNetworkDespawn() => TeamIndex.Changed -= TeamChanged;
        void TeamChanged(int previous, int current) => ApplyTeamColor();
        protected virtual Color TeamColor => Team == 0 ? SoccerSession.Blue : SoccerSession.Orange;
        protected void ApplyTeamColor()
        {
            if (renderers == null) return;
            var tint = new MaterialPropertyBlock();
            Color color = TeamColor;
            tint.SetColor("_BaseColor", color); tint.SetColor("_Color", color);
            foreach (var renderer in renderers)
                if (!indicator || renderer != indicator.bodyRenderer) renderer.SetPropertyBlock(tint);
            if (indicator) indicator.SetRestingColor(color);
        }
        public override void OnSimulationAuthorityChanged() { ApplyAuthority(); kickedBalls.Clear(); }
        void ApplyAuthority()
        {
            if (!body) return;
            bool simulate = SimulatesMovement;
            body.isKinematic = !simulate;
            // Local physics interpolation is independent of the network snapshot buffer.
            body.interpolation = simulate ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            body.detectCollisions = NetworkManager.IsServer || simulate;
            if (simulate && !wasSimulating)
            {
                body.position = transform.position;
                body.linearVelocity = new Vector3(MoveInput.x, 0, MoveInput.y) * Speed;
            }
            wasSimulating = simulate;
        }
        protected void Update()
        {
            if (!IsSpawned || !IsOwner) return;
            if (WaveKeyEnabled && UnityEngine.Input.GetKeyDown(KeyCode.Space)) RequestWave();
            Vector2 input = SoccerStick.Input;
            if (input.sqrMagnitude < .001f)
                input = KeyboardInput?.Invoke() ?? new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            input = Vector2.ClampMagnitude(input, 1);
            SubmitInput(input);
        }

        protected virtual void SubmitInput(Vector2 input)
        {
            if (Time.unscaledTime >= nextInput || input != lastSent)
            {
                SetMoveRpc(input);
                lastSent = input;
                nextInput = Time.unscaledTime + 1f / NetworkManager.TickRate;
            }
        }
        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.UnreliableSequenced)]
        public void SetMoveRpc(Vector2 input) => ApplyMoveInput(input);

        internal void ApplyMoveInput(Vector2 input)
        {
            if (!HasAuthority || !float.IsFinite(input.x) || !float.IsFinite(input.y)) return;
            ApplyLocalInput(input);
        }

        protected void ApplyLocalInput(Vector2 input)
        {
            MoveInput = Vector2.ClampMagnitude(input, 1);
            inputReceived = Time.unscaledTime;
        }
        internal bool SuppressRemoteContactProbe { get; set; }

        public virtual void RequestWave()
        {
            if (!IsSpawned || !IsOwner || wave.IsBusy) return;
            if (HasAuthority) Celebrate(); else RequestWaveRpc();
        }
        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestWaveRpc() { Celebrate(); }

        public virtual void Celebrate()
        {
            if (HasAuthority) PlayWave();
        }
        protected void PlayWave() => wave.TryWave(networkAnimator);

        protected void OnCollisionEnter(Collision collision) => TryKick(collision);
        protected void OnCollisionStay(Collision collision) => TryKick(collision);
        protected void OnCollisionExit(Collision collision)
        {
            if (collision.collider.TryGetComponent(out SoccerBall ball)) EndBallContact(ball);
        }
        void TryKick(Collision collision)
        {
            if (!IsSpawned || !SimulatesMovement) return;
            if (collision.collider.TryGetComponent(out SoccerBall ball)) TryKickBall(ball, body.position, MoveInput);
        }

        internal void EndBallContact(SoccerBall ball)
        {
            if (ball.IsSpawned) kickedBalls.Remove(ball.NetworkObject.EntityId.Value);
        }

        internal void TryKickBall(SoccerBall ball, Vector3 position, Vector2 move)
        {
            if (!ball.IsSpawned || ball.NetworkManager != NetworkManager) return;
            Vector3 toward = ball.transform.position - position;
            bool overhead = toward.y > ball.ContactRadius + .65f;
            toward.y = 0;
            if (!overhead && Vector3.Dot(new Vector3(move.x, 0, move.y), toward.normalized) <= .05f) return;
            ulong id = ball.EntityId.Value;
            bool continued = kickedBalls.TryGetValue(id, out float nextLift);
            if (continued && Time.unscaledTime < nextLift) return;

            // The initial contact kicks. Sustained contact only lifts a trapped ball.
            kickedBalls[id] = Time.unscaledTime + .4f;
            Kick(ball, position, continued || overhead);
        }

        protected virtual void Kick(SoccerBall ball, Vector3 position, bool liftOnly) =>
            ball.ContactFrom(NetworkObject, position, liftOnly);

        protected void FixedUpdate()
        {
            if (!IsSpawned || !SimulatesMovement) return;
            if (Time.unscaledTime - inputReceived > .25f) MoveInput = Vector2.zero;
            Vector3 desired = new Vector3(MoveInput.x, 0, MoveInput.y) * Speed;
            Vector3 pos = body.position;
            if ((pos.x <= -50.5f && desired.x < 0) || (pos.x >= 50.5f && desired.x > 0)) desired.x = 0;
            if ((pos.z <= -32.3f && desired.z < 0) || (pos.z >= 32.3f && desired.z > 0)) desired.z = 0;
            body.linearVelocity = desired;
            if (desired.sqrMagnitude > .001f) body.MoveRotation(Quaternion.LookRotation(desired));
            animator.SetFloat("Speed", MoveInput.magnitude);
        }
        protected override void WriteHandoffState(NetWriter writer)
        {
            writer.Write(MoveInput.x); writer.Write(MoveInput.y);
            writer.Write(Mathf.Max(0, .25f - (Time.unscaledTime - inputReceived)));
        }
        protected override void ReadHandoffState(NetReader reader)
        {
            MoveInput = new Vector2(reader.ReadFloat(), reader.ReadFloat());
            inputReceived = Time.unscaledTime - .25f + reader.ReadFloat();
        }
    }
}
