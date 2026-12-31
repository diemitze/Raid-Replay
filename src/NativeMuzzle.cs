using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    internal sealed partial class Preview
    {
        MuzzleManager muzzle;
        Shot muzzleEvent;
        Renderer jet;
        bool muzzleFailed;
        readonly System.Collections.Generic.List<Action> muzzleRestore=new();

        void BindMuzzle(int mask)
        {
            // FirearmsEffects.Init is the observed-player entry point. Only the
            // detached container may own a manager, mesh, material or light.
            var root=playerBones.WeaponRoot?.Original;
            if(!root || !weapon.IsChildOf(root) || !root.IsChildOf(body))root=weapon;
            var manager=weapon.GetComponent<MuzzleManager>();
            if(!manager)manager=weapon.GetComponentInChildren<MuzzleManager>(true);
            if(!manager || !manager.JetMaterial)throw new InvalidOperationException("MuzzleManager / JetMaterial");
            var oldMaterial=manager.JetMaterial;
            var oldRoot=manager.Hierarchy;
            var oldLight=manager.Light;
            var lights=root.GetComponentsInChildren<MuzzleLight>(true);
            var originalMeshes=new System.Collections.Generic.HashSet<int>();
            bool active=manager.enabled;
            // UpdateJetsAndFumes clears the existing mesh in place. Keep the
            // asset untouched when the menu prefab already contains one.
            foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if(filter.name!="MuzzleJetCombinedMesh")continue;
                originalMeshes.Add(filter.GetInstanceID());
                var mesh=filter.sharedMesh;
                var renderer=filter.GetComponent<Renderer>();
                var mat=renderer.sharedMaterial;
                bool hidden=renderer.forceRenderingOff;
                bool enabled=renderer.enabled;
                int oldLayer=renderer.gameObject.layer;
                muzzleRestore.Add(()=>{
                    if(filter)
                    {
                        var generated=filter.sharedMesh;
                        filter.sharedMesh=mesh;
                        if(generated && !GameThread.Same(mesh,generated))Object.Destroy(generated);
                    }
                    if(renderer){renderer.sharedMaterial=mat;renderer.forceRenderingOff=hidden;renderer.enabled=enabled;renderer.gameObject.layer=oldLayer;}
                });
                filter.sharedMesh=null;
            }
            var fx=weapon.GetComponent<FirearmsEffects>();
            bool added=!fx;
            if(added)fx=weapon.gameObject.AddComponent<FirearmsEffects>();
            bool wasEnabled=fx.enabled;
            var prior=fx._muzzleManager;
            muzzleRestore.Add(()=>{
                if(fx)
                {
                    fx._muzzleManager=prior;
                    fx.enabled=!added && wasEnabled;
                    if(added)Object.Destroy(fx);
                }
                if(!manager)return;
                if(root)
                {
                    foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if(filter.name!="MuzzleJetCombinedMesh" || originalMeshes.Contains(filter.GetInstanceID()))continue;
                        filter.gameObject.SetActive(false);
                        if(filter.sharedMesh)Object.Destroy(filter.sharedMesh);
                        Object.Destroy(filter.gameObject);
                    }
                    var lamp=manager.Light;
                    if(lamp && lamp.transform.IsChildOf(root) && lamp.name=="Muzzle Light" &&
                        !Array.Exists<MuzzleLight>(lights,old=>GameThread.Same(old,lamp)))
                    {
                        lamp.gameObject.SetActive(false);
                        Object.Destroy(lamp.gameObject);
                    }
                }
                var copy=manager.JetMaterial;
                manager.JetMaterial=oldMaterial;
                manager.Hierarchy=oldRoot;
                manager.Light=oldLight;
                manager.enabled=active;
                if(copy && !GameThread.Same(copy,oldMaterial))Object.Destroy(copy);
            });
            fx.enabled=true;
            fx.Init(root);
            if(!GameThread.Same(manager,fx._muzzleManager))
                throw new InvalidOperationException("FirearmsEffects.Init");
            if(GameThread.Same(manager.JetMaterial,oldMaterial))
            {
                manager.JetMaterial=new Material(oldMaterial);
                manager.UpdateJetsAndFumes();
            }
            // Disable the real-time MuzzleSystem ticks. The replay clock samples
            // the same native curves explicitly, including on pause and seek.
            manager.enabled=false;
            muzzle=manager;
            foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if(renderer.name!="MuzzleJetCombinedMesh" || !GameThread.Same(renderer.sharedMaterial,manager.JetMaterial))continue;
                jet=renderer;
                jet.gameObject.layer=layer;
                jet.enabled=true;
                jet.forceRenderingOff=true;
                break;
            }
            if(!jet && manager._muzzleJets?.Length>0)throw new InvalidOperationException("MuzzleJetCombinedMesh");
            if(manager.Light)
            {
                var lamp=manager.Light;
                bool wasActive=lamp.enabled;
                lamp.enabled=false;
                muzzleRestore.Add(()=>{if(lamp)lamp.enabled=wasActive;});
                if(lamp.Lights==null || lamp.Lights.Length==0)lamp.Start();
                foreach(var light in lamp.Lights)
                {
                    if(!light)continue;
                    var oldMask=light.cullingMask;
                    float oldRange=light.range,oldIntensity=light.intensity;
                    bool on=light.enabled;
                    muzzleRestore.Add(()=>{
                        if(!light)return;
                        light.cullingMask=oldMask;light.range=oldRange;light.intensity=oldIntensity;light.enabled=on;
                    });
                    light.cullingMask=mask;
                }
                lamp.SetIntensity(0);
            }
            Plugin.Log.Note($"EFT muzzle | model={Id} jets={manager._muzzleJets?.Length} mesh={jet!=null} length={manager.ShotLength}");
        }

        internal void ShowMuzzle(Shot shot,float time,int mask)
        {
            if(muzzleFailed)return;
            try
            {
                if(!Armed || !weapon || !playerBones)shot=null;
                if(shot!=null && !muzzle)BindMuzzle(mask);
                if(!muzzle)return;
                float age=shot==null ? float.PositiveInfinity:time-shot.Time;
                if(!(age>=0 && age<muzzle.ShotLength))
                {
                    if(muzzleEvent!=null)HideMuzzle();
                    return;
                }
                if(muzzleEvent!=shot)
                {
                    // MuzzleManager.Shot also sends smoke and heat to the global
                    // raid singleton. Invoke only its native flash and light paths.
                    muzzleEvent=shot;
                    MuzzleJet.RandomizeMaterial(muzzle.JetMaterial,muzzle._cellSize);
                    if(muzzle.Light && muzzle._summaryJetsProbability>0)muzzle.Light.OnShot();
                }
                float phase=age/muzzle.ShotLength;
                muzzle.SetT(phase);
                muzzle.LateUpdateLights(phase);
                if(jet)jet.forceRenderingOff=false;
            }
            catch(Exception e)
            {
                ClearMuzzle();
                muzzleFailed=true;
                Plugin.Log.LogWarning("Вспышка EFT • модель "+Id,e);
            }
        }

        void HideMuzzle()
        {
            muzzleEvent=null;
            if(jet)jet.forceRenderingOff=true;
            if(muzzle && muzzle.Light)muzzle.Light.SetIntensity(0);
        }

        void ClearMuzzle()
        {
            try{HideMuzzle();}catch(Exception e){Plugin.Log.LogWarning("Свет EFT",e);}
            for(int i=muzzleRestore.Count-1;i>=0;--i)
                try{muzzleRestore[i]();}catch(Exception e){Plugin.Log.LogWarning("Выгрузка эффекта EFT",e);}
            muzzleRestore.Clear();
            muzzle=null;
            jet=null;
            muzzleFailed=false;
        }
    }
}
