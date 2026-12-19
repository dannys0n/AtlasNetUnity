#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AtlasNet;
using AtlasNet.Native;
using AtlasNet.Samples.Soccer;
using UnityEngine;
using NativeClient = AtlasNet.Native.AtlasNetNativeClient;

// Each native connection stays with
// its worker after admission and runs without a Unity replica or separate process.
internal sealed class NativeSoccerLoadClients : IDisposable
{
    private const int Limit = 200;
    private const int SoccerClientsPerWorker = 5;
    private const int ParallelJoins = 8;
    private readonly bool scaleMode;
    private readonly string endpoint;
    private readonly double moveInterval;
    private readonly object gate = new();
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly int clientsPerWorker;
    private readonly float ballRadius;
    private readonly WorkerStatus[] workers;
    private volatile int target;
    private int workerCount, joinsInFlight, nextBot = -1;
    private double nextJoin;
    private volatile bool stopping;
    private volatile bool patrol;
    private volatile string error;
    private string count = "1";

    public NativeSoccerLoadClients(string host, int port, int tickRate, bool scaleMode, float ballRadius)
    {
        this.scaleMode = scaleMode;
        clientsPerWorker = scaleMode ? 10 : SoccerClientsPerWorker;
        this.ballRadius = ballRadius;
        workers = new WorkerStatus[(Limit + clientsPerWorker - 1) / clientsPerWorker];
        endpoint = $"{host}:{port}";
        moveInterval = 1d / tickRate;
    }

    public void SetTarget(int value)
    {
        lock (gate)
        {
            if (stopping) return;
            target = Mathf.Clamp(value, 0, Limit);
            int required = (target + clientsPerWorker - 1) / clientsPerWorker;
            while (workerCount < required)
            {
                int index = workerCount++;
                var status = new WorkerStatus();
                workers[index] = status;
                var thread = new Thread(() => Run(index, status))
                {
                    IsBackground = true,
                    Name = $"AtlasNet load clients {index + 1}"
                };
                thread.Start();
            }
            Monitor.PulseAll(gate);
        }
    }

    public string Status
    {
        get
        {
            int connected = 0, active = 0, failed = 0;
            foreach (var worker in workers)
            {
                if (worker == null) break;
                connected += worker.Connected;
                active += worker.Active;
                failed += worker.Failed;
            }
            return $"Load clients {connected}/{target}  |  Active {active}  |  Failed {failed}";
        }
    }

    private sealed class WorkerStatus
    {
        public volatile int Connected;
        public volatile int Active;
        public volatile int Failed;
    }

    public void DrawControls(bool isConnected)
    {
        GUILayout.Space(14);
        GUILayout.Label(Status);
        if (!scaleMode)
            patrol = GUILayout.Toggle(patrol, "Patrol (off: Soccer AI)");
        GUILayout.BeginHorizontal();
        GUILayout.Label("Clients per action");
        count = GUILayout.TextField(count, 3, GUILayout.Width(45));
        GUILayout.EndHorizontal();
        int.TryParse(count, out int amount);
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && isConnected && amount > 0 && target < Limit;
        GUILayout.Space(7);
        if (GUILayout.Button("Spawn headless clients", GUILayout.Height(28))) SetTarget(target + amount);
        GUI.enabled = enabled && amount > 0 && target > 0;
        GUILayout.Space(10);
        if (GUILayout.Button("Despawn headless clients", GUILayout.Height(28))) SetTarget(target - amount);
        GUI.enabled = enabled && target > 0;
        GUILayout.Space(10);
        if (GUILayout.Button("Despawn all headless clients", GUILayout.Height(28))) SetTarget(0);
        GUI.enabled = enabled;
        if (!string.IsNullOrEmpty(error)) GUILayout.Label(error);
    }

    private int WorkerTarget(int index) => Math.Clamp(target - index * clientsPerWorker, 0, clientsPerWorker);

    private void Run(int index, WorkerStatus status)
    {
        var bots = new List<Bot>(clientsPerWorker);
        var buffer = new byte[65536];
        var random = new System.Random();
        var joins = new List<Task<NativeClient.Handle>>();
        try
        {
            while (!stopping)
            {
                if (bots.Count == 0 && joins.Count == 0)
                {
                    lock (gate)
                    {
                        while (!stopping && WorkerTarget(index) == 0) Monitor.Wait(gate);
                    }
                    if (stopping) break;
                }

                double now = time.Elapsed.TotalSeconds;
                int desired = WorkerTarget(index);
                int active = 0;
                bool usePatrol = patrol;
                for (int i = bots.Count - 1; i >= 0; --i)
                {
                    var bot = bots[i];
                    if (i >= desired || !bot.Update(buffer, time, usePatrol))
                    {
                        bot.Dispose();
                        bots.RemoveAt(i);
                        continue;
                    }
                    if (bot.IsActive(usePatrol)) active++;
                }
                status.Connected = bots.Count;
                status.Active = active;
                for (int i = joins.Count - 1; i >= 0; --i)
                {
                    if (!joins[i].IsCompleted) continue;
                    var handle = joins[i].GetAwaiter().GetResult();
                    joins.RemoveAt(i);
                    if (handle == null)
                    {
                        status.Failed++;
                    }
                    else if (bots.Count < WorkerTarget(index) && !stopping)
                        bots.Add(new Bot(handle, now, .5f + (float)random.NextDouble() * .5f, scaleMode,
                            Interlocked.Increment(ref nextBot), moveInterval, ballRadius));
                    else handle.Dispose();
                }
                while (bots.Count + joins.Count < WorkerTarget(index) && TryReserveJoin())
                    joins.Add(Task.Run(Connect));
                Thread.Sleep(4);
            }
        }
        catch (Exception exception) { error = exception.Message; }
        finally
        {
            foreach (var bot in bots) bot.Dispose();
            status.Connected = status.Active = 0;
            foreach (var join in joins)
                _ = join.ContinueWith(task => task.Result?.Dispose(), TaskScheduler.Default);
        }
    }

    private bool TryReserveJoin()
    {
        lock (gate)
        {
            double now = time.Elapsed.TotalSeconds;
            if (stopping || now < nextJoin || joinsInFlight >= (scaleMode ? ParallelJoins : 1))
                return false;
            joinsInFlight++;
            if (!scaleMode) nextJoin = now + .18;
            return true;
        }
    }

    private NativeClient.Handle Connect()
    {
        NativeClient.Handle handle = null;
        bool admitted = false;
        try
        {
            handle = NativeClient.anu_create();
            admitted = !handle.IsInvalid &&
                NativeClient.anu_connect(handle, endpoint, Array.Empty<byte>(), 0) == NativeClient.Result.Ok;
            return admitted ? handle : null;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return null;
        }
        finally
        {
            try
            {
                if (!admitted) handle?.Dispose();
            }
            finally
            {
                lock (gate)
                {
                    joinsInFlight--;
                    if (!admitted) nextJoin = Math.Max(nextJoin, time.Elapsed.TotalSeconds + .18);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            stopping = true;
            Monitor.PulseAll(gate);
        }
    }

    private sealed class Bot : IDisposable
    {
        private readonly NativeClient.Handle handle;
        private readonly double joinDeadline;
        private readonly float speed;
        private readonly bool scaleMode;
        private readonly Vector3 scaleOrigin;
        private readonly double joinedAt;
        private readonly float patrolPhase;
        private ulong ownEntity, ball;
        private int team;
        private Vector3 position, ballPosition;
        private bool hasPosition;
        private bool readySent;
        private ulong nextSequence;
        private readonly double moveInterval;
        private readonly float ballRadius;
        private bool clearingAirborneBall;
        private double nextMove, nextContact, movementHeartbeat;
        private double lastOwnTransform = double.NegativeInfinity;
        private double lastOwnState = double.NegativeInfinity;
        private Vector2 lastMovement;
        private uint ownEpoch, ownInstance, ballEpoch, ballInstance;

        public Bot(NativeClient.Handle handle, double now, float speed, bool scaleMode, int ordinal, double moveInterval, float ballRadius)
        {
            this.handle = handle;
            this.speed = speed;
            this.scaleMode = scaleMode;
            joinedAt = now;
            patrolPhase = ordinal * 2.39996323f;
            this.moveInterval = moveInterval;
            this.ballRadius = ballRadius;
            nextMove = now + moveInterval * (ordinal * .61803398875 % 1);
            scaleOrigin = new Vector3(Mathf.Lerp(-14, 14, (ordinal % 15) / 14f), 1,
                Mathf.Lerp(-11, 11, (ordinal / 15 % 14) / 13f));
            joinDeadline = now + 10;
        }

        public bool IsActive(bool patrol) => ownEntity != 0 && hasPosition && (scaleMode || patrol || ball != 0);

        public bool Update(byte[] buffer, Stopwatch time, bool patrol)
        {
            double now = time.Elapsed.TotalSeconds;
            // Consume the current receive batch before deciding where to move.
            // Do not turn a receive backlog into a replay of old steering inputs.
            // Five Soccer clients can each drain for 4 ms within a 30 Hz period.
            double receiveDeadline = now + (scaleMode ? .002 : .004);
            int receiveLimit = scaleMode ? 192 : 512;
            for (int i = 0; i < receiveLimit; i++)
            {
                var result = NativeClient.anu_receive(handle, buffer, (uint)buffer.Length, out uint size);
                if (result == NativeClient.Result.Empty) break;
                if (result != NativeClient.Result.Ok) return false;
                ReadSignal(buffer, size, now);
                if (time.Elapsed.TotalSeconds >= receiveDeadline) break;
            }
            if (IsActive(patrol) && !SendDueInput(time.Elapsed.TotalSeconds, patrol)) return false;
            if (!readySent && ownEntity != 0)
            {
                using var ready = new NetWriter();
                if (!Send(NativeShardBackend.ReadyMethod, ready, NetworkDelivery.ReliableOrdered))
                    return false;
                readySent = true;
            }
            return ownEntity != 0 && hasPosition ? now - lastOwnState < 6 : now < joinDeadline;
        }

        private bool SendDueInput(double now, bool patrol)
        {
            if (scaleMode)
            {
                if (now < nextMove) return true;
                AdvanceMoveDeadline(now);
                using var pose = new NetWriter();
                pose.Write(ScaleMotion.Evaluate(scaleOrigin, (float)(now - joinedAt) * 3f));
                return Send(NativeShardBackend.ScalePoseMethod, pose, NetworkDelivery.UnreliableSequenced);
            }
            clearingAirborneBall = !patrol && NativeSoccerLoadDriver.ShouldClearAirborneBall(
                position, ballPosition, ballRadius, clearingAirborneBall);
            if (now >= nextMove)
            {
                AdvanceMoveDeadline(now);
                float attackingGoalX = team == 0 ? 52 : -52;
                Vector2 direction = patrol ? PatrolDirection(now) : NativeSoccerLoadDriver.Steer(
                    position, ballPosition, attackingGoalX, ballRadius, clearingAirborneBall);
                Vector2 movement = direction * speed;
                if (now >= movementHeartbeat || (movement - lastMovement).sqrMagnitude >= .000625f)
                {
                    using var writer = new NetWriter();
                    writer.Write(movement.x);
                    writer.Write(movement.y);
                    if (!Send(NativeShardBackend.LoadMoveMethod, writer, NetworkDelivery.UnreliableSequenced)) return false;
                    lastMovement = movement;
                    movementHeartbeat = now + .08;
                }
            }
            if (!patrol && !clearingAirborneBall && now >= nextContact && (position - ballPosition).sqrMagnitude < 25)
            {
                nextContact = now + .1;
                using var writer = new NetWriter();
                writer.Write(ball);
                if (!Send(NativeShardBackend.RemoteBallContactMethod, writer, NetworkDelivery.UnreliableSequenced)) return false;
            }
            return true;
        }

        private Vector2 PatrolDirection(double now)
        {
            float angle = patrolPhase + (float)(now - joinedAt) * speed * .075f;
            Vector2 waypoint = new(Mathf.Cos(angle) * 32f, Mathf.Sin(angle) * 18f);
            return Vector2.ClampMagnitude((waypoint - new Vector2(position.x, position.z)) * .5f, 1f);
        }

        private void AdvanceMoveDeadline(double now)
        {
            // Keep each client's phase and skip missed slots instead of sending stale input in a burst.
            nextMove += (Math.Floor((now - nextMove) / moveInterval) + 1) * moveInterval;
        }

        private bool Send(uint method, NetWriter writer, NetworkDelivery delivery)
        {
            byte[] packet = NativeShardBackend.EncodeGameplayCommand(NativeShardBackend.AdapterBehaviour,
                method, writer.ToArray(), ++nextSequence, delivery);
            return NativeClient.anu_send(handle, packet, (uint)packet.Length) != NativeClient.Result.Error;
        }

        private void ReadSignal(byte[] buffer, uint size, double now)
        {
            const int signalHeader = 21;
            const int content = 33;
            const int entityHeader = content + 20;
            if (size < content || BitConverter.ToUInt16(buffer, 11) != 7) return;
            uint signal = BitConverter.ToUInt32(buffer, signalHeader);
            if (signal == 0x415507 && size >= content + sizeof(ulong))
            {
                ulong removed = BitConverter.ToUInt64(buffer, content);
                if (removed == ownEntity) { ownEntity = 0; hasPosition = false; }
                if (removed == ball)
                {
                    ball = 0;
                    ballEpoch = ballInstance = 0;
                    clearingAirborneBall = false;
                }
                return;
            }
            if (signal == NativeShardBackend.SessionSignal && size >= content + 18)
            {
                ownEntity = BitConverter.ToUInt64(buffer, content + 9);
                team = buffer[content + 17];
                return;
            }
            if (signal == NativeShardBackend.SnapshotSignal && size > entityHeader + 1)
            {
                ulong entity = BitConverter.ToUInt64(buffer, content);
                // Only the unowned ball is a world replica in Native Soccer.
                // Unity writes the prefab key as a seven-bit encoded string.
                int offset = entityHeader;
                int nameLength = 0, shift = 0;
                byte next;
                do
                {
                    if (offset >= size || shift >= 21) return;
                    next = buffer[offset++];
                    nameLength |= (next & 127) << shift;
                    shift += 7;
                } while ((next & 128) != 0);
                offset += nameLength;
                // Skip the owner and root pose before reading the shared snapshot format.
                int snapshotOffset = offset + sizeof(ulong) + 7 * sizeof(float);
                if (snapshotOffset > size) return;
                ulong owner = BitConverter.ToUInt64(buffer, offset);
                if (owner != 0 && entity != ownEntity) return;
                if (!NativeReplicationSamples.TryReadSnapshotTick(buffer.AsSpan(snapshotOffset, (int)size - snapshotOffset), out var tick))
                    return;
                uint epoch = BitConverter.ToUInt32(buffer, content + 16);
                if (owner == 0 && (ball != entity || epoch >= ballEpoch))
                {
                    if (ball != entity || epoch != ballEpoch)
                    {
                        if (ball != entity) clearingAirborneBall = false;
                        ball = entity;
                        ballEpoch = epoch;
                        ballInstance = 0;
                    }
                    if (tick.HasValue ? AcceptState(epoch, tick.Value, ref ballEpoch, ref ballInstance) : ballInstance == 0)
                        ballPosition = ReadPosition(buffer, offset + 8);
                }
                else if (entity == ownEntity && epoch >= ownEpoch)
                {
                    if (epoch != ownEpoch)
                    {
                        ownEpoch = epoch;
                        ownInstance = 0;
                        lastOwnTransform = double.NegativeInfinity;
                    }
                    if (tick.HasValue ? AcceptState(epoch, tick.Value, ref ownEpoch, ref ownInstance) : now - lastOwnTransform > .25)
                        position = ReadPosition(buffer, offset + 8);
                    hasPosition = true;
                    lastOwnState = now;
                }
            }
            if (signal == NativeShardBackend.TransformSignal && size >= entityHeader + 8 &&
                (buffer[entityHeader + 1] & 1) != 0)
            {
                ulong entity = BitConverter.ToUInt64(buffer, content);
                if (entity != ownEntity && entity != ball) return;
                uint epoch = BitConverter.ToUInt32(buffer, content + 16);
                int transformOffset = entityHeader + 1;
                if (!NativeReplicationSamples.TryReadTransformTick(buffer.AsSpan(transformOffset, (int)size - transformOffset), out var tick))
                    return;
                uint instance = tick ?? BitConverter.ToUInt32(buffer, signalHeader + 4);
                if (entity == ownEntity && AcceptState(epoch, instance, ref ownEpoch, ref ownInstance))
                {
                    position = ReadDeltaPosition(buffer, entityHeader + 1);
                    lastOwnTransform = lastOwnState = now;
                    hasPosition = true;
                }
                else if (entity == ball && AcceptState(epoch, instance, ref ballEpoch, ref ballInstance))
                    ballPosition = ReadDeltaPosition(buffer, entityHeader + 1);
            }
        }

        private static Vector3 ReadDeltaPosition(byte[] buffer, int flags) =>
            (buffer[flags] & 32) == 0 ? ReadPosition(buffer, flags + 1) :
            new Vector3(Mathf.HalfToFloat(BitConverter.ToUInt16(buffer, flags + 1)),
                Mathf.HalfToFloat(BitConverter.ToUInt16(buffer, flags + 3)),
                Mathf.HalfToFloat(BitConverter.ToUInt16(buffer, flags + 5)));

        private static Vector3 ReadPosition(byte[] buffer, int offset) =>
            new(BitConverter.ToSingle(buffer, offset), BitConverter.ToSingle(buffer, offset + 4),
                BitConverter.ToSingle(buffer, offset + 8));

        private static bool AcceptState(uint epoch, uint instance, ref uint previousEpoch, ref uint previousInstance)
        {
            if (epoch < previousEpoch ||
                (epoch == previousEpoch && previousInstance != 0 && !NativeReplicationSamples.IsNewer(instance, previousInstance)))
                return false;
            previousEpoch = epoch;
            previousInstance = instance;
            return true;
        }

        public void Dispose()
        {
            NativeClient.anu_disconnect(handle);
            handle.Dispose();
        }
    }
}

internal sealed class NativeSoccerLoadDriver
{
    private readonly NetworkManager manager;
    private readonly Task parentPipe;
    private readonly double connectDeadline;
    private readonly float speedMultiplier = UnityEngine.Random.Range(.5f, 1f);
    private SoccerPlayer player;
    private SoccerBall ball;
    private Vector2 movement;
    private bool clearingAirborneBall;
    private double nextDecision;
    private double quitAt;
    private bool connected;
    private int exitCode;

    public NativeSoccerLoadDriver(NetworkManager manager, bool parentControlled)
    {
        this.manager = manager;
        if (parentControlled) parentPipe = Task.Run(() => Console.In.ReadLine());
        connectDeadline = Time.unscaledTimeAsDouble + 20;
    }

    public void Update()
    {
        double now = Time.unscaledTimeAsDouble;
        if (quitAt > 0)
        {
            if (now >= quitAt) Application.Quit(exitCode);
            return;
        }
        connected |= manager.IsConnectedClient;
        bool requested = parentPipe?.IsCompleted == true;
        if (requested || !manager.IsRunning || (!connected && now >= connectDeadline))
        {
            exitCode = requested ? 0 : 1;
            if (manager.IsRunning) manager.Stop();
            quitAt = now + .5;
            return;
        }

        if (now < nextDecision) return;
        nextDecision = now + .1;
        if (!player || !player.IsSpawned || !ball || !ball.IsSpawned)
        {
            foreach (var replica in manager.SpawnedObjects)
            {
                if (replica.IsOwner && replica.TryGetComponent(out SoccerPlayer owner) && player != owner)
                {
                    player = owner;
                    player.WaveKeyEnabled = false;
                    player.KeyboardInput = () => movement;
                }
                if (replica.TryGetComponent(out SoccerBall currentBall)) ball = currentBall;
            }
        }

        if (!player || !player.IsSpawned || !ball || !ball.IsSpawned)
        {
            movement = Vector2.zero;
            clearingAirborneBall = false;
            if (player) player.SuppressRemoteContactProbe = false;
            return;
        }

        Vector3 playerPosition = player.transform.position;
        Vector3 ballPosition = ball.transform.position;
        float ballRadius = ball.ContactRadius;
        clearingAirborneBall = ShouldClearAirborneBall(playerPosition, ballPosition, ballRadius, clearingAirborneBall);
        player.SuppressRemoteContactProbe = clearingAirborneBall;
        movement = Steer(playerPosition, ballPosition, player.AttackingGoal.x, ballRadius, clearingAirborneBall) * speedMultiplier;
    }

    internal static bool ShouldClearAirborneBall(Vector3 playerPosition, Vector3 ballPosition, float ballRadius, bool clearing)
    {
        // The native Soccer player capsule reaches 2.1 units above its root.
        // An oversized ball's center can sit above that even on the ground.
        const float headHeight = 2.1f;
        float height = ballPosition.y - playerPosition.y;
        return clearing ? height > ballRadius + .2f : height >= Mathf.Max(headHeight, ballRadius + .6f);
    }

    internal static Vector2 Steer(Vector3 playerPosition, Vector3 ballPosition, float attackingGoalX,
        float ballRadius, bool clearingAirborneBall)
    {
        Vector3 offset = playerPosition - ballPosition;
        Vector2 relative = new(offset.x, offset.z);
        if (clearingAirborneBall)
            return ClearLandingArea(relative, ballPosition, ballRadius, attackingGoalX);
        Vector3 escape = SoccerBall.BoundaryEscape(ballPosition, 3.4f);
        if (escape != Vector3.zero)
        {
            // The normal position behind the ball may be outside the pitch.
            // Approach it from the open side so the authority can kick it inward.
            Vector2 approach = new Vector2(escape.x, escape.z) * 2.4f;
            Vector2 toApproach = approach - relative;
            return (toApproach.sqrMagnitude <= 2.25f || relative.sqrMagnitude <= 10f
                ? -relative : toApproach).normalized;
        }

        Vector2 targetGoal = new(attackingGoalX - ballPosition.x, -ballPosition.z);
        Vector2 goalDirection = targetGoal.normalized;
        Vector2 behindBall = -goalDirection * 3.2f;
        Vector2 side = new(-goalDirection.y, goalDirection.x);
        float lateral = Vector2.Dot(relative, side);
        bool canPush = Vector2.Dot(relative, goalDirection) < -.9f && Mathf.Abs(lateral) < 1.5f;
        Vector2 target = canPush ? goalDirection : behindBall;
        if (!canPush && Vector2.Dot(relative, goalDirection) > -.9f)
            target = behindBall + side * (lateral >= 0 ? 3.8f : -3.8f);
        return (target - relative).normalized;
    }

    private static Vector2 ClearLandingArea(Vector2 relative, Vector3 ballPosition, float ballRadius, float attackingGoalX)
    {
        float clearance = ballRadius + 2.25f;
        Vector2 ball = new(ballPosition.x, ballPosition.z);
        Vector2 away = relative.sqrMagnitude > .001f ? relative.normalized : new Vector2(-Mathf.Sign(attackingGoalX), 0f);
        Vector2 target = KeepOnPitch(ball + away * clearance);
        if ((target - ball).sqrMagnitude < clearance * clearance - .1f)
        {
            // At a wall or corner, leave enough room on the playable side.
            Vector3 inward = SoccerBall.BoundaryEscape(ballPosition, clearance + 1f);
            if (inward != Vector3.zero)
                target = KeepOnPitch(ball + new Vector2(inward.x, inward.z) * clearance);
        }
        Vector2 toWaitingPosition = target - ball - relative;
        return toWaitingPosition.sqrMagnitude < .0625f ? Vector2.zero : Vector2.ClampMagnitude(toWaitingPosition, 1f);
    }

    private static Vector2 KeepOnPitch(Vector2 point) => new(
        Mathf.Clamp(point.x, -SoccerBall.GoalLineX + 1f, SoccerBall.GoalLineX - 1f),
        Mathf.Clamp(point.y, -SoccerBall.FieldHalfWidth + 1f, SoccerBall.FieldHalfWidth - 1f));
}
#endif
