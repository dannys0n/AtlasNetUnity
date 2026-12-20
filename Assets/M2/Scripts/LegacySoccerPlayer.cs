using AtlasNet;
using AtlasNet.Samples.Soccer;
using UnityEngine;

// Historical M2 variants and prediction test fixtures only.
public sealed class LegacySoccerPlayer : SoccerPlayer
{
    [SerializeField] bool allowMovement = true;
    [SerializeField] bool colorByOwnership;
    SessionId? viewer;
    PredictedSoccerMotor motor;
    bool ownerMovement, ownerAnimation;

    public bool AllowMovement => allowMovement;
    protected override bool SimulatesMovement => allowMovement && !motor && (ownerMovement ? IsOwner : HasAuthority);
    protected override Color TeamColor => !colorByOwnership ? base.TeamColor :
        (viewer.HasValue ? viewer.Value.Value != 0 && OwnerSession == viewer.Value : IsOwner)
        ? SoccerSession.Orange : SoccerSession.Blue;

    public void SetColorViewer(SessionId id) { viewer = id; ApplyTeamColor(); }
    public override void OnNetworkSpawn()
    {
        motor = GetComponent<PredictedSoccerMotor>();
        ownerMovement = !motor && GetComponent<NetworkTransform>().PositionWriter == TransformWriter.Owner;
        ownerAnimation = GetComponent<NetworkAnimator>().Writer == AnimatorWriter.Owner;
        base.OnNetworkSpawn();
        if (body && !allowMovement) body.detectCollisions = false;
    }
    protected override void SubmitInput(Vector2 input)
    {
        if (!allowMovement) return;
        if (motor) motor.SetInput(input);
        else if (ownerMovement) ApplyLocalInput(input);
        else base.SubmitInput(input);
    }
    internal void SetPredictedMovement(Vector2 move)
    {
        MoveInput = move;
        animator.SetFloat("Speed", move.magnitude);
    }
    public override void RequestWave()
    {
        if (ownerAnimation && IsOwner) PlayWave();
        else base.RequestWave();
    }
    public override void Celebrate()
    {
        if (ownerAnimation && HasAuthority) CelebrateOwnerRpc();
        else base.Celebrate();
    }
    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
    public void CelebrateOwnerRpc() { if (ownerAnimation && IsOwner) PlayWave(); }
    protected override void Kick(SoccerBall ball, Vector3 position, bool liftOnly)
    {
        if (ownerMovement) RequestKickRpc(ball.EntityId.Value, position, liftOnly);
        else base.Kick(ball, position, liftOnly);
    }
        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestKickRpc(ulong ballId, Vector3 position, bool liftOnly)
        {
            if (!ownerMovement || !HasAuthority || !float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) return;
            if ((position - transform.position).sqrMagnitude > 16) return;
            if (NetworkManager.TryGet(new AtlasNet.EntityId(ballId), out var target) && target.TryGetComponent(out SoccerBall ball))
                ball.ContactFrom(NetworkObject, position, liftOnly);
        }
}
