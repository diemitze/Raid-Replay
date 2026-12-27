using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;

namespace RaidReplay
{
    internal sealed partial class RaidCapture
    {
        readonly Dictionary<int,Flight> airborne=new();
        int flightSamples;

        void InstallGrenades()
        {
            void Observe(Type type,string method,Type[] signature,string handler)
            {
                try
                {
                    var target=AccessTools.DeclaredMethod(type,method,signature) ?? throw new MissingMethodException(type.Name,method);
                    hooks.Patch(target,prefix:new HarmonyMethod(typeof(RaidCapture),handler));
                }
                catch(Exception ex){Report("гранаты • "+method,ex);}
            }
            Observe(typeof(GameWorld),nameof(GameWorld.RegisterGrenade),new[]{typeof(Throwable)},nameof(Registered));
            Observe(typeof(Grenade),nameof(Grenade.Explosion),Type.EmptyTypes,nameof(Detonating));
            Observe(typeof(Grenade),nameof(Grenade.Explosion),new[]{
                typeof(Grenade),typeof(IExplosiveItem),typeof(UnityEngine.Vector3),typeof(int),
                typeof(EFT.Ballistics.IBallisticsCalculator),typeof(Item),typeof(UnityEngine.Vector3),typeof(bool)
            },nameof(ExplosionPoint));
            Observe(typeof(Grenade),nameof(Grenade.OnExplosion),Type.EmptyTypes,nameof(Detonating));
            Observe(typeof(SmokeGrenade),nameof(SmokeGrenade.OnExplosion),Type.EmptyTypes,nameof(Detonating));
            Observe(typeof(VolumetricGrenade),nameof(VolumetricGrenade.OnExplosion),Type.EmptyTypes,nameof(Detonating));
        }

        static void Registered(GameWorld __instance,Throwable __0)
        {
            var c=current;
            if(c==null || !c.Active || !GameThread.Same(c.world,__instance))return;
            try
            {
                var grenade=__0?.TryCast<Grenade>();
                if(!grenade)return;
                int id=grenade.GetInstanceID();
                if(c.airborne.TryGetValue(id,out var previous) && previous.Detonated)c.airborne.Remove(id);
                c.ObserveGrenade(grenade,c.Elapsed,false);
            }
            catch(Exception e){c.Report("бросок",e);}
        }
        static void ExplosionPoint(Grenade __0,UnityEngine.Vector3 __2)
        {
            var c=current;
            if(c==null || !c.Active || !__0)return;
            try
            {
                var now=c.Elapsed;
                c.ObserveGrenade(__0,now,true);
                if(c.airborne.TryGetValue(__0.GetInstanceID(),out var f) && f.Detonated && now==f.End &&
                   __2.sqrMagnitude<1e12f)f.Points[^1]=f.Points[^1] with {Position=__2};
            }
            catch(Exception e){c.Report("координаты взрыва",e);}
        }
        static void Detonating(Grenade __instance)
        {
            var c=current;
            if(c==null || !c.Active)return;
            try { c.ObserveGrenade(__instance,c.Elapsed,true); }
            catch(Exception e){c.Report("взрыв",e);}
        }
        void SampleGrenades(float now)
        {
            try
            {
                var list=world.Grenades;
                if(list==null)return;
                int count=list.Count;
                for(int i=0;i<count;i++)
                {
                    var item=list.GetByIndex(i);
                    if(item)ObserveGrenade(item.TryCast<Grenade>(),now,false);
                }
            }
            catch(Exception e){Report("полёт гранат",e);}
        }
        void ObserveGrenade(Grenade grenade,float now,bool burst)
        {
            if(!grenade || flightSamples>=GrenadeTape.MaxSamples)return;
            int id=grenade.GetInstanceID();
            grenade.transform.GetPositionAndRotation(out var pos,out var rot);
            if(!(pos.sqrMagnitude<1e12f))return;
            if(!airborne.TryGetValue(id,out var flight))
            {
                if(info.Grenades.Flights.Count>=GrenadeTape.MaxFlights)return;
                var source=grenade.WeaponSource;
                if(source==null)return;
                string path=source.Prefab?.path?.ToLowerInvariant();
                string effect=source.ExplosionEffectType;
                flight=new Flight{
                    Bundle=GrenadeTape.Allowed(path)?path:"",
                    Effect=effect!=null && effect.Length<=128 ? effect : "",
                    Kind=source.ThrowType switch {
                        ThrowWeapType.frag_grenade => Burst.Frag,
                        ThrowWeapType.flash_grenade or ThrowWeapType.stun_grenade => Burst.Flash,
                        ThrowWeapType.smoke_grenade or ThrowWeapType.gas_grenade => Burst.Smoke,
                        _ => Burst.Other
                    }
                };
                if(flight.Kind==Burst.Smoke)
                {
                    if(grenade.GrenadeSettings)
                    {
                        var name=grenade.GrenadeSettings.gameObject.name.Replace("(Clone)","").Trim();
                        if(name.Length>0 && name.Length<=128)flight.Effect=name;
                    }
                    flight.EmissionSeconds=Math.Clamp(float.IsFinite(source.EmitTime) ? source.EmitTime : 0,0,120);
                }
                airborne.Add(id,flight);
                info.Grenades.Flights.Add(flight);
            }
            if(flight.Detonated)return;
            int before=flight.Points.Count;
            flight.Add(new Flight.Sample(now,pos,rot),burst);
            flightSamples+=flight.Points.Count-before;
        }
    }
}
