using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;

[BepInPlugin("local.satone.shorts","Satone shorts fitting","0.8.0")]
[BepInDependency("com.chillwithyou.changeofpacecostume")]
public sealed class SatoneShorts : BaseUnityPlugin {
    internal static SatoneShorts Instance;
    const BindingFlags StaticMembers=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly string[] BoneNames={"Hips","Spine","Spine1","LeftUpLeg","LeftLeg","LeftFoot","LeftToeBase","RightUpLeg","RightLeg","RightFoot","RightToeBase","LeftTee","LeftTee1","RightTee","RightTee1"};
    sealed class Model {
        public Mesh Mesh;
        public Material[] Materials;
    }
    readonly Model[] models=new Model[6];
    readonly string[] labels={"原装下装","暖灰短裤","炭灰百褶裙","修身牛仔短裤","企鹅连体睡衣","白蕾丝南瓜裤"};
    readonly Button[] buttons=new Button[6];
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
    PenguinSuit penguin;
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
        var previous=Config.Bind("Clothes","WarmGrayShorts",true,"Previous choice.");
        selected=Config.Bind("Clothes","BottomStyle",previous.Value?1:0,"0 jeans, 1 original shorts, 2 skirt, 3 fitted denim shorts, 4 penguin onesie, 5 lace bloomers (Tee and Polo).");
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
            models[5]=LoadModel("Bloomers","Satone lace bloomers");
            models[3]=LoadModel("Denim","Satone fitted denim shorts");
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
            if(resource=="skirt-model")BuildDrape(replacement,vertices);
            return new Model{Mesh=replacement,Materials=materials};
        }
    }
    static void BuildDrape(Mesh mesh,List<Vector3> vertices){
        for(int side=0;side<2;side++){
            var offsets=new Vector3[vertices.Count];
            for(int i=0;i<vertices.Count;i++){
                Vector3 p=vertices[i];
                float free=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.985f,.675f,p.y));
                float right=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.11f,.11f,p.x));
                float share=side==0?1-right:right;
                float thighDistance=Mathf.Abs(Mathf.Abs(p.x)-.075f);
                float height=.014f+.050f*Mathf.Sqrt(Mathf.Clamp01(1-thighDistance*thighDistance/.0042f));
                // Flatten the front pleats across each thigh. The outer panels can hang lower.
                float outside=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.122f,.169f,Mathf.Abs(p.x)));
                float rear=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.049f,.032f,p.z));
                float panel=Mathf.Max(rear,outside*.82f);
                float down=Mathf.Max(0,p.z-height)*.89f*(1-outside*.55f)+outside*.014f*(1-rear);
                // Fold the back and sides toward the underside of the lap, retaining the hem.
                float seatLift=Mathf.Max(0,.785f-p.y)*rear*.7f;
                offsets[i]=new Vector3(p.x*(.065f*panel-.035f)*free,seatLift,
                    (.044f*rear-down)*free)*share;
            }
            mesh.AddBlendShapeFrame(side==0?"Left lap":"Right lap",100,offsets,null,null);
        }
    }
    void LateUpdate(){
        if(!worn || drapeBones==null || worn.sharedMesh!=models[2].Mesh)return;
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
        if(penguin!=null){penguin.Clear();penguin=null;}
        drapeBones=null;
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
        for(int i=0;i<buttons.Length;i++)
            if(buttons[i])buttons[i].interactable=i!=selected.Value;
        if(innerRow)innerRow.SetActive(selected.Value==2);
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
        if(selected.Value==2){drapeBones=renderer.bones;TuckTop();}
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
    int FootProfile(){
        if(footwearStyle==null && Time.unscaledTime>=footwearLookup){
            footwearLookup=Time.unscaledTime+2;
            BepInEx.PluginInfo plugin;
            if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shoetryon",out plugin) && plugin.Instance)
                plugin.Instance.Config.TryGetEntry(new ConfigDefinition("Footwear","Style"),out footwearStyle);
        }
        int style=footwearStyle==null?0:footwearStyle.Value;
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
        if(selected.Value==2){
            bool added=!innerLayer;
            if(added)innerLayer=AddLayer(innerModels[innerChoice.Value]);
            if((added || layerChanged) && innerChoice.Value==0){
                var mats=(Material[])innerModels[0].Materials.Clone();
                if(profile==1)mats[0]=VeiledStripe();
                mats[2]=legLayer.sharedMaterial;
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
    void BuildPanel(){
        foreach(var scroll in Resources.FindObjectsOfTypeAll<ScrollRect>()){
            if(scroll.name!="DecorationScrollView" || !scroll.gameObject.scene.IsValid() || !scroll.content)continue;
            var host=scroll.content.Find("CostumeSection");if(!host)continue;
            var type=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume",true);
            var holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelector",38f});
            row=holder.gameObject;holder.SetAsFirstSibling();
            var create=type.GetMethod("CreateTmpButton",StaticMembers);
            try{
                for(int i=0;i<buttons.Length;i++){
                    if(i==3){holder=(Transform)type.GetMethod("CreateHorizontalRow",StaticMembers).Invoke(null,new object[]{host,"BottomSelectorMore",38f});moreBottoms=holder.gameObject;holder.SetSiblingIndex(row.transform.GetSiblingIndex()+1);}
                    int style=i;
                    var button=(Button)create.Invoke(null,new object[]{holder,"Bottom"+i,36f,16,labels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    button.onClick.AddListener(delegate{Pick(style);});
                    buttons[i]=button;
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
                Refresh();
            }catch{Destroy(row);if(moreBottoms)Destroy(moreBottoms);if(innerRow)Destroy(innerRow);row=null;innerRow=null;throw;}
            return;
        }
    }
    void Update(){
        if(!row && Time.unscaledTime>=menuCheck){
            menuCheck=Time.unscaledTime+3;
            try{BuildPanel();}catch(Exception e){Logger.LogWarning(e.GetBaseException().Message);menuCheck+=10;}
        }
        if(worn && (!worn.enabled || !worn.gameObject.activeInHierarchy ||
            worn.sharedMesh!=(active==null?original:active.Mesh)))Restore();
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
    void OnDisable(){Restore();}
    void OnDestroy(){
        Restore();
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
        Instance=null;
    }
}
