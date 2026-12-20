using UnityEngine;

namespace AtlasNet
{
    public enum TransformWriter { Server, Owner }

    /// <summary>Position and rotation have independent writers; owner authority need not cover an entire entity.</summary>
    [AddComponentMenu("AtlasNet/Network Transform")]
    public sealed class NetworkTransform : NetworkBehaviour
    {
        [SerializeField, Tooltip("Defaults to this object's Transform.")]
        private Transform target;
        [SerializeField, Tooltip("Sync relative to the parent. The target hierarchy must match on all peers.")]
        private bool inLocalSpace;
        [SerializeField] private bool syncPosition = true;
        [SerializeField] private bool syncRotation = true;
        [SerializeField, Tooltip("Sync the target's local scale. Parent scale must match across peers.")]
        private bool syncScale;
        [SerializeField] private TransformWriter scaleWriter = TransformWriter.Server;
        [SerializeField] private TransformWriter positionWriter = TransformWriter.Server;
        [SerializeField] private TransformWriter rotationWriter = TransformWriter.Owner;
        [SerializeField, Range(1, 30), Tooltip("Check for changes once per this many network ticks.")]
        private int sendIntervalTicks = 1;
        [SerializeField, Min(0), Tooltip("Minimum position change since the last position sent, in units of the chosen space.")]
        private float positionThreshold = 0.001f;
        [SerializeField, Min(0), Tooltip("Minimum rotation change since the last rotation sent, in degrees.")]
        private float rotationThreshold = 0.1f;
        [SerializeField, Min(0), Tooltip("Minimum local scale change since the last update.")]
        private float scaleThreshold = 0.001f;
        [SerializeField, Tooltip("Buffer pose channels received from another writer on joined clients.")]
        private bool interpolate = true;
        [SerializeField, Tooltip("Also buffer server updates for the controlling client.")]
        private bool interpolateOwner = true;
        [SerializeField, Min(1), Tooltip("Display delay in network ticks. The effective delay is at least two send intervals.")]
        private int interpolationBufferTicks = 3;
        [SerializeField, Tooltip("Apply large position changes immediately instead of interpolating across them.")]
        private bool snapOnLargeMove;
        [SerializeField, Min(0), Tooltip("Distance between consecutive received positions, in units of the chosen space.")]
        private float snapDistance = 5f;

        [System.Serializable]
        private sealed class Axes
        {
            public bool x = true, y = true, z = true;
            internal bool All => x && y && z;
            internal Vector3 Select(Vector3 incoming, Vector3 current) =>
                new Vector3(x ? incoming.x : current.x, y ? incoming.y : current.y, z ? incoming.z : current.z);
        }

        [SerializeField] private Axes positionAxes = new();
        [SerializeField] private Axes rotationAxes = new();
        [SerializeField] private Axes scaleAxes = new();

        [SerializeField, Tooltip("Pack only changed channels in native transform updates. Requires matching client builds.")]
        private bool compactDeltas;
        [SerializeField, Tooltip("Pack normalized quaternion components as four signed 16-bit values.")]
        private bool useQuaternionCompression;
        [SerializeField, Tooltip("Half precision position and scale. Use full precision in large worlds.")]
        private bool useHalfFloatPrecision;
        [SerializeField, Tooltip("Use sequenced state delivery. Disable for reliable individual transform messages.")]
        private bool useUnreliableDeltas = true;
        [SerializeField] private bool usePositionSlerp;
        public bool CompactDeltas { get => compactDeltas; set => compactDeltas = value; }
        public bool UseQuaternionCompression { get => useQuaternionCompression; set => useQuaternionCompression = value; }
        public bool UseHalfFloatPrecision { get => useHalfFloatPrecision; set => useHalfFloatPrecision = value; }
        public bool UseUnreliableDeltas { get => useUnreliableDeltas; set => useUnreliableDeltas = value; }
        public bool UsePositionSlerp { get => usePositionSlerp; set => usePositionSlerp = value; }
        public bool SyncPositionX { get => positionAxes.x; set => positionAxes.x = value; }
        public bool SyncPositionY { get => positionAxes.y; set => positionAxes.y = value; }
        public bool SyncPositionZ { get => positionAxes.z; set => positionAxes.z = value; }
        public bool SyncRotAngleX { get => rotationAxes.x; set => rotationAxes.x = value; }
        public bool SyncRotAngleY { get => rotationAxes.y; set => rotationAxes.y = value; }
        public bool SyncRotAngleZ { get => rotationAxes.z; set => rotationAxes.z = value; }
        public bool SyncScaleX { get => scaleAxes.x; set => scaleAxes.x = value; }
        public bool SyncScaleY { get => scaleAxes.y; set => scaleAxes.y = value; }
        public bool SyncScaleZ { get => scaleAxes.z; set => scaleAxes.z = value; }

        private Vector3 lastSentPosition, lastSentScale;
        private Quaternion lastSentRotation;
        private Vector3 lastReceivedPosition;
        private readonly BufferedInterpolator<Vector3> positions = new(Vector3.Lerp);
        private readonly BufferedInterpolator<Quaternion> rotations = new(Quaternion.Slerp);
        private readonly BufferedInterpolator<Vector3> scales = new(Vector3.Lerp);
        private bool positionBuffered, rotationBuffered, scaleBuffered;
        private Rigidbody simulationBody;

        public int SendIntervalTicks => Mathf.Max(1, sendIntervalTicks);
        public TransformWriter PositionWriter => positionWriter;
        public TransformWriter RotationWriter => rotationWriter;
        public bool SyncPosition => syncPosition;
        public bool SyncRotation => syncRotation;
        public bool InLocalSpace => inLocalSpace;
        public bool Interpolate { get => interpolate; set { if (interpolate != value) { interpolate = value; ResetPose(); } } }
        public bool InterpolateOwner => interpolateOwner;
        public float PositionThreshold { get => positionThreshold; set => positionThreshold = Mathf.Max(0, value); }
        public float RotAngleThreshold { get => rotationThreshold; set => rotationThreshold = Mathf.Max(0, value); }
        public float ScaleThreshold { get => scaleThreshold; set => scaleThreshold = Mathf.Max(0, value); }
        public bool SyncScale => syncScale;
        public TransformWriter ScaleWriter => scaleWriter;
        internal Transform Target => target != null ? target : transform;

        private Vector3 Position
        {
            get => inLocalSpace ? Target.localPosition : Target.position;
            set
            {
                if (!positionAxes.All) value = positionAxes.Select(value, Position);
                if (inLocalSpace) Target.localPosition = value;
                else Target.position = value;
            }
        }

        private Quaternion Rotation
        {
            get => inLocalSpace ? Target.localRotation : Target.rotation;
            set
            {
                if (!rotationAxes.All) value = Quaternion.Euler(rotationAxes.Select(value.eulerAngles, Rotation.eulerAngles));
                if (inLocalSpace) Target.localRotation = value;
                else Target.rotation = value;
            }
        }

        private Vector3 Scale
        {
            get => Target.localScale;
            set => Target.localScale = scaleAxes.All ? value : scaleAxes.Select(value, Target.localScale);
        }

        private bool RotationChanged(Quaternion rotation)
        {
            float threshold = Mathf.Max(0, rotationThreshold);
            if (rotationAxes.All) return Quaternion.Angle(rotation, lastSentRotation) > threshold;
            var previous = lastSentRotation.eulerAngles;
            var current = rotation.eulerAngles;
            return (rotationAxes.x && Mathf.Abs(Mathf.DeltaAngle(previous.x, current.x)) > threshold)
                || (rotationAxes.y && Mathf.Abs(Mathf.DeltaAngle(previous.y, current.y)) > threshold)
                || (rotationAxes.z && Mathf.Abs(Mathf.DeltaAngle(previous.z, current.z)) > threshold);
        }

        private bool IsBorrowedGhost => simulationBody && !simulationBody.isKinematic && NetworkObject.IsGhost &&
            TryGetComponent<NetworkRigidbody>(out var physics) && physics.Borrowed;

        private void Awake() => simulationBody = Target.GetComponent<Rigidbody>();

        private void SamplePose(out Vector3 position, out Quaternion rotation)
        {
            if (!simulationBody || simulationBody.isKinematic)
            {
                position = Position;
                rotation = Rotation;
                return;
            }

            // Rigidbody interpolation offsets Transform from the actual simulation pose.
            position = simulationBody.position;
            rotation = simulationBody.rotation;
            if (inLocalSpace && Target.parent)
            {
                position = Target.parent.InverseTransformPoint(position);
                rotation = Quaternion.Inverse(Target.parent.rotation) * rotation;
            }
        }

        public override void OnNetworkSpawn() => ResetPose();

        private void Update()
        {
            if (!(positionBuffered || rotationBuffered || scaleBuffered) ||
                !IsSpawned || NetworkManager.IsServer || !interpolate) return;
            double displayTime = Time.unscaledTimeAsDouble -
                (double)Mathf.Max(interpolationBufferTicks, SendIntervalTicks * 2) / NetworkManager.TickRate;
            if (positionBuffered)
            {
                Position = positions.Evaluate(displayTime, usePositionSlerp ? Vector3.Slerp : Vector3.Lerp);
                positionBuffered = positions.HasPending(displayTime);
            }
            if (rotationBuffered)
            {
                Rotation = rotations.Evaluate(displayTime);
                rotationBuffered = rotations.HasPending(displayTime);
            }
            if (scaleBuffered)
            {
                Scale = scales.Evaluate(displayTime);
                scaleBuffered = scales.HasPending(displayTime);
            }
        }

        /// <summary>Move server-written channels immediately in the configured transform space.</summary>
        public void Teleport(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (!HasAuthority) throw new System.InvalidOperationException("Teleport requires simulation authority.");
            byte flags = 0;
            if (syncPosition && positionWriter == TransformWriter.Server) { Position = position; flags |= 1; }
            if (syncRotation && rotationWriter == TransformWriter.Server) { Rotation = rotation; flags |= 2; }
            if (syncScale && scaleWriter == TransformWriter.Server) { Scale = scale; flags |= 4; }
            if (flags == 0) throw new System.InvalidOperationException("No server-written channels are enabled.");
            ResetPose();
            NetworkManager.SendTransform(this, (byte)(flags | 8), Position, Rotation, Scale);
        }

        public override void OnNetworkTick()
        {
            if (NetworkManager.Tick % (uint)SendIntervalTicks != 0) return;
            SamplePose(out Vector3 position, out Quaternion rotation);
            float distance = Mathf.Max(0, positionThreshold);
            byte flags = 0;
            if (syncPosition && CanWrite(positionWriter) && positionAxes.Select(position - lastSentPosition, Vector3.zero).sqrMagnitude > distance * distance)
            {
                flags |= 1;
                lastSentPosition = position;
            }
            if (syncRotation && CanWrite(rotationWriter) && RotationChanged(rotation))
            {
                flags |= 2;
                lastSentRotation = rotation;
            }
            Vector3 scale = Target.localScale;
            float scaleDelta = Mathf.Max(0, scaleThreshold);
            if (syncScale && CanWrite(scaleWriter) && scaleAxes.Select(scale - lastSentScale, Vector3.zero).sqrMagnitude > scaleDelta * scaleDelta)
            {
                flags |= 4;
                lastSentScale = scale;
            }
            if (flags != 0) NetworkObject.Manager.SendTransform(this, flags, position, rotation, scale);
        }

        private bool CanWrite(TransformWriter writer) => writer == TransformWriter.Owner ? IsOwner : HasAuthority;

        internal bool AcceptOwnerState(SessionId sender, byte flags, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (sender != OwnerSession || sender.Value == 0 || (flags & ~7) != 0) return false;
            if ((flags & 1) != 0 && positionWriter != TransformWriter.Owner) return false;
            if ((flags & 2) != 0 && rotationWriter != TransformWriter.Owner) return false;
            if ((flags & 1) != 0 && !syncPosition) return false;
            if ((flags & 2) != 0 && !syncRotation) return false;
            if ((flags & 4) != 0 && (!syncScale || scaleWriter != TransformWriter.Owner)) return false;
            if ((flags & 1) != 0) Position = position;
            if ((flags & 2) != 0) Rotation = rotation;
            if ((flags & 4) != 0) Scale = scale;
            return true;
        }

        internal void AcceptServerState(byte flags, Vector3 position, Quaternion rotation, Vector3 scale, bool snapPose = false)
        {
            if (IsBorrowedGhost) return;
            bool applyPosition = syncPosition && (flags & 1) != 0 && !(IsOwner && positionWriter == TransformWriter.Owner);
            bool applyRotation = syncRotation && (flags & 2) != 0 && !(IsOwner && rotationWriter == TransformWriter.Owner);
            bool applyScale = syncScale && (flags & 4) != 0 && !(IsOwner && scaleWriter == TransformWriter.Owner);
            bool buffer = interpolate && (interpolateOwner || !IsOwner) && !NetworkManager.IsServer && !snapPose;
            float distance = Mathf.Max(0, snapDistance);
            bool snap = buffer && applyPosition && snapOnLargeMove &&
                positionAxes.Select(position - lastReceivedPosition, Vector3.zero).sqrMagnitude > distance * distance;
            double now = Time.unscaledTimeAsDouble;

            if (applyPosition)
            {
                lastReceivedPosition = position;
                positionBuffered = buffer && !snap;
                if (positionBuffered) positions.Add(now, position);
                else
                {
                    Position = position;
                    positions.Reset(now, position);
                }
            }
            if (applyRotation)
            {
                rotationBuffered = buffer && !snap;
                if (rotationBuffered) rotations.Add(now, rotation);
                else
                {
                    Rotation = rotation;
                    rotations.Reset(now, rotation);
                }
            }
            if (applyScale)
            {
                scaleBuffered = buffer && !snap;
                if (scaleBuffered) scales.Add(now, scale);
                else
                {
                    Scale = scale;
                    scales.Reset(now, scale);
                }
            }
        }

        protected override void WriteExtraSnapshot(NetWriter writer)
        {
            SamplePose(out Vector3 position, out Quaternion rotation);
            writer.Write(position);
            writer.Write(rotation);
            if (syncScale) writer.Write(Target.localScale);
        }

        internal override void ReadExtraSnapshotChannels(NetReader reader, byte channels)
        {
            Vector3 position = reader.ReadVector3();
            Quaternion rotation = reader.ReadQuaternion();
            Vector3 scale = syncScale ? reader.ReadVector3() : default;
            if (IsBorrowedGhost) return;
            if (NetworkObject.HasCompletedSpawn && !NetworkManager.IsServer)
            {
                // Refreshes use the same interpolation and writer rules as live samples.
                AcceptServerState(channels, position, rotation, scale);
                return;
            }

            Position = position;
            Rotation = rotation;
            if (syncScale) Scale = scale;
            ResetPose();
        }

        private void ResetPose()
        {
            lastSentPosition = lastReceivedPosition = Position;
            lastSentRotation = Rotation;
            double now = Time.unscaledTimeAsDouble;
            positions.Reset(now, lastSentPosition);
            rotations.Reset(now, lastSentRotation);
            lastSentScale = Target.localScale;
            scales.Reset(now, lastSentScale);
            positionBuffered = rotationBuffered = scaleBuffered = false;
        }

        internal override void WriteExtraOwnerState(NetWriter writer)
        {
            byte flags = 0;
            if (syncPosition && positionWriter == TransformWriter.Owner) flags |= 1;
            if (syncRotation && rotationWriter == TransformWriter.Owner) flags |= 2;
            if (syncScale && scaleWriter == TransformWriter.Owner) flags |= 4;
            writer.Write(flags);
            if ((flags & 1) != 0) writer.Write(Position);
            if ((flags & 2) != 0) writer.Write(Rotation);
            if ((flags & 4) != 0) writer.Write(Target.localScale);
        }

        internal override void ReadExtraOwnerState(NetReader reader)
        {
            byte flags = reader.ReadByte();
            byte expected = 0;
            if (syncPosition && positionWriter == TransformWriter.Owner) expected |= 1;
            if (syncRotation && rotationWriter == TransformWriter.Owner) expected |= 2;
            if (syncScale && scaleWriter == TransformWriter.Owner) expected |= 4;
            if (flags != expected) throw new System.InvalidOperationException("Owner transform channels differ across workers");
            if ((flags & 1) != 0)
            {
                Position = reader.ReadVector3();
                lastSentPosition = lastReceivedPosition = Position;
                positions.Reset(Time.unscaledTimeAsDouble, lastSentPosition);
                positionBuffered = false;
            }
            if ((flags & 2) != 0)
            {
                Rotation = reader.ReadQuaternion();
                lastSentRotation = Rotation;
                rotations.Reset(Time.unscaledTimeAsDouble, lastSentRotation);
                rotationBuffered = false;
            }
            if ((flags & 4) != 0)
            {
                Scale = reader.ReadVector3();
                lastSentScale = Scale;
                scales.Reset(Time.unscaledTimeAsDouble, lastSentScale);
                scaleBuffered = false;
            }
        }
    }
}
