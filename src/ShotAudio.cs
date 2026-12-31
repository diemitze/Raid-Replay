using System;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace RaidReplay
{
    // EFT 48982 has independent gunshot emitters. BetterSource only captures some
    // of their related sounds (impacts, mechanics, etc.). Resolve the emitter's
    // bank from the detached gun, or retain the matching installed audio bundle.
    internal sealed class ShotAudio : IDisposable
    {
        SoundBank bank;
        Action release;
        bool warned,loading,disposed;
        internal async Task Load(WeaponPrefab prefab, Item held)
        {
            if (!prefab || held?.TryCast<Weapon>() is not { } gun) return;
            loading=true;
            try
            {
                bool quiet=false;
                try
                {
                    if(gun.Mods is { } mods)
                        foreach(var mod in mods)
                            if(mod?.TryCast<Silencer>()!=null){quiet=true;break;}
                    var player=prefab.GetComponentInChildren<WeaponSoundPlayer>(true);
                    if(player) bank=quiet && player.BodySilenced ? player.BodySilenced : player.Body;
                    if(bank && bank.Environments?.Length>0) return;
                }
                catch(Exception e){Plugin.Log.LogDebug("Звук на модели • "+e.Message);}
                bank=null;

                string name=(held.Template?._name ?? "").ToLowerInvariant().Replace("_","").Replace("-","");
                string path=held.Template?.Prefab?.path;
                if(string.IsNullOrEmpty(path) || !Singleton<IEasyAssets>.Instantiated)return;
                string family=System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)).ToLowerInvariant().Replace("-","");
                string variant=family;
                if(name.Contains("vpo209") || held.StringTemplateId=="59e6687d86f77411d949b251")variant="vpo209";
                else if(name.Contains("vpo101"))variant="vpo101";
                else if(name.Contains("ak74m"))variant="ak74m";
                else if(name.Contains("ak101"))variant="ak101";
                else if(name.Contains("ak102"))variant="ak102";
                else if(name.Contains("aks74u"))variant="aksu";
                else if(name.Contains("m590"))variant="m590a1";
                else if(family=="vector")variant=name.Contains("45acp")?"vector45":"vector9";
                else if(family=="m9a3")variant="m9";
                else if(family=="p226r")variant="p226";
                else if(family=="pp1901")variant="vityaz";
                else if(family=="aks74")variant="ak74";
                string bundle=variant switch
                {
                    "m590a1" or "ks23" => "mr133", "vpo101" => "sks", "aug" => "ash12",
                    "ump" or "vector45" or "vector9" or "mp9" => "mp7",
                    "m9" or "m1911" or "fiveseven" => "glock17", "svd" => "m1a",
                    "p90" => "kedr", "vpo215" or "m700" => "sv-98", _=>variant
                };
                if(string.IsNullOrEmpty(bundle) || bundle.Contains(".."))return;
                var assets=Singleton<IEasyAssets>.Instance;
                string key="assets/content/audio/banks/"+bundle+".bundle";
                string target=variant+"_main";
                bool Match(SoundBank candidate)
                {
                    if(!candidate)return false;
                    if(quiet && candidate.name.Equals(target+"_silenced",StringComparison.OrdinalIgnoreCase))
                    {bank=candidate;return true;}
                    if(candidate.name.Equals(target,StringComparison.OrdinalIgnoreCase))
                    {bank=candidate;return !quiet;}
                    return false;
                }
                if(assets.System.Nodes.ContainsKey(key))
                {
                    var token=assets.Retain(GameThread.Keys(new[]{key}),null,Il2CppSystem.Threading.CancellationToken.None);
                    release=()=>token.Release();
                    await GameThread.Wait(EasyAssetsExtensions.LoadBundles(token));
                    if(disposed)return;
                    var entries=assets.System.Nodes[key].Data?.Assets;
                    if(entries!=null)
                        foreach(var obj in entries)
                            if(Match(obj?.TryCast<SoundBank>()))break;
                }
                // A bank can be a dependency, absent from the top-level asset list.
                if(!bank)
                    foreach(var entry in Resources.FindObjectsOfTypeAll<SoundBank>())
                        if(Match(entry))break;
                if(!bank)Plugin.Log.LogWarning("Нет звука выстрела");
                else Plugin.Log.LogDebug("Звук выстрела • "+bank.name);
            }
            catch(Exception e){ Warn(e); }
            finally { loading=false; if(disposed)Dispose(); }
        }
        void Warn(Exception e)
        {
            if(warned)return;
            warned=true;
            Plugin.Log.LogWarning("Звук оружия", e);
        }
        public AudioClip Clip(float distance,bool indoor,int seed)
        {
            try
            {
                if(!bank)return null;
                var envs=bank.Environments;
                if(envs==null || envs.Length==0)return null;
                int index=indoor && envs.Length>1 ? 1 : 0;
                for(int j=0;j<envs.Length;j++)
                {
                    var ranges=envs[(index+j)%envs.Length]?.Clips;
                    if(ranges==null || ranges.Length==0)continue;
                    int range=Math.Min(ranges.Length-1,distance<35 ? 0 : distance<100 ? 1 : 2);
                    for(int k=0;k<ranges.Length;k++)
                    {
                        var clips=ranges[(range+k)%ranges.Length]?.Clips;
                        if(clips==null || clips.Length==0)continue;
                        for(int n=0;n<clips.Length;n++)
                        {
                            var clip=clips[(seed+n)%clips.Length];
                            if(clip && clip.length>0)return clip;
                        }
                    }
                }
            }
            catch(Exception e){ Warn(e); }
            return null;
        }
        public void Dispose()
        {
            disposed=true;
            if(loading)return;
            var clean=release;
            release=null;
            bank=null;
            clean?.Invoke();
        }
    }
}
