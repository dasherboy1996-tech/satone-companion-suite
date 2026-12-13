using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;

[BepInPlugin("local.satone.shorts","Satone shorts fitting","0.11.4")]
[DefaultExecutionOrder(30500)]
[BepInDependency("com.chillwithyou.changeofpacecostume")]
public sealed class SatoneShorts : BaseUnityPlugin {
    internal static SatoneShorts Instance;
    const BindingFlags StaticMembers=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly string[] BoneNames={"Hips","Spine","Spine1","LeftUpLeg","LeftLeg","LeftFoot","LeftToeBase","RightUpLeg","RightLeg","RightFoot","RightToeBase","LeftTee","LeftTee1","RightTee","RightTee1"};
    sealed class Model {
        public Mesh Mesh;
        public Material[] Materials;
    }
    readonly Model[] models=new Model[8];
    readonly string[] labels={"原装下装","暖灰短裤","炭灰百褶裙","修身牛仔短裤","企鹅连体睡衣","白蕾丝南瓜裤","雾蓝清凉睡衣","森系双层长裙"};
    readonly Button[] buttons=new Button[8];
    Texture2D denimWeave;
    readonly float[] lap=new float[2], lapVelocity=new float[2];
    Transform[] drapeBones;
    Transform leftHand,rightHand;
    Material veiledStripe;
    Texture2D veilTexture;
    Model active;
    SkinnedMeshRenderer skirtTop;
    Mesh originalTop, tuckedTop;
    readonly Model[] legModels=new Model[3];
    readonly Model[] cuffModels=new Model[3];
    readonly Model[] innerModels=new Model[2];
    Texture2D stripeTexture,whiteWeave;
    SkinnedMeshRenderer legLayer,innerLayer;
    ConfigEntry<int> innerChoice,footwearStyle;
    GameObject innerRow;
    readonly Button[] innerButtons=new Button[2];
    float footwearLookup;
    int profile=-1;
    public SkinnedMeshRenderer ContinuousLegLayer {
        get {
            return profile>0 && legLayer && legLayer.enabled && legLayer.gameObject.activeInHierarchy &&
                   !legLayer.forceRenderingOff ? legLayer : null;
        }
    }

    internal SkinnedMeshRenderer worn;
    PenguinSuit penguin,hoodie;
    ConfigEntry<bool> saturn;
    GameObject topRow;
    ConfigEntry<int> separates;
    readonly Button[] topButtons=new Button[6];
    readonly string[] topNames={"原装上衣","土星卫衣","藏青工装","奶白蕾丝内衬","苔绿开衫＋内衬","夜蝶斜肩衫"};
    GameObject forestRow;
    int TopIndex {get{return separates.Value>=2?separates.Value:saturn.Value?1:0;}}
    void ChooseTop(int style){
        Restore();
        saturn.Value=style==1;separates.Value=style>=2?style:0;
        if(style>=2)EnsureBase();
        if(InSuit)selected.Value=SeparateBottom;
        next=0;
        Refresh();
    }
    Mesh original;
    Material[] originalMaterials;
    Bounds originalBounds;
    bool originalOffscreen;
    Transform[] originalBones;
    ConfigEntry<int> selected;
    GameObject row,moreBottoms;
    float next,menuCheck,materialCheck;

    void Awake(){
        Instance=this;
        Logger.LogInfo("[WardrobeDiag] Awake id="+GetInstanceID()+" source="+System.IO.Path.GetFileName(Info.Location));
        var previous=Config.Bind("Clothes","WarmGrayShorts",true,"Previous choice.");
        saturn=Config.Bind("Clothes","SaturnHoodie",false,"Light gray Saturn hoodie for Tee and Polo.");
        separates=Config.Bind("Clothes","LayeredTop",0,"0 classic, 2 navy workwear, 3 ivory blouse, 4 cardigan and blouse, 5 midnight knit.");
        if(separates.Value<2 || separates.Value>5)separates.Value=0;
        lastBottom=Config.Bind("Clothes","BeforePenguin",0,"Last separate bottom worn before the penguin suit.");
        selected=Config.Bind("Clothes","BottomStyle",previous.Value?1:0,"0 jeans, 1 original shorts, 2 skirt, 3 fitted denim shorts, 4 penguin onesie, 5 lace bloomers, 6 summer pajamas, 7 forest skirt (Tee and Polo).");
        if(selected.Value<0 || selected.Value>=models.Length)selected.Value=0;
        innerChoice=Config.Bind("Clothes","SkirtLining",1,"0 pink stripes, 1 graphite safety shorts.");
        if(innerChoice.Value<0 || innerChoice.Value>=innerModels.Length)innerChoice.Value=1;
        try{
            string[] profiles={"Tall","White","ContinuousBare"};
            for(int i=0;i<profiles.Length;i++){
                legModels[i]=LoadModel("Leg"+profiles[i],"Satone continuous legs");
                cuffModels[i]=LoadModel("Cuff"+profiles[i],"Satone cuff lining");
            }
            innerModels[0]=LoadModel("Stripe","Satone striped skirt lining");
            innerModels[1]=LoadModel("Liner","Satone skirt safety shorts");
            models[1]=LoadModel("shorts-model","Satone curved-waist shorts");
            models[2]=LoadModel("skirt-model","Satone pleated skirt");
            models[7]=MakeForestSkirt();
            models[5]=LoadModel("Bloomers","Satone lace bloomers");
            models[6]=LoadModel("Bloomers","Summer ruffle shorts");
            var blues=new[]{new Color(.64f,.735f,.87f),new Color(.54f,.64f,.81f),new Color(.78f,.855f,.965f)};
            for(int i=0;i<3;i++){
                var m=models[6].Materials[i];m.color=blues[i];
                if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",blues[i]);
            }
            models[3]=LoadModel("Denim","Satone fitted denim shorts");
            Logger.LogInfo("[WardrobeDiag] Models ready");
        }catch(Exception e){Logger.LogError("[WardrobeDiag] Could not load shorts: "+e);enabled=false;}
    }
    Model LoadModel(string resource,string meshName){
        var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if(!shader)throw new InvalidOperationException("Missing clothing shader.");
        var asm=Assembly.GetExecutingAssembly();
        var poses=new Matrix4x4[BoneNames.Length];
        using(var br=new BinaryReader(asm.GetManifestResourceStream("bottom-bind")))
            for(int b=0;b<poses.Length;b++)for(int i=0;i<4;i++)for(int j=0;j<4;j++)poses[b][i,j]=br.ReadSingle();
        var vertices=new List<Vector3>();var normals=new List<Vector3>();var weights=new List<BoneWeight>();
        using(var br=new BinaryReader(asm.GetManifestResourceStream(resource))){
            if(System.Text.Encoding.ASCII.GetString(br.ReadBytes(4))!="SSH1")throw new InvalidDataException();
            int count=br.ReadInt32();
            var materials=new Material[count];
            var triangles=new int[count][];
            for(int s=0;s<count;s++){
                string name=System.Text.Encoding.UTF8.GetString(br.ReadBytes(br.ReadByte()));
                var color=new Color(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                var mat=new Material(shader);materials[s]=mat;mat.name=name;mat.color=color;
                if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",color);
                if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",(name.StartsWith("Button") || name.StartsWith("Silver gray"))?.54f:name=="Ivory hosiery"?.09f:.18f);
                if(mat.HasProperty("_Metallic") && (name.StartsWith("Button") || name.StartsWith("Silver gray")))mat.SetFloat("_Metallic",.60f);
                int offset=vertices.Count,n=br.ReadInt32(),nt=br.ReadInt32();
                for(int i=0;i<n;i++)vertices.Add(new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle()));
                for(int i=0;i<n;i++)normals.Add(new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle()));
                var indices=br.ReadBytes(n*4);
                for(int i=0;i<n;i++)weights.Add(new BoneWeight{boneIndex0=indices[i*4],boneIndex1=indices[i*4+1],boneIndex2=indices[i*4+2],boneIndex3=indices[i*4+3],
                    weight0=br.ReadSingle(),weight1=br.ReadSingle(),weight2=br.ReadSingle(),weight3=br.ReadSingle()});
                int[] tris=new int[nt];triangles[s]=tris;
                for(int i=0;i<nt;i++)tris[i]=offset+br.ReadInt32();
            }
            if(meshName=="Summer ruffle shorts"){
                for(int i=0;i<vertices.Count;i++){
                    var q=vertices[i];
                    float k=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.98f,.8f,q.y));
                    q.x*=1-.039f*k;q.z*=1-.065f*k;
                    q.y+=.021f*k;vertices[i]=q;
                }
            }
            if(resource=="Stripe" || resource=="Liner"){
                for(int i=0;i<vertices.Count;i++){
                    var v=vertices[i];
                    float taper=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.79f,.86f,v.y));
                    if(v.z<0)v.z*=1-.25f*taper;
                    vertices[i]=v;
                }
            }
            var replacement=new Mesh{name=meshName,indexFormat=IndexFormat.UInt32};
            replacement.SetVertices(vertices);replacement.SetNormals(normals);replacement.boneWeights=weights.ToArray();replacement.bindposes=poses;
            replacement.subMeshCount=count;
            for(int i=0;i<count;i++)replacement.SetTriangles(triangles[i],i,false);
            replacement.RecalculateBounds();
            if(resource=="Stripe")ApplyStripes(replacement,materials[0],vertices);
            if(resource=="LegWhite" || resource=="CuffWhite"){
                if(!whiteWeave)whiteWeave=WhiteHosieryMaterial.CreateWeave();
                foreach(var material in materials)
                    WhiteHosieryMaterial.Apply(replacement,material,vertices,whiteWeave);
            }
            if(resource=="Denim")ApplyDenim(replacement,materials,vertices);
            if(resource=="skirt-model"){
                foreach(var m in materials)if(m.HasProperty("_Cull"))m.SetFloat("_Cull",0);
                BuildDrape(replacement,vertices);
            }
            return new Model{Mesh=replacement,Materials=materials};
        }
    }
    static void BuildDrape(Mesh mesh,List<Vector3> vertices){
        // Rotate the free rear fabric along with the lap. Keep the waistband anchored.
        var weights=mesh.boneWeights;
        for(int i=0;i<vertices.Count;i++){
            var p=vertices[i];
            float rear=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.045f,.032f,p.z));
            float follow=Mathf.Max(rear,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.075f,.123f,Mathf.Abs(p.x))))*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.971f,.771f,p.y));
            if(follow<=0)continue;
            var b=weights[i];
            float hip=b.boneIndex0==0?b.weight0:b.boneIndex1==0?b.weight1:b.boneIndex2==0?b.weight2:0;
            hip=Mathf.Lerp(hip,.018f,follow);
            float right=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.111f,.111f,p.x));
            weights[i]=new BoneWeight{boneIndex0=0,weight0=hip,boneIndex1=3,weight1=(1-hip)*(1-right),boneIndex2=7,weight2=(1-hip)*right};
        }
        mesh.boneWeights=weights;
        for(int side=0;side<2;side++){
            var offsets=new Vector3[vertices.Count];
            for(int i=0;i<vertices.Count;i++){
                Vector3 p=vertices[i];
                float free=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.985f,.675f,p.y));
                float right=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.11f,.11f,p.x));
                float share=side==0?1-right:right;
                float thighDistance=Mathf.Abs(Mathf.Abs(p.x)-.075f);
                float height=.024f+.058f*Mathf.Sqrt(Mathf.Clamp01(1-thighDistance*thighDistance/.0042f));
                // Flatten the front pleats across each thigh. The outer panels can hang lower.
                float outside=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.122f,.169f,Mathf.Abs(p.x)));
                float rear=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.049f,.032f,p.z));
                float panel=Mathf.Max(rear,outside*.82f);
                float down=Mathf.Max(0,p.z-height)*.89f*(1-outside*.55f)+outside*.014f*(1-rear);
                // Fold the back and sides toward the underside of the lap, retaining the hem.
                float seatLift=Mathf.Max(0,.76f-p.y)*rear*.13f;
                float flatten=(-.042f-p.z)*rear*.90f;
                float ease=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.967f,.817f,p.y));
                float outer=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.073f,.132f,Mathf.Abs(p.x)));
                float room=Mathf.Max(0,.161f-Mathf.Abs(p.x))*outer*ease;
                room*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.038f,.102f,Mathf.Abs(p.z)));
                offsets[i]=new Vector3(p.x*(.065f*panel-.035f)*free+Mathf.Sign(p.x)*room,seatLift,
                    flatten*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.917f,.80f,p.y))-down*free)*share;
            }
            mesh.AddBlendShapeFrame(side==0?"Left lap":"Right lap",100,offsets,null,null);
        }
    }
    // Only the skirt queries this seat. Do not add a permanent collider to the room.
    Renderer chair;
    float seatHeight, nextChair, nextRig;
    Bounds cushion;
    Vector3[] rest, corrected, leftFold, rightFold;
    BoneWeight[] skirtWeights;
    Matrix4x4[] bind, skinMatrix;
    void MeasureSeat(Vector3 hip){
        nextChair=Time.unscaledTime+2;
        if(chair && chair.enabled && chair.gameObject.activeInHierarchy && chair.bounds.SqrDistance(hip)<.28f)return;
        float closest=.40f;
        Renderer found=null;
        foreach(var r in FindObjectsOfType<MeshRenderer>()){
            if(!r.enabled || r.name.IndexOf("chair",StringComparison.OrdinalIgnoreCase)<0)continue;
            var b=r.bounds;
            float dist=b.SqrDistance(hip);
            if(dist>=closest || b.size.y<.6f || b.size.y>1.5f)continue;
            closest=dist;found=r;
        }
        if(!found){chair=null;return;}
        if(found==chair)return;
        chair=found;
        var bb=chair.bounds;
        seatHeight=bb.size.y*.509f;
        var filter=chair.GetComponent<MeshFilter>();
        if(filter && filter.sharedMesh){
            var sample=new GameObject("Seat height sample");
            sample.layer=2;
            sample.transform.SetParent(chair.transform,false);
            try{
                var mc=sample.AddComponent<MeshCollider>();
                mc.sharedMesh=filter.sharedMesh;
                RaycastHit hit;
                var origin=bb.center+Vector3.up*bb.size.y*.17f;
                if(mc.Raycast(new Ray(origin,Vector3.down),out hit,bb.size.y*.31f) && hit.normal.y>.7f){
                    seatHeight=hit.point.y-bb.min.y;
                    Logger.LogInfo("Seat surface sampled");
                }else Logger.LogInfo("Using calibrated chair bounds");
                mc.enabled=false;
            }catch(Exception e){Logger.LogWarning("Seat height fallback: "+e.Message);}
            finally{sample.SetActive(false);Destroy(sample);}
        }
        Logger.LogInfo("Skirt seat "+chair.name+" top="+(bb.min.y+seatHeight).ToString("F4"));
    }
    int[] above,below;
    Vector3[] surface,relaxed;
    // Trace vertical edges across material splits without averaging across pleat ridges.
    void TrackFolds(Mesh m){
        int n=rest.Length;
        above=new int[n];below=new int[n];
        surface=new Vector3[n];relaxed=new Vector3[n];
        var ids=new Dictionary<Vector3,int>();
        for(int i=0;i<n;i++){
            if(!ids.ContainsKey(rest[i]))ids.Add(rest[i],i);
            above[i]=below[i]=i;
        }
        for(int sub=0;sub<Math.Min(3,m.subMeshCount);sub++){
            var tri=m.GetTriangles(sub);
            for(int k=0;k<tri.Length;k+=3)for(int j=0;j<3;j++){
                int a=ids[rest[tri[k+j]]],b=ids[rest[tri[k+(j+1)%3]]];
                if(rest[a].y>rest[b].y){int temp=a;a=b;b=temp;}
                if(rest[b].y-rest[a].y<.025f)continue;
                float d=FoldDistance(a,b);
                if(above[a]==a || d<FoldDistance(a,above[a]))above[a]=b;
                if(below[b]==b || d<FoldDistance(b,below[b]))below[b]=a;
            }
        }
        for(int i=0;i<n;i++){
            int k=ids[rest[i]];
            above[i]=above[k];below[i]=below[k];
        }
    }
    float FoldDistance(int i,int j){
        Vector3 a=rest[i],b=rest[j];
        a.y=b.y=0;
        return (a.normalized-b.normalized).sqrMagnitude+.15f*(a-b).sqrMagnitude;
    }
    void PrepareContact(Mesh m){
        if(rest!=null)return;
        rest=m.vertices;corrected=(Vector3[])rest.Clone();
        leftFold=new Vector3[rest.Length];rightFold=new Vector3[rest.Length];
        m.GetBlendShapeFrameVertices(0,0,leftFold,null,null);
        m.GetBlendShapeFrameVertices(1,0,rightFold,null,null);
        skirtWeights=m.boneWeights;bind=m.bindposes;skinMatrix=new Matrix4x4[bind.Length];
        TrackFolds(m);
        m.MarkDynamic();
    }
    static Matrix4x4 GarmentMatrix(Matrix4x4[] transforms,BoneWeight w){
        var a=transforms[w.boneIndex0];var b=transforms[w.boneIndex1];var c=transforms[w.boneIndex2];
        for(int i=0;i<4;i++)a.SetColumn(i,a.GetColumn(i)*w.weight0+b.GetColumn(i)*w.weight1+c.GetColumn(i)*w.weight2);
        return a;
    }
    void ResolveContact(){
        var mesh=models[2].Mesh;
        PrepareContact(mesh);
        Vector3 l=drapeBones[3].position,r=drapeBones[7].position;
        Vector3 lt=drapeBones[4].position-l,rt=drapeBones[8].position-r;
        Vector3 across=(r-l).normalized;
        if(Time.unscaledTime>=nextChair)MeasureSeat((l+r)*.5f);
        if(chair){
            var box=chair.bounds;
            cushion=new Bounds(new Vector3(box.center.x,box.min.y+seatHeight-.06f,box.center.z),
                new Vector3(box.size.x*.77f,.12f,box.size.z*.99f));
        }
        float seat=cushion.max.y+.010f;
        for(int i=0;i<bind.Length;i++)if(drapeBones[i])skinMatrix[i]=drapeBones[i].localToWorldMatrix*bind[i];
        float wl=lap[0]*.01f,wr=lap[1]*.01f;
        var leftSide=Vector3.ProjectOnPlane(-across,lt).normalized;
        var rightSide=Vector3.ProjectOnPlane(across,rt).normalized;
        for(int i=0;i<rest.Length;i++){
            Vector3 p=rest[i];
            if(p.y>1.04f)continue;
            var w=skirtWeights[i];
            var local=p+leftFold[i]*wl+rightFold[i]*wr;
            var world=skinMatrix[w.boneIndex0].MultiplyPoint3x4(local)*w.weight0+
                skinMatrix[w.boneIndex1].MultiplyPoint3x4(local)*w.weight1+
                skinMatrix[w.boneIndex2].MultiplyPoint3x4(local)*w.weight2;
            surface[i]=world;
            if(p.y>.977f)continue;
            var q=world;
            // A soft reserve over the lining keeps relaxation from cutting into the back.
            float back=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.01f,-.048f,p.z));
            float reserve=back*Mathf.Exp(-Mathf.Pow((p.y-.89f)/.077f,2));
            q+=skinMatrix[0].MultiplyVector(Vector3.back)*(.016f*reserve);
            bool right=p.x>0;
            var axis=right?rt:lt;
            Vector3 start=right?r:l;
            float t=Mathf.Clamp01(Vector3.Dot(q-start,axis)/Mathf.Max(.001f,axis.sqrMagnitude));
            Vector3 center=start+t*axis;
            Vector3 delta=q-center;
            float ease=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.977f,.85f,p.y));
            float radius=Mathf.Lerp(.083f,.066f,t)*ease;
            float outer=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.081f,.119f,Mathf.Abs(p.x)));
            Vector3 lateral=right?rightSide:leftSide;
            // Keep the long side folds on the outside of the leg while rising.
            float sidePanel=outer*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,.093f,Mathf.Abs(p.z))));
            float hem=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.86f,.705f,p.y));
            float along=Vector3.Dot(delta,axis.normalized);
            float panelLength=Mathf.Lerp(.50f,.69f,hem)*axis.magnitude;
            float extend=Mathf.Clamp(panelLength-t*axis.magnitude-along,0,.045f);
            q+=axis.normalized*extend*sidePanel*hem;
            radius+=.009f*sidePanel*ease;
            delta=q-center;
            float gap=(radius+.004f*hem)*outer-Vector3.Dot(delta,lateral);
            if(gap>0 && outer>0)q+=lateral*gap*outer;
            delta=q-center;
            if(delta.sqrMagnitude<radius*radius)q=center+delta.normalized*radius;
            if(chair && q.y<seat && q.y>seat-.24f){
                var d=q-cushion.center;
                float edge=Mathf.Max(Mathf.Abs(d.x)-cushion.extents.x,Mathf.Abs(d.z)-cushion.extents.z);
                q.y=Mathf.Lerp(q.y,seat,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,0,edge)));
            }
            surface[i]=q;
            corrected[i]=p;
            if((q-world).sqrMagnitude>1e-10f)
                corrected[i]+=Vector3.ClampMagnitude(GarmentMatrix(skinMatrix,w).inverse.MultiplyVector(q-world),.17f);
        }
        // Relax the bent upper panel in posed space. No history from the previous frame.
        for(int pass=0;pass<3;pass++){
            for(int i=0;i<rest.Length;i++){
                var q=surface[i];relaxed[i]=q;
                int a=above[i],b=below[i];
                var p=rest[i];
                if(p.y>.977f || p.y<.71f || a==i || b==i || rest[a].y>1.04f)continue;
                float rear=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.03f,.058f,p.z));
                float blend=rear*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.71f,.826f,p.y));
                if(blend<=0)continue;
                float t=Mathf.InverseLerp(rest[b].y,rest[a].y,p.y);
                var mid=Vector3.Lerp(surface[b],surface[a],t);
                Vector3 shift=Vector3.ClampMagnitude((mid-q)*(.42f*blend),.008f);
                if(chair && q.y+shift.y<seat && q.y>seat-.24f)
                    shift.y=Mathf.Max(shift.y,Mathf.Min(0,seat-q.y));
                relaxed[i]=q+shift;
            }
            var swap=surface;surface=relaxed;relaxed=swap;
        }
        for(int i=0;i<rest.Length;i++){
            if(rest[i].y>.977f || rest[i].y<.71f || rest[i].z>=.058f)continue;
            var mat=GarmentMatrix(skinMatrix,skirtWeights[i]);
            var local=corrected[i]+leftFold[i]*wl+rightFold[i]*wr;
            var change=surface[i]-mat.MultiplyPoint3x4(local);
            if(change.sqrMagnitude>1e-10f)
                corrected[i]+=Vector3.ClampMagnitude(mat.inverse.MultiplyVector(change),.06f);
        }
        mesh.SetVertices(corrected,0,corrected.Length,MeshUpdateFlags.DontRecalculateBounds);
    }

    const int Around=96,Rows=41;
    readonly Vector3[] forestPoints=new Vector3[Around*Rows];
    Matrix4x4 hipBind;
    Model MakeForestSkirt(){
        var mesh=new Mesh{name="Satone forest skirt"};mesh.MarkDynamic();
        var poses=models[2].Mesh.bindposes;hipBind=poses[0];
        var weights=new BoneWeight[forestPoints.Length];
        var faces=new[]{new List<int>(),new List<int>(),new List<int>()};
        for(int i=0;i<weights.Length;i++){
            weights[i]=new BoneWeight{boneIndex0=0,weight0=1};
            int r=i/Around,j=i%Around,k=i-j+(j+1)%Around;
            if(r==0)continue;
            var f=faces[r<=2?2:r>=37?1:0];
            f.AddRange(new[]{i,k,k-Around,i,k-Around,i-Around});
        }
        mesh.vertices=forestPoints;mesh.bindposes=poses;mesh.boneWeights=weights;mesh.subMeshCount=3;
        var palette=new[]{new Color(.224f,.205f,.165f),new Color(.395f,.297f,.231f),new Color(.165f,.143f,.119f)};
        var materials=new Material[3];
        for(int i=0;i<3;i++){
            mesh.SetTriangles(faces[i],i);
            var m=new Material(models[2].Materials[0]);materials[i]=m;m.color=palette[i];
            if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",palette[i]);
            if(m.HasProperty("_Cull"))m.SetFloat("_Cull",0);
        }
        mesh.bounds=new Bounds(new Vector3(0,.68f,0),Vector3.one*2);
        return new Model{Mesh=mesh,Materials=materials};
    }
    // Build a single continuous surface around both leg chains in posed space.
    // Return to the hip's bind space once, avoiding a second knee deformation.
    void DrapeForest(){
        var b=drapeBones;
        if(!b[0]||!b[3]||!b[4]||!b[5]||!b[7]||!b[8]||!b[9])return;
        Matrix4x4 root=b[0].localToWorldMatrix*hipBind,inv=root.inverse;
        Vector3 l=b[3].position,r=b[7].position,h=(l+r)*.5f;
        Vector3 k=(b[4].position+b[8].position)*.5f,f=(b[5].position+b[9].position)*.5f;
        Vector3 x=(r-l).normalized,up=root.MultiplyVector(Vector3.up).normalized,z=Vector3.Cross(x,up).normalized;
        Vector3 thigh=(k-h).normalized,shin=(f-k).normalized;
        Vector3 front=Vector3.Cross(thigh,x).normalized,lower=Vector3.Cross(shin,x).normalized;
        float sit=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.83f,.18f,Vector3.Dot(thigh,Vector3.down)));
        if(sit>.01f && Time.unscaledTime>=nextChair)MeasureSeat(h);
        float floor=h.y-.085f;
        if(chair && sit>.01f){var box=chair.bounds;float y=box.min.y+seatHeight+.008f;if(box.SqrDistance(h)<.04f && Mathf.Abs(y-floor)<.055f)floor=y;}
        Vector3 knees=(b[8].position-b[4].position)*.5f,feet=(b[9].position-b[5].position)*.5f;
        for(int j=0;j<Around;j++){
            float a=j*2*Mathf.PI/Around,u=Mathf.Sin(a),v=Mathf.Cos(a);
            float wave=Mathf.Sin(13*a+.5f*Mathf.Sin(3*a))+.32f*Mathf.Sin(24*a);
            float rear=sit*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,-.74f,v));
            Vector3 waist=root.MultiplyPoint3x4(new Vector3(.112f*u,1.050f,.007f+.086f*v));
            Vector3 hip=h+x*.161f*u+z*.128f*v+up*.025f;
            float spread=u*(1.45f-.45f*u*u);
            float fold=wave*(1-.72f*sit);
            Vector3 side=knees*spread+x*u*(.102f+.009f*fold);
            // Reserve cloth clearance above both knees, including the valleys between folds.
            float cap=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.76f,v));
            Vector3 knee=k+side+front*v*(.092f+.007f*fold+.018f*cap);
            Vector3 bend=k+side+lower*v*(.098f+.008f*fold+.012f*cap);
            Vector3 hem=Vector3.Lerp(k,f,.81f)+Vector3.Lerp(knees,feet,.81f)*spread+x*u*(.146f+.016f*wave)+lower*v*(.14f+.015f*wave)+shin*(.006f*Mathf.Sin(7*a));
            // Pull the inside of the bend back along the lap before turning down.
            // Both tangents meet at one control point, instead of reversing at the seat.
            float radius=Mathf.Min(.40f*(k-h).magnitude,.105f+.041f*rear);
            Vector3 enter=knee-thigh*radius,exit=bend+shin*radius;
            Vector3 corner=knee+bend-k-side;
            corner=Vector3.Lerp((knee+bend)*.5f,corner,sit);
            corner.y=Mathf.Lerp(corner.y,Mathf.Max(corner.y,floor),rear);
            enter.y=Mathf.Lerp(enter.y,Mathf.Max(enter.y,floor),rear);
            for(int i=0;i<Rows;i++){
                Vector3 p;
                if(i<=8){float t=i/8f;p=Vector3.Lerp(waist,hip,t)+x*u*.005f*Mathf.Sin(t*Mathf.PI);}
                else if(i<=18){float t=(i-8)/10f;p=Vector3.Lerp(hip,enter,t);}
                else if(i<=29){float t=(i-18)/11f;p=Vector3.Lerp(Vector3.Lerp(enter,corner,t),Vector3.Lerp(corner,exit,t),t);}
                else {float t=(i-29)/11f;p=Vector3.Lerp(exit,hem,t);}
                if(i>=36){float flare=i==36?.006f:i==37?-.009f:.003f*(i-38);p+=(x*u+lower*v)*(flare+.005f*Mathf.Sin(26*a));}
                Vector3 local=inv.MultiplyPoint3x4(p);
                // Keep the waistband under the blouse in hip space even during a forward lean.
                if(i<=12 && TopIndex>=2){
                    float high=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.912f,.984f,local.y));
                    float taper=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.965f,1.05f,local.y));
                    float rx=.131f-.020f*taper,rz=.099f-.014f*taper;
                    float dx=local.x/rx,dz=(local.z-.007f)/rz;
                    float scale=Mathf.Lerp(1,1/Mathf.Max(1,Mathf.Sqrt(dx*dx+dz*dz)),high);
                    local.x*=scale;local.z=.007f+(local.z-.007f)*scale;
                }
                forestPoints[i*Around+j]=local;
            }
        }
        // Smooth the bend along the fabric only; leave the flounce and waist untouched.
        for(int pass=0;pass<3;pass++)for(int j=0;j<Around;j++){
            Vector3 prev=forestPoints[6*Around+j];
            for(int i=7;i<34;i++){
                int idx=i*Around+j;
                Vector3 current=forestPoints[idx];
                forestPoints[idx]=current*.5f+(prev+forestPoints[idx+Around])*.25f;
                prev=current;
            }
        }
        var m=models[7].Mesh;m.vertices=forestPoints;m.RecalculateNormals();
    }

    void LateUpdate(){
        if(hoodie!=null)hoodie.FitStraps();
        if(!worn || drapeBones==null)return;
        if(worn.sharedMesh==models[7].Mesh){
            if(Time.unscaledTime>=nextRig){drapeBones=worn.bones;nextRig=Time.unscaledTime+.15f;}
            DrapeForest();return;
        }
        if(worn.sharedMesh!=models[2].Mesh)return;
        // LegFit can swap in scaled skin proxies after a costume change.
        if(Time.unscaledTime>=nextRig){
            drapeBones=worn.bones;
            nextRig=Time.unscaledTime+.15f;
        }
        for(int side=0;side<2;side++){
            int thigh=side==0?3:7;
            if(!drapeBones[thigh] || !drapeBones[thigh+1])continue;
            Vector3 axis=(drapeBones[thigh+1].position-drapeBones[thigh].position).normalized;
            float target=100*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.92f,.15f,Vector3.Dot(axis,Vector3.down)));
            if(target>10 && leftHand && rightHand){
                Vector3 mid=Vector3.Lerp(drapeBones[thigh].position,drapeBones[thigh+1].position,.56f);
                float distance=Mathf.Min(Vector3.Distance(mid,leftHand.position),Vector3.Distance(mid,rightHand.position));
                target=Mathf.Lerp(target,100,Mathf.InverseLerp(.24f,.08f,distance));
            }
            lap[side]=Mathf.SmoothDamp(lap[side],target,ref lapVelocity[side],.18f,500f,Time.deltaTime);
            worn.SetBlendShapeWeight(side,lap[side]);
        }
        ResolveContact();
    }
    Material VeiledStripe(){
        if(veiledStripe)return veiledStripe;
        veiledStripe=new Material(innerModels[0].Materials[0]);
        veilTexture=new Texture2D(2,32,TextureFormat.RGBA32,false);
        veilTexture.wrapMode=TextureWrapMode.Repeat;
        var colors=new Color[64];
        for(int y=0;y<32;y++)for(int x=0;x<2;x++){
            bool stripe=y>=10 && y<20;
            colors[y*2+x]=stripe?new Color(.93f,.71f,.77f):new Color(.99f,.96f,.97f);
        }
        veilTexture.SetPixels(colors);
        veilTexture.Apply(false,true);
        if(veiledStripe.HasProperty("_BaseMap"))veiledStripe.SetTexture("_BaseMap",veilTexture);
        else veiledStripe.mainTexture=veilTexture;
        return veiledStripe;
    }
    void ApplyDenim(Mesh mesh,Material[] materials,List<Vector3> vertices){
        denimWeave=new Texture2D(16,16,TextureFormat.RGBA32,true);
        denimWeave.name="Indigo denim twill";
        denimWeave.wrapMode=TextureWrapMode.Repeat;
        denimWeave.filterMode=FilterMode.Trilinear;
        var pixels=new Color32[16*16];
        for(int y=0;y<16;y++)
            for(int x=0;x<16;x++){
                byte thread=(byte)((x+y)%4<2?251:224);
                pixels[y*16+x]=new Color32(thread,thread,thread,255);
            }
        denimWeave.SetPixels32(pixels);
        denimWeave.Apply(true,true);
        var uv=new List<Vector2>(vertices.Count);
        foreach(var v in vertices)uv.Add(new Vector2((v.x+.5f*v.z)*29,v.y*30));
        mesh.SetUVs(0,uv);
        foreach(var material in materials){
            if(!material.name.StartsWith("Indigo") && !material.name.StartsWith("Denim"))continue;
            if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",denimWeave);
            else material.mainTexture=denimWeave;
        }
    }
    void ApplyStripes(Mesh mesh,Material material,List<Vector3> vertices){
        stripeTexture=new Texture2D(2,32,TextureFormat.RGBA32,false);
        stripeTexture.wrapMode=TextureWrapMode.Repeat;
        var pale=new Color(.99f,.95f,.96f);
        var pink=new Color(.86f,.48f,.60f);
        for(int y=0;y<32;y++)for(int x=0;x<2;x++)
            stripeTexture.SetPixel(x,y,y>=10 && y<20?pink:pale);
        stripeTexture.Apply(false,true);
        var uv=new List<Vector2>(vertices.Count);
        foreach(var point in vertices)uv.Add(new Vector2(.25f,(point.y-.008f*Mathf.Pow(point.x/.11f,2))/.013f));
        foreach(int index in mesh.GetTriangles(2)){
            var point=vertices[index];
            uv[index]=new Vector2((point.x+.18f*point.z)*26,(point.y+.75f*point.z)*30);
        }
        mesh.SetUVs(0,uv);
        if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",stripeTexture);
        else material.mainTexture=stripeTexture;
    }
    static Transform BaseBone(Transform b){return b && b.name=="Satone leg skin"?b.parent:b;}
    static bool Supported(SkinnedMeshRenderer r){
        if(!r.enabled || !r.sharedMesh || r.sharedMesh.name!="Bottom2" || r.sharedMesh.vertexCount!=1536)return false;
        var bones=r.bones;
        if(bones.Length!=BoneNames.Length)return false;
        for(int i=0;i<bones.Length;i++){
            var b=BaseBone(bones[i]); if(!b || b.name!="Character_"+BoneNames[i])return false;
        }
        return true;
    }
    static void ResetProxies(SkinnedMeshRenderer r){
        var bones=r.bones;
        for(int i=0;i<bones.Length;i++)bones[i]=BaseBone(bones[i]);
        r.bones=bones;
    }
    void Pick(int style){
        if(selected.Value==style)return;
        Restore();
        selected.Value=style;
        next=0;
        Refresh();
    }
    void Restore(){
        if(hoodie!=null){hoodie.Clear();hoodie=null;}
        if(penguin!=null){penguin.Clear();penguin=null;}
        drapeBones=null;nextRig=0;
        leftHand=null;
        rightHand=null;
        Array.Clear(lap,0,2);
        Array.Clear(lapVelocity,0,2);
        RestoreTop();
        RemoveLayer(ref legLayer);
        RemoveLayer(ref innerLayer);
        profile=-1;
        if(worn && active!=null && worn.sharedMesh==active.Mesh){
            worn.sharedMesh=original;
            worn.sharedMaterials=originalMaterials;
            worn.bones=originalBones;
            worn.localBounds=originalBounds;
            worn.updateWhenOffscreen=originalOffscreen;
        }
        worn=null;active=null;original=null;originalMaterials=null;originalBones=null;
    }
    void Refresh(){
        for(int i=0;i<topButtons.Length;i++)if(topButtons[i])topButtons[i].interactable=InSuit || TopIndex!=i;
        for(int i=0;i<buttons.Length;i++)
            if(buttons[i])buttons[i].interactable=i!=selected.Value;
        ShowPage(page);
        for(int i=0;i<innerButtons.Length;i++)
            if(innerButtons[i])innerButtons[i].interactable=i!=innerChoice.Value;
    }
    void Attach(SkinnedMeshRenderer renderer){
        worn=renderer;
        original=renderer.sharedMesh;
        if(selected.Value==4){penguin=new PenguinSuit();penguin.Attach(renderer);Logger.LogInfo("Penguin onesie fitted to "+renderer.transform.parent.name);return;}
        var model=models[selected.Value];
        if(model!=null){
            originalMaterials=renderer.sharedMaterials;
            originalBones=renderer.bones;
            originalBounds=renderer.localBounds;
            originalOffscreen=renderer.updateWhenOffscreen;
            active=model;
            renderer.sharedMesh=model.Mesh;
            renderer.sharedMaterials=model.Materials;
            ResetProxies(renderer);
            var bounds=originalBounds;
            bounds.Expand(.45f);
            renderer.localBounds=bounds;
            renderer.updateWhenOffscreen=true;
        }
        SyncLayers();
        if(selected.Value==2 || selected.Value==7){drapeBones=renderer.bones;TuckTop();if(selected.Value==7)DrapeForest();}
        if(selected.Value==6){hoodie=new PenguinSuit();hoodie.Attach(renderer,false,true);}
        else if(TopIndex>0){hoodie=new PenguinSuit();hoodie.Attach(renderer,true,false,TopIndex);Logger.LogInfo(topNames[TopIndex]+" fitted to "+renderer.transform.parent.name);}
        Logger.LogInfo(labels[selected.Value]+" attached to "+renderer.transform.parent.name);
    }
    void TuckTop(){
        foreach(var renderer in worn.transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            var template=renderer.sharedMesh;
            if(!template || !((template.name=="Top2" && template.vertexCount==1815) ||
                              (template.name=="Top3" && template.vertexCount==2149)))continue;
            var bones=renderer.bones;
            if(bones.Length!=80 || !bones[0] || bones[0].name!="Character_Hips")continue;
            leftHand=bones[9];
            rightHand=bones[37];
            var copy=Instantiate(template);
            copy.name=template.name;
            var vertices=copy.vertices;
            var normals=copy.normals;
            var weights=copy.boneWeights;
            const float oldHem=.787f, newHem=1.023f, end=1.16f;
            float scale=(end-newHem)/(end-oldHem);
            for(int i=0;i<vertices.Length;i++){
                var vertex=vertices[i];
                if(vertex.y>=end || Mathf.Abs(vertex.x)>.187f)continue;
                float height=vertex.y;
                vertex.y=newHem+(height-oldHem)*scale;
                vertices[i]=vertex;
                var normal=normals[i];
                normal.y/=scale;
                normals[i]=normal.normalized;
                if(height<.98f)
                    weights[i]=new BoneWeight{boneIndex0=0,weight0=1f};
            }
            copy.vertices=vertices;
            copy.normals=normals;
            copy.boneWeights=weights;
            copy.RecalculateBounds();
            originalTop=template;
            tuckedTop=copy;
            skirtTop=renderer;
            renderer.sharedMesh=copy;
            Logger.LogInfo("Shortened "+template.name+" hem for the pleated skirt.");
            return;
        }
    }
    void RestoreTop(){
        if(skirtTop && skirtTop.sharedMesh==tuckedTop)skirtTop.sharedMesh=originalTop;
        if(tuckedTop)Destroy(tuckedTop);
        skirtTop=null;
        tuckedTop=null;
        originalTop=null;
    }
    static void RemoveLayer(ref SkinnedMeshRenderer layer){
        if(layer){layer.enabled=false;Destroy(layer.gameObject);}
        layer=null;
    }
    SkinnedMeshRenderer AddLayer(Model model){
        var holder=new GameObject(model.Mesh.name);
        holder.layer=worn.gameObject.layer;
        holder.transform.SetParent(worn.transform,false);
        var layer=holder.AddComponent<SkinnedMeshRenderer>();
        layer.sharedMesh=model.Mesh;
        layer.sharedMaterials=model.Materials;
        layer.rootBone=worn.rootBone;
        layer.bones=Array.ConvertAll(worn.bones,BaseBone);
        layer.localBounds=worn.localBounds;
        layer.updateWhenOffscreen=true;
        return layer;
    }
    ConfigEntry<int> longSock,shortSock;
    int lastLong=-1;
    int FootProfile(){
        if(footwearStyle==null && Time.unscaledTime>=footwearLookup){
            footwearLookup=Time.unscaledTime+2;
            BepInEx.PluginInfo plugin;
            if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shoetryon",out plugin) && plugin.Instance)
            {
                plugin.Instance.Config.TryGetEntry(new ConfigDefinition("Footwear","Style"),out footwearStyle);
                plugin.Instance.Config.TryGetEntry(new ConfigDefinition("Footwear","LongSock"),out longSock);
                plugin.Instance.Config.TryGetEntry(new ConfigDefinition("Footwear","ShortSock"),out shortSock);
            }
        }
        int style=footwearStyle==null?0:footwearStyle.Value;
        if(longSock!=null && shortSock!=null)return longSock.Value==0 && shortSock.Value==0?2:1;
        if(style==8)return 2;
        return style==4 || style==6?1:0;
    }
    void SyncLayers(){
        if(!worn)return;
        if(active!=null && Time.unscaledTime>=materialCheck){
            materialCheck=Time.unscaledTime+.2f;
            var current=worn.sharedMaterials;
            if(current.Length==1 && current[0]!=active.Materials[0]){
                // The costume transition may finish applying its denim after the mesh swap.
                originalMaterials=current;
                worn.sharedMaterials=active.Materials;
            }
        }
        int nextProfile=FootProfile();
        bool layerChanged=!legLayer || profile!=nextProfile;
        if(layerChanged){
            RemoveLayer(ref legLayer);
            legLayer=AddLayer((selected.Value==0?cuffModels:legModels)[nextProfile]);
            profile=nextProfile;
        }
        if(selected.Value==2 || selected.Value==7){
            bool added=!innerLayer;
            if(added)innerLayer=AddLayer(innerModels[innerChoice.Value]);
            if((added || layerChanged || (longSock!=null && lastLong!=longSock.Value)) && innerChoice.Value==0){
                var mats=(Material[])innerModels[0].Materials.Clone();
                lastLong=longSock==null?2:longSock.Value;
                if(profile==1 && lastLong==2)mats[0]=VeiledStripe();
                mats[2]=profile==1 && lastLong==2?legModels[1].Materials[0]:legModels[0].Materials[0];
                innerLayer.sharedMaterials=mats;
            }
        }
        MatchVisibility(legLayer);
        MatchVisibility(innerLayer);
    }
    void MatchVisibility(SkinnedMeshRenderer layer){
        if(!layer)return;
        if(!layer.gameObject.activeSelf)layer.gameObject.SetActive(true);
        layer.enabled=worn.enabled;
        layer.forceRenderingOff=worn.forceRenderingOff;
    }
    void PickLining(int value){
        innerChoice.Value=value;
        RemoveLayer(ref innerLayer);
        SyncLayers();
        Refresh();
    }
    readonly string[] tabNames={"上衣","下装","袜子","鞋子"};
    readonly string[] groups={"TopSelector","BottomSelector","BottomSelectorMore","SkirtLining",
        "SockSelector0","SockSelector1","SockSelector2","SockSelector3",
        "ShoeSelector","ShoeSelectorMore","ShoeSelectorLast","ForestTops"};
    readonly int[] pages={0,1,1,1,2,2,2,2,3,3,3,0};
    readonly Button[] tabs=new Button[4];
    readonly List<Button> nativeButtons=new List<Button>();
    GameObject tabRow;
    int page;
    ConfigEntry<int> lastBottom;
    bool InSuit {get{return selected.Value==4 || selected.Value==6;}}
    int SeparateBottom {get{return lastBottom.Value>=0 && lastBottom.Value<buttons.Length && lastBottom.Value!=4 && lastBottom.Value!=6?lastBottom.Value:0;}}
    void ExitSuit(){
        if(InSuit)Pick(SeparateBottom);
    }
    void EnsureBase(){
        var type=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume",true);
        var service=type.GetField("_costumeService",StaticMembers).GetValue(null);
        var flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        var prop=service.GetType().GetProperty("CurrentSkinType",flags);
        var skin=prop.GetValue(service,null).ToString();
        if(!skin.StartsWith("Tee_") && !skin.StartsWith("Polo_")){
            service.GetType().GetMethod("ChangeCostume",flags).Invoke(service,new[]{Enum.Parse(prop.PropertyType,"Tee_1")});
        }
    }
    void ChooseSuit(int index){
        EnsureBase();
        if(!InSuit)lastBottom.Value=selected.Value;
        Pick(index);
    }
    void ShowPage(int index){
        page=index;
        if(!tabRow)return;
        var host=tabRow.transform.parent;
        for(int i=0;i<tabs.Length;i++){
            var tab=tabs[i];
            if(!tab)continue;
            tab.image.color=i==page?new Color(.18f,.5f,.53f,1):new Color(.145f,.19f,.25f,.96f);
        }
        for(int i=0;i<groups.Length;i++){
            var group=host.Find(groups[i]);
            if(group)group.gameObject.SetActive(pages[i]==page && (i!=3 || selected.Value==2 || selected.Value==7));
        }
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)host);
    }
    void Arrange(){
        var host=tabRow.transform.parent;
        // Keep the original outfit title and native skin buttons together.
        var anchor=nativeButtons[nativeButtons.Count-1].transform;
        var order=new List<Transform>{buttons[4].transform,buttons[6].transform,tabRow.transform};
        foreach(var name in groups){
            var group=host.Find(name);
            if(group)order.Add(group);
        }
        foreach(var item in order)item.SetAsLastSibling();
        int pos=anchor.GetSiblingIndex()+1;
        foreach(var item in order)item.SetSiblingIndex(pos++);
        ShowPage(page);
    }
    void ReleaseMenu(){
        foreach(var b in nativeButtons)if(b)b.onClick.RemoveListener(ExitSuit);
        nativeButtons.Clear();
        if(buttons[6])Destroy(buttons[6].gameObject);
        if(buttons[4])Destroy(buttons[4].gameObject);
        if(tabRow)Destroy(tabRow);
        tabRow=null;
    }
    string lastPanelState;
    void ReportPanel(string state){
        if(lastPanelState==state)return;
        lastPanelState=state;
        Logger.LogInfo("[WardrobeDiag] "+state);
    }
    void ResetPanel(){
        ReleaseMenu();
        foreach(var obj in new[]{forestRow,topRow,row,moreBottoms,innerRow})if(obj)Destroy(obj);
        forestRow=topRow=row=moreBottoms=innerRow=null;
    }
    void BuildPanel(){
        Transform host=null;
        int views=0,sections=0,score=0;
        foreach(var scroll in Resources.FindObjectsOfTypeAll<ScrollRect>()){
            if(scroll.name!="DecorationScrollView" || !scroll.gameObject.scene.IsValid())continue;
            views++;
            if(!scroll.content)continue;
            foreach(Transform section in scroll.content){
                if(section.name!="CostumeSection")continue;
                sections++;
                int count=0;
                foreach(Transform child in section)
                    if(child.name.StartsWith("Btn_") && child.GetComponent<Button>())count++;
                if(count==0)continue;
                int rank=count+(scroll.gameObject.activeInHierarchy?100:0)+(section.gameObject.activeInHierarchy?200:0);
                if(rank>score){score=rank;host=section;}
            }
        }
        if(!host){
            ReportPanel("Waiting views="+views+" sections="+sections+" usable buttons=0");
            return;
        }
        if(row && tabRow && topRow && forestRow && moreBottoms && innerRow &&
           row.transform.parent==host && tabRow.transform.parent==host)return;
        if(row || tabRow || nativeButtons.Count>0)ResetPanel();
        ReportPanel("Binding section="+host.GetInstanceID()+" scene="+host.gameObject.scene.name);
        var type=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume",true);
        foreach(Transform child in host){
            if(!child.name.StartsWith("Btn_"))continue;
            var native=child.GetComponent<Button>();
            if(native)nativeButtons.Add(native);
        }
        try{
            var holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelector",38f});
            row=holder.gameObject;holder.SetAsFirstSibling();
            var create=type.GetMethod("CreateTmpButton",StaticMembers);
                for(int i=0;i<buttons.Length;i++){
                    if(i==3){holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelectorMore",38f});moreBottoms=holder.gameObject;holder.SetSiblingIndex(row.transform.GetSiblingIndex()+1);}
                    if(i==4 || i==6)continue;
                    int style=i;
                    var button=(Button)create.Invoke(null,new object[]{holder,"Bottom"+i,36f,16,labels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    button.onClick.AddListener(delegate{if(style==7)EnsureBase();Pick(style);});
                    buttons[i]=button;
                }
                var tops=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"TopSelector",38f});
                topRow=tops.gameObject;
                tops.SetAsFirstSibling();
                var forest=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"ForestTops",38f});
                forestRow=forest.gameObject;
                for(int i=0;i<topButtons.Length;i++){
                    int style=i;
                    var button=(Button)create.Invoke(null,new object[]{i<3?tops:forest,"TopStyle"+i,36f,16,topNames[i],true,new Color(.19f,.24f,.32f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    button.onClick.AddListener(delegate{ChooseTop(style);});
                    topButtons[i]=button;
                }
                var lining=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"SkirtLining",38f});
                innerRow=lining.gameObject;
                lining.SetSiblingIndex(row.transform.GetSiblingIndex()+1);
                string[] liningLabels={"粉色条纹内裤","深灰打底裤"};
                for(int i=0;i<liningLabels.Length;i++){
                    int value=i;
                    var button=(Button)create.Invoke(null,new object[]{lining,"Lining"+i,36f,16,liningLabels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    button.onClick.AddListener(delegate{PickLining(value);});
                    innerButtons[i]=button;
                }
                buttons[4]=(Button)create.Invoke(null,new object[]{host,"Bottom4",34f,16,"企鹅连体睡衣",true,new Color(.19f,.26f,.34f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                buttons[4].onClick.AddListener(delegate{ChooseSuit(4);});
                buttons[6]=(Button)create.Invoke(null,new object[]{host,"Bottom6",34f,16,labels[6],true,new Color(.25f,.36f,.50f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                buttons[6].onClick.AddListener(delegate{ChooseSuit(6);});
                foreach(var b in nativeButtons)b.onClick.AddListener(ExitSuit);
                var bar=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"WardrobeTabs",42f});
                tabRow=bar.gameObject;
                for(int i=0;i<tabs.Length;i++){
                    int index=i;
                    tabs[i]=(Button)create.Invoke(null,new object[]{bar,"WardrobeTab"+i,38f,17,tabNames[i],true,Color.white,Color.white,new Color(.40f,.52f,.59f)});
                    tabs[i].onClick.AddListener(delegate{ShowPage(index);});
                }
                Arrange();
                Refresh();
                Logger.LogInfo("Wardrobe tabs ready, native count="+nativeButtons.Count);
        }catch{ResetPanel();throw;}
    }
    bool firstFrame=true;
    void Update(){
        if(firstFrame){firstFrame=false;Logger.LogInfo("[WardrobeDiag] First Update id="+GetInstanceID());}
        if(Time.unscaledTime>=menuCheck){
            menuCheck=Time.unscaledTime+3;
            try{
                BuildPanel();
                if(tabRow){
                    var shoe=tabRow.transform.parent.Find("ShoeSelector");
                    if(shoe && shoe.GetSiblingIndex()<tabRow.transform.GetSiblingIndex())Arrange();
                }
            }catch(Exception e){Logger.LogError("[WardrobeDiag] Panel failure: "+e);menuCheck+=7;}
        }
        if(worn && (!worn.enabled || !worn.gameObject.activeInHierarchy ||
            worn.sharedMesh!=(active==null?original:active.Mesh)))Restore();
        if(hoodie!=null)hoodie.Tick();
        if(worn){if(penguin!=null)penguin.Tick();else SyncLayers();}
        if(worn || Time.unscaledTime<next)return;
        next=Time.unscaledTime+.5f;
        foreach(var renderer in FindObjectsOfType<SkinnedMeshRenderer>()){
            if(!Supported(renderer) || renderer.forceRenderingOff)continue;
            try{Attach(renderer);}
            catch(Exception e){Restore();Logger.LogError(e);}
            break;
        }
    }
    void OnEnable(){Logger.LogInfo("[WardrobeDiag] Enabled id="+GetInstanceID());}
    void OnDisable(){Logger.LogInfo("[WardrobeDiag] Disabled id="+GetInstanceID());Restore();}
    void OnDestroy(){
        Logger.LogInfo("[WardrobeDiag] Destroyed id="+GetInstanceID());
        ReleaseMenu();
        Restore();
        if(forestRow)Destroy(forestRow);if(topRow)Destroy(topRow);
        if(row)Destroy(row);if(moreBottoms)Destroy(moreBottoms);
        if(innerRow)Destroy(innerRow);
        if(stripeTexture)Destroy(stripeTexture);
        if(whiteWeave)Destroy(whiteWeave);
        if(denimWeave)Destroy(denimWeave);
        if(veilTexture)Destroy(veilTexture);
        if(veiledStripe)Destroy(veiledStripe);
        foreach(var group in new[]{models,legModels,cuffModels,innerModels})
        foreach(var model in group){
            if(model==null)continue;
            Destroy(model.Mesh);
            foreach(var material in model.Materials)if(material)Destroy(material);
        }
        if(Instance==this)Instance=null;
    }
}






