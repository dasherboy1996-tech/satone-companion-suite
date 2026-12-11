using System;
using System.Collections.Generic;
using UnityEngine;

// All surfaces are authored in the costume bind space. Each garment ring
// follows the same joints as the character, including the shortened legs.
internal sealed class PenguinSuit {
    readonly List<Vector3> verts=new List<Vector3>();
    readonly List<BoneWeight> skin=new List<BoneWeight>();
    readonly List<int>[] tris=new List<int>[5];
    readonly List<Transform> bones=new List<Transform>();
    readonly List<Matrix4x4> poses=new List<Matrix4x4>();
    readonly Dictionary<string,int> slots=new Dictionary<string,int>();
    readonly Dictionary<Renderer,bool> masks=new Dictionary<Renderer,bool>();
    readonly Dictionary<Renderer,UnityEngine.Rendering.ShadowCastingMode> shadows=new Dictionary<Renderer,UnityEngine.Rendering.ShadowCastingMode>();
    Material[] mats; Mesh suit,hands,topMesh;
    SkinnedMeshRenderer body,top,basePants,baseSkin;
    Transform host;
    float nextMask;
    const int Navy=0,Cream=1,Gold=2,Ink=3,Rib=4;
    int Slot(string key){return slots["Character_"+key];}
    Vector3 Joint(string key){return poses[Slot(key)].inverse.MultiplyPoint3x4(Vector3.zero);}
    BoneWeight Blend(string a,string b,float t){
        return new BoneWeight{boneIndex0=Slot(a),boneIndex1=Slot(b),weight0=1-t,weight1=t};
    }
    void Rings(int rows,int cols,Func<int,float,Vector3> point,Func<int,float,BoneWeight> weight,Func<int,float,int> color,bool flip){
        int start=verts.Count;
        for(int r=0;r<rows;r++)for(int j=0;j<cols;j++){
            float a=2*Mathf.PI*j/cols;
            verts.Add(point(r,a)); skin.Add(weight(r,a));
            if(r==0)continue;
            int i=start+(r-1)*cols+j,k=start+(r-1)*cols+(j+1)%cols;
            var f=tris[color(r,a)];
            if(flip)f.AddRange(new[]{i,k+cols,k,i,i+cols,k+cols});
            else f.AddRange(new[]{i,k,k+cols,i,k+cols,i+cols});
        }
    }
    void Blob(Vector3 c,Vector3 radius,string bone,int color,float tilt){
        Rings(15,32,delegate(int r,float a){
            float lat=Mathf.Lerp(-1.569f,1.569f,r/14f),h=Mathf.Cos(lat);
            var p=new Vector3(radius.x*h*Mathf.Sin(a),radius.y*Mathf.Sin(lat),radius.z*h*Mathf.Cos(a));
            return c+Quaternion.AngleAxis(tilt,Vector3.forward)*p;
        },(r,a)=>Blend(bone,bone,0),(r,a)=>color,false);
    }
    void AddSkeleton(SkinnedMeshRenderer r){
        var bs=r.bones;var bp=r.sharedMesh.bindposes;
        for(int i=0;i<Math.Min(bs.Length,bp.Length);i++){
            var b=bs[i]; if(!b)continue;
            string name=b.name=="Satone leg skin" && b.parent?b.parent.name:b.name;
            if(slots.ContainsKey(name))continue;
            slots[name]=bones.Count;bones.Add(b);poses.Add(bp[i]);
        }
    }
    static Color[] Palette(){return new[]{new Color(.205f,.232f,.28f),new Color(.97f,.953f,.87f),new Color(.99f,.71f,.25f),new Color(.093f,.10f,.13f),new Color(.158f,.181f,.221f)};}
    void Make(){
        for(int i=0;i<tris.Length;i++)tris[i]=new List<int>();
        var hip=Joint("Hips");var neck=Joint("Neck");var head=Joint("Head");
        float low=Joint("LeftUpLeg").y-.086f, high=neck.y+.008f;
        Func<float,float,Vector3> trunk=(t,a)=>{
            float rx=Mathf.Lerp(.155f,.097f,t)+.038f*Mathf.Sin(Mathf.PI*t)+.044f*Mathf.Exp(-Mathf.Pow((t-.83f)/.13f,2));
            float rz=.094f+.035f*Mathf.Sin(Mathf.PI*t)-.026f*t;
            return new Vector3(rx*Mathf.Sin(a),Mathf.Lerp(low,high,t),hip.z+rz*Mathf.Cos(a));
        };
        Func<float,BoneWeight> tw=t=>t<.48f?Blend("Hips","Spine1",Mathf.InverseLerp(.28f,.48f,t)):Blend("Spine1","Neck",Mathf.InverseLerp(.78f,1,t)*.42f);
        Rings(33,64,(r,a)=>trunk(r/32f,a),(r,a)=>tw(r/32f),(r,a)=>Navy,false);
        // Appliqué conforms to the fleece instead of projecting through it at the edges.
        Rings(18,60,(r,a)=>{
            float rad=(r+.01f)/17.01f,t=.47f+.305f*rad*Mathf.Cos(a);
            Vector3 q=trunk(t,.69f*rad*Mathf.Sin(a));q.z+=.009f;return q;
        },(r,a)=>tw(.47f+.305f*(r+.01f)/17.01f*Mathf.Cos(a)),(r,a)=>Cream,false);
        for(int side=-1;side<=1;side+=2){
            string s=side<0?"Left":"Right";
            string arm=s+"Arm",fore=s+"ForeArm",hand=s+"Hand";
            Vector3 sh=Joint(arm),el=Joint(fore),wr=Joint(hand);
            Rings(25,32,(r,a)=>{
                float t=r/24f;Vector3 axis=t<.5f?el-sh:wr-el;
                Vector3 c=t<.5f?Vector3.Lerp(sh,el,t*2):Vector3.Lerp(el,wr,2*t-1);
                Vector3 up=Vector3.Cross(Vector3.forward,axis.normalized).normalized*side;
                float rad=.058f+.013f*Mathf.Sin(Mathf.PI*t)-.019f*t;
                // Ease the sleeve root inside the shoulder slope before expanding to sleeve width.
                float join=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.23f,t));
                c+=new Vector3(-side*.045f,.008f,0)*(1-join);
                rad*=Mathf.Lerp(.64f,1f,join);
                if(r>=21)rad=.035f+.0015f*Mathf.Cos(16*a);
                return c+rad*(up*Mathf.Sin(a)+Vector3.forward*Mathf.Cos(a));
            },(r,a)=>Blend(arm,fore,Mathf.InverseLerp(9,15,r)),(r,a)=>r>=22?Rib:Navy,side>0);
            string thigh=s+"UpLeg",shin=s+"Leg",foot=s+"Foot";
            var hi=Joint(thigh);var kn=Joint(shin);var an=Joint(foot);
            Rings(32,40,(r,a)=>{
                float t=r/31f;var c=t<.52f?Vector3.Lerp(an,kn,t/.52f):Vector3.Lerp(kn,hi,(t-.52f)/.48f);
                float rad=r<4?.044f:.054f+.031f*t+.005f*Mathf.Sin(t*3.14f);
                return c+new Vector3(rad*Mathf.Sin(a),0,rad*.96f*Mathf.Cos(a));
            },(r,a)=>Blend(shin,thigh,Mathf.InverseLerp(13,19,r)),(r,a)=>r<=4?Rib:Navy,false);
            var slipper=an+new Vector3(0,-.031f,.038f);
            Blob(slipper+Vector3.forward*.006f,new Vector3(.063f,.048f,.117f),foot,Gold,0);
        }
        var hc=head+new Vector3(0,.095f,-.005f);
        Rings(31,64,(r,a)=>{
            float t=r/30f,phi=Mathf.Lerp(-1.565f,.76f,t),h=Mathf.Cos(phi);
            return hc+new Vector3(.174f*h*Mathf.Sin(a),.198f*h*Mathf.Cos(a)-.014f*t,.151f*Mathf.Sin(phi));
        },(r,a)=>Blend("Head","Head",0),(r,a)=>r>=25?Cream:Navy,true);
        for(int side=-1;side<=1;side+=2){
            Blob(hc+new Vector3(side*.160f,.019f,-.012f),new Vector3(.074f,.026f,.046f),"Head",Navy,-side*29);
            Blob(hc+new Vector3(side*.064f,.128f,.092f),new Vector3(.038f,.037f,.012f),"Head",Cream,0);
            Blob(hc+new Vector3(side*.062f,.134f,.104f),new Vector3(.013f,.016f,.008f),"Head",Ink,0);
            Blob(hc+new Vector3(side*.062f-.003f,.139f,.110f),Vector3.one*.004f,"Head",Cream,0);
        }
        Blob(hc+new Vector3(0,.108f,.122f),new Vector3(.042f,.021f,.038f),"Head",Gold,0);
        Blob(hip+new Vector3(0,-.025f,-.113f),new Vector3(.050f,.072f,.048f),"Hips",Navy,0);
        Vector3 badge=trunk(.76f,.55f);
        Blob(badge,new Vector3(.023f,.022f,.009f),"Spine1",Ink,0);
        Blob(badge+Vector3.forward*.008f,new Vector3(.018f,.015f,.004f),"Spine1",Cream,0);
        for(int i=-1;i<=1;i+=2)Blob(badge+new Vector3(i*.008f,.004f,.012f),Vector3.one*.003f,"Spine1",Ink,0);
        Blob(badge+new Vector3(0,-.001f,.014f),new Vector3(.005f,.003f,.003f),"Spine1",Gold,0);
    }
    public void Attach(SkinnedMeshRenderer pants){
        basePants=pants;host=pants.transform.parent;
        foreach(var r in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(r.sharedMesh && (r.sharedMesh.name=="Top2"||r.sharedMesh.name=="Top3")){top=r;break;}
        if(!top)throw new InvalidOperationException("No Tee/Polo top mesh");
        AddSkeleton(pants);AddSkeleton(top);
        if(!slots.ContainsKey("Character_Head")){
            foreach(var r in pants.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(r.sharedMesh && Array.IndexOf(r.bones,bones[Slot("Hips")])>=0)AddSkeleton(r);
        }
        Make();
        var palette=Palette(); mats=new Material[5];
        var shader=Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard");
        for(int i=0;i<5;i++){
            mats[i]=new Material(shader);mats[i].color=palette[i];
            if(mats[i].HasProperty("_BaseColor"))mats[i].SetColor("_BaseColor",palette[i]);
            if(mats[i].HasProperty("_Smoothness"))mats[i].SetFloat("_Smoothness",.13f);
            if(mats[i].HasProperty("_Cull"))mats[i].SetFloat("_Cull",0);
        }
        suit=new Mesh{name="Penguin fleece onesie"};suit.SetVertices(verts);suit.boneWeights=skin.ToArray();
        suit.bindposes=poses.ToArray();suit.subMeshCount=5;
        for(int i=0;i<5;i++)suit.SetTriangles(tris[i],i);
        suit.RecalculateNormals();suit.RecalculateBounds();
        var holder=new GameObject("企鹅连体睡衣");holder.layer=pants.gameObject.layer;holder.transform.SetParent(pants.transform,false);
        body=holder.AddComponent<SkinnedMeshRenderer>();body.sharedMesh=suit;body.sharedMaterials=mats;
        body.bones=bones.ToArray();body.rootBone=pants.rootBone;body.localBounds=suit.bounds;body.updateWhenOffscreen=true;
        // The base body contains both the hands and covered torso polygons.
        // Preserve exposed extremities while keeping the original asset for restoration.
        Mask(top);
        foreach(var candidate in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(candidate.sharedMesh && candidate.sharedMesh.name=="Body1"){baseSkin=candidate;break;}
        if(baseSkin){
            topMesh=baseSkin.sharedMesh;hands=UnityEngine.Object.Instantiate(topMesh);
            var weights=hands.boneWeights;var joints=baseSkin.bones;
            var keep=new bool[weights.Length];
            for(int i=0;i<keep.Length;i++){
                var b=joints[weights[i].boneIndex0];
                keep[i]=b && (b.name.Contains("Hand") || b.name.Contains("Neck") || b.name.Contains("Head"));
            }
            for(int s=0;s<hands.subMeshCount;s++){
                var src=hands.GetTriangles(s);var dst=new List<int>();
                for(int j=0;j<src.Length;j+=3)if(keep[src[j]]||keep[src[j+1]]||keep[src[j+2]])dst.AddRange(new[]{src[j],src[j+1],src[j+2]});
                hands.SetTriangles(dst,s);
            }
            baseSkin.sharedMesh=hands;
        }
        Mask(pants);Tick();
    }
    void Mask(Renderer r){if(!masks.ContainsKey(r))masks.Add(r,r.forceRenderingOff);if(!shadows.ContainsKey(r))shadows.Add(r,r.shadowCastingMode);r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;r.forceRenderingOff=true;}
    public void Tick(){
        if(!host || Time.unscaledTime<nextMask)return;
        nextMask=Time.unscaledTime+.25f;
        foreach(var r in basePants.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            if(r.sharedMesh && (r.sharedMesh.name=="Socks"||r.name.StartsWith("Fitting ")))Mask(r);
        }
    }
    public void Clear(){
        foreach(var e in shadows)if(e.Key)e.Key.shadowCastingMode=e.Value;
        foreach(var e in masks)if(e.Key)e.Key.forceRenderingOff=e.Value;
        if(baseSkin && hands && baseSkin.sharedMesh==hands)baseSkin.sharedMesh=topMesh;
        if(body){body.enabled=false;UnityEngine.Object.Destroy(body.gameObject);}
        if(hands)UnityEngine.Object.Destroy(hands);if(suit)UnityEngine.Object.Destroy(suit);
        if(mats!=null)foreach(var m in mats)if(m)UnityEngine.Object.Destroy(m);
    }
}
