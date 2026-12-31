using System;
using System.Collections.Generic;
using AnimationSystem;
using FastAnimatorSystem;
using UnityEngine;

namespace RaidReplay
{
    // Both EFT animator implementations expose the same trigger notifications.
    // Keep callbacks independent of Unity and of the frame being written.
    internal sealed class ItemCommands
    {
        static readonly int idle=Animator.StringToHash("Hands.IDLE");
        static readonly int shortIdle=Animator.StringToHash("IDLE");
        static readonly int[] hashes=Array.ConvertAll(AnimatorNames.HandTriggers,Animator.StringToHash);
        // Some controllers consume a trigger and reset it within a single
        // recording tick. Recover only confirmed transitions out of idle.
        static readonly Dictionary<int,uint> starts=ActionStarts();
        static Dictionary<int,uint> ActionStarts()
        {
            var result=new Dictionary<int,uint>();
            void Map(string trigger,params string[] states)
            {
                uint bit=1u<<Array.IndexOf(AnimatorNames.HandTriggers,trigger);
                foreach(var name in states)result[Animator.StringToHash("Hands."+name)]=bit;
            }
            Map("Reload","RELOAD START","RELOAD START EMPTY","RELOAD FIRST",
                "RELOAD FIRST CATCH ON","RELOAD FIRST CATCH 2","RELOAD FIRST 2");
            Map("ReloadFast","RELOAD OUT ALL");
            Map("CheckAmmo","CHECK");
            Map("CheckChamber","CHECK CHAMBER","CHECK CHAMBER CATCHED");
            Map("Look","LOOK","JAM_LOOK");
            return result;
        }

        bool wasIdle;
        uint sent;
        IAnimator source;
        Action detach;
        uint triggers,resets;
        bool warned;

        void Changed(int hash,bool value)
        {
            int index=Array.IndexOf(hashes,hash);
            if(index<0)return;
            uint bit=1u<<index;
            lock(this)
            {
                triggers=value ? triggers|bit : triggers&~bit;
                resets=value ? resets&~bit : resets|bit;
            }
        }

        public void Retry(MotionFrame previous)
        {
            lock(this)
            {
                uint missing=~(triggers|resets);
                triggers|=previous.Triggers&missing;
                resets|=previous.Resets&missing;
            }
        }

        public void Clear()
        {
            try { detach?.Invoke(); }
            catch(Exception e){Plugin.Log.LogWarning("Отключение меток предмета",e);}
            detach=null;
            source=null;
            wasIdle=false;
            sent=0;
            lock(this) triggers=resets=0;
        }

        public bool Bind(IAnimator animator)
        {
            if(GameThread.Same(source,animator))return detach!=null;
            Clear();
            source=animator;
            if(animator==null)return false;
            try
            {
                Action<int,bool> handler=Changed;
                if(animator.TryCast<UnityAnimatorWrapper>() is { } unity)
                {
                    unity.OnTriggerChanged+=handler;
                    detach=()=>unity.OnTriggerChanged-=handler;
                }
                else if(animator.TryCast<FastAnimatorProcessor>() is { } fast)
                {
                    fast.OnTriggerChanged+=handler;
                    detach=()=>fast.OnTriggerChanged-=handler;
                }
                else throw new NotSupportedException("IAnimator");
            }
            catch(Exception e)
            {
                if(!warned)Plugin.Log.LogWarning("Метки предмета недоступны, используются слои EFT",e);
                warned=true;
            }
            return detach!=null;
        }

        public void Sample(MotionFrame frame)
        {
            lock(this)
            {
                frame.Triggers=triggers;
                frame.Resets=resets;
                triggers=resets=0;
            }
            // Idle is a natural boundary when seeking back through a hand action.
            try
            {
                var state=source.GetCurrentAnimatorStateInfo(0);
                bool resting=state.fullPathHash==idle || state.shortNameHash==shortIdle;
                bool leaving=resting && source.IsInTransition(0);
                sent|=frame.Triggers;
                if(wasIdle && (leaving || !resting))
                {
                    int target=leaving ? source.GetNextAnimatorStateInfo(0).fullPathHash : state.fullPathHash;
                    if(starts.TryGetValue(target,out uint bit) && (sent&bit)==0)
                    {
                        frame.Triggers|=bit;
                        frame.Resets&=~bit;
                    }
                }
                wasIdle=resting && !leaving;
                frame.HandsIdle=wasIdle && sent==0;
                sent=wasIdle ? frame.Triggers:0;
            }
            catch(Exception e)
            {
                if(!warned)Plugin.Log.LogWarning("Граница действия EFT",e);
                warned=true;
            }
        }
    }
}
