using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    [RequireComponent(typeof(NetworkAnimator))]
    public sealed class AnimationExamples : NetworkBehaviour
    {
        private static readonly int Wave = Animator.StringToHash("Wave");

        public void RequestWave(bool play)
        {
            var sync = GetComponent<NetworkAnimator>();
            if (sync.Writer == AnimatorWriter.Server ? !HasAuthority : !IsOwner) return;

            // Both methods also accept "Wave". Reset only cancels a pending trigger.
            if (play) sync.SetTrigger(Wave);
            else sync.ResetTrigger(Wave);
        }
    }
}
