using System;
using System.Collections.Generic;
using System.IO;
using Bulbul;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

[BepInPlugin("local.satone.legfit","Satone Leg Proportions","1.3.0")]
[DefaultExecutionOrder(28000)]
public class LegFit : BaseUnityPlugin {
    ConfigEntry<float> thigh,shin;
    Transform hips,head;
    Transform[] joints;
    readonly Vector3[] original=new Vector3[4], modified=new Vector3[4];
    bool applied,reported;
    float lookup,ready;
    string folder;
    const float MediumRatio = .75f;
    bool mediumPreset;
    float ThighRatio { get { return mediumPreset ? MediumRatio : thigh.Value; } }
    float ShinRatio { get { return mediumPreset ? MediumRatio : shin.Value; } }
    void Awake(){
        folder=Path.GetDirectoryName(Info.Location);
        mediumPreset=File.Exists(Path.Combine(folder,"Medium75.preset"));
        thigh=Config.Bind("Proportions","Thigh",.65f,new ConfigDescription("Hip to knee length multiplier. 1 restores the original.",new AcceptableValueRange<float>(.55f,1f)));
        shin=Config.Bind("Proportions","Shin",.65f,new ConfigDescription("Knee to ankle length multiplier.",new AcceptableValueRange<float>(.55f,1f)));
    }
    void Restore(){
        if(shifted && hips && (hips.localPosition-shiftedHip).sqrMagnitude<1e-10f)hips.localPosition=baseHip;
        shifted=false;
        if(!applied)return;
        for(int i=0;i<4;i++)if(joints[i] && (joints[i].localPosition-modified[i]).sqrMagnitude<1e-11f)joints[i].localPosition=original[i];
        applied=false;
    }
    void Update(){Restore();}
    const string ProxyName="Satone leg skin";
    readonly Dictionary<Transform,Transform> normalBones=new Dictionary<Transform,Transform>();
    readonly Dictionary<Transform,Transform> trouserBones=new Dictionary<Transform,Transform>();
    readonly HashSet<SkinnedMeshRenderer> bound=new HashSet<SkinnedMeshRenderer>();
    float nextScan;
    void OnDisable(){
        Restore();
        foreach(var r in bound){
            if(!r)continue;
            var bones=r.bones;
            for(int i=0;i<bones.Length;i++)if(bones[i] && bones[i].name==ProxyName)bones[i]=bones[i].parent;
            r.bones=bones;
        }
        bound.Clear();
        foreach(var proxy in normalBones.Values)if(proxy)Destroy(proxy.gameObject);
        foreach(var proxy in trouserBones.Values)if(proxy)Destroy(proxy.gameObject);
        normalBones.Clear();trouserBones.Clear();
    }
    void BindSkin(){
        if(Time.unscaledTime<nextScan)return;
        nextScan=Time.unscaledTime+.4f;
        foreach(var r in FindObjectsOfType<SkinnedMeshRenderer>()){
            if(!r.enabled || !r.sharedMesh)continue;
            bool trousers=r.sharedMesh.name=="Bottom2", changed=false,eligible=false;
            var bones=r.bones;
            var cache=trousers?trouserBones:normalBones;
            for(int i=0;i<bones.Length;i++){
                var current=bones[i];if(!current)continue;
                var b=current.name==ProxyName?current.parent:current;
                if(!b || !b.IsChildOf(hips))continue;
                string n=b.name;
                if(n!="Character_LeftUpLeg" && n!="Character_RightUpLeg" && n!="Character_LeftLeg" && n!="Character_RightLeg" &&
                   !(trousers && (n=="Character_LeftFoot" || n=="Character_RightFoot")))continue;
                Transform proxy;
                if(!cache.TryGetValue(b,out proxy) || !proxy){
                    proxy=new GameObject(ProxyName).transform;proxy.SetParent(b,false);cache[b]=proxy;
                }
                eligible=true;
                if(current!=proxy){bones[i]=proxy;changed=true;}
            }
            if(changed)r.bones=bones;
            if(eligible)bound.Add(r);
        }
        bound.RemoveWhere(r=>!r);
    }
    void ShapeSkin(bool adjusted){
        ShapeBones(normalBones,false,adjusted);ShapeBones(trouserBones,true,adjusted);
    }
    void ShapeBones(Dictionary<Transform,Transform> cache,bool trousers,bool adjusted){
        foreach(var pair in cache){
            var b=pair.Key;var proxy=pair.Value;
            if(!b || !proxy)continue;
            bool upper=b.name.EndsWith("UpLeg"), foot=b.name.EndsWith("Foot");
            // The native limb points along local X. Compress only this axis so the knee retains its width.
            float cuff=trousers && adjusted ? .10f*(1-ShinRatio)/.35f : 0;
            float factor=upper?ThighRatio:(foot?1:ShinRatio-cuff);
            proxy.localScale=adjusted?new Vector3(factor,1,1):Vector3.one;
            if(foot){
                int ankle=b.name.Contains("Left")?1:3;
                Vector3 towardsKnee=joints[ankle-1].position-joints[ankle].position;
                proxy.localPosition=adjusted?b.InverseTransformVector(towardsKnee)*(cuff/ShinRatio):Vector3.zero;
            }
        }
    }
    bool Bind(){
        if(Time.unscaledTime<lookup)return false;
        lookup=Time.unscaledTime+1;
        foreach(var r in FindObjectsOfType<SkinnedMeshRenderer>()){
            if(!r.enabled || !r.sharedMesh || (r.sharedMesh.name!="Autumn" && r.sharedMesh.name!="Socks" && !r.sharedMesh.name.StartsWith("Autumn")))continue;
            foreach(var bone in r.bones){
                Transform root=bone;
                while(root && root.name!="Character_Hips")root=root.parent;
                if(!root)continue;
                var names=new Dictionary<string,Transform>();
                foreach(var t in root.GetComponentsInChildren<Transform>(true)){
                    if(t.parent && t.name==t.parent.name)continue;
                    if(!names.ContainsKey(t.name))names.Add(t.name,t);
                }
                string[] keys={"LeftLeg","LeftFoot","RightLeg","RightFoot"};
                var set=new Transform[4];bool valid=true;
                for(int i=0;i<4;i++)valid &= names.TryGetValue("Character_"+keys[i],out set[i]);
                if(!valid || set[0].parent.name!="Character_LeftUpLeg" || set[2].parent.name!="Character_RightUpLeg" || !set[1].IsChildOf(set[0]) || !set[3].IsChildOf(set[2]) || set[0].localPosition.sqrMagnitude<1e-8f || set[1].localPosition.sqrMagnitude<1e-8f || set[2].localPosition.sqrMagnitude<1e-8f || set[3].localPosition.sqrMagnitude<1e-8f)continue;
                hips=root;joints=set;names.TryGetValue("Character_Head",out head);ready=Time.unscaledTime+2;reported=false;
                return true;
            }
        }
        return false;
    }
    float Length(int i){return Vector3.Distance(joints[i].position,joints[i].parent.position);}
    HeroineService actor;
    Animator characterAnimator;
    readonly List<AnimatorClipInfo> playing=new List<AnimatorClipInfo>(8);
    float sofaBlend,groundBlend;
    bool shifted;
    Vector3 baseHip,shiftedHip;
    static float Ease(float t){return t*t*(3f-2f*t);}
    void Contact(Vector3 left,Vector3 right,Vector3 knees){
        if(!actor)actor=FindObjectOfType<HeroineService>();
        if(!actor)return;
        if(!characterAnimator)characterAnimator=hips.GetComponentInParent<Animator>();
        bool moving=actor.IsMovingLocation() || actor.IsLeaveChair();
        bool sofa=false,walk=false;
        if(characterAnimator && characterAnimator.layerCount>0){
            characterAnimator.GetCurrentAnimatorClipInfo(0,playing);
            foreach(var info in playing){
                if(!info.clip || info.weight<.12f)continue;
                string name=info.clip.name;
                sofa |= name.IndexOf("sofa",StringComparison.OrdinalIgnoreCase)>=0;
                walk |= name.IndexOf("walk",StringComparison.OrdinalIgnoreCase)>=0 || name.IndexOf("leavechair",StringComparison.OrdinalIgnoreCase)>=0;
            }
        }
        // The original animated ankles are moving floor references. Follow the support foot,
        // preserving the other foot's lift. Seated sofa clips need the original knee projection.
        int motion=(int)actor.GetCurrentAnimationType();
        bool sofaSequence=sofa || (motion>=151 && motion<=154) ||
            actor.GetCurrentAIState()==HeroineAI.ActionStateType.LeaveChairGoSofa;
        float legLength=original[0].magnitude+original[1].magnitude;
        float reach=(hips.position.y-Mathf.Min(left.y,right.y))/Mathf.Max(.01f,legLength*hips.lossyScale.y);
        float standing=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.62f,.89f,reach));
        float groundTarget=(moving || walk || sofaSequence)?standing:0;
        float sofaTarget=sofaSequence?1-standing:0;
        float step=Time.unscaledDeltaTime/.32f;
        groundBlend=Mathf.MoveTowards(groundBlend,groundTarget,step);
        sofaBlend=Mathf.MoveTowards(sofaBlend,sofaTarget,step);
        Vector3 shift=ContactDelta(left,right,knees,joints[1].position,joints[3].position,
            (joints[0].position+joints[2].position)*.5f,Ease(groundBlend),Ease(sofaBlend));
        if(shift.sqrMagnitude<1e-12f)return;
        baseHip=hips.localPosition;hips.position+=shift;shiftedHip=hips.localPosition;shifted=true;
    }
    public static Vector3 ContactDelta(Vector3 left,Vector3 right,Vector3 knees,Vector3 shortLeft,Vector3 shortRight,Vector3 shortKnees,float ground,float sofa){
        float vertical=Mathf.Min(left.y,right.y)-Mathf.Min(shortLeft.y,shortRight.y);
        Vector3 advance=knees-shortKnees;advance.y=0;
        return advance*sofa+Vector3.up*vertical*ground;
    }
    void Apply(){
        for(int i=0;i<4;i++){
            original[i]=joints[i].localPosition;
            modified[i]=original[i]*(i%2==0?ThighRatio:ShinRatio);
            joints[i].localPosition=modified[i];
        }
        applied=true;
    }
    void LateUpdate(){
        if(!hips || !hips.gameObject.activeInHierarchy || joints==null || !joints[1] || !joints[3]){
            if(!Bind())return;
        }
        BindSkin();
        bool measure=!reported && Time.unscaledTime>=ready;
        float a=measure?Length(0):0,b=measure?Length(1):0;
        var marker=Path.Combine(folder,"compare.once");
        bool photo=measure && head && File.Exists(marker);
        Camera view=null;
        try{
            if(photo){
                ShapeSkin(false);
                view=CreateCamera();
                Capture(view,"Before.png");
            }
            Vector3 left=joints[1].position,right=joints[3].position;
            Vector3 knees=(joints[0].position+joints[2].position)*.5f;
            Apply();Contact(left,right,knees);ShapeSkin(true);
            if(measure){
                Logger.LogInfo(string.Format("Left thigh/shin {0:F4}/{1:F4} -> {2:F4}/{3:F4}; right {4:F4}/{5:F4}; hip-to-head {6:F4}; parents {7}/{8}",a,b,Length(0),Length(1),Length(2),Length(3),head?Vector3.Distance(hips.position,head.position):0,joints[0].parent.name,joints[1].parent.name));
                if(photo){Capture(view,"After.png");File.Delete(marker);}
                reported=true;
            }
        }catch(Exception e){if(!applied)Apply();ShapeSkin(true);reported=true;Logger.LogWarning(e.Message);}
        finally{if(view)Destroy(view.gameObject);}
    }
    Camera CreateCamera(){
        var cam=new GameObject("Proportion comparison").AddComponent<Camera>();cam.enabled=false;
        Vector3 top=head.position+Vector3.up*.18f;
        Vector3 low=(joints[1].position+joints[3].position)*.5f-Vector3.up*.13f;
        Vector3 center=(top+low)*.5f;
        Vector3 direction=Camera.main?Camera.main.transform.position-center:Vector3.forward;
        direction.y=0;direction=Quaternion.AngleAxis(26,Vector3.up)*direction.normalized;
        cam.transform.position=center+direction*3+Vector3.up*.12f;
        cam.transform.LookAt(center);cam.orthographic=true;cam.orthographicSize=Mathf.Max(.66f,(top.y-low.y)*.59f);
        cam.nearClipPlane=.02f;cam.farClipPlane=6;cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=new Color(.65f,.62f,.61f);cam.cullingMask=1<<30;return cam;
    }
    void Capture(Camera cam,string name){
        var snapshots=new List<GameObject>();
        var meshes=new List<Mesh>();
        var rt=RenderTexture.GetTemporary(700,800,24);
        var prior=RenderTexture.active;var tex=new Texture2D(700,800,TextureFormat.RGB24,false);
        try{
            foreach(var r in FindObjectsOfType<SkinnedMeshRenderer>()){
                if(!r.enabled || r.forceRenderingOff || !r.sharedMesh)continue;
                foreach(var b in r.bones)if(b && (b==hips || b.IsChildOf(hips))){
                    var mesh=new Mesh();meshes.Add(mesh);r.BakeMesh(mesh,false);
                    var copy=new GameObject("Pose sample");snapshots.Add(copy);copy.layer=30;
                    copy.transform.SetParent(r.transform,false);
                    copy.AddComponent<MeshFilter>().sharedMesh=mesh;
                    copy.AddComponent<MeshRenderer>().sharedMaterials=r.sharedMaterials;
                    break;
                }
            }
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,700,800),0,0);tex.Apply();
            File.WriteAllBytes(Path.Combine(folder,name),tex.EncodeToPNG());
        }finally{
            foreach(var copy in snapshots){copy.SetActive(false);Destroy(copy);}
            foreach(var mesh in meshes)Destroy(mesh);
            RenderTexture.active=prior;cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);Destroy(tex);
        }
    }
}


