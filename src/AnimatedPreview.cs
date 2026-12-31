using System;
using System.Collections.Generic;
using AnimationSystem;
using UnityEngine;

namespace RaidReplay
{
    internal sealed partial class Preview
    {
        ReplayAnimator bodyPlayback,itemPlayback;
        ReplayOrigin origin;
        bool bodyFailed,itemFailed,reloadReported;
        readonly List<MotionSample> history=new();
        readonly List<Renderer> throwingParts=new();

        void BindThrowingParts(GrenadePrefab prefab)
        {
            var names=prefab.ThrowingParts;
            if(names==null)return;
            foreach(var part in prefab.GetComponentsInChildren<Transform>(true))
            {
                foreach(string name in names)
                {
                    if(part.name!=name)continue;
                    foreach(var renderer in part.GetComponentsInChildren<Renderer>(true))
                        if(!renderer.forceRenderingOff)throwingParts.Add(renderer);
                    break;
                }
            }
        }

        internal void ShowGrenade(bool visible)
        {
            foreach(var renderer in throwingParts)
                if(renderer)renderer.forceRenderingOff=!visible;
        }
        int lastRevision;
        float lastTime=float.NaN;
        Pose priorA,priorB;
        MotionFrame estimated;
        float priorSeconds;

        void StopAnimation()
        {
            itemPlayback?.Dispose();
            itemPlayback=null;
            bodyPlayback?.Dispose();
            bodyPlayback=null;
            history.Clear();
            lastTime=float.NaN;
            priorA=priorB=null;
            estimated=null;
        }

        MotionFrame Estimate(Pose a,Pose b,float seconds,bool bot)
        {
            if(priorA!=a || priorB!=b || priorSeconds!=seconds)
            {
                priorA=a;
                priorB=b;
                priorSeconds=seconds;
                estimated=LegacyMotion.From(a,b,seconds,bot);
            }
            return estimated;
        }

        internal void Animate(Pose a,Pose b,float t,bool firstPerson,float time,float seconds,int revision,
            RuntimeAnimatorController controller,bool bot,TapeReader tape)
        {
            if(!Ready || !body)return;
            // Physical ragdolls and impact views are literal samples.
            if(!a.Alive)
            {
                StopAnimation();
                Place(a,b.Motion==null ? b:a,t,firstPerson);
                return;
            }
            SetRoot(a,b,t,firstPerson);
            var position=body.position;
            var rotation=body.rotation;
            bool same=a.ModelId==b.ModelId && b.Alive;
            var input=a.Motion ?? Estimate(a,b,seconds,bot);
            var next=same ? b.Motion : null;
            float previous=lastTime;
            var step=AnimationStep.Between(previous,time,revision!=lastRevision);
            var poser=loader.ModelPlayerPoser;
            if(!bodyFailed && controller)
            {
                try
                {
                    bodyPlayback??=new ReplayAnimator(poser.PlayerAnimatorController,controller,false,poser);
                    int weaponType=a.Motion==null || input.Body.Layers.Length==0 ?
                        (stowed || !weapon ? 4:poser._weaponAnimationType) : -1;
                    if(input.Commands)
                    {
                        bool cut=step.Seek || bodyPlayback.NeedsHistory;
                        tape.MotionHistory(a,previous,cut,history,hands:false);
                        bodyPlayback.PlayCommands(history,cut,previous,time,input.Body,next?.Body,t,firstPerson,weaponType);
                        history.Clear();
                    }
                    else bodyPlayback.Evaluate(input.Body,next?.Body,t,firstPerson,weaponType,step,input,time);
                }
                catch(Exception e)
                {
                    StopAnimation();
                    bodyFailed=true;
                    Plugin.Log.LogWarning("Анимация тела EFT • модель "+Id,e);
                }
                finally
                {
                    // Finish the body pass before the item and native IK read it.
                    origin.Place(position,rotation);
                }
            }
            if(bodyPlayback==null)
            {
                if(a.Motion==null){Place(a,same && b.Motion==null ? b:a,t,firstPerson);return;}
                // Use the detached model's own menu idle on a missing/corrupt
                // controller. A compact sample never contains a full skeleton.
                if(!bodyFailed || !float.IsFinite(lastTime))
                {
                    bodyFailed=true;
                    Plugin.Log.Note($"EFT animator | model={Id} fallback=menu");
                    var idle=poser.PlayerAnimatorController;
                    if(idle && idle.runtimeAnimatorController)
                    {
                        try { idle.enabled=true;idle.Update(0); }
                        catch(Exception e){Plugin.Log.LogWarning("Резервная поза EFT",e);}
                        finally{idle.enabled=false;}
                    }
                }
                origin.Place(position,rotation);
            }
            lastTime=time;
            lastRevision=revision;
            if(targets==null || stowed || a.ModelId!=Id || switchFailed)return;
            if(bodyPlayback!=null)AnimateItem(a,input,next,t,step,previous,time,firstPerson,tape);
            // The loaded EFT model owns weapon offsets, palms, fingers and IK.
            if(gripWarning || (!firearm && !throwable) || !nativePoser || !playerBones)return;
            try
            {
                nativePoser.LateUpdate();
                if(firearm && a.HandsBusy && !reloadReported)ReportReload(time);
                if(!reported)
                {
                    reported=true;
                    ReportHands(bones.Length);
                }
            }
            catch(Exception e)
            {
                gripWarning=true;
                Plugin.Log.LogWarning("Хват предмета EFT • модель "+Id,e);
            }
        }

        // Read-only observation of the first detached hand target per item.
        // Keep logging failures separate from the solver's error handling.
        void ReportReload(float time)
        {
            try
            {
                var grip=targets[4];
                var marker=targets[6];
                if(!grip || !marker || !playerBones.LeftPalm)return;
                float travel=Vector3.Distance(marker.position,grip.position);
                if(travel<.1f)return;
                var solver=nativePoser.Limbs[0].solver;
                if(solver.IKPositionWeight<=0)return;
                reloadReported=true;
                float target=Vector3.Distance(marker.position,solver.IKPosition);
                float hand=Vector3.Distance(marker.position,playerBones.LeftPalm.position);
                Plugin.Log.Note($"EFT left hand | model={Id} time={time:F3} gripToMarker={travel*100:F1}cm "+
                    $"targetToMarker={target*100:F1}cm palmToMarker={hand*100:F1}cm gripWeight={nativePoser.LeftHandPoser.GripWeight:F2}");
            }
            catch(Exception e)
            {
                reloadReported=true;
                Plugin.Log.LogWarning("Замер движения кисти",e);
            }
        }

        void AnimateItem(Pose actor,MotionFrame input,MotionFrame next,float t,AnimationStep step,
            float previous,float time,bool firstPerson,TapeReader tape)
        {
            if(itemFailed || !weapon)return;
            if(input.Hands==null)
            {
                if(itemPlayback!=null)
                {
                    itemPlayback.Dispose();
                    itemPlayback=null;
                    ResetWeaponPose();
                }
                return;
            }
            try
            {
                if(itemPlayback==null)
                {
                    var prefab=loader._weaponPrefab;
                    var target=nativePoser?._weaponAnimator?.TryCast<UnityAnimatorWrapper>()?.Animator;
                    if(!target && prefab && prefab.Hierarchy)target=prefab.Hierarchy.GetComponent<Animator>();
                    if(!target && prefab)target=prefab._formerAnimator;
                    // The animator belongs to the generated TransformLinks
                    // hierarchy. Depending on the pool, EFT may reparent it.
                    bool Owned(Animator candidate)=>candidate && candidate.transform.IsChildOf(body) &&
                        (!targets[1] || targets[1].IsChildOf(candidate.transform));
                    if(!Owned(target))
                    {
                        target=null;
                        foreach(var candidate in weapon.GetComponentsInChildren<Animator>(true))
                            if(Owned(candidate)){target=candidate;break;}
                    }
                    if(!target || GameThread.Same(target,loader.ModelPlayerPoser.PlayerAnimatorController))
                        throw new InvalidOperationException("Нет отдельного Animator предмета");
                    var asset=prefab ? prefab._originalAnimatorController:null;
                    if(!asset && prefab)asset=prefab.AnimatorController;
                    if(!asset)asset=target.runtimeAnimatorController;
                    var owner=prefab ? prefab.FirearmsAnimator:null;
                    var bound=owner?.Animator?.TryCast<UnityAnimatorWrapper>()?.Animator;
                    itemPlayback=new ReplayAnimator(target,asset,true,nativePoser,
                        GameThread.Same(bound,target) ? owner:null);
                }
                if(input.Commands)
                {
                    bool cut=step.Seek || itemPlayback.NeedsHistory;
                    tape.MotionHistory(actor,previous,cut,history,hands:true);
                    itemPlayback.PlayCommands(history,cut,previous,time,input.Hands,next?.Hands,t,firstPerson);
                    history.Clear();
                }
                else itemPlayback.Evaluate(input.Hands,next?.Hands,t,firstPerson,-1,step,input,time);
            }
            catch(Exception e)
            {
                itemPlayback?.Dispose();
                itemPlayback=null;
                itemFailed=true;
                ResetWeaponPose();
                Plugin.Log.LogWarning("Анимация предмета EFT • модель "+Id,e);
            }
        }

        internal bool WeaponMount(out Vector3 position,out Quaternion rotation)
        {
            position=default;
            rotation=Quaternion.identity;
            if(!Ready || !Armed || targets==null || !targets[1])return false;
            targets[1].GetPositionAndRotation(out position,out rotation);
            return true;
        }
    }
}
