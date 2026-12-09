using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

internal sealed class BedViewer {
    GameObject stand;
    Camera camera;
    Animator rig;
    Transform head,hips,left,right;
    PlayableGraph graph;
    AnimationClipPlayable playback;
    AnimationClip clip;
    float elapsed,duration;
    readonly List<SkinnedMeshRenderer> drawings=new List<SkinnedMeshRenderer>();
    public RenderTexture Image {get;private set;}
    public bool Active {get{return stand!=null;}}
    Transform CopyRig(Transform from, Transform parent,Dictionary<Transform,Transform> map){
        var to=new GameObject(from.name).transform;
        to.SetParent(parent,false);to.gameObject.layer=30;
        to.localPosition=from.localPosition;to.localRotation=from.localRotation;to.localScale=from.localScale;
        map[from]=to;
        foreach(Transform child in from)CopyRig(child,to,map);
        return to;
    }
    public string Start(Animator source,string name,int id){
        Close();
        if(!source || !source.runtimeAnimatorController)return "角色动画尚未就绪。";
        if(string.IsNullOrEmpty(name) && id==100101)name="anim_dlc1_bed_work_006_toy_loop";
        if(string.IsNullOrEmpty(name))return "这个编号是组合状态，没有绑定独立的试播片段。";
        foreach(var c in source.runtimeAnimatorController.animationClips)
            if(c && c.name==name && (!clip || c.humanMotion))clip=c;
        if(!clip)return "当前角色控制器未加载这段床上动画："+name;
        stand=new GameObject("Bed motion viewer");
        stand.transform.position=new Vector3(5000,3000,5000);
        var map=new Dictionary<Transform,Transform>();
        Transform model=CopyRig(source.transform,stand.transform,map);
        model.localPosition=Vector3.zero;model.localRotation=Quaternion.identity;model.localScale=source.transform.lossyScale;
        var byName=new Dictionary<string,Transform>();
        foreach(var kv in map)if(!byName.ContainsKey(kv.Key.name))byName.Add(kv.Key.name,kv.Value);
        foreach(var original in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()){
            if(!original.enabled || original.forceRenderingOff || !original.gameObject.activeInHierarchy || !original.sharedMesh)continue;
            var bones=original.bones;bool valid=true,isCharacter=false;
            for(int i=0;i<bones.Length;i++){
                Transform b=bones[i];
                if(!b)continue;
                if(b.name.StartsWith("Character_",StringComparison.Ordinal))isCharacter=true;
                if(map.TryGetValue(b,out bones[i]))continue;
                if(b.name=="Satone leg skin" && b.parent && byName.TryGetValue(b.parent.name,out bones[i])){
                    var proxy=new GameObject("Preview skin").transform;proxy.SetParent(bones[i],false);
                    proxy.localPosition=b.localPosition;proxy.localRotation=b.localRotation;proxy.localScale=b.localScale;
                    bones[i]=proxy;isCharacter=true;continue;
                }
                if(!byName.TryGetValue(b.name,out bones[i])){valid=false;break;}
            }
            if(!valid || !isCharacter)continue;
            Transform target;
            if(!map.TryGetValue(original.transform,out target)){
                target=new GameObject(original.name).transform;target.SetParent(model,false);target.gameObject.layer=30;
                target.localPosition=source.transform.InverseTransformPoint(original.transform.position);
                target.localRotation=Quaternion.Inverse(source.transform.rotation)*original.transform.rotation;
                var own=original.transform.lossyScale;var baseScale=model.lossyScale;
                target.localScale=new Vector3(own.x/baseScale.x,own.y/baseScale.y,own.z/baseScale.z);
            }
            var copy=target.gameObject.AddComponent<SkinnedMeshRenderer>();
            drawings.Add(copy);copy.enabled=false;
            copy.sharedMesh=original.sharedMesh;copy.sharedMaterials=original.sharedMaterials;copy.bones=bones;
            if(original.rootBone && map.ContainsKey(original.rootBone))copy.rootBone=map[original.rootBone];
            copy.localBounds=original.localBounds;copy.updateWhenOffscreen=true;
            for(int i=0;i<copy.sharedMesh.blendShapeCount;i++)copy.SetBlendShapeWeight(i,original.GetBlendShapeWeight(i));
        }
        foreach(var pair in map){
            if(pair.Key.parent && pair.Key.name==pair.Key.parent.name)continue;
            switch(pair.Key.name){case "Character_Head": head=pair.Value;break;case "Character_Hips":hips=pair.Value;break;
                case "Character_LeftFoot":left=pair.Value;break;case "Character_RightFoot":right=pair.Value;break;}
        }
        if(drawings.Count<2){Close();return "角色服装尚未加载完成，请稍后再试。";}
        if(!hips || !head || !left || !right){Close();return "预览骨架未就绪。";}
        rig=model.gameObject.AddComponent<Animator>();rig.avatar=source.avatar;rig.applyRootMotion=false;rig.fireEvents=false;rig.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        graph=PlayableGraph.Create("Bed sample");graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        playback=AnimationClipPlayable.Create(graph,clip);
        var output=AnimationPlayableOutput.Create(graph,"Preview",rig);
        output.SetSourcePlayable(playback);graph.Play();
        camera=new GameObject("Bed preview camera").AddComponent<Camera>();camera.transform.SetParent(stand.transform,false);
        camera.enabled=false;camera.orthographic=true;camera.nearClipPlane=.02f;camera.farClipPlane=8;camera.cullingMask=1<<30;
        camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.36f,.39f,.43f);
        Image=RenderTexture.GetTemporary(448,448,24);camera.targetTexture=Image;
        duration=Mathf.Max(.05f,clip.length);elapsed=0;Render(0);
        return "床上动作独立试播中，点「停止」或切换编号结束。";
    }
    public void Render(float dt){
        if(!Active)return;
        elapsed+=dt;
        playback.SetTime(elapsed%duration);graph.Evaluate(0);
        var box=new Bounds(head.position,Vector3.one*.34f);box.Encapsulate(hips.position);box.Encapsulate(left.position);box.Encapsulate(right.position);
        camera.orthographicSize=Mathf.Max(.66f,box.extents.magnitude*1.15f);
        camera.transform.position=box.center+new Vector3(.9f,.65f,2.5f);camera.transform.LookAt(box.center);
        foreach(var r in drawings)r.enabled=true;
        try{camera.Render();}finally{foreach(var r in drawings)r.enabled=false;}
    }
    // Exercise contact math on sampled game clips without moving the live actor.
    public string ContactCheck(Animator source,string clipName,bool sofa){
        string msg=Start(source,clipName,0);if(!Active)return msg;
        var solve=HarmonyLib.AccessTools.Method(HarmonyLib.AccessTools.TypeByName("LegFit"),"ContactDelta");
        float peak=0,error=0;
        for(int i=1;i<=12;i++){
            playback.SetTime(duration*i/13f);graph.Evaluate(0);
            var lk=left.parent;while(lk && lk.name==left.name)lk=lk.parent;
            var rk=right.parent;while(rk && rk.name==right.name)rk=rk.parent;
            if(!lk || !rk)throw new InvalidOperationException("Missing preview knee");
            var knees=(lk.position+rk.position)*.5f;var l=left.position;var r=right.position;
            var l0=lk.localPosition;var r0=rk.localPosition;var l1=left.localPosition;var r1=right.localPosition;
            lk.localPosition*=.65f;rk.localPosition*=.65f;left.localPosition*=.65f;right.localPosition*=.65f;
            var shortK=(lk.position+rk.position)*.5f;
            var shift=(Vector3)solve.Invoke(null,new object[]{l,r,knees,left.position,right.position,shortK,sofa?0f:1f,sofa?1f:0f});
            peak=Mathf.Max(peak,shift.magnitude);
            var delta=shortK+shift-knees;delta.y=0;
            error=Mathf.Max(error,sofa?delta.magnitude:Mathf.Abs(Mathf.Min(left.position.y,right.position.y)+shift.y-Mathf.Min(l.y,r.y)));
            lk.localPosition=l0;rk.localPosition=r0;left.localPosition=l1;right.localPosition=r1;
        }
        Close();return string.Format("samples=12 correction={0:F4} residual={1:F4}",peak,error);
    }
    public void Close(){
        if(graph.IsValid())graph.Destroy();
        if(camera)camera.targetTexture=null;
        if(Image){RenderTexture.ReleaseTemporary(Image);Image=null;}
        if(stand){stand.SetActive(false);UnityEngine.Object.Destroy(stand);}
        drawings.Clear();stand=null;clip=null;camera=null;head=null;hips=null;left=null;right=null;
    }
}
