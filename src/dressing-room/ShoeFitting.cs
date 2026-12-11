using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using UnityEngine;

[BepInPlugin("local.satone.shoetryon","Satone shoe fitting","0.9.1")]
public class ShoeFitting : BaseUnityPlugin {
    SkinnedMeshRenderer source;
    Mesh sourceMesh;
    Transform[] footBones;
    static readonly int[] AutumnFeet={20,21,23,24};
    static readonly int[] SockFeet={0,1,2,3};
    readonly List<SkinnedMeshRenderer> pieces = new List<SkinnedMeshRenderer>();
    readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
    float next, panelCheck, photoAt;
    bool shot; int lastStyle=2;
    BepInEx.Configuration.ConfigEntry<int> selection;
    GameObject row, secondRow, thirdRow;
    readonly UnityEngine.UI.Button[] choices=new UnityEngine.UI.Button[9];
    readonly string[] labels={"原装","玛丽珍","帆布鞋","马丁靴","凉鞋＋白丝","老爹鞋","白丝","便士乐福鞋","裸足"};
    readonly List<SkinnedMeshRenderer> standaloneFeet=new List<SkinnedMeshRenderer>();
    Texture2D whiteWeave;
    BaseUnityPlugin bottoms;
    System.Reflection.PropertyInfo continuousLegs;
    string Folder {get{return Path.GetDirectoryName(Info.Location);}}
    static readonly string[] ModelNames={"","Pair","Canvas","Boots","SandalsWhite","Retro","WhiteStockings","Loafers","Barefoot"};
    string ModelName {get{return ModelNames[selection.Value];}}
    BepInEx.Configuration.ConfigEntry<string> footwearDay;
    BepInEx.Configuration.ConfigEntry<bool> dailyEnabled;
    readonly System.Random random=new System.Random();
    float dailyCheck;
    static string DateKey {get{return DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);}}
    public string WornFootwear {
        get {
            int id=selection.Value;
            if(id<0 || id>=descriptions.Length)return null;
            if(id!=0 && (!source || !source.enabled || !source.gameObject.activeInHierarchy || source.sharedMesh!=sourceMesh || pieces.Count==0))return null;
            return descriptions[id];
        }
    }
    static readonly string[] descriptions={"原装鞋袜","深棕玛丽珍鞋配米白短袜","炭黑高帮帆布鞋配米白针织短袜","暖炭黑系带短靴，搭配当前服装的原装袜","米白厚底凉鞋配象牙白丝袜","奶白、灰粉和灰紫拼接的厚底运动鞋配白袜","象牙白丝袜，没有穿鞋","深巧克力棕圆头便士乐福鞋配米白泡泡堆堆袜，鞋面有开缝横带和围裙式走线","裸足，没有穿鞋袜"};
    public bool SelfPickedToday {get{return footwearDay.Value==DateKey+" auto";}}
    bool InFittingTest(){return File.Exists(Path.Combine(Folder,"loafers.once"));}
    void Awake(){
        footwearDay=Config.Bind("Footwear","LastChoice","","Date and source of today's footwear.");
        dailyEnabled=Config.Bind("Footwear","DailyChoice",true,"Choose a different pair once each local day.");
        selection=Config.Bind("Footwear","Style",2,"0 original, 1 Mary Janes, 2 canvas, 3 boots, 4 sandals with stockings, 5 retro sneakers, 6 stockings, 7 loafers, 8 bare feet");
        if(selection.Value<0 || selection.Value>=ModelNames.Length)selection.Value=0;
    }
    void Pick(int style){ApplyStyle(style,false);}
    void DailyPick(){
        if(Time.unscaledTime<dailyCheck || !row)return;
        dailyCheck=Time.unscaledTime+1;
        if(!dailyEnabled.Value || footwearDay.Value.StartsWith(DateKey+" ") || InFittingTest())return;
        var options=new List<int>();
        for(int i=1;i<ModelNames.Length;i++){
            if(i==6 || i==8 || i==selection.Value)continue;
            if(File.Exists(Path.Combine(Folder,ModelNames[i]+".meshbin")) && File.Exists(Path.Combine(Folder,(i==1?"Autumn":ModelNames[i])+".fit")))options.Add(i);
        }
        if(options.Count>0){int choice=footwearDay.Value.Length==0 && options.Contains(7)?7:options[random.Next(options.Count)]; ApplyStyle(choice,true);}
    }
    void ApplyStyle(int style,bool automatic){
        if(style<0 || style>=labels.Length)return;
        Clear();
        Config.SaveOnConfigSet=false;
        try{
            selection.Value=style;
            if(!InFittingTest())footwearDay.Value=DateKey+(automatic?" auto":" manual");
            Config.Save();
        }finally{Config.SaveOnConfigSet=true;}
        next=0;shot=false;
        if(automatic)Logger.LogInfo("Daily footwear selected: "+descriptions[style]);
        Refresh();Logger.LogInfo("Shoe selection: "+labels[style]);
    }
    void Refresh(){
        for(int i=0;i<choices.Length;i++)if(choices[i])choices[i].interactable=(i!=selection.Value);
    }
    void BuildPanel(){
        foreach(var scroll in Resources.FindObjectsOfTypeAll<UnityEngine.UI.ScrollRect>()){
            if(scroll.name!="DecorationScrollView" || !scroll.gameObject.scene.IsValid() || !scroll.content)continue;
            Transform host=scroll.content.Find("CostumeSection");
            if(!host)continue;
            var uiType=Type.GetType("ChangeOfPaceCostume.CostumeButtonsInjector, ChangeOfPaceCostume");
            var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
            var makeRow=uiType.GetMethod("CreateHorizontalRow",flags);
            var makeButton=uiType.GetMethod("CreateTmpButton",flags);
            var holder=(Transform)makeRow.Invoke(null,new object[]{host,"ShoeSelector",38f});
            row=holder.gameObject;
            holder.SetAsFirstSibling();
            try {
                for(int i=0;i<labels.Length;i++){
                    if(i==3 || i==6){
                        holder=(Transform)makeRow.Invoke(null,new object[]{host,i==3?"ShoeSelectorMore":"ShoeSelectorLast",38f});
                        if(i==3)secondRow=holder.gameObject;
                        else thirdRow=holder.gameObject;
                        holder.SetSiblingIndex(row.transform.GetSiblingIndex()+i/3);
                    }
                    int index=i;
                    var btn=(UnityEngine.UI.Button)makeButton.Invoke(null,new object[]{holder,"Shoe"+i,36f,16,labels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    choices[i]=btn;
                    btn.onClick.AddListener(delegate{Pick(index);});
                }
                Refresh();
                Logger.LogInfo("Shoe selector ready: "+scroll.name+"/"+host.name);
            }catch{Destroy(row);if(secondRow)Destroy(secondRow);if(thirdRow)Destroy(thirdRow);row=null;throw;}
            return;
        }
    }
    void Update(){
        if(!row && Time.unscaledTime>=panelCheck){
            panelCheck=Time.unscaledTime+3;
            try{BuildPanel();}catch(Exception e){Logger.LogWarning("Shoe panel: "+e.GetBaseException().Message);panelCheck+=15;}
        }
        DailyPick();
        if(Input.GetKeyDown(KeyCode.F9)){if(selection.Value!=0)lastStyle=selection.Value; Pick(selection.Value==0?lastStyle:0);}
        if(selection.Value==0)return;
        if(source && (!source.enabled || !source.gameObject.activeInHierarchy || source.sharedMesh!=sourceMesh)){
            Clear();next=0;
        }
        if(Time.unscaledTime>=next){
            next=Time.unscaledTime+.4f;
            if(source && !SameRig(source))Clear();
            if(!source){
                Clear();
                foreach(var r in FindObjectsOfType<SkinnedMeshRenderer>()){
                    if(!r.enabled || FootSlots(r)==null)continue;
                    try{Attach(r);photoAt=Time.unscaledTime+2;}catch(Exception e){Clear();Logger.LogWarning(e.Message);next+=2;}
                    if(source)break;
                }
            }
        }
        if(!shot && source && Camera.main && Time.unscaledTime>=photoAt){
            try{Photo();shot=true;}catch(Exception e){Logger.LogWarning(e.Message);photoAt+=10;}
        }
    }
    static int[] FootSlots(SkinnedMeshRenderer renderer){
        if(!renderer.sharedMesh)return null;
        switch(renderer.sharedMesh.name){
            case "Autumn":return AutumnFeet;
            case "Socks":return SockFeet;
            default:return null;
        }
    }
    bool SameRig(SkinnedMeshRenderer renderer){
        var slots=FootSlots(renderer);
        if(slots==null || footBones==null)return false;
        var bones=renderer.bones;
        for(int i=0;i<4;i++)if(slots[i]>=bones.Length || !footBones[i] || bones[slots[i]]!=footBones[i])return false;
        return true;
    }
    // Fit files use the Autumn vertex weights. Only these four slots have nonzero influences.
    static int FootIndex(int slot,float weight){
        if(weight==0)return 0;
        int index=Array.IndexOf(AutumnFeet,slot);
        if(index<0)throw new InvalidDataException("Unexpected leg influence "+slot);
        return index;
    }
    Mesh originalGarment, maskedGarment;
    bool ownsSockVisibility, previousVisibility;
    void MaskSocks(SkinnedMeshRenderer renderer){
        if(renderer.sharedMesh.name=="Socks"){
            previousVisibility=renderer.forceRenderingOff;
            ownsSockVisibility=true;
            renderer.forceRenderingOff=true;
            return;
        }
        var original=renderer.sharedMesh;
        if(original.vertexCount!=6297 || original.subMeshCount!=1 || original.GetIndexCount(0)!=30924)
            throw new InvalidDataException("Autumn garment does not match the measured sock index range");
        var copy=Instantiate(original);
        owned.Add(copy);
        var desc=copy.GetSubMesh(0);
        // The first two connected components are the two 458-triangle socks.
        desc.indexStart+=916*3;
        desc.indexCount-=916*3;
        copy.SetSubMesh(0,desc,UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds |
                               UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices);
        if(copy.GetIndexCount(0)!=(10308-916)*3)throw new InvalidDataException("Sock mask was not applied");
        copy.name=original.name;
        originalGarment=original;maskedGarment=copy;renderer.sharedMesh=copy;sourceMesh=copy;
    }
    void Clear(){
        if(source && ownsSockVisibility)source.forceRenderingOff=previousVisibility;
        if(source && maskedGarment && source.sharedMesh==maskedGarment)source.sharedMesh=originalGarment;
        ownsSockVisibility=false;originalGarment=null;maskedGarment=null;
        foreach(var p in pieces) if(p){p.enabled=false;Destroy(p.gameObject);}
        foreach(var a in owned) if(a) Destroy(a);
        pieces.Clear(); standaloneFeet.Clear(); owned.Clear();source=null;sourceMesh=null;footBones=null;
    }
    void OnDestroy(){Clear();if(whiteWeave)Destroy(whiteWeave);if(row)Destroy(row);if(secondRow)Destroy(secondRow);if(thirdRow)Destroy(thirdRow);}
    static Transform Unwrap(Transform t){
        return t && t.name=="Satone leg skin"?t.parent:t;
    }
    void LateUpdate(){
        if(standaloneFeet.Count==0 || footBones==null)return;
        if(!bottoms){
            BepInEx.PluginInfo plugin;
            if(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shorts",out plugin) && plugin.Instance){
                bottoms=plugin.Instance;
                continuousLegs=bottoms.GetType().GetProperty("ContinuousLegLayer");
            }
        }
        var full=bottoms && continuousLegs!=null ? continuousLegs.GetValue(bottoms,null) as SkinnedMeshRenderer : null;
        bool useContinuous=false;
        if(full){
            var bones=full.bones;
            useContinuous=bones.Length==15 && Unwrap(bones[4])==Unwrap(footBones[0]) &&
                          Unwrap(bones[8])==Unwrap(footBones[2]);
        }
        foreach(var foot in standaloneFeet)
            if(foot)foot.forceRenderingOff=useContinuous;
    }
    void Attach(SkinnedMeshRenderer r) {
        var template=r.sharedMesh;
        var slots=FootSlots(r);
        var bones=r.bones;
        var mapped=new Transform[4];
        for(int i=0;i<4;i++){
            if(slots[i]>=bones.Length || !bones[slots[i]])throw new InvalidDataException("Missing foot bone on "+r.name);
            mapped[i]=bones[slots[i]];
        }
        using(var fit=new BinaryReader(File.OpenRead(Path.Combine(Folder,(selection.Value==1?"Autumn":ModelName)+".fit")))){
        int nb=fit.ReadInt32();
        if(nb!=25)throw new InvalidDataException("Unexpected shoe bind-pose count");
        var poses=new Matrix4x4[4];
        for(int b=0;b<nb;b++){
            var pose=new Matrix4x4();
            for(int i=0;i<4;i++)for(int j=0;j<4;j++)pose[i,j]=fit.ReadSingle();
            int mappedIndex=Array.IndexOf(AutumnFeet,b);
            if(mappedIndex>=0)poses[mappedIndex]=pose;
        }
        var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if(!shader) throw new Exception("No supported material");
        source=r;sourceMesh=template;footBones=mapped;
        using(var br=new BinaryReader(File.OpenRead(Path.Combine(Folder,ModelName+".meshbin")))){
            int count=br.ReadInt32();
            for(int k=0;k<count;k++){
                string name=Encoding.ASCII.GetString(br.ReadBytes(br.ReadByte()));
                var color=new Color(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                int n=br.ReadInt32(); var v=new Vector3[n]; var w=new BoneWeight[n];
                for(int i=0;i<n;i++){
                    v[i]=new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                    w[i]=new BoneWeight{boneIndex0=fit.ReadInt32(),boneIndex1=fit.ReadInt32(),boneIndex2=fit.ReadInt32(),boneIndex3=fit.ReadInt32(),weight0=fit.ReadSingle(),weight1=fit.ReadSingle(),weight2=fit.ReadSingle(),weight3=fit.ReadSingle()};
                    var weight=w[i];
                    weight.boneIndex0=FootIndex(weight.boneIndex0,weight.weight0);
                    weight.boneIndex1=FootIndex(weight.boneIndex1,weight.weight1);
                    weight.boneIndex2=FootIndex(weight.boneIndex2,weight.weight2);
                    weight.boneIndex3=FootIndex(weight.boneIndex3,weight.weight3);
                    w[i]=weight;
                }
                int[] tris=new int[br.ReadInt32()]; for(int i=0;i<tris.Length;i++) tris[i]=br.ReadInt32();
                var m=new Mesh(); owned.Add(m); m.name=name; m.vertices=v;m.triangles=tris;m.boneWeights=w;m.bindposes=poses;m.RecalculateNormals();m.RecalculateBounds();
                var mat=new Material(shader);owned.Add(mat); mat.color=color;
                if(mat.HasProperty("_EmissionColor")){mat.EnableKeyword("_EMISSION");mat.SetColor("_EmissionColor",color.linear*.065f);} if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",color);
                mat.SetFloat("_Smoothness",name.Contains("White_hosiery")?.09f:name.Contains("sock")?.12f:.36f);
                if(name.EndsWith("_Bare_foot"))FinishSkin(v,m,mat,color);
                if(name.Contains("_Nail_"))FinishNail(v,m,mat,color);
                if(name.EndsWith("_White_hosiery")){
                    if(!whiteWeave)whiteWeave=WhiteHosieryMaterial.CreateWeave();
                    WhiteHosieryMaterial.Apply(m,mat,v,whiteWeave);
                }
                var go=new GameObject("Fitting "+name);go.layer=r.gameObject.layer;go.transform.SetParent(r.transform,false);
                var p=go.AddComponent<SkinnedMeshRenderer>(); pieces.Add(p);p.sharedMesh=m;p.sharedMaterial=mat;p.bones=mapped;p.rootBone=r.rootBone;p.localBounds=r.localBounds;p.updateWhenOffscreen=true;
                if(name.EndsWith("_Bare_foot") || name.EndsWith("_White_hosiery"))standaloneFeet.Add(p);
            }
        }
        } if(selection.Value==4 || selection.Value==6 || selection.Value==8)MaskSocks(r); Logger.LogInfo("Fitted "+pieces.Count+" parts to "+r.name+" / "+template.name);
    }
    // Map heel, toe and ball warmth in rest-pose coordinates on both mirrored feet.
    static float Pad(float x,float q,float cx,float cq,float width,float length){
        float a=(x-cx)/width,b=(q-cq)/length;
        return Mathf.Exp(-a*a-b*b);
    }
    void FinishSkin(Vector3[] vertices,Mesh mesh,Material material,Color skinColor){
        var uv=new Vector2[vertices.Length];
        for(int i=0;i<uv.Length;i++){
            var p=vertices[i]*1000f;
            float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(22,77,p.y));
            uv[i]=new Vector2(Mathf.Abs(p.x)/128f,Mathf.Lerp((p.z+64)/288f,.995f,fade));
        }
        mesh.uv=uv;
        var tex=new Texture2D(96,160,TextureFormat.RGBA32,false);owned.Add(tex);tex.wrapMode=TextureWrapMode.Clamp;
        var pixels=new Color32[96*160];
        for(int j=0;j<160;j++)for(int i=0;i<96;i++){
            float x=(i+.5f)*128/96,q=(j+.5f)*288/160-64;
            float warmth=.52f*Pad(x,q,65,-12,28,23)+.38f*Pad(x,q,62,139,39,23)+.64f*Pad(x,q,62,188,49,20);
            warmth*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(204,220,q));
            pixels[j*96+i]=Color.Lerp(skinColor,new Color(skinColor.r,skinColor.g*.84f,skinColor.b*.81f),warmth);
        }
        tex.SetPixels32(pixels);tex.Apply(false,true);
        material.color=Color.white;
        if(material.HasProperty("_MainTex"))material.SetTexture("_MainTex",tex);
        if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",tex);
        if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",Color.white);
    }
    // Tint the distal nail edge using a small shared-format ramp in toe-local coordinates.
    void FinishNail(Vector3[] vertices, Mesh mesh, Material material, Color nail){
        float front=float.MinValue,back=float.MaxValue,lo=float.MaxValue,hi=float.MinValue;
        foreach(var v in vertices){front=Mathf.Max(front,v.z);back=Mathf.Min(back,v.z);lo=Mathf.Min(lo,v.x);hi=Mathf.Max(hi,v.x);}
        var uv=new Vector2[vertices.Length];
        for(int i=0;i<uv.Length;i++){
            float side=2*Mathf.InverseLerp(lo,hi,vertices[i].x)-1;
            uv[i]=new Vector2(Mathf.Clamp01(Mathf.InverseLerp(back,front,vertices[i].z)+.15f*side*side),.5f);
        }
        mesh.uv=uv;
        var ramp=new Texture2D(64,1,TextureFormat.RGBA32,false);owned.Add(ramp);
        ramp.wrapMode=TextureWrapMode.Clamp;
        for(int i=0;i<64;i++){float t=i/63f; ramp.SetPixel(i,0,Color.Lerp(nail,new Color(.99f,.88f,.83f),Mathf.SmoothStep(0,1,Mathf.InverseLerp(.83f,.93f,t))));}
        ramp.Apply(false,true);material.color=Color.white;
        if(material.HasProperty("_MainTex"))material.SetTexture("_MainTex",ramp);
        if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",ramp);
        if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",Color.white);
        if(material.HasProperty("_Smoothness"))material.SetFloat("_Smoothness",.46f);
    }
    void Photo(){
        var camGo=new GameObject("Temporary fitting camera");var cam=camGo.AddComponent<Camera>();cam.enabled=false;
        var rt=RenderTexture.GetTemporary(1000,850,24);var prior=RenderTexture.active;
        var tmp=new Mesh();var image=new Texture2D(1000,850,TextureFormat.RGB24,false);
        try{
            Bounds bounds=new Bounds();bool first=true;
            foreach(var p in pieces){ p.BakeMesh(tmp); foreach(var v in tmp.vertices){var point=p.transform.TransformPoint(v);if(first){bounds=new Bounds(point,Vector3.zero);first=false;}else bounds.Encapsulate(point);} }
            Vector3 delta=Camera.main.transform.position-bounds.center;
            delta.y=delta.magnitude*.11f;cam.transform.position=bounds.center+delta.normalized*(bounds.size.magnitude*1.25f);
            cam.transform.LookAt(bounds.center);cam.orthographic=true;cam.orthographicSize=bounds.size.magnitude*.55f;
            cam.nearClipPlane=.003f;cam.farClipPlane=20;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.56f,.54f,.55f);cam.targetTexture=rt;
            cam.Render();RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,1000,850),0,0);image.Apply();
            File.WriteAllBytes(Path.Combine(Folder,(selection.Value==1?"MaryJanes":ModelName)+"-in-game.png"),image.EncodeToPNG());Logger.LogInfo("Fitting photograph captured");
        }finally{RenderTexture.active=prior;cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);Destroy(image);Destroy(tmp);Destroy(camGo);}
    }
}
