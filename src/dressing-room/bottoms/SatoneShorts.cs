using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;

[BepInPlugin("local.satone.shorts","Satone shorts fitting","0.15.0")]
[DefaultExecutionOrder(30500)]
[BepInDependency("com.chillwithyou.changeofpacecostume")]
[BepInDependency("local.satone.location-switch",BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("local.satone.shoetryon",BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("local.satone.wardrobe",BepInDependency.DependencyFlags.SoftDependency)]
public sealed partial class SatoneShorts : BaseUnityPlugin {
    internal static SatoneShorts Instance;
    const BindingFlags StaticMembers=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly string[] BoneNames={"Hips","Spine","Spine1","LeftUpLeg","LeftLeg","LeftFoot","LeftToeBase","RightUpLeg","RightLeg","RightFoot","RightToeBase","LeftTee","LeftTee1","RightTee","RightTee1"};
    sealed class Model {
        public Mesh Mesh;
        public Material[] Materials;
    }
    readonly Model[] models=new Model[11];
    readonly string[] labels={"原装下装","暖灰短裤","炭灰百褶裙","修身牛仔短裤","企鹅连体睡衣","白蕾丝南瓜裤","雾蓝清凉睡衣","森系双层长裙","圣夜雪绒 · Noel","叛逆少女 · 银链裙","冬森驯鹿 · Fawn"};
    readonly Button[] buttons=new Button[11];
    Texture2D denimWeave;
    readonly float[] lap=new float[2], lapVelocity=new float[2];
    Transform[] drapeBones;
    Transform leftHand,rightHand;
    Material veiledStripe;
    Texture2D veilTexture;
    Model active;
    SkinnedMeshRenderer skirtTop;
    Mesh originalTop, tuckedTop;
    readonly Model[] legModels=new Model[4];
    readonly Model[] cuffModels=new Model[4];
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
    readonly Button[] topButtons=new Button[8];
    readonly string[] topNames={"原装上衣","土星卫衣","藏青工装","奶白蕾丝内衬","苔绿开衫＋内衬","夜蝶斜肩衫","露脐黑背心","叛逆少女 · 落肩皮衣"};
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
        gameObject.hideFlags |= HideFlags.HideAndDontSave;
        DontDestroyOnLoad(gameObject);
        Instance=this;
        antlers=Config.Bind("Clothes","Antlers",false,"Independent antler headwear");
        var previous=Config.Bind("Clothes","WarmGrayShorts",true,"Previous choice.");
        saturn=Config.Bind("Clothes","SaturnHoodie",false,"Light gray Saturn hoodie for Tee and Polo.");
        separates=Config.Bind("Clothes","LayeredTop",0,"0 classic, 2 navy workwear, 3 ivory blouse, 4 cardigan and blouse, 5 midnight knit, 6 cropped tank, 7 biker jacket.");
        if(separates.Value<2 || separates.Value>7)separates.Value=0;
        lastBottom=Config.Bind("Clothes","BeforePenguin",0,"Last separate bottom worn before the penguin suit.");
        selected=Config.Bind("Clothes","BottomStyle",previous.Value?1:0,"0 jeans, 1 original shorts, 2 skirt, 3 fitted denim shorts, 4 penguin onesie, 5 lace bloomers, 6 summer pajamas, 7 forest skirt, 8 Noel, 9 chain skirt, 10 Fawn (Tee and Polo).");
        if(selected.Value<0 || selected.Value>=models.Length)selected.Value=0;
        fish=Config.Bind("Clothes","Fishnet",false,"Diamond knit socks");
        var migrated=Config.Bind("Clothes","JetSeparated",false,"Independent Jet pieces");
        if(!migrated.Value){
            if(selected.Value==9){
                separates.Value=7;fish.Value=true;
                previousShoes=Config.Bind("Clothes","NoelPreviousFootwear",-1,"Footwear before Noel");
                previousShoes.Value=-1;
            }
            migrated.Value=true;
        }
        innerChoice=Config.Bind("Clothes","SkirtLining",1,"0 pink stripes, 1 graphite safety shorts.");
        if(innerChoice.Value<0 || innerChoice.Value>=innerModels.Length)innerChoice.Value=1;
        try{
            string[] profiles={"Tall","White","ContinuousBare"};
            for(int i=0;i<profiles.Length;i++){
                legModels[i]=LoadModel("Leg"+profiles[i],"Satone continuous legs");
                cuffModels[i]=LoadModel("Cuff"+profiles[i],"Satone cuff lining");
            }
            legModels[3]=FishModel("Leg");cuffModels[3]=FishModel("Cuff");
            innerModels[0]=LoadModel("Stripe","Satone striped skirt lining");
            innerModels[1]=LoadModel("Liner","Satone skirt safety shorts");
            models[1]=LoadModel("shorts-model","Satone curved-waist shorts");
            models[2]=LoadModel("skirt-model","Satone pleated skirt");
            models[7]=MakeForestSkirt();
            models[9]=models[2];
            models[10]=LoadModel("skirt-model","Fawn cocoa pleats");
            var cocoa=new[]{new Color(.301f,.157f,.104f),new Color(.356f,.197f,.132f),new Color(.207f,.093f,.069f)};
            for(int j=0;j<models[10].Materials.Length;j++){
                var m=models[10].Materials[j];var c=cocoa[Math.Min(2,j)];
                m.color=c;if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",c);
            }
            models[8]=LoadModel("NoelSkirt","Noel tiered skirt");
            models[5]=LoadModel("Bloomers","Satone lace bloomers");
            models[6]=LoadModel("Bloomers","Summer ruffle shorts");
            var blues=new[]{new Color(.64f,.735f,.87f),new Color(.54f,.64f,.81f),new Color(.78f,.855f,.965f)};
            for(int i=0;i<3;i++){
                var m=models[6].Materials[i];m.color=blues[i];
                if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",blues[i]);
            }
            models[3]=LoadModel("Denim","Satone fitted denim shorts");
            SetupFestival();
        }catch(Exception e){Logger.LogError("Could not load shorts: "+e);enabled=false;}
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
            if(resource=="skirt-model" || resource=="NoelSkirt"){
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
        if(filter && filter.sharedMesh && filter.sharedMesh.isReadable){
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
        var mesh=active.Mesh;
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

    float noelPhoto;
    bool noelDone;
    void PreviewNoel(){
        if(noelDone || !worn || (selected.Value!=8 && selected.Value!=10 && TopIndex<6) || !Camera.main)return;
        if(File.Exists(Path.Combine(Path.GetDirectoryName(Info.Location),"Noel-test.once.deer")))return;
        if(noelPhoto==0)noelPhoto=Time.unscaledTime+9;
        if(Time.unscaledTime<noelPhoto)return;
        noelDone=true;
        string path=Path.Combine(Path.GetDirectoryName(Info.Location),"Noel-test.once");
        if(!File.Exists(path))return;
        var go=new GameObject("Noel fit check");
        var cam=go.AddComponent<Camera>();cam.enabled=false;
        var old=RenderTexture.active;
        var rt=RenderTexture.GetTemporary(820,960,24);
        var im=new Texture2D(820,960,TextureFormat.RGB24,false);
        try{
            var joints=worn.bones;
            var right=Vector3.ProjectOnPlane(joints[7].position-joints[3].position,Vector3.up).normalized;
            var front=Vector3.Cross(right,Vector3.up);
            var target=joints[0].position+Vector3.up*.30f;
            cam.transform.position=target+front*1.10f-right*.29f+Vector3.up*.28f;
            cam.transform.LookAt(target);cam.nearClipPlane=.76f;cam.fieldOfView=40;
            if(selected.Value==10){
                target+=Vector3.up*.10f;
                cam.transform.position=target+front*1.23f-right*.22f+Vector3.up*.22f;
                cam.transform.LookAt(target);cam.fieldOfView=47;
            }
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            im.ReadPixels(new Rect(0,0,820,960),0,0);im.Apply();
            File.WriteAllBytes(path+".png",im.EncodeToPNG());
            if(selected.Value==10){
                var calf=(joints[4].position+joints[8].position)*.255f+(joints[5].position+joints[9].position)*.245f;
                cam.transform.position=calf+front*.92f+right*.25f+Vector3.up*.075f;
                cam.transform.LookAt(calf);cam.nearClipPlane=.21f;
                cam.Render();RenderTexture.active=rt;
                im.ReadPixels(new Rect(0,0,820,960),0,0);im.Apply();
                File.WriteAllBytes(path+".boots.png",im.EncodeToPNG());
            }
            if(TopIndex==7 && !InSuit){
                for(int side=-1;side<=1;side+=2){
                    Vector3 focus=target+Vector3.up*.104f;
                    cam.transform.position=focus-front*.48f+right*(.59f*side)+Vector3.up*.31f;
                    cam.transform.LookAt(focus);cam.nearClipPlane=.57f;cam.fieldOfView=34;
                    cam.Render();RenderTexture.active=rt;
                    im.ReadPixels(new Rect(0,0,820,960),0,0);im.Apply();
                    File.WriteAllBytes(path+".back"+side+".png",im.EncodeToPNG());
                }
            }
            if(hoodie!=null)hoodie.WriteCoat(path+".mesh");
            if(TopIndex>=6 && selected.Value==9 && File.Exists(path+".split")){
                var calf=(joints[4].position+joints[8].position)*.32f+(joints[5].position+joints[9].position)*.18f;
                cam.transform.position=calf+front*.74f+Vector3.up*.035f;
                cam.transform.LookAt(calf);cam.nearClipPlane=.18f;cam.Render();RenderTexture.active=rt;
                im.ReadPixels(new Rect(0,0,820,960),0,0);im.Apply();
                File.WriteAllBytes(path+".legs.png",im.EncodeToPNG());
                if(TopIndex==7){
                    File.Copy(path+".png",path+".jacket.png",true);
                    File.Copy(path+".mesh",path+".jacket.mesh",true);
                    noelDone=false;noelPhoto=Time.unscaledTime+3;ChooseTop(6);
                }else{
                    File.Delete(path+".split");File.Delete(path);ChooseTop(7);
                }
            }else File.Delete(path);
        }finally{cam.targetTexture=null;RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);Destroy(im);Destroy(go);}
    }

    void LateUpdate(){
        PreviewNoel();
        if(hoodie!=null)hoodie.FitStraps();
        if(!worn || drapeBones==null)return;
        if(worn.sharedMesh==models[7].Mesh){
            if(Time.unscaledTime>=nextRig){drapeBones=worn.bones;nextRig=Time.unscaledTime+.15f;}
            DrapeForest();return;
        }
        if(worn.sharedMesh!=models[2].Mesh && worn.sharedMesh!=models[8].Mesh && worn.sharedMesh!=models[10].Mesh)return;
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
    float noelCheck;
    ConfigEntry<int> previousShoes;
    readonly Dictionary<Material,Color> shoeColors=new Dictionary<Material,Color>();
    int shoeSuit;
    ConfigEntry<bool> fish;
    Button fishButton;
    GameObject fishRow,jetRow;
    PenguinSuit chain;
    Texture2D knitNet;
    Model FishModel(string prefix){
        Model model=LoadModel(prefix+"ContinuousBare","Satone woven fishnet");
        var v=model.Mesh.vertices;var uv=new Vector2[v.Length];
        for(int i=0;i<v.Length;i++){
            float h=v[i].y;
            float x=Mathf.Abs(v[i].x)-.0677f,z=v[i].z+Mathf.Lerp(.002f,.014f,Mathf.InverseLerp(.16f,.38f,h));
            // Fold the angular UV at a full diamond repeat, avoiding a seam across the calf.
            uv[i]=new Vector2(Mathf.Abs(Mathf.Atan2(x,z))/Mathf.PI,h/.5f);
        }
        model.Mesh.uv=uv;
        if(!knitNet){
            const int w=256,h=1024;
            knitNet=new Texture2D(w,h,TextureFormat.RGBA32,true);
            knitNet.wrapMode=TextureWrapMode.Clamp;knitNet.filterMode=FilterMode.Trilinear;
            var pixels=new Color32[w*h];
            for(int j=0;j<h;j++)for(int i=0;i<w;i++){
                float y=(j+.5f)*.5f/h, u=(i+.5f)*8/w;
                float a=Mathf.Abs(Mathf.Repeat(u+y*56+.5f,1)-.5f);
                float b=Mathf.Abs(Mathf.Repeat(u-y*56+.5f,1)-.5f);
                float line=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.024f,.065f,Mathf.Min(a,b)));
                float ink=y>.383f || y<.074f?0:y>.367f || y<.081f?1:line*.92f;
                pixels[j*w+i]=Color.Lerp(Color.white,new Color(.055f,.051f,.075f),ink);
            }
            knitNet.SetPixels32(pixels);knitNet.Apply(true,true);
        }
        foreach(var m in model.Materials)m.SetTexture(m.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",knitNet);
        return model;
    }
    void ToggleNet(){
        FootProfile();
        if(!fish.Value){
            BepInEx.PluginInfo plugin;
            if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shoetryon",out plugin) && plugin.Instance){
                var pick=plugin.Instance.GetType().GetMethod("PickSock",BindingFlags.NonPublic|BindingFlags.Instance);
                if(pick!=null)foreach(bool outer in new[]{false,true})pick.Invoke(plugin.Instance,new object[]{outer,0});
            }
        }
        fish.Value=!fish.Value;
        if(worn && active!=null)SyncLayers();
    }

    void NoelFootwear(){
        if(Time.unscaledTime<noelCheck)return;
        noelCheck=Time.unscaledTime+.25f;
        bool deer=selected.Value==10;
        bool on=(selected.Value==8 || deer) && worn;
        int shoeId=deer?7:1;
        if(!deer && selected.Value!=8 && preserveShoes)savedShoes.Value=preserveShoes=false;
        if(previousShoes==null)previousShoes=Config.Bind("Clothes","NoelPreviousFootwear",-1,"Footwear before Noel");
        if(!on && (deer || selected.Value==8 || previousShoes.Value<0))return;
        FootProfile();
        BepInEx.PluginInfo plug;
        if(footwearStyle==null || longSock==null || shortSock==null ||
            !BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shoetryon",out plug) || !plug.Instance)return;
        var api=plug.Instance;
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var pick=api.GetType().GetMethod("Pick",flags);
        if(pick==null)return;

        if(on && !preserveShoes && (previousShoes.Value<0 || shoeSuit!=selected.Value)){
            shoeSuit=selected.Value;
            if(previousShoes.Value<0)
            previousShoes.Value=footwearStyle.Value*100+longSock.Value*10+shortSock.Value;
            longSock.Value=deer?0:5;shortSock.Value=deer?1:0;
            pick.Invoke(api,new object[]{shoeId});
        }
        if(!on || footwearStyle.Value!=shoeId){
            foreach(var pair in shoeColors)if(pair.Key){
                pair.Key.color=pair.Value;
                if(pair.Key.HasProperty("_BaseColor"))pair.Key.SetColor("_BaseColor",pair.Value);
            }
            shoeColors.Clear();
        }
        if(!on){
            int code=previousShoes.Value;
            if(((footwearStyle.Value==1 && longSock.Value==5)||(shoeSuit==10 && footwearStyle.Value==7 && longSock.Value==0)) && shortSock.Value==(shoeSuit==10?1:0)){
                longSock.Value=code/10%10;shortSock.Value=code%10;
                pick.Invoke(api,new object[]{code/100});
            }
            previousShoes.Value=-1;
            return;
        }
        if(hoodie!=null)hoodie.ShowNoelExtras(deer?longSock.Value==0 && shortSock.Value<=1:longSock.Value==5,footwearStyle.Value==shoeId);
        if(footwearStyle.Value!=shoeId)return;
        var field=api.GetType().GetField("pieces",flags);
        var pieces=field==null?null:field.GetValue(api) as List<SkinnedMeshRenderer>;
        if(pieces==null)return;
        foreach(var part in pieces){
            if(!part)continue;
            string n=part.name;
            if(!(deer && (n.Contains("Vamp") || n.Contains("penny") || n.Contains("Apron"))) && !n.Contains("Calfskin_upper") && !n.Contains("Rolled_topline") && !n.Contains("Instep_strap") && !n.Contains("Quarter_seams"))continue;
            var mat=part.sharedMaterial;
            if(!mat || shoeColors.ContainsKey(mat))continue;
            shoeColors.Add(mat,mat.color);
            mat.color=deer?new Color(.438f,.219f,.12f):new Color(.45f,.033f,.096f);
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",mat.color);
        }
    }

    void Pick(int style){
        if(selected.Value==style)return;
        savedShoes.Value=preserveShoes=false;
        Restore();
        selected.Value=style;
        next=0;
        Refresh();
    }
    void Restore(){
        if(chain!=null){chain.Clear();chain=null;}
        if(hoodie!=null){hoodie.Clear();hoodie=null;}
        if(penguin!=null){penguin.Clear();penguin=null;}
        if(rest!=null && active!=null && (active==models[2] || active==models[8] || active==models[10])){
            active.Mesh.vertices=rest;rest=null;
        }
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
        if(selected.Value==2 || selected.Value==7 || selected.Value>=8){drapeBones=renderer.bones;TuckTop();if(selected.Value==7)DrapeForest();}
        if(selected.Value==9){chain=new PenguinSuit();chain.Attach(renderer,true,false,11);}
        if(selected.Value==8 || selected.Value==10){hoodie=new PenguinSuit();hoodie.Attach(renderer,true,false,selected.Value);}
        else if(selected.Value==6){hoodie=new PenguinSuit();hoodie.Attach(renderer,false,true);}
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
        if(!InSuit && fish.Value && nextProfile!=2 && longSock!=null && shortSock!=null)fish.Value=false;
        if(fish.Value && nextProfile==2 && !InSuit)nextProfile=3;
        if(fishButton)fishButton.image.color=nextProfile==3?new Color(.17f,.52f,.53f):new Color(.19f,.24f,.32f);
        bool layerChanged=!legLayer || profile!=nextProfile;
        if(layerChanged){
            RemoveLayer(ref legLayer);
            legLayer=AddLayer((selected.Value==0?cuffModels:legModels)[nextProfile]);
            profile=nextProfile;
        }
        if(selected.Value==2 || selected.Value==7 || selected.Value>=8){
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
    readonly string[] tabNames={"上衣","下装","袜子","鞋子","衣架"};
    readonly string[] groups={"TopSelector","BottomSelector","BottomSelectorMore","SkirtLining",
        "SockSelector0","SockSelector1","SockSelector2","SockSelector3",
        "ShoeSelector","ShoeSelectorMore","ShoeSelectorLast","ForestTops","JetTops","NetSocks","Rack0","Rack1","Rack2","Rack3","Rack4","RackMode"};
    readonly int[] pages={0,1,1,1,2,2,2,2,3,3,3,0,0,2,4,4,4,4,4,4};
    readonly Button[] tabs=new Button[5];
    readonly List<Button> nativeButtons=new List<Button>();
    GameObject tabRow;
    int page;
    ConfigEntry<int> lastBottom;
    bool InSuit {get{return selected.Value==4 || selected.Value==6 || selected.Value==8 || selected.Value==10;}}
    int SeparateBottom {get{return lastBottom.Value>=0 && lastBottom.Value<buttons.Length && lastBottom.Value!=4 && lastBottom.Value!=6 && lastBottom.Value!=8 && lastBottom.Value!=10?lastBottom.Value:0;}}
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
        if(index!=4 && confirming>=0){confirming=-1;RefreshRack();}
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
            if(group)group.gameObject.SetActive(pages[i]==page && (i!=3 || selected.Value==2 || selected.Value==7 || selected.Value>=8));
        }
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)host);
    }
    void Arrange(){
        var host=tabRow.transform.parent;
        // Keep the original outfit title and native skin buttons together.
        var anchor=nativeButtons[nativeButtons.Count-1].transform;
        var order=new List<Transform>{buttons[4].transform,buttons[6].transform,buttons[8].transform,buttons[10].transform,tabRow.transform};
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
        ClearRack();
        if(jetRow)Destroy(jetRow);if(fishRow)Destroy(fishRow);
        if(buttons[10])Destroy(buttons[10].gameObject);
        if(antlerButton)Destroy(antlerButton.gameObject);
        if(buttons[8])Destroy(buttons[8].gameObject);
        if(buttons[6])Destroy(buttons[6].gameObject);
        if(buttons[4])Destroy(buttons[4].gameObject);
        if(tabRow)Destroy(tabRow);
        tabRow=null;
    }
    void BuildPanel(){
        foreach(var scroll in Resources.FindObjectsOfTypeAll<ScrollRect>()){
            if(scroll.name!="DecorationScrollView" || !scroll.gameObject.scene.IsValid() || !scroll.content)continue;
            var host=scroll.content.Find("CostumeSection");if(!host)continue;
            var type=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume",true);
            nativeButtons.Clear();
            foreach(Transform child in host){
                if(!child.name.StartsWith("Btn_"))continue;
                var native=child.GetComponent<Button>();
                if(native)nativeButtons.Add(native);
            }
            if(nativeButtons.Count==0)return;
            var holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelector",38f});
            row=holder.gameObject;holder.SetAsFirstSibling();
            var create=type.GetMethod("CreateTmpButton",StaticMembers);
            try{
                for(int i=0;i<buttons.Length;i++){
                    if(i==3){holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelectorMore",38f});moreBottoms=holder.gameObject;holder.SetSiblingIndex(row.transform.GetSiblingIndex()+1);}
                    if(i==4 || i==6 || i==8 || i==10)continue;
                    int style=i;
                    var button=(Button)create.Invoke(null,new object[]{holder,"Bottom"+i,36f,16,labels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    button.onClick.AddListener(delegate{if(style==7 || style==9)EnsureBase();Pick(style);});
                    buttons[i]=button;
                }
                var tops=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"TopSelector",38f});
                topRow=tops.gameObject;
                tops.SetAsFirstSibling();
                var forest=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"ForestTops",38f});
                forestRow=forest.gameObject;
                var jet=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"JetTops",38f});
                jetRow=jet.gameObject;
                var nets=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"NetSocks",38f});
                fishRow=nets.gameObject;
                fishButton=(Button)create.Invoke(null,new object[]{nets,"Fishnet",36f,16,"菱格渔网袜 · 开关",true,new Color(.19f,.24f,.32f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                fishButton.onClick.AddListener(ToggleNet);
                for(int i=0;i<topButtons.Length;i++){
                    int style=i;
                    var button=(Button)create.Invoke(null,new object[]{i<3?tops:i<6?forest:jet,"TopStyle"+i,36f,16,topNames[i],true,new Color(.19f,.24f,.32f,.96f),Color.white,new Color(.40f,.52f,.59f)});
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
                buttons[8]=(Button)create.Invoke(null,new object[]{host,"Bottom8",34f,16,labels[8],true,new Color(.51f,.075f,.135f,.96f),Color.white,new Color(.77f,.38f,.25f)});
                buttons[8].onClick.AddListener(delegate{ChooseSuit(8);});
                buttons[10]=(Button)create.Invoke(null,new object[]{host,"Bottom10",34f,16,labels[10],true,new Color(.49f,.245f,.118f,.96f),Color.white,new Color(.87f,.63f,.34f)});
                buttons[10].onClick.AddListener(delegate{ChooseSuit(10);});
                AddAntlerButton(type,create);
                foreach(var b in nativeButtons)b.onClick.AddListener(ExitSuit);
                var bar=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"WardrobeTabs",42f});
                tabRow=bar.gameObject;
                for(int i=0;i<tabs.Length;i++){
                    int index=i;
                    tabs[i]=(Button)create.Invoke(null,new object[]{bar,"WardrobeTab"+i,38f,17,tabNames[i],true,Color.white,Color.white,new Color(.40f,.52f,.59f)});
                    tabs[i].onClick.AddListener(delegate{ShowPage(index);});
                }
                BuildRack(host,type,create);
                Arrange();
                Refresh();
                Logger.LogInfo("Wardrobe tabs ready, native count="+nativeButtons.Count);
            }catch{ReleaseMenu();if(forestRow)Destroy(forestRow);if(topRow)Destroy(topRow);Destroy(row);if(moreBottoms)Destroy(moreBottoms);if(innerRow)Destroy(innerRow);row=null;innerRow=null;throw;}
            return;
        }
    }
    ConfigEntry<bool> antlers;
    GameObject antlerObject;
    PenguinSuit antlerMesh;
    Button antlerButton;
    float hatPoll;bool deerStarted;
    static readonly Type Decor=Type.GetType("ChangeOfPaceCostume.LimitedDecorationController, ChangeOfPaceCostume");
    static object DecorCall(string name,params object[] args){
        return Decor.GetMethod(name,StaticMembers).Invoke(null,args);
    }
    bool OtherHat(bool remove){
        var entries=(System.Collections.IEnumerable)DecorCall("GetAllEntries");
        foreach(object entry in entries){
            var type=entry.GetType();
            const BindingFlags access=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            string key=(string)type.GetField("Key",access).GetValue(entry);
            if(!(bool)DecorCall("IsEnabled",key))continue;
            var rules=type.GetField("Rules",access).GetValue(entry);
            if(!(bool)type.GetField("IsHat",access).GetValue(entry) && !(bool)DecorCall("HasGroup",rules,"Head"))continue;
            if(!remove)return true;
            DecorCall("Toggle",key);
        }
        if(remove)Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume").GetMethod("UpdateDecorHighlights",StaticMembers).Invoke(null,null);
        var hat=DecorCall("GetCurrentHatType");
        if(hat==null || hat.ToString()=="None")return false;
        if(!remove)return true;
        var service=Decor.GetField("_hatService",StaticMembers).GetValue(null);
        service.GetType().GetMethod("ChangeHat").Invoke(service,new[]{Enum.Parse(hat.GetType(),"None")});
        return false;
    }
    void ToggleAntlers(){
        if(!antlers.Value)OtherHat(true);
        antlers.Value=!antlers.Value;
        hatPoll=0;
    }
    void DropAntlers(){
        if(antlerObject)Destroy(antlerObject);
        if(antlerMesh!=null)antlerMesh.Clear();
        antlerMesh=null;antlerObject=null;
    }
    void SyncAntlers(){
        if(Time.unscaledTime<hatPoll)return;
        hatPoll=Time.unscaledTime+.25f;
        try{
            bool finale=(bool)DecorCall("IsFinaleHandlingPeriod");
            if(antlers.Value && !finale && OtherHat(false))antlers.Value=false;
            if(antlerButton)antlerButton.image.color=antlers.Value?new Color(.19f,.52f,.42f):new Color(.39f,.225f,.135f);
            if(!antlers.Value || finale){if(antlerMesh!=null)DropAntlers();return;}
            if(antlerObject && antlerObject.activeInHierarchy)return;
            DropAntlers();
            foreach(var renderer in FindObjectsOfType<SkinnedMeshRenderer>()){
                if(!renderer.enabled || !renderer.sharedMesh || renderer.sharedMesh.name!="Body1")continue;
                foreach(var bone in renderer.transform.root.GetComponentsInChildren<Transform>(true))if(bone && bone.name=="Character_Head" && bone.gameObject.activeInHierarchy){
                    antlerMesh=new PenguinSuit();antlerObject=antlerMesh.MakeAntlers(bone);
                    antlerObject.layer=renderer.gameObject.layer;
                    Logger.LogInfo("Deer headwear fitted to "+bone.name);return;
                }
            }
        }catch(Exception e){Logger.LogWarning("Headwear: "+e.GetBaseException());hatPoll+=5;}
    }
    void AddAntlerButton(Type type,MethodInfo create){
        if(antlerButton)return;
        var images=type.GetField("_decorButtonImages",StaticMembers).GetValue(null) as System.Collections.IDictionary;
        if(images==null)return;
        Image last=null;
        foreach(Image item in images.Values)if(item && (!last || item.transform.GetSiblingIndex()>last.transform.GetSiblingIndex()))last=item;
        if(!last)return;
        antlerButton=(Button)create.Invoke(null,new object[]{last.transform.parent,"DeerAntlers",36f,16,"冬森鹿角",true,new Color(.39f,.225f,.135f),Color.white,new Color(.72f,.50f,.27f)});
        antlerButton.transform.SetSiblingIndex(last.transform.GetSiblingIndex()+1);
        antlerButton.onClick.AddListener(ToggleAntlers);
        Logger.LogInfo("Deer accessory slot beside "+last.name);
    }

    void Update(){
        FestivalTick();
        if(row && antlerButton && !deerStarted){
            deerStarted=true;
            string marker=Path.Combine(Path.GetDirectoryName(Info.Location),"Noel-test.once.deer");
            if(File.Exists(marker)){
                File.Delete(marker);
                ChooseSuit(10);
                if(!antlers.Value)ToggleAntlers();
                if(antlers.Value && !OtherHat(false)){
                    foreach(object item in (System.Collections.IEnumerable)DecorCall("GetAllEntries")){
                        const BindingFlags access=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                        if(!(bool)item.GetType().GetField("IsHat",access).GetValue(item))continue;
                        string key=(string)item.GetType().GetField("Key",access).GetValue(item);
                        if(!item.GetType().GetField("HatType",access).GetValue(item).ToString().Contains("Beret"))continue;
                        DecorCall("Toggle",key);
                        hatPoll=0;SyncAntlers();
                        bool hidden=!antlers.Value && (bool)DecorCall("IsEnabled",key);
                        if(!antlers.Value)ToggleAntlers();
                        else OtherHat(true);
                        Logger.LogInfo("Deer hat check "+key+" hidden="+hidden+" restored="+(antlers.Value && !OtherHat(false)));
                        break;
                    }
                }
                noelPhoto=Time.unscaledTime+8;noelDone=false;
            }
        }
        SyncAntlers();
        if(!row && Time.unscaledTime>=menuCheck){
            menuCheck=Time.unscaledTime+3;
            try{BuildPanel();}catch(Exception e){Logger.LogWarning(e.GetBaseException().Message);menuCheck+=10;}
        }
        if(tabRow && Time.unscaledTime>=menuCheck){
            menuCheck=Time.unscaledTime+1;
            if(!antlerButton){
                var injector=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume");
                AddAntlerButton(injector,injector.GetMethod("CreateTmpButton",StaticMembers));
            }
            var shoe=tabRow.transform.parent.Find("ShoeSelector");
            if(shoe && shoe.GetSiblingIndex()<tabRow.transform.GetSiblingIndex())Arrange();
        }
        if(worn && (!worn.enabled || !worn.gameObject.activeInHierarchy ||
            worn.sharedMesh!=(active==null?original:active.Mesh)))Restore();
        if(hoodie!=null)hoodie.Tick();
        if(worn){if(penguin!=null)penguin.Tick();else SyncLayers();}
        NoelFootwear();
        if(worn || Time.unscaledTime<next)return;
        next=Time.unscaledTime+.5f;
        foreach(var renderer in FindObjectsOfType<SkinnedMeshRenderer>()){
            if(!Supported(renderer) || renderer.forceRenderingOff)continue;
            try{Attach(renderer);}
            catch(Exception e){Restore();Logger.LogError(e);}
            break;
        }
    }
    void OnDisable(){DropAntlers();Restore();}
    void OnDestroy(){
        StopFestival();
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
        if(knitNet)Destroy(knitNet);
        models[9]=null; // Shares the pleated skirt.
        foreach(var group in new[]{models,legModels,cuffModels,innerModels})
        foreach(var model in group){
            if(model==null)continue;
            Destroy(model.Mesh);
            foreach(var material in model.Materials)if(material)Destroy(material);
        }
        Instance=null;
    }
}










