using System;
using System.Collections.Generic;
using AnimationSystem;
using UnityEngine;

namespace RaidReplay
{
    // One instance per detached body or item. A shared RuntimeAnimatorController
    // is an asset, its state machine and parameters are local to this Animator.
    internal sealed class ReplayAnimator : IDisposable
    {
        readonly Animator animator;
        readonly MenuPlayerPoser poser;
        readonly FirearmsAnimator mounted;
        RaidAnimation native;
        readonly RuntimeAnimatorController previous;
        readonly IntPtr pointer;
        readonly AnimatorCullingMode culling;
        readonly bool enabled,rootMotion,hands;
        readonly bool? events;
        readonly float speed;
        readonly AnimatorBindings bindings;
        readonly ulong patrolMask;
        bool? patrol;
        bool patrolUnavailable;
        readonly Dictionary<(int layer,int state),bool> known=new();
        bool disposed,started,stamped,noClock,noRebind,noCrossfade,commands;
        float lastRate=1;
        static bool warnedEvents;

        internal ReplayAnimator(Animator target,RuntimeAnimatorController controller,bool hands,MenuPlayerPoser poser=null,FirearmsAnimator mounted=null)
        {
            if(!target || !controller)throw new InvalidOperationException("Нет контроллера EFT");
            animator=target;
            this.poser=poser;
            this.mounted=mounted;
            pointer=target.Pointer;
            this.hands=hands;
            previous=target.runtimeAnimatorController;
            culling=target.cullingMode;
            enabled=target.enabled;
            speed=target.speed;
            rootMotion=target.applyRootMotion;
            GameLocomotion.Attach(target);
            try
            {
                target.enabled=false;
                try { events=target.fireEvents; target.fireEvents=false; }
                catch(Exception e)
                {
                    events=null;
                    if(!warnedEvents)Plugin.Log.LogWarning("События Animator недоступны, включён фильтр EFT",e);
                    warnedEvents=true;
                }
                // Match Player.bundle. ReplayOrigin handles the separate
                // translation and rotation authored on the child Root_Joint.
                target.applyRootMotion=!hands;
                if(!GameThread.Same(controller,previous))target.runtimeAnimatorController=controller;
                target.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                target.speed=0;
                target.enabled=true;
                target.Update(0);
                try { bindings=AnimatorBindings.Read(target,hands); }
                catch(Exception) { bindings=AnimatorBindings.Read(UnityAnimatorWrapper.Create(target).Cast<IAnimator>(),hands); }
                if(hands && poser!=null)
                    foreach(var field in bindings.Bools)
                        if(AnimatorNames.HandBools[field.Index]=="Patrol")patrolMask=1UL<<field.Index;
                if(bindings.Layers[0]<0 || (!hands && bindings.Floats.Length<5))
                    throw new InvalidOperationException("Несовместимый контроллер "+controller.name);
                Plugin.Log.Note($"EFT animator | {(hands ? "item":"body")}={controller.name} "+
                    $"parameters={bindings.Floats.Length+bindings.Bools.Length+bindings.Integers.Length} layers={target.layerCount}");
            }
            catch { Dispose();throw; }
        }

        bool Available(int layer,int state)
        {
            if(state==0 || layer<0)return false;
            if(known.TryGetValue((layer,state),out bool found))return found;
            found=animator.HasState(layer,state);
            if(known.Count<1024)known.Add((layer,state),found);
            return found;
        }

        void SetInput(AnimatorInput a,AnimatorInput b,float t,bool firstPerson,int itemType)
        {
            if(b==null || t<=0){b=a;t=0;}
            var step=t>=1 ? b:a;
            foreach(var field in bindings.Floats)
            {
                int i=field.Index;
                float value=a.Values[i]+(b.Values[i]-a.Values[i])*t;
                if(i==(hands ? AnimatorNames.HandView : (int)Axis.ThirdPersonFloat))value=firstPerson ? 0:1;
                if(!hands && itemType>=0 && i==(int)Axis.WeaponTypeFloat)value=itemType;
                animator.SetFloat(field.Hash,value);
            }
            foreach(var field in bindings.Integers)
            {
                int value=!hands && itemType>=0 && field.Index==0 ? itemType : step.Integers[field.Index];
                animator.SetInteger(field.Hash,value);
            }
            ulong flags=step.Flags;
            if(!hands)flags=firstPerson ? flags&~(ulong)Switch.ThirdPerson : flags|(ulong)Switch.ThirdPerson;
            foreach(var field in bindings.Bools)
                animator.SetBool(field.Hash,(flags & (1UL<<field.Index))!=0);
            for(int i=0;i<a.Layers.Length;i++)
            {
                var sample=a.Sample(i,b,t);
                int layer=bindings.Layers[sample.Id];
                if(layer>0 && (hands || sample.Id!=AnimatorNames.WeaponLayer))animator.SetLayerWeight(layer,sample.Weight);
            }
            if(!hands && bindings.Layers[AnimatorNames.WeaponLayer]>0)
                animator.SetLayerWeight(bindings.Layers[AnimatorNames.WeaponLayer],firstPerson ? 0:1);
        }

        // Recreate a transition at a cut without dispatching past triggers.
        // State IDs in the archive are looked up only on this controller.
        void Synchronize(AnimatorInput a,AnimatorInput b,float t,bool seek,MotionFrame movement,float time)
        {
            bool changed=false,hasBase=false;
            for(int i=0;i<a.Layers.Length;i++)
            {
                var s=a.Sample(i,b,t);
                int layer=bindings.Layers[s.Id];
                if(s.Weight<=0 || !Available(layer,s.State))continue;
                if(s.Id==0)hasBase=true;
                var state=animator.GetCurrentAnimatorStateInfo(layer);
                int current=state.shortNameHash==s.State ? s.State:state.fullPathHash;
                int next=0;
                if(animator.IsInTransition(layer))
                {
                    var target=animator.GetNextAnimatorStateInfo(layer);
                    next=target.shortNameHash!=0 && (target.shortNameHash==s.State || target.shortNameHash==s.Next)
                        ? target.shortNameHash:target.fullPathHash;
                }
                if(!MotionSync.Correct(s,current,state.normalizedTime,next,seek))continue;
                animator.Play(s.State,layer,s.Phase);
                changed=true;
                if(!noCrossfade && Available(layer,s.Next))
                {
                    animator.Update(0);
                    try { animator.CrossFade(s.Next,.12f,layer,s.NextPhase,s.Mix); }
                    catch(Exception e)
                    {
                        noCrossfade=true;
                        Plugin.Log.LogWarning("Переходы по времени недоступны, используются переходы EFT",e);
                    }
                }
            }
            if(!hands && !hasBase && seek)
            {
                int entry=Animator.StringToHash(MotionSync.Entry(movement)),layer=bindings.Layers[0];
                if(Available(layer,entry))
                {
                    animator.Play(entry,layer,time-MathF.Floor(time));
                    changed=true;
                }
            }
            if(changed)animator.Update(0);
        }

        void ResetController()
        {
            patrol=null;
            if(!started || noRebind)return;
            try { animator.Rebind(); }
            catch(Exception e){noRebind=true;Plugin.Log.LogWarning("Перемотка без сброса Animator",e);return;}
            native?.Rebound();
        }

        internal bool NeedsHistory=>!commands;

        // ChangeWeapon initializes the menu's patrol pose. Setting an Animator
        // bool alone leaves the menu grip blender in that pose. Notify the EFT
        // poser once per visible mode change, after any idle reset on seek.
        void SyncPatrol(AnimatorInput input)
        {
            if(patrolMask==0 || patrolUnavailable)return;
            bool value=(input.Flags&patrolMask)!=0;
            if(patrol==value)return;
            try
            {
                poser.Patrol=value;
                patrol=value;
            }
            catch(Exception e)
            {
                // The item controller already received its recorded flag.
                // A missing grip on this prefab must not stop its animation.
                patrolUnavailable=true;
                Plugin.Log.LogWarning("Режим удержания предмета EFT",e);
            }
        }

        void Advance(float seconds)
        {
            if(seconds<=0)return;
            native.Tick(seconds);
        }

        // The list runs newest to oldest. First advance to the command using
        // the preceding inputs, then let EFT consume it exactly once.
        internal void PlayCommands(List<MotionSample> history,bool cut,float previous,float time,
            AnimatorInput current,AnimatorInput next,float fraction,bool firstPerson,int itemType=-1)
        {
            native??=new RaidAnimation(animator,bindings,hands,poser,mounted);
            if(cut)ResetController();
            float cursor=cut ? (history.Count>0 ? history[^1].Time : time) : previous;
            try
            {
                animator.speed=lastRate;
                for(int i=history.Count-1;i>=0;i--)
                {
                    var sample=history[i];
                    float at=Math.Min(time,sample.Time);
                    Advance(at-cursor);
                    cursor=at;
                    var motion=sample.Motion;
                    var input=hands ? motion.Hands : motion.Body;
                    animator.speed=input.Rate;
                    native.Apply(input,null,0,firstPerson,itemType);
                    if(hands && cut && i==history.Count-1 && motion.HandsIdle)
                    {
                        native.Idle();
                    }
                    if(hands && (motion.Resets|motion.Triggers)!=0)
                    {
                        foreach(var action in bindings.Triggers)
                        {
                            uint bit=1u<<action.Index;
                            if((motion.Resets&bit)!=0)native.Trigger(action,false);
                            if((motion.Triggers&bit)!=0)native.Trigger(action,true);
                        }
                    }
                    native.Tick(0);
                }
                Advance(time-cursor);
                lastRate=current.Rate;
                if(history.Count==0 || (fraction>0 && next!=null))
                {
                    native.Apply(current,next,fraction,firstPerson,itemType);
                    native.Tick(0);
                }
                SyncPatrol(fraction>=1 && next!=null ? next:current);
                started=commands=true;
            }
            finally { animator.speed=0; }
        }

        internal void Evaluate(AnimatorInput a,AnimatorInput b,float t,bool firstPerson,int itemType,
            AnimationStep step,MotionFrame movement,float time)
        {
            if(t>=1 && b!=null){a=b;t=0;}
            bool hasStamp=a.Layers.Length>0 && a.Layers[0].State!=0;
            bool seek=!started || step.Seek || hasStamp!=stamped || commands;
            commands=false;
            if(seek)ResetController();
            animator.speed=b==null ? a.Rate : a.Rate+(b.Rate-a.Rate)*t;
            try
            {
                SetInput(a,b,t,firstPerson,itemType);
                if(seek || step.Count==0)animator.Update(0);
                else for(int i=0;i<step.Count;i++)animator.Update(step.Delta);
                if(!noClock && (hasStamp || seek))
                {
                    try { Synchronize(a,b,t,seek,movement,time); }
                    catch(Exception e)
                    {
                        noClock=true;
                        Plugin.Log.LogWarning("Анимация EFT продолжается по параметрам без коррекции времени",e);
                    }
                }
                SyncPatrol(a);
                started=true;
                stamped=hasStamp;
            }
            finally { animator.speed=0; }
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            try { native?.Dispose(); }
            catch(Exception e){Plugin.Log.LogWarning("Выгрузка PlayerAnimator",e);}
            try
            {
                if(!animator)return;
                animator.enabled=false;
                if(!GameThread.Same(animator.runtimeAnimatorController,previous))
                    animator.runtimeAnimatorController=previous;
                animator.applyRootMotion=rootMotion;
                animator.speed=speed;
                animator.cullingMode=culling;
                if(events.HasValue)animator.fireEvents=events.Value;
                animator.enabled=enabled;
            }
            catch(Exception e){Plugin.Log.LogWarning("Восстановление Animator EFT",e);}
            finally { GameLocomotion.Detach(pointer); }
        }
    }
}
