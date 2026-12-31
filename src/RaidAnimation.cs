using System;
using AnimationSystem;
using EFT;
using EFT.NextObservedPlayer;
using UnityEngine;

namespace RaidReplay
{
    // The view has no active raid or inventory. Use the same animation endpoints
    // as an observed player, driving only the detached model's two animators.
    internal sealed class RaidAnimation : IDisposable
    {
        readonly IAnimator target;
        readonly AnimatorBindings bindings;
        readonly MenuPlayerPoser poser;
        readonly Il2CppSystem.Func<IAnimator> getter;
        readonly FirearmsAnimator item;
        PlayerAnimator body;

        internal RaidAnimation(Animator animator,AnimatorBindings bindings,bool hands,MenuPlayerPoser poser,FirearmsAnimator mounted)
        {
            this.bindings=bindings;
            this.poser=poser;
            if(mounted!=null)
            {
                item=mounted;
                target=mounted.Animator;
                return;
            }
            target=AnimatorFactory.CreateAnimator(animator);
            var adapter=target;
            getter=(Func<IAnimator>)(()=>adapter);
            if(hands)
            {
                item=new FirearmsAnimator();
                item.SetAnimatorGetter(getter);
            }
            else CreateBody();
        }

        void CreateBody()
        {
            body=new PlayerAnimator(getter,poser);
            body.UpdateLayerIndexes();
            body.UpdateLayersAfterInitialization();
        }

        internal void Rebound()
        {
            // PlayerAnimator caches values. A freshly rebound Unity controller
            // must receive them again even when the new inputs are identical.
            if(body==null)return;
            body.Dispose();
            CreateBody();
        }

        internal void Tick(float seconds)=>target.Update(seconds);

        internal void Apply(AnimatorInput a,AnimatorInput b,float t,bool firstPerson,int itemType)
        {
            if(b==null || t<=0){b=a;t=0;}
            var discrete=t>=1 ? b:a;
            float Value(int i)=>a.Values[i]+(b.Values[i]-a.Values[i])*t;
            if(body!=null)
            {
                bool Has(Switch flag)=>(discrete.Flags&(ulong)flag)!=0;
                var model=new ObservedPlayerAnimatorModel();
                model.EnableInert(Has(Switch.Inert));
                model.EnableSprint(Has(Switch.Sprint));
                model.EnableProne(Has(Switch.Prone));
                model.EnableProneReload(Has(Switch.ProneReload));
                model.EnableJump(Has(Switch.IsJumping));
                model.EnableLanding(Has(Switch.Landing));
                model.EnableClimb(Has(Switch.DoClimb));
                model.EnableVault(Has(Switch.DoVault));
                model.SetBlindFireFloat(Value((int)Axis.BlindFireFloat));
                model.Apply(body);
                body.SetIsThirdPerson(!firstPerson);
                body.SetIsGrounded(Has(Switch.IsGrounded));
                body.EnableFallingDown(Has(Switch.FallingDown));
                body.SetAiming(Has(Switch.isAiming));
                body.SetLeftStance(Has(Switch.LeftStance));
                body.SetIsVaulting(Has(Switch.IsVaulting));
                body.SetMovementDirection(new Vector2(Value((int)Axis.Direct_X),Value((int)Axis.Direct_Y)));
                body.SetDiscreteDirection(Value((int)Axis.Direct));
                body.SetCharacterMovementSpeed(Value((int)Axis.Speed));
                body.SetCharacterSprintSpeed(Value((int)Axis.SprintSpeed));
                body.SetPoseLevel(Value((int)Axis.Level));
                body.SetAimAngle(Value((int)Axis.Aim_angle));
                body.SetDeltaRotation(Value((int)Axis.DeltaRotation));
                body.SetTilt(Value((int)Axis.Tilt));
                int type=itemType>=0 ? itemType:discrete.Integers[0];
                if(type is >=0 and <=5)body.SetWeaponType((PlayerAnimator.EWeaponAnimationType)type);
            }

            // Preserve item-specific inputs and auxiliary channels that do not
            // have an observed movement field. Never feed pose or grip offsets.
            foreach(var field in bindings.Floats)
            {
                int i=field.Index;
                if(body!=null)
                {
                    if((Axis)i is Axis.Direct_X or Axis.Direct_Y or Axis.Direct or Axis.Speed or Axis.SprintSpeed
                        or Axis.Level or Axis.Aim_angle or Axis.DeltaRotation or Axis.Tilt or Axis.BlindFireFloat
                        or Axis.ThirdPersonFloat)continue;
                    if((Axis)i==Axis.WeaponTypeFloat)
                    {
                        body.SetWeaponTypeFloat(itemType>=0 ? itemType:Value(i));
                        continue;
                    }
                }
                else if(i==AnimatorNames.HandView)
                {
                    AnimationControllerParametersTable.SetThirdPerson(target,firstPerson ? 0:1);
                    continue;
                }
                target.SetFloat(field.Hash,Value(i));
            }
            foreach(var field in bindings.Bools)
            {
                var bit=1UL<<field.Index;
                if(body!=null && ((Switch)bit is Switch.Inert or Switch.Sprint or Switch.Prone or Switch.ProneReload
                    or Switch.IsJumping or Switch.Landing or Switch.DoClimb or Switch.DoVault or Switch.ThirdPerson
                    or Switch.IsGrounded or Switch.FallingDown or Switch.isAiming or Switch.LeftStance or Switch.IsVaulting))continue;
                target.SetBool(field.Hash,(discrete.Flags&bit)!=0);
            }
            foreach(var field in bindings.Integers)
            {
                if(body!=null && field.Index==0)continue;
                int value=discrete.Integers[field.Index];
                if(item!=null && AnimatorNames.HandIntegers[field.Index]=="GrenadeFire")
                    item.SetGrenadeFire((FirearmsAnimator.EGrenadeFire)Math.Clamp(value,0,2));
                else if(item!=null && AnimatorNames.HandIntegers[field.Index]=="GrenadeAltFire")
                    item.SetGrenadeAltFire((FirearmsAnimator.EGrenadeFire)Math.Clamp(value,0,2));
                else target.SetInteger(field.Hash,value);
            }
            for(int i=0;i<a.Layers.Length;i++)
            {
                var sample=a.Sample(i,b,t);
                int layer=bindings.Layers[sample.Id];
                if(layer<=0)continue;
                if(body==null || sample.Id!=AnimatorNames.WeaponLayer)target.SetLayerWeight(layer,sample.Weight);
            }
            // MovementContext.PlayerAnimatorPointOfView switches Weapon together
            // with ThirdPerson. Additive_FP_Offsets keeps its recorded weight.
            if(body!=null && bindings.Layers[AnimatorNames.WeaponLayer]>0)
                body.SetLayerWeight(bindings.Layers[AnimatorNames.WeaponLayer],firstPerson ? 0:1);
        }

        internal void Idle()=>poser.ForceWeaponIdleState();

        internal void Trigger(AnimatorBindings.Binding action,bool active)
        {
            if(!active){target.ResetTrigger(action.Hash);return;}
            switch(AnimatorNames.HandTriggers[action.Index])
            {
                case "Reload": item.Reload(true);break;
                case "ReloadFast": item.ReloadFast(true);break;
                case "CheckAmmo": item.CheckAmmo();break;
                case "CheckChamber": item.CheckChamber();break;
                case "Look": item.LookTrigger();break;
                case "FiremodeCheck": item.TriggerFiremodeCheck();break;
                case "FiremodeSwitch": AnimationControllerParametersTable.TriggerFiremodeSwitch(target);break;
                case "MagInFromInv": item.InsertMagInInventoryMode();break;
                case "MagOutFromInv": item.PullOutMagInInventoryMode();break;
                default: target.SetTrigger(action.Hash);break;
            }
        }

        public void Dispose()=>body?.Dispose();
    }
}
