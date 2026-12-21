using System;
using System.Collections.Generic;
using UnityEngine;

// All surfaces are authored in the costume bind space. Each garment ring
// follows the same joints as the character, including the shortened legs.
internal sealed class PenguinSuit {
    readonly List<Vector3> verts=new List<Vector3>();
    readonly List<BoneWeight> skin=new List<BoneWeight>();
    readonly List<int>[] tris=new List<int>[7];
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
    int style;
    string StyleName {get{return style==2?"藏青工装":style==3?"奶白蕾丝内衬":style==4?"苔绿系带开衫":"浅灰土星卫衣";}}
    Color[] OutfitColors(){
        var ivory=new Color(.99f,.959f,.856f);
        var moss=new Color(.613f,.626f,.448f);
        return new[]{Color.white,ivory,style==2?new Color(.128f,.161f,.299f):style==3?new Color(.945f,.898f,.778f):moss,
            style==2?new Color(.099f,.136f,.268f):new Color(.227f,.145f,.105f),
            style==2?new Color(.55f,.506f,.735f):style==3?ivory:new Color(.514f,.535f,.359f)};
    }
    Texture2D ClothPrint(){
        const int n=512;
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,true);tex.wrapMode=TextureWrapMode.Clamp;
        var palette=OutfitColors();var pixels=new Color32[n*n];
        for(int j=0;j<n;j++)for(int i=0;i<n;i++){
            float x=((i+.5f)/n-.5f)*.44f,y=.91f+.54f*(j+.5f)/n,d=Mathf.Abs(x);
            Color c=palette[Gold];
            if(style==2){
                float open=.074f*Mathf.Clamp01((y-1.114f)/.251f);
                float lapel=.024f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.11f,1.19f,y));
                float grain=.982f+.012f*Mathf.Cos((x+y*.52f)*640)+.006f*Mathf.Sin(y*790);
                c*=grain;
                if(d<open){
                    float stripe=Mathf.Abs(Mathf.Repeat(x+.009f,.018f)-.009f);
                    c=Color.Lerp(new Color(.275f,.312f,.43f),palette[Cream],Mathf.InverseLerp(.0008f,.0021f,stripe));
                    c*=Mathf.Lerp(.71f,1,Mathf.InverseLerp(0,.006f,open-d));
                }else if(d<open+lapel){
                    c=new Color(.185f,.224f,.368f)*grain;
                    if(d-open<.002f || open+lapel-d<.0018f)c=palette[Ink];
                    if(Mathf.Abs(d-open-.004f)<.0008f && Mathf.Repeat(y,.005f)<.003f)c=new Color(.37f,.41f,.55f);
                }
                else if(d<.0012f && y<1.114f)c=palette[Ink];
                if(x>.071f && x<.109f && Mathf.Abs(y-1.225f-.062f*x)<.0018f)c=new Color(.32f,.36f,.50f);
                if(d*d+(y-1.091f)*(y-1.091f)<.000023f || d*d+(y-1.043f)*(y-1.043f)<.000023f)c=palette[Rib];
            }else{
                float edge=CardiganEdge(y);
                if(style==4 && d<edge)c=palette[Cream];
                if(style==4 && d>=edge && d<edge+.006f)c=palette[Rib];
                if(style==3 && y>1.339f+.042f*Mathf.Pow(x/.097f,2))c=palette[Cream];
                if(style==4 && d>edge+.006f)c*=.994f+.006f*Mathf.Cos(x*520f);
            }
            if(i<2||i>=n-2||j>=n-2)c=palette[Gold];
            pixels[j*n+i]=c;
        }
        tex.SetPixels32(pixels);tex.Apply(true,true);return tex;
    }
    // Locate each trim point on the actual front triangle, retaining the shirt's blend weights.
    void TrimPoint(float x,float y,float lift){
        int ia=0,ib=0,ic=0;float a=1,b=0,c=0,z=-1,nearest=float.MaxValue;
        var indices=style==9 && Mathf.Abs(x)<.04f?tris[Rib]:tris[Navy];
        for(int i=0;i<indices.Count;i+=3){
            int u=indices[i],v=indices[i+1],w=indices[i+2];
            var p=verts[u];var q=verts[v]-p;var t=verts[w]-p;
            float dx=x-p.x,dy=y-p.y,dist=dx*dx+dy*dy;
            if(z<0 && p.z>0 && dist<nearest){nearest=dist;ia=ib=ic=u;}
            float det=q.x*t.y-q.y*t.x;if(Mathf.Abs(det)<1e-9f)continue;
            float s=(dx*t.y-dy*t.x)/det,h=(dy*q.x-dx*q.y)/det;
            if(s<-.0001f||h<-.0001f||s+h>1.0001f)continue;
            float depth=p.z+s*q.z+h*t.z;if(depth<=z || depth<=0)continue;
            z=depth;ia=u;ib=v;ic=w;a=1-s-h;b=s;c=h;
        }
        if(z<0)z=verts[ia].z;
        verts.Add(new Vector3(x,y,z+lift));
        var sums=new float[bones.Count];
        Accumulate(sums,skin[ia],a);Accumulate(sums,skin[ib],b);Accumulate(sums,skin[ic],c);
        int[] ids=new int[4];float[] amounts=new float[4];
        for(int i=0;i<sums.Length;i++)for(int j=0;j<4;j++)if(sums[i]>amounts[j]){
            for(int k=3;k>j;k--){ids[k]=ids[k-1];amounts[k]=amounts[k-1];}
            ids[j]=i;amounts[j]=sums[i];break;
        }
        float total=amounts[0]+amounts[1]+amounts[2]+amounts[3];
        skin.Add(total<.001f?skin[ia]:new BoneWeight{boneIndex0=ids[0],boneIndex1=ids[1],boneIndex2=ids[2],boneIndex3=ids[3],weight0=amounts[0]/total,weight1=amounts[1]/total,weight2=amounts[2]/total,weight3=amounts[3]/total});
    }
    static void Accumulate(float[] arr,BoneWeight w,float f){
        arr[w.boneIndex0]+=w.weight0*f;arr[w.boneIndex1]+=w.weight1*f;
        arr[w.boneIndex2]+=w.weight2*f;arr[w.boneIndex3]+=w.weight3*f;
    }
    void Ribbon(Func<float,float,Vector2> path,int color,float lift,int rows){
        int start=verts.Count;
        for(int i=0;i<=rows;i++)for(int j=0;j<=4;j++){
            float t=i/(float)rows,u=j*.5f-1;var p=path(t,u);
            TrimPoint(p.x,p.y,lift+.0012f*(1-u*u));
            if(i==0 || j==0)continue;
            int k=start+i*5+j;
            var face=tris[color];
            if(Vector3.Cross(verts[k-5]-verts[k-6],verts[k]-verts[k-6]).z>=0)
                face.AddRange(new[]{k-6,k-5,k,k-6,k,k-1});
            else face.AddRange(new[]{k-6,k,k-5,k-6,k-1,k});
        }
    }
    static float CardiganEdge(float y){
        float d=y-1.216f;
        return .024f+.053f*(Mathf.Sqrt(d*d+.00085f)-.029f)/.177f;
    }
    void Details(){
        if(style==2){
            foreach(int side in new[]{-1,1}){
                // Shallow facing on the same skinned shirt, with a rolled outer edge.
                Ribbon((t,u)=>{
                    float y=1.359f-.234f*t;
                    float inner=.074f*Mathf.Clamp01((y-1.114f)/.251f);
                    float width=(.016f+.006f*Mathf.Sin(t*Mathf.PI))*(1-.92f*t*t);
                    return new Vector2(side*(inner+.001f+width*(u+1)*.5f),y);
                },Gold,.0032f,46);
                Ribbon((t,u)=>{
                    float y=1.351f-.217f*t;
                    return new Vector2(side*(.074f*(y-1.114f)/.251f+.003f+.00085f*u),y);
                },Ink,.005f,44);
                // Broad folded tips with a single inset piping line.
                Ribbon((t,u)=>new Vector2(side*(.037f-.008f*t+.028f*u*(1-.96f*t)),1.353f-.054f*t+.013f*u*(1-t)),Cream,.006f,14);
                Ribbon((t,u)=>new Vector2(side*(.059f-.029f*t+.0011f*u),1.363f-.058f*t),Gold,.008f,14);
            }
            Ribbon((t,u)=>new Vector2(u*(.010f+.009f*t),1.326f-.193f*t-.014f*t*t*(1-Mathf.Abs(u))),Ink,.005f,40);
            for(int n=0;n<3;n++){
                float y=1.281f-.054f*n,w=.0095f+.009f*(1.326f-y)/.193f;
                Ribbon((t,u)=>new Vector2((2*t-1)*w,y+.014f*(t-.5f)+u*.0014f),Rib,.0075f,8);
            }
            Ribbon((t,u)=>new Vector2(u*(.017f-.008f*t),1.345f-t*.029f),Ink,.009f,10);
            return;
        }
        if(style==4){
            float edgeY=1.1f;
            for(int i=0;i<chestCount;i++)if(Mathf.Abs(verts[i].x)<.105f && verts[i].z>.04f)edgeY=Mathf.Min(edgeY,verts[i].y);
            foreach(int side in new[]{-1,1}){
                Ribbon((t,u)=>{
                    float y=Mathf.Lerp(1.352f,edgeY+.012f,t);
                    return new Vector2(side*(CardiganEdge(y)+.003f+.0035f*u),y);
                },Rib,.002f,42);
            }
            for(int n=0;n<2;n++)foreach(int side in new[]{-1,1}){
                float y=1.313f-.065f*n;
                float start=CardiganEdge(y)+.003f,end=CardiganEdge(y-.065f)+.003f;
                Ribbon((t,u)=>new Vector2(side*Mathf.Lerp(start,-end,t),y-.065f*t+.0045f*u),Ink,.0055f+.0012f*side,22);
            }
        }
        float knot=style==3?1.314f:1.174f,scale=style==3?.51f:1;
        foreach(int side in new[]{-1,1}){
            Ribbon((t,u)=>{
                float angle=t*2*Mathf.PI;
                float width=.022f+.0035f*u;
                return new Vector2(side*scale*(.024f-width*Mathf.Cos(angle)),knot+scale*((.010f+.0035f*u)*Mathf.Sin(angle)+.005f*(1-Mathf.Cos(angle))));
            },Ink,.007f,32);
            Ribbon((t,u)=>new Vector2(scale*(side*(.004f+.023f*t+.003f*Mathf.Sin(t*6))+.005f*u),knot-scale*t*(.074f+.005f*side)),Ink,.0045f,22);
        }
        Ribbon((t,u)=>new Vector2(.009f*u*scale,knot+(.010f-.018f*t)*scale),Ink,.010f,6);
        LaceHem();
    }
    void LaceHem(){
        float bottom=2;
        for(int i=0;i<chestCount;i++)if(Mathf.Abs(verts[i].x)<.17f)bottom=Mathf.Min(bottom,verts[i].y);
        const int count=144;
        var rim=new Vector3[count];var wt=new BoneWeight[count];
        for(int j=0;j<count;j++){
            float a=j*2*Mathf.PI/count;Vector3 axis=new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
            float best=float.MaxValue;
            for(int i=0;i<chestCount;i++){
                Vector3 q=verts[i];if(q.y>bottom+.068f || Mathf.Abs(q.x)>.19f)continue;
                q.y=0;q.z-=.007f;
                float score=(axis-q.normalized).sqrMagnitude+1.7f*(verts[i].y-bottom);
                if(score>=best)continue;
                best=score;rim[j]=axis*(q.magnitude+.003f)+new Vector3(0,verts[i].y,.007f);wt[j]=skin[i];
            }
        }
        Rings(7,count,(r,a)=>{
            int j=Mathf.RoundToInt(a*count/(2*Mathf.PI))%count;
            var p=(rim[(j+count-1)%count]+rim[j]*2+rim[(j+1)%count])*.25f;
            float t=r/6f;
            return p+Vector3.up*(.011f-(1-t)*(.042f+.005f*Mathf.Cos(24*a)))+new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*(1-t)*(.013f+.002f*Mathf.Sin(36*a));
        },(r,a)=>wt[Mathf.RoundToInt(a*count/(2*Mathf.PI))%count],(r,a)=>Cream,false);
    }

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
            if(style==10 && !tucked && p.y<1.16f && Mathf.Abs(p.x)<.189f){
                sleeve=false;
                p.y=1.034f+Mathf.Max(0,p.y-.787f)*.338f;
            }
            if(style!=10 && !sleeve && !tucked && p.y<1.14f && Mathf.Abs(p.x)<.235f){
                float k=Mathf.Clamp01((1.14f-p.y)/.353f);
                p.y+=.155f*k;
                p.x*=1-.087f*k;
                if(k>.47f)b=Blend("Hips","Spine1",.12f*(1-k));
                Vector3 normal=nativeNormals[i];normal.y*=1.78f;nativeNormals[i]=normal.normalized;
            }
            if(style>=2 && !sleeve && p.y<1.18f && Mathf.Abs(p.x)<.204f){
                float depth=p.z-.007f;
                float a=Mathf.Atan2(p.x,depth);
                float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.175f,1.025f,p.y));
                float length=Mathf.Clamp01((1.16f-p.y)/(tucked?.137f:.218f));
                float relaxed=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.56f,1,length));
                float fold=.0028f*Mathf.Sin(8*a+length*1.6f)+.0016f*Mathf.Sin(13*a-length);
                if(style==2){
                    // Follow the waist, with a short curved front and slight ease at the side seams.
                    float side=Mathf.Abs(Mathf.Sin(a));
                    p.y+=relaxed*((tucked?.008f:.046f)+.009f*side*side+.004f*Mathf.Cos(3*a));
                    float ease=.013f*relaxed+fold;
                    p.x=Mathf.Lerp(p.x,Mathf.Sin(a)*(.121f+ease),t);
                    p.z=Mathf.Lerp(p.z,.007f+Mathf.Cos(a)*(.094f+ease),t);
                }else if(tucked || style==10){
                    p.x=Mathf.Lerp(p.x,Mathf.Sin(a)*(.140f+fold),t);
                    p.z=Mathf.Lerp(p.z,.007f+Mathf.Cos(a)*(.109f+fold),t);
                }
                if(tucked || style==2 || style==10){
                    if(t>.78f)b=Blend("Hips","Spine1",.12f*(1-t));
                    nativeNormals[i]=Vector3.Lerp(nativeNormals[i],new Vector3(Mathf.Sin(a),.09f,1.24f*Mathf.Cos(a)).normalized,t*.8f).normalized;
                }
            }
            if((style==8 || style==10) && !sleeve && p.y>1.34f){
                float neckRoll=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.098f,.052f,Mathf.Abs(p.x)));
                p.y-=neckRoll*.016f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.34f,1.411f,p.y));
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
                if(style>=2)rad+=(style==4?.017f:style==3?.009f:.005f)*Mathf.Sin(Mathf.PI*t)*(.94f+.06f*Mathf.Sin(9*a+3*t));
                rad=Mathf.Lerp(rad,.024f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.77f,.85f,t)));
                if(style==8 || style==10){
                    if(style==10)rad+=.012f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.59f,t));
                    float roll=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.73f,.82f,t));
                    rad+=roll*(.005f+.0012f*Mathf.Sin(17*a+2*t)+.002f*Mathf.Sin(16*(t-.8f)));
                    t*=.966f;
                }
                return Vector3.LerpUnclamped(el,wr,t-.02f*(1-t))+rad*(up*Mathf.Sin(a)+fwd*Mathf.Cos(a));
            },(r,a)=>Blend(fore,hand,.24f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(27,31,r))),(r,a)=>style==8 || style==10?(r>=25?Cream:Navy):style==2?(r<26?Gold:Mathf.Cos(10*a)>.72f?Ink:Cream):r>=26?Rib:Gold,side>0);
            if(style==4){
                for(int n=-1;n<=1;n+=2){
                    float sign=n;
                    Rings(21,8,(r,a)=>{
                        float q=r*Mathf.PI/20;
                        return Vector3.Lerp(el,wr,.89f)+up*(.023f+.026f*Mathf.Sin(q))+axis*(.009f*sign*Mathf.Sin(q*2))+.0023f*(fwd*Mathf.Cos(a)+(axis*Mathf.Cos(q)-up*Mathf.Sin(q))*Mathf.Sin(a));
                    },(r,a)=>Blend(fore,hand,.08f),(r,a)=>Rib,false);
                }
            }
        }

        if(style==10){Deer();return;}
        if(style==8){NoelCoat();return;}
        if(style>=2){Details();return;}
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
            if(style==5 && m==0)continue;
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
    int sockStart,shoeStart,noelFlags=3;
    public void ShowNoelExtras(bool socks,bool shoes){
        int flags=(socks?1:0)+(shoes?2:0);
        if(style<8 || !suit || flags==noelFlags)return;
        noelFlags=flags;
        for(int j=0;j<suit.subMeshCount;j++)
            suit.SetTriangles(tris[j].FindAll(k=>k<sockStart || (k<shoeStart?socks:shoes)),j,false);
    }
    public void WriteCoat(string path){
        if(style<8 || !suit)return;
        using(var f=new System.IO.BinaryWriter(System.IO.File.Create(path))){
            f.Write(bones.Count);
            foreach(var b in bones)f.Write(b.name);
            f.Write(sockStart);
            for(int k=0;k<sockStart;k++){
                var v=verts[k];var w=skin[k];
                f.Write(v.x);f.Write(v.y);f.Write(v.z);
                f.Write(w.boneIndex0);f.Write(w.boneIndex1);f.Write(w.boneIndex2);f.Write(w.boneIndex3);
                f.Write(w.weight0);f.Write(w.weight1);f.Write(w.weight2);f.Write(w.weight3);
            }
            foreach(var group in tris)foreach(int k in group)if(k<sockStart)f.Write(k);
        }
    }
    void Deer(){
        // Plush waist, centre binding and folded collar.
        Rings(17,128,(r,a)=>{
            float p=r*Mathf.PI/8,d=.010f*Mathf.Sin(p)+.00095f*Mathf.Cos(34*a+2*p);
            return new Vector3((.142f+d)*Mathf.Sin(a),1.035f+.018f*Mathf.Cos(p),.007f+(.112f+d)*Mathf.Cos(a));
        },(r,a)=>Blend("Hips","Spine1",.014f),(r,a)=>Cream,true);
        Rings(19,120,(r,a)=>{
            float p=r*Mathf.PI/9,c=Mathf.Cos(a),d=.023f*Mathf.Sin(p)+.001f*Mathf.Cos(32*a+p);
            return new Vector3((.075f+d)*Mathf.Sin(a),1.402f-.034f*Mathf.Max(0,c)*Mathf.Max(0,c)+.025f*Mathf.Cos(p),.012f+(.058f+d)*c);
        },(r,a)=>Blend("Spine2","Neck",.09f),(r,a)=>Cream,true);
        Ribbon((t,u)=>new Vector2(.012f*u*(1+.06f*Mathf.Sin(t*98)),1.040f+t*.318f),Cream,.004f,72);
        for(int side=-1;side<=1;side+=2){
            int sign=side;
            Ribbon((t,u)=>new Vector2(sign*(.011f+.023f*t+.010f*u+.003f*Mathf.Sin(t*5)),1.338f-.096f*t+.004f*u),Rib,.011f,24);
            Ribbon((t,u)=>new Vector2(sign*(.004f+.052f*t),1.338f+.005f*Mathf.Sin(t*4)-.008f*t+u*(.008f+.015f*t)),Rib,.017f,16);
            Ribbon((t,u)=>new Vector2(sign*(.011f+.032f*t),1.339f-.005f*t+.004f*u*Mathf.Sin(t*Mathf.PI)),5,.020f,14);
        }
        TrimPoint(0,1.338f,.021f);
        int center=verts.Count-1;
        Blob(verts[center],new Vector3(.014f,.014f,.01f),"Spine2",Rib,0);
        for(int i=center+1;i<verts.Count;i++)skin[i]=skin[center];
        sockStart=verts.Count;
        for(int side=-1;side<=1;side+=2){
            int sign=side;
            string leg=side<0?"LeftLeg":"RightLeg";
            Rings(86,80,(r,a)=>{
                float t=r/85f;
                float y=.074f+.317f*t;
                float roll=Mathf.Sin(35*t+1.2f*Mathf.Sin(2*a)+.3f*Mathf.Cos(5*a));
                float fullness=.007f*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,.78f,t)));
                float rad=.033f+.013f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.17f,.77f,t))+fullness*(.86f+.64f*roll);
                rad+=r>72?.0014f*Mathf.Cos(32*a):.0013f*Mathf.Cos(18*a+.8f*Mathf.Sin(39*t+3*a));
                if(r<5 || r>81)rad+=.0016f;
                return new Vector3(sign*.068f+rad*Mathf.Sin(a),y+.002f*Mathf.Sin(a*3+15*t),.001f-.015f*t+(rad+.003f)*Mathf.Cos(a));
            },(r,a)=>Blend(leg,side<0?"LeftFoot":"RightFoot",.21f*Mathf.Clamp01(1-r/10f)),(r,a)=>r==73?Gold:Cream,false);
        }
        shoeStart=verts.Count;
    }

    // A head-local mesh independent of the currently selected costume.
    public GameObject MakeAntlers(Transform head){
        for(int i=0;i<tris.Length;i++)tris[i]=new List<int>();
        slots["Character_Head"]=0;
        foreach(int sign in new[]{-1,1}){
            Vector3 root=new Vector3(sign*.070f,.178f,.004f);
            Branch(root,new Vector3(sign*.123f,.242f,-.012f),new Vector3(sign*.102f,.294f,-.008f),.012f,.007f);
            Branch(new Vector3(sign*.100f,.225f,-.005f),new Vector3(sign*.161f,.220f,-.008f),new Vector3(sign*.164f,.267f,.004f),.009f,.006f);
            Branch(new Vector3(sign*.095f,.216f,-.005f),new Vector3(sign*.062f,.230f,.012f),new Vector3(sign*.067f,.252f,.013f),.007f,.005f);
            Branch(new Vector3(sign*.142f,.234f,-.004f),new Vector3(sign*.151f,.247f,-.006f),new Vector3(sign*.141f,.259f,-.003f),.005f,.004f);
            Blob(new Vector3(sign*.119f,.166f,.003f),new Vector3(.040f,.020f,.014f),"Head",2,sign*24);
            Blob(new Vector3(sign*.125f,.166f,.010f),new Vector3(.028f,.013f,.010f),"Head",3,sign*24);
        }
        suit=new Mesh{name="Reindeer antlers"};suit.SetVertices(verts);suit.subMeshCount=4;
        mats=new Material[4];
        Color[] palette={new Color(.35f,.164f,.079f),new Color(1,.69f,.24f),new Color(.67f,.352f,.169f),new Color(.99f,.679f,.536f)};
        for(int i=0;i<4;i++){
            suit.SetTriangles(tris[i],i);
            mats[i]=new Material(Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard"));
            mats[i].color=palette[i];mats[i].SetFloat("_Smoothness",.14f);
            if(mats[i].HasProperty("_Cull"))mats[i].SetFloat("_Cull",0);
        }
        suit.RecalculateNormals();suit.RecalculateBounds();
        GameObject go=new GameObject("冬森鹿角");go.transform.SetParent(head,false);
        go.AddComponent<MeshFilter>().sharedMesh=suit;go.AddComponent<MeshRenderer>().sharedMaterials=mats;
        return go;
    }
    void Branch(Vector3 a,Vector3 b,Vector3 c,float r0,float r1){
        Rings(25,16,(r,h)=>{
            float t=r/24f;
            Vector3 axis=Vector3.Lerp(b-a,c-b,t).normalized;
            Vector3 u=Vector3.Cross(axis,Vector3.forward).normalized;
            return Vector3.Lerp(Vector3.Lerp(a,b,t),Vector3.Lerp(b,c,t),t)+Mathf.Lerp(r0,r1,t)*(u*Mathf.Cos(h)+Vector3.Cross(axis,u)*Mathf.Sin(h));
        },(r,h)=>Blend("Head","Head",0),(r,h)=>r0>.008f && (r==19||r==20)?1:0,false);
        Blob(c,Vector3.one*r1,"Head",0,0);
    }

    void NoelCoat(){
        // Keep the lower edge close to the tucked shirt and follow the hips.
        Rings(17,128,(r,a)=>{
            float p=r*Mathf.PI/8,fluff=.0012f*Mathf.Cos(38*a+2*p);
            float d=.010f*Mathf.Sin(p)+fluff;
            return new Vector3((.141f+d)*Mathf.Sin(a),1.030f+(.018f+fluff)*Mathf.Cos(p),.007f+(.11f+d)*Mathf.Cos(a));
        },(r,a)=>Blend("Hips","Spine1",.012f),(r,a)=>Cream,true);
        // Folded ivory collar with a dipped centre.
        Rings(19,120,(r,a)=>{
            float p=r*Mathf.PI/9,c=Mathf.Cos(a),s=Mathf.Sin(a);
            float d=.021f*Mathf.Sin(p)+.00085f*Mathf.Cos(30*a+p);
            return new Vector3((.073f+d)*s,1.402f-.034f*Mathf.Max(0,c)*Mathf.Max(0,c)+.024f*Mathf.Cos(p),.012f+(.058f+d)*c);
        },(r,a)=>Blend("Spine2","Neck",.09f),(r,a)=>Cream,true);
        Ribbon((t,u)=>new Vector2(.012f*u,1.049f+t*.294f),Rib,.002f,40);
        foreach(float y in new[]{1.090f,1.234f,1.306f}){
            for(int j=0;j<6;j++){
                float phi=j*Mathf.PI/3;
                Vector2 dir=new Vector2(Mathf.Sin(phi),Mathf.Cos(phi)),cross=new Vector2(dir.y,-dir.x);
                Ribbon((t,u)=>new Vector2(0,y)+dir*(.015f*t)+cross*(u*(.0012f+.0015f*Mathf.Sin(t*Mathf.PI))),Gold,.005f,4);
            }
            TrimPoint(0,y,.008f);
            int k=verts.Count-1;
            Blob(verts[k],Vector3.one*.0048f,"Spine2",Gold,0);
            for(int i=k+1;i<verts.Count;i++)skin[i]=skin[k];
        }
        for(int j=-1;j<=1;j+=2){
            float sign=j;
            Ribbon((t,u)=>new Vector2(sign*(.051f+.047f*t),1.090f+.016f*t+.006f*u),Rib,.003f,12);
            Ribbon((t,u)=>new Vector2(sign*(.051f+.047f*t),1.096f+.016f*t+.001f*u),Gold,.004f,12);
        }
        // Fit the strap to the same surface and weights as the coat.
        const float waist=1.170f;
        // Sample the coat around the waist and inherit its skinning.
        int first=verts.Count;
        for(int r=0;r<=8;r++)for(int j=0;j<96;j++){
            float a=j*Mathf.PI/48,y=waist+(r-4)*.0055f;
            var axis=new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
            var side=new Vector3(axis.z,0,-axis.x);
            var origin=new Vector3(0,y,.007f);
            float depth=0;
            BoneWeight bind=Blend("Spine","Spine1",.5f);
            for(int k=0;k<tris[Navy].Count;k+=3){
                int i=tris[Navy][k],m=tris[Navy][k+1],n=tris[Navy][k+2];
                if(i>=chestCount||m>=chestCount||n>=chestCount)continue;
                var h=verts[i]-origin;var u=verts[m]-verts[i];var v=verts[n]-verts[i];
                if((h.y<0 && h.y+u.y<0 && h.y+v.y<0)||(h.y>0 && h.y+u.y>0 && h.y+v.y>0))continue;
                float x=Vector3.Dot(h,side),du=Vector3.Dot(u,side),dv=Vector3.Dot(v,side);
                float det=du*v.y-dv*u.y;if(Mathf.Abs(det)<1e-9f)continue;
                float b=(dv*h.y-x*v.y)/det,c=(x*u.y-du*h.y)/det;
                if(b<-.00001f||c<-.00001f||b+c>1.00001f)continue;
                float d=Vector3.Dot(h+b*u+c*v,axis);
                if(d<=depth||d>.162f)continue;
                depth=d;
                var sum=new float[bones.Count];
                Accumulate(sum,skin[i],1-b-c);Accumulate(sum,skin[m],b);Accumulate(sum,skin[n],c);
                int[] ids=new int[4];float[] w=new float[4];
                for(int z=0;z<sum.Length;z++)for(int l=0;l<4;l++)if(sum[z]>w[l]){
                    for(int o=3;o>l;o--){ids[o]=ids[o-1];w[o]=w[o-1];}
                    w[l]=sum[z];ids[l]=z;break;
                }
                float t=w[0]+w[1]+w[2]+w[3];
                if(t>0)bind=new BoneWeight{boneIndex0=ids[0],boneIndex1=ids[1],boneIndex2=ids[2],boneIndex3=ids[3],weight0=w[0]/t,weight1=w[1]/t,weight2=w[2]/t,weight3=w[3]/t};
            }
            if(depth==0)depth=.10f+.024f*axis.x*axis.x;
            verts.Add(origin+axis*(depth+(r==0||r==8?.008f:.010f)));skin.Add(bind);
            if(r==0)continue;
            int l0=first+(r-1)*96+j,l1=first+(r-1)*96+(j+1)%96;
            tris[6].AddRange(new[]{l0,l1,l1+96,l0,l1+96,l0+96});
        }
        foreach(int sign in new[]{-1,1}){
            Ribbon((t,u)=>new Vector2(.067f*(t-.5f),waist+sign*.022f+.0036f*u),Gold,.016f,15);
            Ribbon((t,u)=>new Vector2(sign*.031f+.0035f*u,waist+.046f*(t-.5f)),Gold,.016f,10);
        }
        Ribbon((t,u)=>new Vector2(-.030f+.035f*t,waist+.0024f*u),Gold,.017f,8);
        Ribbon((t,u)=>new Vector2(.047f+.004f*u,waist+.046f*(t-.5f)),6,.014f,10);
        // Holly sprig over the left chest.
        for(int j=-1;j<=1;j++){
            float angle=j*.87f-.24f;
            Vector2 d=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle)),n=new Vector2(d.y,-d.x);
            Ribbon((t,u)=>new Vector2(-.060f,1.261f)+d*(.029f*t)+n*(u*.0078f*Mathf.Sin(Mathf.PI*t)*(.89f+.11f*Mathf.Cos(6*t*Mathf.PI))),5,.005f,14);
        }
        for(int j=0;j<3;j++){
            TrimPoint(-.060f+.005f*Mathf.Sin(2.094f*j),1.261f+.005f*Mathf.Cos(2.094f*j),.008f);
            int k=verts.Count-1;
            Blob(verts[k],Vector3.one*.005f,"Spine2",Ink,0);
            for(int i=k+1;i<verts.Count;i++)skin[i]=skin[k];
        }
        var head=Joint("Head");
        NoelBow(head+new Vector3(-.102f,.134f,.057f),"Head",1.16f);
        sockStart=verts.Count;
        for(int i=-1;i<=1;i+=2){
            string leg=i<0?"LeftUpLeg":"RightUpLeg";
            Rings(15,96,(r,a)=>{
                float t=r/14f;
                float rad=.049f+.003f*Mathf.Cos(18*a)+.005f*Mathf.Cos(2*t*Mathf.PI);
                if(r>=5 && r<=9)rad=.051f;
                return new Vector3(i*.0718f+rad*Mathf.Sin(a),.604f+t*.041f+.002f*Mathf.Sin(18*a),-.001f+rad*Mathf.Cos(a));
            },(r,a)=>Blend(leg,leg,0),(r,a)=>r>=6 && r<=9?5:Cream,false);
            NoelBow(new Vector3(.098f*i,.625f,.043f),leg,.76f);
        }
        shoeStart=verts.Count;
        for(int i=-1;i<=1;i+=2){
            NoelBow(new Vector3(.066f*i,.041f,.143f),i<0?"LeftFoot":"RightFoot",.54f);
        }
    }
    void NoelBow(Vector3 c,string joint,float size){
        for(int i=-1;i<=1;i+=2){
            for(int border=0;border<=1;border++){
                float k=border==0?1.13f:1;
                Blob(c+new Vector3(.019f*i,.004f,.005f*border)*size,
                    new Vector3(.022f,.014f,.006f)*size*k,joint,border==0?5:Navy,i*19);
            }
            Blob(c+new Vector3(.013f*i,-.024f,-.001f)*size,new Vector3(.007f,.028f,.003f)*size,joint,Navy,i*25);
        }
        Blob(c+Vector3.forward*.009f*size,Vector3.one*.008f*size,joint,Gold,0);
    }

    bool vestOnly; int shell;
    // Jet: fitted jersey and an open leather shell in the same bind space.
    void Jet(Func<float,BoneWeight> spine,Func<float,float,Vector3> cloth){
        Rings(48,96,(r,a)=>{
            float h=r/47f;
            var q=cloth(1,a);
            float y=Mathf.Lerp(1.006f,q.y,h);
            float t=Mathf.InverseLerp(cloth(0,a).y,q.y,y);
            var p=cloth(t,a);
            float belt=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.090f,1.026f,y));
            p.x=Mathf.Lerp(p.x,.099f*Mathf.Sin(a),belt);
            p.z=Mathf.Lerp(p.z,.013f+.069f*Mathf.Cos(a),belt);
            return p;
        },(r,a)=>spine(Mathf.Lerp(1.006f,cloth(1,a).y,r/47f)),
          (r,a)=>r<21?Ink:r<=23?Rib:Cream,false);
        if(vestOnly)return;
        // The two front edges run independently from hem to lapel.
        shell=verts.Count;
        for(int r=0;r<=56;r++)for(int j=0;j<=96;j++){
            float t=r/56f,k=j/96f,side=k<.5f?1:-1;
            float open=.46f+.18f*t+.29f*Mathf.Pow(t,4);
            float a=Mathf.Lerp(open,2*Mathf.PI-open,k);
            float x=Mathf.Sin(a),z=Mathf.Cos(a);
            float y=Mathf.Lerp(1.028f,1.365f-.072f*Mathf.Max(0,-x)-.043f*Mathf.Max(0,z)+.019f*Mathf.Max(0,-z),t);
            float fit=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.024f,1.15f,y));
            float upper=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.16f,1.28f,y));
            float fold=.0024f*Mathf.Sin(13*a+4*t)*Mathf.Sin(t*Mathf.PI);
            float rx=.130f-.012f*fit+.024f*upper+fold;
            float back=Mathf.Max(0,-z);
            float rz=.100f-.015f*fit+.024f*upper+fold-(.032f+.027f*back)*Mathf.Pow(t,4);
            rx-=.010f*back*upper;
            float dart=.0022f*Mathf.Sin(31*t+6*a)*Mathf.Sin(t*Mathf.PI)*fit;
            rx+=dart;rz+=dart;
            int edge=Math.Min(j,96-j);
            float lapel=Mathf.Sin(Mathf.PI*Mathf.Clamp01((t-.54f)/.46f))*Mathf.Clamp01(1-edge/8f);
            verts.Add(new Vector3(rx*x+side*.011f*lapel,y,.006f+rz*z+.022f*lapel));
            skin.Add(spine(y));
            if(j==0||r==0)continue;
            int n=verts.Count-1;
            int mat=edge==(j<48?1:0)?Gold:r<6?Rib:t>.54f && edge<7?5:Navy;
            tris[mat].AddRange(new[]{n-98,n-97,n,n-98,n,n-1});
        }
        for(int i=-1;i<=1;i+=2){
            int sign=i;
            Ribbon((t,u)=>new Vector2(sign*(.084f+.021f*t+.0016f*u),1.076f+.065f*t),Gold,.003f,14);
            Rings(27,8,(r,a)=>{
                float t=r/26f;
                return new Vector3(sign*(.044f*t+.0014f*Mathf.Sin(a)),1.311f+.062f*t,.113f-.070f*t*t+.0014f*Mathf.Cos(a));
            },(r,a)=>spine(1.31f),(r,a)=>Gold,false);
        }
        for(int i=0;i<4;i++)Blob(new Vector3(0,1.307f,.116f),new Vector3(.0023f,i%2==0?.017f:.011f,.003f),"Spine2",Gold,i*45);
        Rings(6,64,(r,a)=>new Vector3(.047f*Mathf.Sin(a),1.391f+.003f*r,.012f+.047f*Mathf.Cos(a)),(r,a)=>Blend("Spine2","Neck",.46f),(r,a)=>Rib,false);
        Blob(new Vector3(0,1.397f,.061f),new Vector3(.005f,.005f,.003f),"Neck",Gold,0);
    }
    void JetBelt(){
        for(int i=0;i<tris.Length;i++)tris[i]=new List<int>();
        Rings(8,96,(r,a)=>new Vector3(.112f*Mathf.Sin(a),1.008f+.005f*r,.011f+.086f*Mathf.Cos(a)),(r,a)=>Blend("Hips","Spine",.24f),(r,a)=>r==1||r==7?5:Rib,false);
        for(int n=-1;n<=1;n+=2){
            Blob(new Vector3(n*.019f,1.026f,.1f),new Vector3(.002f,.013f,.002f),"Hips",Gold,0);
            Blob(new Vector3(0,1.026f+n*.011f,.1f),new Vector3(.021f,.002f,.002f),"Hips",Gold,0);
        }
        // Curb chains sit on the belt and follow the hips.
        for(int j=0;j<2;j++)for(int i=0;i<=28;i++){
            float t=i/28f,a=-1.25f+t*(1.43f+.40f*j);
            float y=1.031f-(.021f+.015f*j)*Mathf.Sin(t*Mathf.PI);
            Vector3 center=new Vector3(.124f*Mathf.Sin(a),y,.011f+.098f*Mathf.Cos(a));
            Vector3 tangent=new Vector3(Mathf.Cos(a),-.34f*Mathf.Cos(t*Mathf.PI),-Mathf.Sin(a)).normalized;
            Vector3 axis=i%2==0?Vector3.up:new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
            Vector3 normal=Vector3.Cross(tangent,axis).normalized;
            Rings(13,6,(r,q)=>{
                float h=r*Mathf.PI/6;
                return center+tangent*((.006f+.001f*Mathf.Cos(q))*Mathf.Cos(h))+axis*((.0028f+.001f*Mathf.Cos(q))*Mathf.Sin(h))+normal*(.001f*Mathf.Sin(q));
            },(r,q)=>Blend("Hips","Spine1",.18f),(r,q)=>Gold,false);
        }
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
        Vector3 insetFront=Vector3.zero,insetBack=Vector3.zero;
        if(style==9)Jet(spine,cloth);
        else if(style==5){
            string bottomName=basePants.sharedMesh.name;
            bool pleated=bottomName=="Satone pleated skirt";
            bool forest=bottomName=="Satone forest skirt";
            bool highHem=pleated || forest;
            bool bloom=bottomName=="Satone lace bloomers";
            // Match the waistband in bind space, then ease into the existing torso.
            Func<float,float> hemLine=a=>pleated?1.014f+.002f*Mathf.Sin(a)*Mathf.Sin(a):
                forest?1.022f:bloom?.98f:1.001f;
            Func<float,float,BoneWeight> waistSkin=(y,a)=>{
                if(!highHem || y>=1.11f)return spine(y);
                float follow=pleated?Mathf.Clamp01(.21f+11.8f*(y-1.009f)):0;
                float release=ease(y,hemLine(a)+.009f,1.11f);
                return new BoneWeight{boneIndex0=Slot("Hips"),boneIndex1=Slot("Spine"),
                    boneIndex2=Slot("Spine1"),weight0=(1-follow)*(1-release),
                    weight1=follow*(1-release),weight2=release};
            };
            Func<float,float> neckline=a=>1.282f-.043f*Mathf.Sin(a)-.020f*Mathf.Cos(a);
            // Follow the same cut on both sides of the neckline. Rows 46-50
            // roll back onto the ivory inset, with no separate shell or cap.
            Func<float,float,Vector3> knit=(row,a)=>{
                float x=Mathf.Sin(a),z=Mathf.Cos(a);
                float covered=ease(-x,.24f,.94f);
                float hem=hemLine(a);
                // Blend the back facing into the sleeve cap instead of leaving a raised fin.
                float rear=ease(-z,.02f,.88f);
                float join=ease(-x,.22f,.82f)*ease(-z,0,.52f);
                float delta=edge(a)-neckline(a)-.006f;
                float upperEdge=neckline(a)+.006f+.5f*(delta+Mathf.Sqrt(delta*delta+.000064f))
                    +covered*(.051f-.018f*rear)-.006f*join;
                float y=row<=46?Mathf.Lerp(hem,neckline(a)-.009f,row/46):
                    row<=50?neckline(a)-.009f+(row-46)*.00225f:
                    Mathf.Lerp(neckline(a),upperEdge,(row-50)/18);
                float waist=ease(y,1.01f,1.135f),upper=ease(y,1.13f,1.29f);
                float fold=.0023f*Mathf.Sin(8*a+18*y)+.0013f*Mathf.Sin(13*a-14*y);
                float rib=ease(row,6,3);
                float ripple=fold*(1-.75f*upper)+.0018f*Mathf.Sin(92*(y-hem)+2*Mathf.Cos(3*a))*ease(row,0,7)*ease(row,21,6);
                ripple+=rib*(.00052f*Mathf.Cos(48*a)-.0025f);
                float turn=ease(row,42,48)*ease(row,51,48)*(1-.64f*rear-.27f*join);
                ripple+=.0038f*turn-.0016f*ease(row,49,51);
                float rx=.136f-.026f*waist+.015f*upper+ripple;
                float rz=.105f-.031f*waist+.009f*upper+.023f*Mathf.Max(z,0)*Mathf.Exp(-Mathf.Pow((y-1.282f)/.076f,2))+ripple;
                float taper=ease(row,50,68);
                rx-=.006f*taper;
                rz-=taper*(.008f+.020f*covered);
                // Feather the reduction from the waist up, rolling the top edge inward.
                float backFit=rear*ease(y,1.098f,1.242f);
                rz-=backFit*(.008f+.006f*taper)+.003f*join*taper;
                rx-=join*ease(row,36,68)*.007f;
                rz-=.002f*rear*ease(row,63,68);
                float wrap=1-ease(y,hem+.012f,1.16f);
                float hipX=pleated?.087f:forest?.129f:bloom?.125f:.128f;
                float hipZ=pleated?.064f:forest?.099f:bloom?.086f:.093f;
                float centerZ=pleated?.019f:forest?.007f:.005f;
                float trim=.00075f*Mathf.Cos(9*a)*ease(row,0,6);
                rx=Mathf.Lerp(rx,hipX+trim,wrap);
                rz=Mathf.Lerp(rz,hipZ+trim,wrap);
                return new Vector3(x*rx,y,Mathf.Lerp(.008f,centerZ,wrap)+z*rz);
            };
            insetFront=knit(68,.72f);insetBack=knit(68,Mathf.PI-.77f);
            Rings(69,144,(r,a)=>knit(r,a),(r,a)=>waistSkin(knit(r,a).y,a),
                (r,a)=>r<5 || (r>=46 && r<=49)?Rib:r<=50?Navy:
                    -Mathf.Sin(a)>.50f || Mathf.Cos(a)<-.20f?Navy:Cream,false);
            // Turn the waistband inward without extending below the hip.
            Rings(5,144,(r,a)=>{
                var q=knit(0,a);
                return q-new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*(.001f*r)
                    +Vector3.up*(.001f*r*r-.002f*r);
            },(r,a)=>waistSkin(knit(0,a).y,a),(r,a)=>Rib,true);
            // Narrow placket follows the exact same surface as the inset.
            for(int i=0;i<=17;i++)for(int j=0;j<=8;j++){
                float u=j*.25f-1f;
                var q=knit(51+i,u*.052f);
                q.z+=.0011f+.00065f*(1-u*u);
                verts.Add(q);skin.Add(spine(q.y));
                if(i==0 || j==0)continue;
                int k=verts.Count-1;
                tris[Cream].AddRange(new[]{k-10,k-9,k,k-10,k,k-1});
            }
            for(int i=0;i<2;i++){
                var button=knit(56+i*7,0)+Vector3.forward*.0023f;
                Blob(button,new Vector3(.0032f,.0032f,.0013f),"Spine2",Rib,0);
            }
            var center=knit(48,.51f)+new Vector3(.002f,0,.005f);
            for(int side=-1;side<=1;side+=2){
                var wing=center+new Vector3(.013f*side,.004f,-.006f*side);
                Blob(wing,new Vector3(.015f,.008f,.004f),"Spine2",Gold,side*24);
                Blob(center+new Vector3(.008f*side,-.012f,-.003f*side),new Vector3(.005f,.016f,.003f),"Spine2",Gold,side*29);
            }
            Blob(center+Vector3.forward*.004f,new Vector3(.004f,.004f,.003f),"Spine2",Cream,0);
        }else{
        Rings(39,96,(r,a)=>cloth(r/38f,a),(r,a)=>spine(cloth(r/38f,a).y),(r,a)=>r==1?Rib:Navy,false);
        Rings(6,128,(r,a)=>{
            var q=cloth(1,a);float t=r/5f;
            q.y+=t*(.009f+.0024f*Mathf.Sin(32*a))-.003f;
            return q+new Vector3(Mathf.Sin(a),0,Mathf.Cos(a))*(.002f+.002f*t);
        },(r,a)=>spine(edge(a)),(r,a)=>r==1?Rib:Cream,false);
        }
        // Neck and shoulder transition underneath the binding.
        Func<float,float,Vector3> shoulder=(t,a)=>{
            float x=Mathf.Sin(a),z=Mathf.Cos(a);
            float y=Mathf.Lerp(edge(a)-.035f,1.370f-.006f*z+.042f*Mathf.Max(-z,0),t);
            float rx=.111f-.049f*ease(t,.51f,1)-.039f*ease(t,.65f,1)*Mathf.Max(-z,0);
            float rz=.073f-.031f*ease(t,.35f,1)+.001f*Mathf.Max(z,0)*Mathf.Sin(t*Mathf.PI)-.021f*Mathf.Max(-z,0)*ease(t,.83f,1);
            if(style==9){
                float bridge=ease(t,.44f,1)*ease(z,-.25f,.45f);
                y+=.022f*bridge;
                rx-=.015f*bridge;
                rz+=.007f*bridge;
            }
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
            if(style==9 && !vestOnly){
                string hand=side<0?"LeftHand":"RightHand";
                bool dropped=sign<0;
                float from=dropped?.236f:.035f;
                int sleeveBase=verts.Count;
                Rings(86,52,(r,a)=>{
                    float u=Mathf.Lerp(from,1.99f,r/85f);
                    Vector3 axis=(path(u+.002f)-path(u-.002f)).normalized;
                    Vector3 up=Vector3.Cross(Vector3.forward,axis).normalized*sign;
                    Vector3 fwd=Vector3.Cross(axis,up)*sign;
                    float rad=.045f+.004f*ease(u,.25f,.8f)+.002f*Mathf.Sin(3*a+.9f*u);
                    float crease=ease(u,.55f,.96f)*(1-ease(u,1.52f,1.78f));
                    rad+=crease*(.0035f*Mathf.Sin(21*u+2.6f*Mathf.Cos(a)+.7f*Mathf.Sin(3*a))
                         +.0018f*Mathf.Cos(32*u-2*Mathf.Cos(a+.9f)));
                    rad=Mathf.Lerp(rad,.028f,ease(u,1.58f,1.79f));
                    rad+=.0018f*ease(u,1.78f,1.82f)*(1-ease(u,1.93f,1.98f));
                    if(dropped)rad+=.005f*(1-ease(r,0,9));
                    return path(u)+rad*(up*Mathf.Sin(a)+fwd*Mathf.Cos(a));
                },(r,a)=>{
                    float u=Mathf.Lerp(from,1.99f,r/85f);
                    if(u>1.7f)return Blend(fore,hand,.30f*ease(u,1.75f,2));
                    return u<.5f?Blend("Spine2",arm,ease(u,-.16f,.30f)):Blend(arm,fore,ease(u,.82f,1.18f));
                },(r,a)=>r==79||r==84?5:r>=77?Rib:r<5?5:Navy,sign>0);
                // One continuous yoke per side. The front, sleeve crown, back and
                // nape share boundary vertices, including their animation weights.
                int first=verts.Count;
                const int rows=20;
                for(int l=0;l<=rows;l++)for(int j=0;j<=48;j++){
                    float t=l/(float)rows;
                    int root=shell+56*97+(sign>0?j:96-j);
                    int rim=sleeveBase+Math.Min(j,26);
                    var p=verts[root];
                    Vector3 endPoint=verts[rim];
                    float armShare=skin[rim].weight1;
                    float across=ease(j,26,48);
                    if(j>26){
                        float f=(j-26)/22f;
                        var neck=new Vector3(0,1.409f,-.029f);
                        var control=new Vector3(sign*.069f,dropped?1.368f:1.391f,-.045f);
                        endPoint=(1-f)*(1-f)*endPoint+2*f*(1-f)*control+f*f*neck;
                        armShare*=1-across;
                    }
                    float lift=Mathf.Sin(t*Mathf.PI);
                    float crown=Mathf.Sin(Mathf.PI*Mathf.Min(j,26)/26);
                    var q=Vector3.Lerp(p,endPoint,t);
                    q.y+=lift*(dropped?-.009f:.015f)*crown;
                    q.z+=lift*.012f*Mathf.Cos(Mathf.PI*Mathf.Min(j,26)/26)*(1-across);
                    q.z-=.004f*lift*across;
                    int k=verts.Count;
                    verts.Add(q);
                    skin.Add(l==0?skin[root]:l==rows && j<=26?skin[rim]:Blend("Spine2",arm,t*armShare));
                    if(l==0 || j==0)continue;
                    int mat=j==1?Gold:j<6 || (dropped && l>16 && j<28)?5:Navy;
                    int i=k-50;
                    if(sign<0)tris[mat].AddRange(new[]{i,i+1,k,i,k,k-1});
                    else tris[mat].AddRange(new[]{i,k,i+1,i,k-1,k});
                }
                // Return the high shoulder over the clavicle and roll the
                // opposite edge down the upper arm. Start on the sewn edge.
                for(int j=0;j<=48;j++){
                    int lip=first+rows*49+j;
                    float angle=j*Mathf.PI/48;
                    float back=ease(j,22,48);
                    float inward=ease(j,0,11);
                    var basePoint=verts[lip];
                    var neckPoint=new Vector3(sign*(.059f+.016f*(1-back))*Mathf.Sin(angle),
                        1.330f+.069f*ease(j,0,22),.012f+.052f*Mathf.Cos(angle));
                    neckPoint.x+=sign*.073f*(1-inward);
                    neckPoint.z+=.027f*(1-inward);
                    float reach=dropped?ease(j,24,48):1;
                    Vector3 dest=Vector3.Lerp(basePoint,neckPoint,reach);
                    for(int l=0;l<=16;l++){
                        float t=l/16f;
                        Vector3 q=Vector3.Lerp(basePoint,dest,t);
                        float arch=Mathf.Sin(Mathf.PI*t);
                        q.y+=arch*(dropped?.005f:.011f);
                        q.z+=arch*.008f*Mathf.Cos(angle);
                        if(dropped && j<48){
                            var radial=(basePoint-path(from)).normalized;
                            q+=(1-reach)*(radial*(arch*.005f+.002f*t)+(path(from+.081f)-path(from))*t);
                        }
                        int k=verts.Count;
                        verts.Add(q);
                        skin.Add(Blend("Spine2",arm,skin[lip].weight1*(1-reach*t)));
                        if(l*j==0)continue;
                        var tri=tris[l==16?Rib:l>=12 || (dropped && j<25)?5:Navy];
                        if(sign>0)tri.AddRange(new[]{k-18,k-17,k,k-18,k,k-1});
                        else tri.AddRange(new[]{k-18,k,k-17,k-18,k-1,k});
                    }
                }
            }
            if(style==5){
                // Garment follows the same arm centreline and elbow blend as the exposed arm.
                string hand=side<0?"LeftHand":"RightHand";
                for(int part=0;part<2;part++){
                    bool cuff=part==1;
                    float from=cuff?1.065f:sign<0?-.22f:.285f;
                    float to=cuff?1.992f:.742f;
                    Rings(54,80,(r,a)=>{
                        float t=r/53f,u=Mathf.Lerp(from,to,t);
                        Vector3 axis=(path(u+.002f)-path(u-.002f)).normalized;
                        Vector3 up=Vector3.Cross(Vector3.forward,axis).normalized*sign;
                        Vector3 forward=Vector3.Cross(axis,up)*sign;
                        float radius;
                        if(cuff){
                            radius=.035f-.010f*ease(t,.21f,.95f)+.00085f*Mathf.Cos(24*a)
                                +.0015f*Mathf.Sin(t*29+.8f*Mathf.Cos(a))+.002f*(ease(t,.93f,1)+ease(t,.09f,0));
                        }else{
                            radius=.040f-.004f*t+.0018f*Mathf.Sin(t*11+1.5f*Mathf.Cos(a));
                            if(sign<0){
                                radius*=.49f+.51f*ease(u,-.22f,.068f);
                                radius-=.0026f*ease(-Mathf.Cos(a),0,.85f)*ease(u,.38f,.04f);
                            }
                            radius+=.002f*(ease(t,.90f,1)+ease(t,.10f,0));
                        }
                        return path(u)+radius*(up*Mathf.Sin(a)+forward*Mathf.Cos(a));
                    },(r,a)=>{
                        float u=Mathf.Lerp(from,to,r/53f);
                        if(u>1.7f)return Blend(fore,hand,.32f*ease(u,1.75f,2));
                        return u<.5f?Blend("Spine2",arm,ease(u,-.16f,.30f)):Blend(arm,fore,ease(u,.82f,1.18f));
                    },(r,a)=>cuff?Cream:r<=4 || r>=49?Rib:Navy,sign>0);
                }
                if(sign<0)continue;
            }

            Func<float,Vector3> strap=t=>{
                var f=style==5?insetFront:cloth(1,sign*.72f);var b=style==5?insetBack:cloth(1,sign*(Mathf.PI-.77f));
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
            },(r,a)=>spine(strap(r/44f).y),(r,a)=>style==5?Gold:Mathf.Abs(Mathf.Sin(a))>.87f?Cream:Rib,false);
        }

        if(style==9){sockStart=verts.Count;return;}
        if(style==5)return;
        var bow=cloth(1,0)+Vector3.forward*.005f;
        for(int i=-1;i<=1;i+=2)Blob(bow+new Vector3(.011f*i,0,0),new Vector3(.011f,.005f,.0028f),"Spine2",Cream,16*i);
        Blob(bow,new Vector3(.004f,.004f,.004f),"Spine2",Gold,0);
    }

    public void Attach(SkinnedMeshRenderer pants,bool topOnly=false,bool light=false,int variant=1){
        vestOnly=variant==6;style=variant==6 || variant==7 ?9:variant;
        summer=light || style==5 || style==9;
        hoodie=topOnly && !summer;
        basePants=pants;host=pants.transform.parent;
        foreach(var r in host.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(r.sharedMesh && (r.sharedMesh.name=="Top2"||r.sharedMesh.name=="Top3")){top=r;break;}
        if(!top)throw new InvalidOperationException("No Tee/Polo top mesh");
        AddSkeleton(pants);AddSkeleton(top);
        if(!slots.ContainsKey("Character_Head")){
            foreach(var r in pants.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(r.sharedMesh && Array.IndexOf(r.bones,bones[Slot("Hips")])>=0)AddSkeleton(r);
        }
        if(style==11)JetBelt();
        else if(summer)MakeSummer();
        else if(hoodie){
            try{MakeHoodie();}
            catch(Exception ex){if(style==8 || style==10)throw;Debug.LogWarning("Hoodie fit skipped "+ex);top=null;return;}
        }else Make();
        var palette=summer?new[]{new Color(.665f,.768f,.91f),new Color(.88f,.924f,1),new Color(.98f,.87f,.61f),Color.white,new Color(.50f,.608f,.77f)}:hoodie?new[]{Color.white,new Color(.97f,.96f,.93f),new Color(.79f,.80f,.82f),new Color(.30f,.32f,.38f),new Color(.68f,.70f,.74f)}:Palette(); if(style==8)palette=new[]{new Color(.73f,.043f,.089f),new Color(1,.965f,.945f),new Color(1,.77f,.34f),new Color(.99f,.105f,.093f),new Color(.425f,.02f,.055f),new Color(.065f,.34f,.15f),new Color(.105f,.067f,.074f)};
        if(style==9 || style==11)palette=new[]{new Color(.081f,.078f,.10f),new Color(.129f,.121f,.153f),new Color(.79f,.82f,.91f),Color.white,new Color(.042f,.04f,.057f),new Color(.141f,.139f,.171f)};
        if(style==10)palette=new[]{new Color(.73f,.39f,.188f),new Color(1,.936f,.808f),new Color(.855f,.739f,.566f),Color.white,new Color(.74f,.053f,.074f),new Color(.435f,.034f,.038f)};
        mats=new Material[palette.Length];
        if(hoodie && style>=2 && style!=8 && style!=10 && style!=11)palette=OutfitColors();
        if(style==5)palette=new[]{new Color(.113f,.113f,.157f),new Color(.975f,.96f,.928f),
            new Color(.20f,.299f,.584f),Color.white,new Color(.175f,.174f,.226f)};
        var shader=Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard");
        for(int i=0;i<mats.Length;i++){
            if(summer && i==Ink){mats[i]=new Material(baseSkin.sharedMaterial);continue;}
            mats[i]=new Material(shader);mats[i].color=palette[i];
            if(mats[i].HasProperty("_BaseColor"))mats[i].SetColor("_BaseColor",palette[i]);
            if(mats[i].HasProperty("_Smoothness"))mats[i].SetFloat("_Smoothness",style==9 && !vestOnly?(i==Gold?.46f:i==5?.34f:i==Navy?.285f:.15f):style==9 && i!=Cream?.58f:.13f);
            if(mats[i].HasProperty("_Cull"))mats[i].SetFloat("_Cull",0);
        }
        suit=new Mesh{name=style==9?"Jet biker":style==10?"Fawn fleece":style==8?"Noel coat":style==5?"Nocturne knit":summer?"Summer cami":hoodie?StyleName:"Penguin fleece onesie"};if(verts.Count>=65535)suit.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;suit.SetVertices(verts);suit.boneWeights=skin.ToArray();
        suit.bindposes=poses.ToArray();suit.subMeshCount=mats.Length;
        for(int i=0;i<mats.Length;i++)suit.SetTriangles(tris[i],i);
        if(style==10){
            if(mats[Cream].HasProperty("_EmissionColor")){
                mats[Cream].EnableKeyword("_EMISSION");
                mats[Cream].SetColor("_EmissionColor",new Color(.102f,.081f,.057f));
            }
            print=new Texture2D(256,256,TextureFormat.RGBA32,true);
            var pix=new Color[256*256];
            var random=new System.Random(202612);
            for(int y=0;y<256;y++)for(int x=0;x<256;x++){
                float dx=x%128-64,dy=y%128-64;
                if(y>=128)dx=(x+64)%128-64;
                float k=Mathf.SmoothStep(0,1,Mathf.InverseLerp(20,17,Mathf.Sqrt(dx*dx+dy*dy)));
                float shadeFawn=.95f+(float)random.NextDouble()*.05f;
                pix[y*256+x]=Color.Lerp(new Color(.73f,.39f,.188f),new Color(.955f,.683f,.405f),k)*shadeFawn;
            }
            print.SetPixels(pix);print.Apply(true,true);
            var coords=new Vector2[verts.Count];
            for(int i=0;i<coords.Length;i++){
                var p=verts[i];
                if(i>=chestCount && i<chestCount+2304){
                    int n=(i-chestCount)%1152;
                    coords[i]=new Vector2((n%36)/36f,(n/36)/31f);
                }else coords[i]=new Vector2(p.x+.22f*p.z,p.y+.11f*p.z)*4.15f;
            }
            suit.uv=coords;
            var m=mats[Navy];m.color=Color.white;
            if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",Color.white);
            m.SetTexture(m.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",print);
        }
        if(hoodie && style!=8 && style!=10 && style!=11){
            print=style>=2?ClothPrint():SaturnPrint();
            var uv=new Vector2[verts.Count];
            for(int i=0;i<chestCount;i++){
                Vector3 p=verts[i];
                uv[i]=style>=2?(p.z<.012f?new Vector2(Mathf.Clamp01(.5f+p.x/.44f),1):new Vector2(.5f+p.x/.44f,(p.y-.91f)/.54f)):new Vector2(.5f+p.x/.162f,p.z<.01f?1.6f:.5f+(p.y-chestCenter)/.162f);
            }
            suit.uv=uv;mats[Navy].SetTexture(mats[Navy].HasProperty("_BaseMap")?"_BaseMap":"_MainTex",print);
        }
        if(summer){
            var map=new Vector2[verts.Count];
            for(int i=0;i<map.Length;i++)map[i]=skinUV;
            if(style==5){
                print=new Texture2D(128,128,TextureFormat.RGBA32,true);
                print.wrapMode=TextureWrapMode.Repeat;
                var threads=new Color[128*128];
                for(int y=0;y<128;y++)for(int x=0;x<128;x++){
                    float u=x*Mathf.PI/8f,v=y*Mathf.PI/8f;
                    float shade=.93f+.042f*Mathf.Cos(u+.55f*Mathf.Sin(v))+.022f*Mathf.Cos(2*v)*Mathf.Sin(u);
                    threads[y*128+x]=new Color(shade,shade,shade);
                }
                print.SetPixels(threads);print.Apply(true,true);
                foreach(int slot in new[]{Navy,Rib,Cream}){
                    var m=mats[slot];
                    m.SetTexture(m.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",print);
                    if(m.HasProperty("_Smoothness"))m.SetFloat("_Smoothness",.055f);
                    foreach(int i in tris[slot]){
                        var q=verts[i];
                        map[i]=new Vector2(q.x+.33f*q.z,q.y)*(slot==Cream?26f:17f);
                    }
                }
            }
            if(style==9 && !vestOnly){
                print=new Texture2D(128,128,TextureFormat.RGBA32,true);
                print.wrapMode=TextureWrapMode.Repeat;
                var rng=new System.Random(1729);var grain=new Color32[128*128];
                for(int k=0;k<grain.Length;k++){
                    byte g=(byte)rng.Next(224,256);grain[k]=new Color32(g,g,g,255);
                }
                print.SetPixels32(grain);print.Apply(true,true);
                foreach(int slot in new[]{Navy,5,Rib}){
                    var m=mats[slot];
                    m.SetTexture(m.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",print);
                    foreach(int i in tris[slot]){
                        var q=verts[i];map[i]=new Vector2(q.x+.51f*q.z,q.y-.23f*q.z)*10;
                    }
                }
            }
            suit.uv=map;
        }
        suit.RecalculateNormals();
        if(hoodie && style!=11){
            var normals=suit.normals;
            Array.Copy(nativeNormals,normals,chestCount);
            suit.normals=normals;
        }
        suit.RecalculateBounds();
        
        var holder=new GameObject(style==11?"银链腰带":vestOnly?"黑色短背心":style==9?"星夜机车夹克":style==10?"冬森驯鹿":style==8?"圣夜短外套":style==5?"夜蝶斜肩衫":summer?"雾蓝清凉睡衣":hoodie?StyleName:"企鹅连体睡衣");holder.layer=pants.gameObject.layer;holder.transform.SetParent(pants.transform,false);
        body=holder.AddComponent<SkinnedMeshRenderer>();body.sharedMesh=suit;body.sharedMaterials=mats;
        body.bones=bones.ToArray();body.rootBone=pants.rootBone;body.localBounds=suit.bounds;body.updateWhenOffscreen=true;
        // The base body contains both the hands and covered torso polygons.
        // Preserve exposed extremities while keeping the original asset for restoration.
        if(style==11)return;
        Mask(top);
        if(summer || style==8 || style==10)return;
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
        if(style==11 || !host || Time.unscaledTime<nextMask)return;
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










