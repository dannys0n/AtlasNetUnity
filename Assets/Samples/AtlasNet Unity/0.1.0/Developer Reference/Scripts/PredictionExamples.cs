using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Use instead of NetworkTransform on this root. Supply input from your own controls.
    public sealed class PredictionExamples : AttributedPredictedBehaviour<PredictionExamples.Input, PredictionExamples.State>
    {
        public struct Input : IPredictionData
        {
            public Vector2 Move;
            public void Serialize(PredictionSerializer serializer) => serializer.Serialize(ref Move);
        }

        public struct State : IPredictionData
        {
            public Vector3 Velocity;
            public void Serialize(PredictionSerializer serializer) => serializer.Serialize(ref Velocity);
        }

        private Vector2 movement;
        private Vector3 velocity;

        public void SetMove(Vector2 value) => movement = value;
        protected override Input ReadInput() => new Input { Move = movement };

        // Replay can call this repeatedly. Keep one-shot effects outside this method.
        [Replicate]
        private void Move(Input input, float deltaTime)
        {
            Vector2 direction = Vector2.ClampMagnitude(input.Move, 1f);
            Vector3 target = new Vector3(direction.x, 0f, direction.y) * 5f;
            velocity = Vector3.MoveTowards(velocity, target, 20f * deltaTime);
            transform.position += velocity * deltaTime;
        }

        protected override State CaptureReconcileState() => new State { Velocity = velocity };

        [Reconcile]
        private void Restore(State state) => velocity = state.Velocity;
    }
}
