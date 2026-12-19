using System;
using System.Reflection;

namespace AtlasNet
{
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ReplicateAttribute : UnityEngine.Scripting.PreserveAttribute { }

    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ReconcileAttribute : UnityEngine.Scripting.PreserveAttribute { }

    /// <summary>Use named prediction callbacks instead of overriding the simulation and restore methods.</summary>
    public abstract class AttributedPredictedBehaviour<TInput, TState> : PredictedBehaviour<TInput, TState>
        where TInput : unmanaged, IPredictionData
        where TState : unmanaged, IPredictionData
    {
        private Action<TInput, float> replicate;
        private Action<TState> reconcile;

        // Initial state can arrive before OnPredictionSpawn. Resolve once per instance, including on late join.
        protected sealed override void SimulateTick(TInput input, float deltaTime)
        {
            replicate ??= PredictionCallbacks.Bind<Action<TInput, float>>(this, typeof(ReplicateAttribute));
            replicate(input, deltaTime);
        }

        protected sealed override void ApplyReconcileState(TState state)
        {
            reconcile ??= PredictionCallbacks.Bind<Action<TState>>(this, typeof(ReconcileAttribute));
            reconcile(state);
        }
    }

    internal static class PredictionCallbacks
    {
        internal static T Bind<T>(object owner, Type attribute) where T : Delegate
        {
            MethodInfo found = null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            for (var type = owner.GetType(); type != null && type != typeof(PredictedBehaviour); type = type.BaseType)
            {
                foreach (var method in type.GetMethods(flags))
                {
                    if (!method.IsDefined(attribute, false)) continue;
                    if (found != null)
                        throw new InvalidOperationException($"{owner.GetType().Name} has multiple {attribute.Name} methods: {found.Name}, {method.Name}.");
                    found = method;
                }
            }

            var signature = typeof(T).GetMethod("Invoke");
            if (found == null || found.IsStatic || found.ContainsGenericParameters ||
                found.ReturnType != typeof(void) || found.IsDefined(typeof(RpcAttribute), false) ||
                !Matches(found.GetParameters(), signature.GetParameters()))
                throw new InvalidOperationException($"{owner.GetType().Name} requires one instance method with {attribute.Name} matching {signature}. Do not combine prediction callbacks with [Rpc].");
            return (T)found.CreateDelegate(typeof(T), owner);
        }

        private static bool Matches(ParameterInfo[] actual, ParameterInfo[] expected)
        {
            if (actual.Length != expected.Length) return false;
            for (int i = 0; i < actual.Length; i++)
                if (actual[i].ParameterType != expected[i].ParameterType) return false;
            return true;
        }
    }
}
