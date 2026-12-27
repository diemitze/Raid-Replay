using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace RaidReplay
{
    internal sealed class WorldGraphics : IDisposable
    {
        public readonly GameObject Root;
        public readonly Camera Camera;
        public readonly int Layer=7, DetailLayer=6;
        public int Mask => (1<<Layer)|(1<<DetailLayer);
        readonly Light key, fill;
        readonly List<Material> materials=new List<Material>();
        readonly List<LineRenderer> lines=new List<LineRenderer>();
        public readonly Material Friend, Rival, Other, Rifle, Amber, Aim;
        RenderTexture target;
        readonly EftVision optics;
        int lineCount;
        bool linesDisabled;

        public WorldGraphics()
        {
            if(!string.IsNullOrEmpty(LayerMask.LayerToName(Layer)) || !string.IsNullOrEmpty(LayerMask.LayerToName(DetailLayer)))
                throw new InvalidOperationException(Language.Pick("Слои просмотра заняты в этой версии EFT.", "Replay layers are in use in this EFT version."));
            Root=new GameObject("RaidReplay • просмотр");
            Root.layer=Layer;
            Object.DontDestroyOnLoad(Root);
            Camera=Child("Камера").AddComponent<Camera>();
            optics=new EftVision(Camera);
            Camera.enabled=false;
            Camera.cullingMask=1<<Layer;
            Camera.clearFlags=CameraClearFlags.SolidColor;
            Camera.nearClipPlane=.035f;
            Camera.farClipPlane=3500;
            Camera.useOcclusionCulling=false;
            Camera.allowHDR=false;
            Camera.renderingPath=RenderingPath.Forward;
            key=Sun(new Vector3(52,35,0),1.25f);
            fill=Sun(new Vector3(12,-132,0),.55f);
            Friend=Mat(new Color32(106,234,198,255),true);
            Rival=Mat(new Color32(247,141,104,255),true);
            Other=Mat(new Color32(250,203,119,255),true);
            Rifle=Mat(new Color32(68,79,85,255),true);
            Amber=Mat(new Color32(255,188,56,255));
            Aim=Mat(new Color32(131,200,234,255));
        }
        public GameObject Child(string name)
        {
            var obj=new GameObject(name){layer=Layer};
            obj.transform.SetParent(Root.transform,false);
            return obj;
        }
        Light Sun(Vector3 angles,float intensity)
        {
            var sun=Child("Свет").AddComponent<Light>();
            sun.type=LightType.Directional; sun.cullingMask=Mask;
            sun.transform.rotation=Quaternion.Euler(angles); sun.intensity=intensity;
            return sun;
        }
        Material Mat(Color color,bool shaded=false)
        {
            var shader=(shaded ? Shader.Find("Standard") : null) ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            var m=new Material(shader){color=color};
            if(shaded && m.HasProperty("_Glossiness"))m.SetFloat("_Glossiness",.06f);
            materials.Add(m); return m;
        }
        public bool TryVision(int mode)
        {
            try{optics.Set(mode);return true;}
            catch(Exception e)
            {
                Plugin.Log.LogWarning("Эффект оптики EFT недоступен", e);
                return false;
            }
        }
        public Material Side(RaidInfo info,int actor)
        {
            if(actor==info.LocalActor) return Friend;
            if(actor<0 || actor>=info.Actors.Count) return Amber;
            string side=info.Actors[actor].Side;
            return side=="BEAR" || side=="USEC" ? Rival : Other;
        }
        public void BeginLines()=>lineCount=0;
        public void Stroke(Vector3[] points,Material material,float width)
        {
            if(linesDisabled || lineCount>=512 || points==null || points.Length<2)return;
            try
            {
                if(lineCount>=lines.Count)
                {
                    var l=Child("След").AddComponent<LineRenderer>();
                    lines.Add(l);
                    l.useWorldSpace=true; l.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    l.receiveShadows=false; l.numCapVertices=2;
                }
                var line=lines[lineCount];
                line.sharedMaterial=material;
                line.startWidth=width; line.endWidth=width*.72f;
                // The array overload calls a missing SetPositions_Injected in EFT 48982.
                line.positionCount=points.Length;
                for(int i=0;i<points.Length;i++) line.SetPosition(i,points[i]);
                line.enabled=true;
                lineCount++;
            }
            catch(Exception ex) { DisableLines(ex); }
        }
        void DisableLines(Exception ex)
        {
            linesDisabled=true;
            Plugin.Log.LogWarning("Линии отключены до закрытия повтора", ex);
            foreach(var line in lines)
            {
                try { if(line) line.gameObject.SetActive(false); }
                catch(Exception cleanup) { Plugin.Log.LogDebug(cleanup.Message); }
            }
        }
        public void Render(int vision,bool inspect,bool tactical)
        {
            if(!linesDisabled)
            {
                try { for(int i=lineCount;i<lines.Count;i++) lines[i].enabled=false; }
                catch(Exception ex) { DisableLines(ex); }
            }
            if(target==null || target.width!=Screen.width || target.height!=Screen.height)
            {
                ClearTarget();
                target=new RenderTexture(Math.Max(Screen.width,1),Math.Max(Screen.height,1),24,RenderTextureFormat.ARGB32);
                target.name="RaidReplay • кадр"; target.Create(); Camera.targetTexture=target;
            }
            Camera.backgroundColor=inspect ? new Color32(33,39,41,255)
                : tactical ? new Color32(76,88,94,255) : new Color32(164,189,207,255);
            key.intensity=tactical || inspect ? 1.25f : .85f;
            fill.intensity=tactical || inspect ? .65f : .36f;
            Camera.cullingMask=tactical ? 1<<Layer : Mask;
            Camera.renderingPath=(tactical && vision!=2) || inspect ? RenderingPath.Forward : RenderingPath.DeferredShading;
            Camera.depthTextureMode=vision==2 ? DepthTextureMode.Depth : DepthTextureMode.None;
            optics.Set(vision);
            float oldNight=Shader.GetGlobalFloat("_NightVisionOn");
            float oldThermal=Shader.GetGlobalFloat("_ThermalVisionOn");
            float oldBias=QualitySettings.lodBias;
            try
            {
                if(tactical) QualitySettings.lodBias=Mathf.Max(oldBias,1.5f);
                Shader.SetGlobalFloat("_NightVisionOn",vision==1 ? 1f : 0f);
                Shader.SetGlobalFloat("_ThermalVisionOn",vision==2 ? 1f : 0f);
                Camera.Render();
            }
            finally
            {
                Shader.SetGlobalFloat("_NightVisionOn",oldNight);
                Shader.SetGlobalFloat("_ThermalVisionOn",oldThermal);
                if(tactical) QualitySettings.lodBias=oldBias;
            }
        }
        public void Draw(int vision)
        {
            if(!target) return;
            var old=GUI.color;
            GUI.color=Color.white;
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),target,ScaleMode.StretchToFill,false);
            GUI.color=old;
        }
        void ClearTarget()
        {
            if(!target)return;
            Camera.targetTexture=null; target.Release(); Object.Destroy(target);
        }
        public void Dispose()
        {
            optics.Dispose();
            ClearTarget();
            if(Root) {Root.SetActive(false); Object.Destroy(Root);}
            foreach(var m in materials) Object.Destroy(m);
        }
    }

}
