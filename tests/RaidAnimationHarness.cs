// Command spies for the EFT boundary. They do not generate animation poses.
using System;
using UnityEngine;

namespace UnityEngine
{
    internal record struct Vector2(float x,float y);
}
namespace Il2CppSystem
{
    internal record Func<T>(System.Func<T> Invoke)
    {
        public static implicit operator Func<T>(System.Func<T> getter)=>new(getter);
    }
}
namespace AnimationSystem
{
    internal static class AnimatorFactory
    {
        public static IAnimator CreateAnimator(Animator animator)=>animator;
    }
}
internal class MenuPlayerPoser
{
    public int idle;
    public bool patrol=true;
    public bool unavailable;
    public int patrolChanges;
    public bool Patrol { set {if(unavailable)throw new InvalidOperationException("No menu grip");patrol=value;patrolChanges++;} }
    public void ForceWeaponIdleState()=>idle++;
}
namespace EFT
{
    internal sealed class PlayerAnimator
    {
        internal enum EWeaponAnimationType { Rifle,Pistol,ThrowWeapon }
        internal readonly IAnimator target;
        public PlayerAnimator(Il2CppSystem.Func<IAnimator> getter,MenuPlayerPoser owner)=>target=getter.Invoke();
        public void UpdateLayerIndexes(){}
        public void UpdateLayersAfterInitialization(){}
        public void Dispose(){}
        public void SetIsThirdPerson(bool flag){}
        public void SetIsGrounded(bool flag){}
        public void EnableFallingDown(bool flag){}
        public void SetAiming(bool flag){}
        public void SetLeftStance(bool flag){}
        public void SetIsVaulting(bool flag){}
        public void SetMovementDirection(Vector2 value)=>target.SetFloat(Animator.StringToHash("Direct_X"),value.x);
        public void SetDiscreteDirection(float value){}
        public void SetCharacterMovementSpeed(float value)=>target.SetFloat(Animator.StringToHash("Speed"),value);
        public void SetCharacterSprintSpeed(float value){}
        public void SetPoseLevel(float value){}
        public void SetAimAngle(float value)=>target.SetFloat(Animator.StringToHash("Aim_angle"),value);
        public void SetDeltaRotation(float value){}
        public void SetTilt(float value){}
        public void SetWeaponType(EWeaponAnimationType type)=>target.SetInteger(Animator.StringToHash("WeaponType"),(int)type);
        public void SetWeaponTypeFloat(float value){}
        public void SetLayerWeight(int layer,float value)=>target.SetLayerWeight(layer,value);
    }
}
namespace EFT.NextObservedPlayer
{
    internal struct ObservedPlayerAnimatorModel
    {
        bool sprint;
        public void EnableSprint(bool value)=>sprint=value;
        public void EnableInert(bool value){}
        public void EnableProne(bool value){}
        public void EnableProneReload(bool value){}
        public void EnableJump(bool value){}
        public void EnableLanding(bool value){}
        public void EnableClimb(bool value){}
        public void EnableVault(bool value){}
        public void SetBlindFireFloat(float value){}
        public void Apply(PlayerAnimator body)=>body.target.SetBool(Animator.StringToHash("Sprint"),sprint);
    }
}
internal static class AnimationControllerParametersTable
{
    public static void SetThirdPerson(IAnimator target,float value)=>target.SetFloat(Animator.StringToHash("ThirdPerson"),value);
    public static void TriggerFiremodeSwitch(IAnimator target)=>target.SetTrigger(Animator.StringToHash("FiremodeSwitch"));
}
internal sealed class FirearmsAnimator
{
    public enum EGrenadeFire { Idle,Hold,Throw }
    IAnimator target;
    public IAnimator Animator=>target;
    public void SetAnimatorGetter(Il2CppSystem.Func<IAnimator> getter)=>target=getter.Invoke();
    public void SetGrenadeFire(EGrenadeFire value)=>target.SetInteger(UnityEngine.Animator.StringToHash("GrenadeFire"),(int)value);
    public void SetGrenadeAltFire(EGrenadeFire value)=>target.SetInteger(UnityEngine.Animator.StringToHash("GrenadeAltFire"),(int)value);
    void Trigger(string name)=>target.SetTrigger(UnityEngine.Animator.StringToHash(name));
    public void Reload(bool value)=>Trigger("Reload");
    public void ReloadFast(bool value)=>Trigger("ReloadFast");
    public void CheckAmmo()=>Trigger("CheckAmmo");
    public void CheckChamber()=>Trigger("CheckChamber");
    public void LookTrigger()=>Trigger("Look");
    public void TriggerFiremodeCheck()=>Trigger("FiremodeCheck");
    public void InsertMagInInventoryMode()=>Trigger("MagInFromInv");
    public void PullOutMagInInventoryMode()=>Trigger("MagOutFromInv");
}
