using UnityEngine;

namespace RaidReplay
{
    // The EFT clips animate Root_Joint below the Animator, even with
    // applyRootMotion disabled. The tape already includes that displacement
    // and heading. Keep the authored pose on the pelvis and all descendants.
    internal readonly struct ReplayOrigin
    {
        readonly Transform body;
        readonly Transform joint;

        internal ReplayOrigin(Transform body)
        {
            this.body=body;
            // Only the direct child of the player. Items have their own roots.
            joint=body.Find("Root_Joint");
        }

        internal void Place(Vector3 position,Quaternion rotation)
        {
            body.SetPositionAndRotation(position,rotation);
            if(joint)
            {
                // Bind transform of the MenuPlayer model used by the viewer.
                joint.localPosition=Vector3.zero;
                joint.localRotation=Quaternion.identity;
            }
        }
    }
}
