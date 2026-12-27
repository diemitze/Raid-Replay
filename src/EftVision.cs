using System;
using BSG.CameraEffects;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    // Let EFT configure its own materials on isolated, inactive components.
    // Its normal camera callbacks also expect the active raid's LevelSettings.
    internal sealed class EftVision : IDisposable
    {
        readonly Camera camera;
        readonly Material[] materials=new Material[3];
        readonly int temp=Shader.PropertyToID("_RaidReplayVision");
        CommandBuffer copy,process;
        int mode;
        CameraEvent processEvent;
        public EftVision(Camera camera){this.camera=camera;}

        Material Create(int requested)
        {
            var optics=Resources.Load<GameObject>("BaseOpticCamera");
            if(!optics)throw new InvalidOperationException(Language.Pick("Камера оптики EFT недоступна.", "EFT scope camera unavailable."));
            var host=new GameObject("RaidReplay • настройки оптики");
            host.SetActive(false);
            var shader=Shader.Find(requested==1 ? "Hidden/NightVision" : "Hidden/ThermalVision");
            if(!shader){Object.Destroy(host);throw new InvalidOperationException(Language.Pick("Шейдер оптики EFT недоступен.", "EFT scope shader unavailable."));}
            var result=new Material(shader);
            try
            {
                if(requested==1)
                {
                    var source=optics.GetComponent<NightVision>();
                    var night=host.AddComponent<NightVision>();
                    night.Shader=shader;
                    // GPNVG-18 settings in the SPT 4.1.6 item catalog.
                    night.Color=new Color32(83,255,69,254);
                    night.Noise=source.Noise;
                    night.NoiseScale=5f;
                    night.NoiseIntensity=.02f;
                    night.Intensity=2.27f;
                    night._switcher=new StateSwitcher();
                    night._material=result;
                    night.ApplySettings();
                }
                else
                {
                    var source=optics.GetComponent<ThermalVision>();
                    var thermal=host.AddComponent<ThermalVision>();
                    // T-7 preset with the installed BlackHot palette.
                    var preset=source.ThermalVisionUtilities;
                    thermal.ThermalVisionUtilities=new ThermalVisionUtilities {
                        CurrentRampPalette=EFT.InventoryLogic.ThermalVisionComponent.SelectablePalette.BlackHot,
                        DepthFade=.03f,
                        RampTexPalletteConnectors=preset.RampTexPalletteConnectors,
                        NoiseParameters=new Noise{NoiseTex=preset.NoiseParameters.NoiseTex,NoiseIntensity=.07f},
                        ValuesCoefs=new ValuesCoefs{MainTexColorCoef=.2f,MinimumTemperatureValue=.25f,RampShift=-.059f}
                    };
                    thermal.UnsharpBias=source.UnsharpBias;
                    thermal.UnsharpRadiusBlur=source.UnsharpRadiusBlur;
                    thermal.IsNoisy=source.IsNoisy;
                    thermal._material=result;
                    thermal.SetMaterialProperties();
                }
                Plugin.Log.LogInfo("Оптика EFT • "+requested);
                return result;
            }
            catch{Object.Destroy(result);throw;}
            finally{Object.Destroy(host);}
        }
        void Clear()
        {
            if(copy!=null)
            {
                if(camera)camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha,copy);
                copy.Release();copy=null;
            }
            if(process!=null)
            {
                if(camera)camera.RemoveCommandBuffer(processEvent,process);
                process.Release();process=null;
            }
            mode=0;
        }
        public void Set(int requested)
        {
            if(mode==requested)return;
            Clear();
            if(requested==0)return;
            if(!materials[requested])materials[requested]=Create(requested);
            var material=materials[requested];
            const BuiltinRenderTextureType target=BuiltinRenderTextureType.CameraTarget;
            process=new CommandBuffer{name="RaidReplay • "+material.shader.name};
            process.GetTemporaryRT(temp,-1,-1);
            if(requested==2)
            {
                copy=new CommandBuffer{name="RaidReplay • GBuffer0"};
                copy.Blit(BuiltinRenderTextureType.GBuffer0,target);
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha,copy);
                process.Blit(target,temp);
                process.Blit(temp,target,material,2);
                process.Blit(target,temp,material,0);
            }
            else process.Blit(target,temp,material);
            process.Blit(temp,target);
            process.ReleaseTemporaryRT(temp);
            processEvent=requested==2 ? CameraEvent.AfterForwardAlpha : CameraEvent.BeforeImageEffects;
            camera.AddCommandBuffer(processEvent,process);
            mode=requested;
        }
        public void Dispose()
        {
            Clear();
            foreach(var mat in materials)if(mat)Object.Destroy(mat);
        }
    }
}
