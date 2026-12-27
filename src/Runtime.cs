using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace RaidReplay
{
    // BepInEx owns the managed plugin. Unity owns only these parameterless callbacks.
    public sealed class ReplayLoop : MonoBehaviour
    {
        public ReplayLoop(IntPtr pointer) : base(pointer) {}
        internal static Plugin Owner;
        void LateUpdate()
        {
            GameThread.Pump();
            Owner?.LateUpdate();
        }
        void OnGUI() => Owner?.OnGUI();
        void OnApplicationQuit() => Owner?.Shutdown();
        void OnDestroy() => Owner?.Shutdown();
    }

    internal static class GameThread
    {
        // The native operation can complete on a worker. Only LateUpdate resumes game code.
        static readonly Queue<Action> pending = new();
        internal static void Pump()
        {
            for (int n = pending.Count; n > 0; --n)
            {
                try { pending.Dequeue()(); }
                catch (Exception ex) { Plugin.Log.LogError("Game thread", ex); }
            }
        }
        internal static FrameWait NextFrame() => new FrameWait(null);
        internal static FrameWait Wait(Il2CppSystem.Threading.Tasks.Task task)
            => new FrameWait(task ?? throw new InvalidOperationException("EFT returned no task"));

        internal readonly struct FrameWait : INotifyCompletion
        {
            readonly Il2CppSystem.Threading.Tasks.Task task;
            internal FrameWait(Il2CppSystem.Threading.Tasks.Task task) => this.task = task;
            public FrameWait GetAwaiter() => this;
            public bool IsCompleted => task != null && task.IsCompleted;
            public void OnCompleted(Action resume)
            {
                var job = task;
                void Poll()
                {
                    if (job != null && !job.IsCompleted) pending.Enqueue(Poll);
                    else resume();
                }
                pending.Enqueue(Poll);
            }
            public void GetResult()
            {
                if (task == null) return;
                if (task.IsCanceled) throw new OperationCanceledException();
                if (task.IsFaulted) throw new InvalidOperationException(task.Exception?.ToString() ?? "EFT task failed");
            }
        }

        internal static bool Same(IIl2CppObjectBase a, IIl2CppObjectBase b) =>
            ReferenceEquals(a,b) || (a != null && b != null && a.Pointer == b.Pointer);

        internal static Il2CppSystem.Collections.Generic.IEnumerable<string> Keys(IEnumerable<string> keys)
        {
            var list = new Il2CppSystem.Collections.Generic.List<string>();
            foreach (var key in keys) list.Add(key);
            return list;
        }
    }
}
