using System;
using System.Collections.Generic;
using RenderStackStructure.Core;
using Lamps = RenderStackStructure.Features.CustomLights;
using UnityEngine;

namespace RaidReplay
{
    // Laboratory_LIGHT stores the bulbs at zero intensity. The authored
    // brightness and falloff live on the culling components. Their Awake
    // would register with the live raid's camera manager, which isn't running.
    internal sealed class LabLights
    {
        sealed class Lamp
        {
            internal Vector3 Position;
            internal float Near2,Far2,Peak,Previous=float.NaN;
            internal AnimationCurve Curve;
            internal Light Bulb;
            internal Lamps.AreaLight Panel;
            internal Lamps.TubeLight Tube;
            internal bool Failed;
        }
        readonly List<Lamp> lamps=new();
        Lamps.AreaLightFeature areas;
        Lamps.TubeLightFeature tubes;
        bool reported,warned;
        Vector3 previous;

        internal static bool Supports(string map)=>string.Equals(map?.Trim(),"laboratory",StringComparison.OrdinalIgnoreCase);

        // Called before the isolation pass disables the culling component.
        // Preserve inactive rooms, disabled lamps and switches controlled by gameplay.
        internal void Collect(Behaviour component)
        {
            if(!component.isActiveAndEnabled)return;
            try
            {
                if(component.TryCast<CullingLightObject>() is { } regular)
                {
                    var bulb=regular._light;
                    if(!bulb || !bulb.isActiveAndEnabled || !regular._useLightIntensityFromEditor ||
                        bulb.gameObject.scene!=component.gameObject.scene)return;
                    Add(new Lamp{Bulb=bulb},bulb.transform.position,regular._maxLightIntensity,
                        regular._fadeStartDistance,regular._fadeEndDistance,regular._fadeCurve);
                }
                else if(component.TryCast<CullingAdvancedLightObject>() is { } custom)
                {
                    var source=custom._light;
                    if(!source || !source.isActiveAndEnabled || custom._isControlledByLampController ||
                        source.gameObject.scene!=component.gameObject.scene)return;
                    var panel=source.TryCast<Lamps.AreaLight>();
                    var tube=source.TryCast<Lamps.TubeLight>();
                    if(!panel && !tube)return;
                    Add(new Lamp{Panel=panel,Tube=tube},source.transform.position,custom._maxLightIntensity,
                        custom._fadeStartDistance,custom._fadeEndDistance,custom._fadeCurve);
                }
            }
            catch(Exception e){Warn(e);}
        }

        void Add(Lamp lamp,Vector3 position,float peak,float start,float end,AnimationCurve curve)
        {
            if(!(peak>0 && end>0) || !float.IsFinite(peak) || !float.IsFinite(end))return;
            lamp.Position=position;
            lamp.Peak=peak;
            lamp.Far2=end*end;
            start=Math.Clamp(start,0,end);
            lamp.Near2=start*start;
            lamp.Curve=curve;
            lamps.Add(lamp);
        }

        // A change of viewport, export resolution or tactical mode recreates
        // the private RenderStack. Never register these lights on the menu stack.
        internal void Bind(RenderStack stack)
        {
            areas=null;
            tubes=null;
            reported=false;
            if(stack==null)return;
            foreach(var feature in stack._features._features)
            {
                areas??=feature?.TryCast<Lamps.AreaLightFeature>();
                tubes??=feature?.TryCast<Lamps.TubeLightFeature>();
            }
            foreach(var lamp in lamps){lamp.Previous=float.NaN;lamp.Failed=false;}
        }

        static float Brightness(Lamp lamp,float distance2)
        {
            if(distance2>=lamp.Far2)return 0;
            if(distance2<=lamp.Near2)return lamp.Peak;
            float t=(distance2-lamp.Near2)/(lamp.Far2-lamp.Near2);
            return lamp.Peak*(lamp.Curve?.Evaluate(t) ?? 1-t);
        }

        void Apply(Lamp lamp,float intensity)
        {
            if(lamp.Bulb)
            {
                lamp.Bulb.intensity=intensity;
                return;
            }
            Lamps.BaseLight custom=lamp.Panel ? (Lamps.BaseLight)lamp.Panel : lamp.Tube;
            if(!custom)return;
            custom.m_Intensity=intensity;
            // FlushObjects may already have registered a visible source.
            // The gated OnEnable cannot register a newly lit source for us.
            if(lamp.Panel && areas!=null)
            {
                if(areas._storage.TryGetIndex(lamp.Panel,out _))areas.Changed(lamp.Panel);
                else if(intensity>0)areas.Register(lamp.Panel);
            }
            else if(lamp.Tube && tubes!=null)
            {
                if(tubes._storage.TryGetIndex(lamp.Tube,out _))tubes.Changed(lamp.Tube);
                else if(intensity>0)tubes.Register(lamp.Tube);
            }
        }

        internal void Illuminate(Vector3 camera)
        {
            if(reported && camera==previous)return;
            previous=camera;
            int lit=0;
            foreach(var lamp in lamps)
            {
                if(lamp.Failed)continue;
                var p=lamp.Position;
                float x=p.x-camera.x,y=p.y-camera.y,z=p.z-camera.z;
                try
                {
                    float value=Brightness(lamp,x*x+y*y+z*z);
                    if(value==lamp.Previous)continue;
                    Apply(lamp,value);
                    lamp.Previous=value;
                    if(value>0)lit++;
                }
                catch(Exception e){lamp.Failed=true;Warn(e);}
            }
            if(!reported)
            {
                Plugin.Log.Note($"Lab lights | sources={lamps.Count} inRange={lit} areas={areas!=null} tubes={tubes!=null}");
                reported=true;
            }
        }

        void Warn(Exception e)
        {
            if(!warned)Plugin.Log.LogWarning("Светильник Лаборатории",e);
            warned=true;
        }
    }
}
