// Editor play-mode test in an isolated project. Compare the visible centre
// of a one-bone mesh with its current transform using real GPU readback.
using UnityEngine;
using UnityEditor;

public class TimingProbe:MonoBehaviour
{
    public static void Run()
    {
        SessionState.SetBool("timing",true);
        EditorApplication.EnterPlaymode();
    }
    [RuntimeInitializeOnLoadMethod]
    static void Begin()
    {
        if(SessionState.GetBool("timing",false))new GameObject().AddComponent<TimingProbe>();
    }

    Camera cam;
    Transform bone;
    Texture2D tex;
    RaidReplay.ReplayRenderGate gate;
    int frame,draws;
    float x;
    readonly float[] peak=new float[4];

    void Start()
    {
        var arm=new GameObject("arm");
        var quad=GameObject.CreatePrimitive(PrimitiveType.Quad);
        var mesh=Instantiate(quad.GetComponent<MeshFilter>().sharedMesh);
        DestroyImmediate(quad);
        bone=new GameObject().transform;
        bone.SetParent(arm.transform,false);
        var r=arm.AddComponent<SkinnedMeshRenderer>();
        var weights=new BoneWeight[mesh.vertexCount];
        for(int i=0;i<weights.Length;i++)weights[i].weight0=1;
        mesh.boneWeights=weights;
        mesh.bindposes=new[]{Matrix4x4.identity};
        r.bones=new[]{bone};
        r.sharedMesh=mesh;
        r.updateWhenOffscreen=true;
        r.localBounds=new Bounds(Vector3.zero,Vector3.one*12);
        r.sharedMaterial=new Material(Shader.Find("Unlit/Color")){color=Color.white};
        for(int i=0;i<2;i++)
        {
            var display=new GameObject().AddComponent<Camera>();
            display.cullingMask=0;
            display.targetTexture=new RenderTexture(16,16,24);
        }
        cam=new GameObject().AddComponent<Camera>();
        cam.enabled=false;
        cam.orthographic=true;
        cam.orthographicSize=4;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=Color.black;
        cam.transform.position=Vector3.back*10;
        cam.targetTexture=new RenderTexture(128,128,24);
        tex=new Texture2D(128,128);
        gate=new RaidReplay.ReplayRenderGate(Check);
    }

    void LateUpdate()
    {
        if(++frame==121)
        {
            gate.Dispose();
            Debug.Log($"TimingProbe max pixels 1x / 0.25x before={peak[0]} / {peak[1]} after={peak[2]} / {peak[3]} draws={draws}");
            bool ok=draws==120 && peak[0]>peak[1] && peak[2]<=.55f && peak[3]<=.55f;
            EditorApplication.Exit(ok?0:1);
            return;
        }
        int i=(frame-1)%30;
        x=Mathf.Sin(i*((frame-1)/30%2==0?.5f:.125f))*2;
        bone.position=new Vector3(x,0,0);
        if(frame<=60)Check();
        else gate.Queue();
    }

    void Check()
    {
        draws++;
        var old=RenderTexture.active;
        cam.Render();
        RenderTexture.active=cam.targetTexture;
        tex.ReadPixels(new Rect(0,0,128,128),0,0);
        tex.Apply();
        RenderTexture.active=old;
        int n=0,sum=0;
        for(int i=0;i<128;i++)if(tex.GetPixel(i,64).r>.5f){sum+=i;n++;}
        int phase=(frame-1)/30;
        if(n==0)peak[phase]=float.PositiveInfinity;
        else if((frame-1)%30>0)peak[phase]=Mathf.Max(peak[phase],Mathf.Abs((float)sum/n-63.5f-x*16));
    }
}