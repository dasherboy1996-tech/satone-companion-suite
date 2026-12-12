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
    bool hoodie;
    Texture2D print;
    int chestCount;
    float chestCenter;
    Texture2D SaturnPrint(){
        const int size=384;
        var texture=new Texture2D(size,size,TextureFormat.RGBA32,true);
        texture.wrapMode=TextureWrapMode.Clamp;
        var pixels=new Color32[size*size];
        var ink=new Color(.21f,.24f,.36f);
        var cloth=new Color(.82f,.83f,.85f);
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            float u=(x+.5f)/size*2-1,v=(y+.5f)/size*2-1;
            float a=.94f*u+.342f*v,b=.94f*v-.342f*u;
            float radius=Mathf.Sqrt(a*a+b*b);
            float orbit=Mathf.Sqrt(a*a+b*b*14);
            Color c=cloth;
            if(radius<.48f){
                c=b<-.21f?new Color(.55f,.51f,.60f):b<-.08f?new Color(.84f,.58f,.39f):
                    b<.025f?new Color(.99f,.81f,.55f):b<.19f?new Color(.88f,.65f,.43f):new Color(1,.85f,.61f);
                if(radius>.447f)c=ink;
            }
            if((b<0 || radius>.48f) && orbit>.61f && orbit<.94f){
                c=orbit<.69f || orbit>.88f || Mathf.Abs(orbit-.80f)<.019f?ink:new Color(.98f,.93f,.8f);
            }
            if(Mathf.Abs(u+.58f)+Mathf.Abs(v-.43f)*.6f<.055f ||
               Mathf.Abs(u-.58f)+Mathf.Abs(v+.4f)*.6f<.045f)c=ink;
            pixels[y*size+x]=c;
        }
        texture.SetPixels32(pixels);texture.Apply(true,true);
        return texture;
    }
    // Sample the player's skinned garment on a temporary rig, never moving the live character.
    Mesh BindTop(SkinnedMeshRenderer source,out BoneWeight[] result){
        var root=new GameObject("Hoodie fit");
        var m=new Mesh();
        try{
            var copy=root.AddComponent<SkinnedMeshRenderer>();
            copy.enabled=false;
            copy.sharedMesh=source.sharedMesh;
            copy.quality=SkinQuality.Bone4;
            var bp=copy.sharedMesh.bindposes;
            var rig=new Transform[bp.Length];
            for(int j=0;j<bp.Length;j++){
                var tr=new GameObject("Fit").transform;
                tr.SetParent(root.transform,false);
                Matrix4x4 mat=bp[j].inverse;
                tr.localPosition=mat.MultiplyPoint3x4(Vector3.zero);
                tr.localRotation=mat.rotation;
                tr.localScale=mat.lossyScale;
                rig[j]=tr;
            }
            copy.bones=rig;
            copy.rootBone=root.transform;
            copy.BakeMesh(m);
            var v=m.vertices;
            if(v.Length<100 || m.triangles.Length==0 || m.normals.Length!=v.Length)
                throw new InvalidOperationException("Empty shirt sample");
            result=new BoneWeight[v.Length];
            // Linear skinning exposes three bone influences per XYZ translation sample.
            Vector3[] axes={Vector3.right,Vector3.up,Vector3.forward};
            for(int k=0;k<rig.Length;k+=3){
                for(int j=0;j<3 && k+j<rig.Length;j++)rig[k+j].localPosition+=axes[j];
                copy.BakeMesh(m);
                var shifted=m.vertices;
                for(int i=0;i<v.Length;i++){
                    var d=shifted[i]-v[i];
                    for(int j=0;j<3 && k+j<rig.Length;j++){
                        float a=d[j];if(a<.00005f)continue;
                        var b=result[i];
                        if(b.weight0==0){b.boneIndex0=k+j;b.weight0=a;}
                        else if(b.weight1==0){b.boneIndex1=k+j;b.weight1=a;}
                        else if(b.weight2==0){b.boneIndex2=k+j;b.weight2=a;}
                        else{b.boneIndex3=k+j;b.weight3=a;}
                        result[i]=b;
                    }
                }
                for(int j=0;j<3 && k+j<rig.Length;j++)rig[k+j].localPosition-=axes[j];
            }
            for(int i=0;i<v.Length;i++){
                var b=result[i];
                float sum=b.weight0+b.weight1+b.weight2+b.weight3;
                if(!(sum>.98f && sum<1.02f))throw new InvalidOperationException("Bad sleeve weights "+sum);
                b.weight0/=sum;b.weight1/=sum;b.weight2/=sum;b.weight3/=sum;
                result[i]=b;
            }
            copy.BakeMesh(m);
            return m;
        }catch{UnityEngine.Object.Destroy(m);throw;}
        finally{UnityEngine.Object.Destroy(root);}
    }
    Vector3[] nativeNormals;
    void MakeHoodie(){
        for(int i=0;i<tris.Length;i++)tris[i]=new List<int>();
        BoneWeight[] w;var mesh=BindTop(top,out w);
        try{
        var joints=top.bones;
        int[] remap=new int[joints.Length];
        for(int i=0;i<joints.Length;i++)if(joints[i])remap[i]=Mathf.Max(0,bones.IndexOf(joints[i]));
        var v=mesh.vertices;

        nativeNormals=mesh.normals;
        bool tucked=!Array.Exists(v,p=>p.y<.92f);
        for(int i=0;i<v.Length;i++){
            var p=v[i];var b=w[i];
            b.boneIndex0=remap[b.boneIndex0];b.boneIndex1=remap[b.boneIndex1];
            b.boneIndex2=remap[b.boneIndex2];b.boneIndex3=remap[b.boneIndex3];
            string arm=p.x<0?"Left":"Right";
            int upper=Slot(arm+"Arm"),lower=Slot(arm+"ForeArm");
            bool sleeve=b.boneIndex0==upper || b.boneIndex0==lower ||
                (b.weight1>.18f && (b.boneIndex1==upper || b.boneIndex1==lower));
            // The original loose sleeve rim also uses secondary cloth joints.
            sleeve |= (Mathf.Abs(p.x)>.195f && p.y>1.045f) || (Mathf.Abs(p.x)>.165f && p.y>1.112f);
            if(sleeve){
                Vector3 a=Joint(arm+"Arm"),e=Joint(arm+"ForeArm");
                Vector3 dir=(e-a).normalized;
                float along=Vector3.Dot(p-a,dir);
                float amt=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.058f,.186f,along));
                Vector3 line=a+dir*along;
                Vector3 off=(p-line).normalized;
                float elbow=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.17f,.255f,along));
                float radius=Mathf.Lerp(.047f,.034f,elbow);
                float beyond=Mathf.Max(0,along-(e-a).magnitude);
                p=Vector3.Lerp(p,line+off*radius-dir*beyond*.30f,amt);
                nativeNormals[i]=Vector3.Lerp(nativeNormals[i],off,amt).normalized;
                if(along>.15f)b=Blend(arm+"Arm",arm+"ForeArm",elbow);
            }
            if(!sleeve && !tucked && p.y<1.14f && Mathf.Abs(p.x)<.235f){
                float k=Mathf.Clamp01((1.14f-p.y)/.353f);
                p.y+=.155f*k;
                p.x*=1-.087f*k;
                if(k>.47f)b=Blend("Hips","Spine1",.12f*(1-k));
                Vector3 normal=nativeNormals[i];normal.y*=1.78f;nativeNormals[i]=normal.normalized;
            }
            verts.Add(p);skin.Add(b);
        }
        tris[Navy].AddRange(mesh.triangles);
        chestCount=v.Length;chestCenter=1.24f;
        }finally{UnityEngine.Object.Destroy(mesh);}
        // Double back from the folded outer shell into the shadowed hood opening.
        string chest=slots.ContainsKey("Character_Spine2")?"Spine2":"Spine1";
        Func<float,BoneWeight> weight=y=>Blend("Spine1",chest,Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.16f,1.36f,y)));
        float neck=Joint("Neck").y;
        for(int side=-1;side<=1;side+=2){
            string s=side<0?"Left":"Right";
            string fore=s+"ForeArm",hand=s+"Hand";
            var el=Joint(fore);var wr=Joint(hand);
            var axis=(wr-el).normalized;
            var up=Vector3.Cross(Vector3.forward,axis).normalized*side;
            var fwd=Vector3.Cross(axis,up).normalized*side;
            Rings(32,36,(r,a)=>{
                float t=r/31f;
                float rad=Mathf.Lerp(.036f,.024f,t)+.002f*Mathf.Sin(t*Mathf.PI);
                rad=Mathf.Lerp(rad,.024f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.77f,.85f,t)));
                return Vector3.LerpUnclamped(el,wr,t-.02f*(1-t))+rad*(up*Mathf.Sin(a)+fwd*Mathf.Cos(a));
            },(r,a)=>Blend(fore,hand,.24f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(27,31,r))),(r,a)=>r>=26?Rib:Gold,side>0);
        }

        for(int side=-1;side<=1;side+=2){
            var cords=new Vector3[24];
            for(int r=0;r<24;r++){
                float t=r/23f;
                float y=Mathf.Lerp(side<0?1.246f:1.261f,1.373f,t);
                float x=side*(.036f-.015f*t+.003f*Mathf.Sin(6*t));
                float z=0,total=0;
                for(int i=0;i<chestCount;i++){
                    Vector3 q=verts[i];
                    if(q.z<.022f)continue;
                    float dist=(q.y-y)*(q.y-y)+(q.x-x)*(q.x-x);
                    float wgt=Mathf.Exp(-dist/.00030f);
                    z+=q.z*wgt;total+=wgt;
                }
                cords[r]=new Vector3(x,y,z/Mathf.Max(.00001f,total)+.007f);
            }
            Rings(24,12,(r,a)=>cords[r]+(r<3?.0034f:.0027f)*new Vector3(Mathf.Sin(a),0,Mathf.Cos(a)),(r,a)=>weight(cords[r].y),(r,a)=>r<3?Ink:Cream,false);
        }
        int hoodStart=verts.Count;
        Rings(35,64,(r,a)=>{
            float t=Mathf.Min(1,r/24f),inside=Mathf.Max(0,(r-24)/10f);
            float x=Mathf.Sin(a),z=Mathf.Cos(a);
            float width=.101f*Mathf.Sqrt(t)*(1.38f-.38f*t)+.012f*Mathf.Sin(t*Mathf.PI);
            float lip=.007f*Mathf.Exp(-Mathf.Pow((r-24)/1.6f,2));
            float depth=.042f*Mathf.Sqrt(t);
            float y=neck-.204f+.197f*t+.024f*x*x*t+.056f*z*t-.096f*inside;
            // Lower the neck-facing lip and lining together, keeping the hanging tip fixed.
            float drop=.054f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.85f,.52f,z));
            y-=drop*t*t*(1-inside);
            float center=-.049f-.008f*t*t;
            return new Vector3(x*(width+lip)*(1-inside),y,center+z*(depth+lip)*(1-inside)-.008f*Mathf.Sin(t*Mathf.PI));
        },(r,a)=>weight(neck-.204f+.197f*Mathf.Min(1,r/24f)),(r,a)=>r>25?Rib:r>=23?Cream:Gold,false);
        // Continue the rim into a curved, piped yoke that tucks into both shoulders.
        for(int j=0;j<=32;j++){
            int idx=hoodStart+24*64+(j+48)%64;
            var edge=verts[idx];
            float lateral=Mathf.Abs(edge.x)/.108f;
            for(int k=0;k<=8;k++){
                float u=k/8f;
                Vector3 q=edge+new Vector3(-edge.x*.15f*u,-(.027f+.008f*lateral)*u,
                    (.008f+.032f*lateral)*u);
                float bead=.003f*Mathf.Sin(u*Mathf.PI)+((k==3||k==4)?.0015f:0);
                q+=new Vector3(Mathf.Sign(edge.x)*lateral,.65f,-.45f)*bead;
                verts.Add(q);skin.Add(skin[idx]);
                if(k==0||j==0)continue;
                int h=verts.Count-1;
                tris[k==4?Rib:k==5?Cream:Gold].AddRange(new[]{h-10,h,h-1,h-10,h-9,h});
            }
        }
    }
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
    bool summer;
    Vector2 skinUV;
    int chestStart;
    readonly int[] armStart=new int[2],bandStart=new int[2];
    readonly Vector3[] anchors=new Vector3[4],curve=new Vector3[45];
    readonly float[] contact=new float[45];
    readonly Matrix4x4[] motion=new Matrix4x4[5];
    readonly Matrix4x4[] prior=new Matrix4x4[5];
    int[] contactBones;
    public void FitStraps(){
        if(!summer || !suit || !body || !body.enabled)return;
        int chest=Slot("Spine2");
        if(contactBones==null)contactBones=new[]{Slot("Neck"),Slot("LeftArm"),Slot("RightArm"),Slot("LeftShoulder"),Slot("RightShoulder")};
        var inv=(bones[chest].localToWorldMatrix*poses[chest]).inverse;
        bool dirty=false;
        for(int i=0;i<5;i++){
            int j=contactBones[i];
            if(!bones[j])return;
            motion[i]=inv*bones[j].localToWorldMatrix*poses[j];
            for(int k=0;k<12;k++)if(Mathf.Abs(prior[i][k]-motion[i][k])>.00025f)dirty=true;
        }
        if(!dirty)return;
        for(int i=0;i<5;i++)prior[i]=motion[i];
        for(int m=0;m<2;m++){
            int sign=m*2-1;
            Vector3 f=anchors[m*2],b=anchors[m*2+1];
            Vector3 origin=new Vector3(.081f*sign,1.312f,.01f);
            float first=Mathf.Atan2(f.y-origin.y,f.z-origin.z);
            float last=Mathf.PI+Mathf.Atan2(origin.y-b.y,origin.z-b.z);
            Array.Clear(contact,0,45);
            // Sample the deformed collar and deltoid in the spine's local frame.
            for(int part=0;part<2;part++){
                int start=part==0?chestStart:armStart[m],count=part==0?65*96:31*48;
                var mat=motion[part==0?0:m+1];
                for(int j=start;j<start+count;j++){
                    var p=verts[j];
                    if(part==0 && Mathf.Abs(p.x-origin.x)>.016f)continue;
                    var w=skin[j];
                    Vector3 pa=part==1 && w.boneIndex0==contactBones[m+3]?motion[m+3].MultiplyPoint3x4(p):p;
                    var mb=part==1 && w.boneIndex1==contactBones[m+3]?motion[m+3]:mat;
                    p=Vector3.LerpUnclamped(pa,mb.MultiplyPoint3x4(p),w.weight1)-origin;
                    float dx=Mathf.Abs(p.x);
                    if(dx>.012f)continue;
                    float u=(Mathf.Atan2(p.y,p.z)-first)*44/(last-first);
                    if(u< -8)u+=Mathf.PI*88/(last-first);
                    int r=Mathf.RoundToInt(u);
                    if(r<0 || r>44)continue;
                    float dist=Mathf.Sqrt(p.y*p.y+p.z*p.z)-dx*.77f;
                    for(int l=Mathf.Max(0,r-2);l<=Mathf.Min(44,r+2);l++)
                        contact[l]=Mathf.Max(contact[l],dist-.0013f*(l-u)*(l-u));
                }
            }
            contact[0]=(f-origin).magnitude;contact[44]=(b-origin).magnitude;
            for(int r=1;r<44;r++)if(contact[r]<.02f){
                int k=r+1;while(k<44 && contact[k]<.02f)k++;
                contact[r]=Mathf.Lerp(contact[r-1],contact[k],1f/(k-r+1));
            }
            for(int r=0;r<45;r++){
                float t=r/44f,a=Mathf.Lerp(first,last,t);
                var p=origin+new Vector3(0,Mathf.Sin(a),Mathf.Cos(a))*(contact[r]+.0038f);
                curve[r]=Vector3.Lerp(r<22?f:b,p,Mathf.Clamp01(Mathf.Min(r,44-r)/3f));
            }
            for(int n=0;n<4;n++)for(int r=1;r<44;r++)
                curve[r]=.5f*curve[r]+.25f*(curve[r-1]+curve[r+1]);
            for(int r=0;r<45;r++){
                var tangent=(curve[Mathf.Min(44,r+1)]-curve[Mathf.Max(0,r-1)]).normalized;
                var normal=Vector3.Cross(Vector3.right,tangent);
                for(int j=0;j<12;j++){
                    float a=j*Mathf.PI/6;
                    verts[bandStart[m]+12*r+j]=curve[r]+Vector3.right*(.0044f*Mathf.Sin(a))+normal*(.0021f*Mathf.Cos(a));
                }
            }
        }
        suit.SetVertices(verts);
    }
    void MakeSummer(){
        for(int i=0;i<tris.Length;i++)tris[i]=new List<int>();
        foreach(var r in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(r.sharedMesh && r.sharedMesh.name=="Body1"){baseSkin=r;break;}
        if(!baseSkin)throw new InvalidOperationException("Summer suit requires Body1");
        BoneWeight[] ignored;
        var sample=BindTop(baseSkin,out ignored);
        var uv=sample.uv;var points=sample.vertices;
        float nearest=100f;
        for(int i=0;i<uv.Length;i++){
            float dist=(points[i]-new Vector3(.342f,1.145f,.031f)).sqrMagnitude;
            if(dist<nearest){nearest=dist;skinUV=uv[i];}
        }
        topMesh=baseSkin.sharedMesh;
        hands=sample;hands.bindposes=topMesh.bindposes;hands.boneWeights=ignored;
        int spineIndex=Array.IndexOf(baseSkin.bones,bones[Slot("Spine2")]);
        for(int i=0;i<points.Length;i++){
            var p=points[i];
            // Roll only the hidden cut margins inwards. Preserve the native neck and clavicles.
            if(Mathf.Abs(p.x)<.12f && p.y>1.30f && p.y<1.413f){
                float margin=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.053f,.087f,Mathf.Abs(p.x)));
                // Keep the buried outer edge aligned with the shared shoulder base when the head tilts.

                if(spineIndex>=0 && Mathf.Abs(p.x)>.055f){
                    var w=ignored[i];
                    float k=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.055f,.071f,Mathf.Abs(p.x)));
                    w.weight0*=1-k;w.weight1*=1-k;w.weight2*=1-k;
                    w.boneIndex3=spineIndex;w.weight3=1-w.weight0-w.weight1-w.weight2;
                    ignored[i]=w;
                }
                float lower=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.354f,1.338f,p.y));
                p.x*=1-.13f*margin;
                p.y-=.015f*margin;
                p.z=Mathf.Lerp(p.z,.012f,Mathf.Max(.56f*margin,.19f*lower));
                // Trim the back-facing T-shirt allowance inside the shoulder blade surface.
                float backLimit=-.021f-.009f*Mathf.Clamp01((1.402f-p.y)/.034f);
                p.z=Mathf.Max(p.z,backLimit);
                points[i]=p;
            }
            // Tuck the cut edge of the stock forearm inside the continuous arm.
            if(Mathf.Abs(p.x)>.20f && p.y>.96f){
                string side=p.x<0?"Left":"Right";
                var e=Joint(side+"ForeArm");var d=Joint(side+"Hand")-e;
                float t=Vector3.Dot(p-e,d)/d.sqrMagnitude;
                if(t<.97f && t>-.33f){
                    float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.97f,.76f,t));
                    Vector3 line=e+d*Mathf.Max(t,.19f);
                    float join=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.52f,.705f,t));
                    float radius=Mathf.Lerp(.0295f,.0165f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.23f,.94f,t)));
                    points[i]=Vector3.Lerp(p,line+(p-e-d*t).normalized*radius*(.36f+.64f*join),fade);
                }
                continue;
            }
        }
        hands.boneWeights=ignored;
        var norm=hands.normals;
        hands.vertices=points;hands.RecalculateNormals();
        var nrm=hands.normals;
        for(int i=0;i<points.Length;i++)if(Mathf.Abs(points[i].x)<.20f)nrm[i]=norm[i];
        hands.normals=nrm;
        baseSkin.sharedMesh=hands;
        Func<float,float,float,float> ease=(v,a,b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,v));
        Func<float,BoneWeight> spine=y=>y<1.11f?Blend("Hips","Spine1",ease(y,.978f,1.11f)):
            Blend("Spine1","Spine2",ease(y,1.11f,1.268f));
        Func<float,float> edge=a=>1.298f+.032f*Mathf.Cos(a)+.009f*Mathf.Sin(a)*Mathf.Sin(a);
        Func<float,float,Vector3> cloth=(t,a)=>{
            float x=Mathf.Sin(a),z=Mathf.Cos(a);
            float y=Mathf.Lerp(.952f+.012f*x*x,edge(a),t);
            float waist=ease(y,.954f,1.132f);
            float upper=ease(y,1.128f,1.29f);
            float wave=.0023f*Mathf.Sin(10*a+2*t)*Mathf.Pow(1-t,2)+.0017f*Mathf.Cos(30*a)*ease(t,.86f,1f);
            float rx=.144f-.042f*waist+.017f*upper;
            float rz=.101f-.034f*waist+.012f*upper+.023f*Mathf.Max(z,0)*Mathf.Exp(-Mathf.Pow((y-1.282f)/.076f,2));
            return new Vector3(x*(rx+wave),y,.008f+z*(rz+wave));
        };
        Rings(39,96,(r,a)=>cloth(r/38f,a),(r,a)=>spine(cloth(r/38f,a).y),(r,a)=>r==1?Rib:Navy,false);
        Rings(6,128,(r,a)=>{
            var q=cloth(1,a);float t=r/5f;
            q.y+=t*(.009f+.0024f*Mathf.Sin(32*a))-.003f;
            return q+new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*(.002f+.002f*t);
        },(r,a)=>spine(edge(a)),(r,a)=>r==1?Rib:Cream,false);
        // Neck and shoulder transition underneath the binding.
        Func<float,float,Vector3> shoulder=(t,a)=>{
            float x=Mathf.Sin(a),z=Mathf.Cos(a);
            float y=Mathf.Lerp(edge(a)-.035f,1.370f-.006f*z+.042f*Mathf.Max(-z,0),t);
            float rx=.111f-.049f*ease(t,.51f,1)-.039f*ease(t,.65f,1)*Mathf.Max(-z,0);
            float rz=.073f-.031f*ease(t,.35f,1)+.001f*Mathf.Max(z,0)*Mathf.Sin(t*Mathf.PI)-.021f*Mathf.Max(-z,0)*ease(t,.83f,1);
            return new Vector3(rx*x,y,.011f+rz*z+.014f*Mathf.Max(z,0)*(1-t));
        };
        chestStart=verts.Count;
        Rings(65,96,(r,a)=>shoulder(r/64f,a),(r,a)=>Blend("Spine2","Neck",.58f*ease(r,49,64)*Mathf.Max(-Mathf.Cos(a),0)),(r,a)=>Ink,false);
        for(int side=-1;side<=1;side+=2){
            int sign=side;
            string arm=(side<0?"Left":"Right")+"Arm",fore=(side<0?"Left":"Right")+"ForeArm";
            var sh=Joint(arm);var el=Joint(fore);
            Vector3 wrist=Joint((side<0?"Left":"Right")+"Hand");
            // A single strip from clavicle to distal forearm, with a rounded deltoid.
            Vector3 start=new Vector3(sign*.039f,1.363f,.010f);
            Vector3 end=Vector3.Lerp(sh,el,.31f)-new Vector3(sign*.008f,-.003f,.003f);
            Vector3 handleA=start+new Vector3(sign*.057f,-.008f,.005f);
            Vector3 handleB=end-(el-sh)*.18f;
            Func<float,Vector3> path=u=>{
                if(u<.31f){
                    float t=(u+.24f)/.55f,v=1-t;
                    return start*(v*v*v)+handleA*(3*v*v*t)+handleB*(3*v*t*t)+end*(t*t*t);
                }
                return el+Vector3.Lerp((el-end)/.69f,wrist-el,ease(u,.85f,1.15f))*(u-1);
            };
            int index=(side+1)/2;armStart[index]=verts.Count;
            Rings(116,48,(r,a)=>{
                float u=r*.018f-.24f;
                Vector3 axis=(path(u+.002f)-path(u-.002f)).normalized;
                Vector3 up=Vector3.Cross(Vector3.forward,axis).normalized*sign;
                Vector3 forward=Vector3.Cross(axis,up)*sign;
                float rad=.0345f-.0035f*ease(u,-.10f,.33f)-.0033f*ease(u,.38f,.99f)
                    +.0018f*ease(u,1,1.23f)-.013f*ease(u,1.23f,1.94f);
                rad*=1-.55f*ease(u,1.681f,1.83f);
                return path(u)+rad*(up*Mathf.Sin(a)+forward*Mathf.Cos(a));
            },(r,a)=>{
                float u=r*.018f-.24f;
                return u<.5f?Blend("Spine2",arm,ease(u,-.16f,.30f)):Blend(arm,fore,ease(u,.82f,1.18f));
            },(r,a)=>Ink,sign>0);
            Func<float,Vector3> strap=t=>{
                var f=cloth(1,sign*.72f);var b=cloth(1,sign*(Mathf.PI-.77f));
                float a=t*Mathf.PI;
                float c=Mathf.Cos(a),s=Mathf.Sin(a);
                var q=Vector3.Lerp(f,b,(1-c)*.5f);
                q.y+=s*(.089f-.018f*c);
                q.x-=sign*.003f*s;
                q.z+=.007f*s+.007f*Mathf.Sin(2*a);
                return q;
            };
            bandStart[index]=verts.Count;anchors[index*2]=strap(0);anchors[index*2+1]=strap(1);
            Rings(45,12,(r,a)=>{
                float t=r/44f;
                Vector3 tangent=strap(Mathf.Min(1,t+.01f))-strap(Mathf.Max(0,t-.01f));
                return strap(t)+Vector3.right*(.0044f*Mathf.Sin(a))+Vector3.Cross(Vector3.right,tangent.normalized)*(.0019f*Mathf.Cos(a));
            },(r,a)=>spine(strap(r/44f).y),(r,a)=>Mathf.Abs(Mathf.Sin(a))>.87f?Cream:Rib,false);
        }
        var bow=cloth(1,0)+Vector3.forward*.005f;
        for(int i=-1;i<=1;i+=2)Blob(bow+new Vector3(.011f*i,0,0),new Vector3(.011f,.005f,.0028f),"Spine2",Cream,16*i);
        Blob(bow,new Vector3(.004f,.004f,.004f),"Spine2",Gold,0);
    }

    public void Attach(SkinnedMeshRenderer pants,bool topOnly=false,bool light=false){
        summer=light;
        hoodie=topOnly;
        basePants=pants;host=pants.transform.parent;
        foreach(var r in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(r.sharedMesh && (r.sharedMesh.name=="Top2"||r.sharedMesh.name=="Top3")){top=r;break;}
        if(!top)throw new InvalidOperationException("No Tee/Polo top mesh");
        AddSkeleton(pants);AddSkeleton(top);
        if(!slots.ContainsKey("Character_Head")){
            foreach(var r in pants.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(r.sharedMesh && Array.IndexOf(r.bones,bones[Slot("Hips")])>=0)AddSkeleton(r);
        }
        if(summer)MakeSummer();
        else if(hoodie){
            try{MakeHoodie();}
            catch(Exception ex){Debug.LogWarning("Hoodie fit skipped "+ex);top=null;return;}
        }else Make();
        var palette=summer?new[]{new Color(.665f,.768f,.91f),new Color(.88f,.924f,1),new Color(.98f,.87f,.61f),Color.white,new Color(.50f,.608f,.77f)}:hoodie?new[]{Color.white,new Color(.97f,.96f,.93f),new Color(.79f,.80f,.82f),new Color(.30f,.32f,.38f),new Color(.68f,.70f,.74f)}:Palette(); mats=new Material[5];
        var shader=Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard");
        for(int i=0;i<5;i++){
            if(summer && i==Ink){mats[i]=new Material(baseSkin.sharedMaterial);continue;}
            mats[i]=new Material(shader);mats[i].color=palette[i];
            if(mats[i].HasProperty("_BaseColor"))mats[i].SetColor("_BaseColor",palette[i]);
            if(mats[i].HasProperty("_Smoothness"))mats[i].SetFloat("_Smoothness",.13f);
            if(mats[i].HasProperty("_Cull"))mats[i].SetFloat("_Cull",0);
        }
        suit=new Mesh{name=summer?"Summer cami":hoodie?"Saturn hoodie":"Penguin fleece onesie"};suit.SetVertices(verts);suit.boneWeights=skin.ToArray();
        suit.bindposes=poses.ToArray();suit.subMeshCount=5;
        for(int i=0;i<5;i++)suit.SetTriangles(tris[i],i);
        if(hoodie){
            print=SaturnPrint();
            var uv=new Vector2[verts.Count];
            for(int i=0;i<chestCount;i++){
                Vector3 p=verts[i];
                uv[i]=new Vector2(.5f+p.x/.162f,p.z<.01f?1.6f:.5f+(p.y-chestCenter)/.162f);
            }
            suit.uv=uv;mats[Navy].SetTexture(mats[Navy].HasProperty("_BaseMap")?"_BaseMap":"_MainTex",print);
        }
        if(summer){var map=new Vector2[verts.Count];for(int i=0;i<map.Length;i++)map[i]=skinUV;suit.uv=map;}
        suit.RecalculateNormals();
        if(hoodie){
            var normals=suit.normals;
            Array.Copy(nativeNormals,normals,chestCount);
            suit.normals=normals;
        }
        suit.RecalculateBounds();
        var holder=new GameObject(summer?"雾蓝清凉睡衣":hoodie?"浅灰土星卫衣":"企鹅连体睡衣");holder.layer=pants.gameObject.layer;holder.transform.SetParent(pants.transform,false);
        body=holder.AddComponent<SkinnedMeshRenderer>();body.sharedMesh=suit;body.sharedMaterials=mats;
        body.bones=bones.ToArray();body.rootBone=pants.rootBone;body.localBounds=suit.bounds;body.updateWhenOffscreen=true;
        // The base body contains both the hands and covered torso polygons.
        // Preserve exposed extremities while keeping the original asset for restoration.
        Mask(top);
        if(summer)return;
        foreach(var candidate in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(candidate.sharedMesh && candidate.sharedMesh.name=="Body1"){baseSkin=candidate;break;}
        if(baseSkin){
            topMesh=baseSkin.sharedMesh;
            if(hoodie){
                BoneWeight[] bw;
                hands=BindTop(baseSkin,out bw);
                hands.bindposes=topMesh.bindposes;hands.boneWeights=bw;
                var points=hands.vertices;
                for(int i=0;i<points.Length;i++){
                    var p=points[i];
                    string side=p.x<0?"Left":"Right";
                    Vector3 e=Joint(side+"ForeArm"),d=Joint(side+"Hand")-e;
                    float t=Vector3.Dot(p-e,d)/d.sqrMagnitude;
                    if(Mathf.Abs(p.x)<.206f || t>1.005f)continue;
                    Vector3 line=e+d*t;
                    float amt=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.005f,.91f,t));
                    points[i]=Vector3.Lerp(p,line+Vector3.ClampMagnitude(p-line,.017f),amt);
                }
                hands.vertices=points;baseSkin.sharedMesh=hands;return;
            }
            hands=UnityEngine.Object.Instantiate(topMesh);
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
        if(!hoodie){Mask(pants);Tick();}
    }
    void Mask(Renderer r){if(!masks.ContainsKey(r))masks.Add(r,r.forceRenderingOff);if(!shadows.ContainsKey(r))shadows.Add(r,r.shadowCastingMode);r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;r.forceRenderingOff=true;}
    public void Tick(){
        if(!host || Time.unscaledTime<nextMask)return;
        nextMask=Time.unscaledTime+.25f;
        if(hoodie || summer){if(top)Mask(top);return;}
        foreach(var r in basePants.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            if(r.sharedMesh && (r.sharedMesh.name=="Socks"||r.name.StartsWith("Fitting ")))Mask(r);
        }
    }
    public void Clear(){
        foreach(var e in shadows)if(e.Key)e.Key.shadowCastingMode=e.Value;
        foreach(var e in masks)if(e.Key)e.Key.forceRenderingOff=e.Value;
        if(baseSkin && hands && baseSkin.sharedMesh==hands)baseSkin.sharedMesh=topMesh;
        if(body){body.enabled=false;UnityEngine.Object.Destroy(body.gameObject);}
        if(print)UnityEngine.Object.Destroy(print);
        if(hands)UnityEngine.Object.Destroy(hands);if(suit)UnityEngine.Object.Destroy(suit);
        if(mats!=null)foreach(var m in mats)if(m)UnityEngine.Object.Destroy(m);
    }
}
