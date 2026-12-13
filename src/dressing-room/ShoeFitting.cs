using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using UnityEngine;

[BepInPlugin("local.satone.shoetryon","Satone shoe fitting","1.1.2")]
public class ShoeFitting : BaseUnityPlugin {
    SkinnedMeshRenderer source;
    Mesh sourceMesh;
    Transform[] footBones;
    static readonly int[] AutumnFeet={20,21,23,24};
    static readonly int[] SockFeet={0,1,2,3};
    readonly List<SkinnedMeshRenderer> pieces = new List<SkinnedMeshRenderer>();
    readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
    float next, panelCheck, photoAt;
    bool shot;
    BepInEx.Configuration.ConfigEntry<int> selection;
    GameObject row, secondRow, thirdRow;
    readonly UnityEngine.UI.Button[] choices=new UnityEngine.UI.Button[10];
    readonly string[] labels={"不穿鞋","玛丽珍","帆布鞋","马丁靴","凉鞋","老爹鞋","","便士乐福鞋","","\u7cfb\u5e26\u9a91\u58eb\u957f\u9774"};
    readonly string[] longLabels={"无长袜","原装黑长袜","白丝","长白袜","黑过膝袜","白过膝袜"};
    readonly string[] shortLabels={"无短袜","玛丽珍短袜","帆布鞋短袜","马丁靴短袜","泡泡袜","运动短袜","蕾丝短白袜"};
    BepInEx.Configuration.ConfigEntry<int> longSock,shortSock;
    readonly List<GameObject> sockRows=new List<GameObject>();
    readonly UnityEngine.UI.Button[] longButtons=new UnityEngine.UI.Button[6],shortButtons=new UnityEngine.UI.Button[7];
    public int SockProfile {get{return longSock.Value*10+shortSock.Value;}}
    string FootModel {get{return SockProfile==0?"Barefoot":"WhiteStockings";}}
    readonly List<SkinnedMeshRenderer> standaloneFeet=new List<SkinnedMeshRenderer>();
    Texture2D whiteWeave;
    BaseUnityPlugin bottoms;
    System.Reflection.PropertyInfo continuousLegs;
    string Folder {get{return Path.GetDirectoryName(Info.Location);}}
    static readonly string[] ModelNames={"","Pair","Canvas","Boots","SandalsWhite","Retro","WhiteStockings","Loafers","Barefoot","Rider"};
    string ModelName {get{return selection.Value==0?FootModel:ModelNames[selection.Value];}}
    BepInEx.Configuration.ConfigEntry<string> footwearDay;
    BepInEx.Configuration.ConfigEntry<bool> dailyEnabled;
    readonly System.Random random=new System.Random();
    float dailyCheck;
    static string DateKey {get{return DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);}}
    public string WornFootwear {
        get {
            int id=selection.Value;
            if(!source || !source.enabled || !source.gameObject.activeInHierarchy || source.sharedMesh!=sourceMesh || pieces.Count==0)return null;
            if(id==0 && SockProfile==0)return "裸足，没有穿鞋袜";
            string result=labels[id];
            if(longSock.Value>0)result+="，穿着"+longLabels[longSock.Value];
            if(shortSock.Value>0)result+=(longSock.Value>0?"，外面叠穿":"，穿着")+shortLabels[shortSock.Value];
            return SockProfile==0?result+"，没穿袜子":result;
        }
    }
    public bool SelfPickedToday {get{return footwearDay.Value==DateKey+" auto";}}
    bool InFittingTest(){return File.Exists(Path.Combine(Folder,"loafers.once"));}
    void Awake(){
        footwearDay=Config.Bind("Footwear","LastChoice","","Date and source of today's footwear.");
        dailyEnabled=Config.Bind("Footwear","DailyChoice",true,"Choose a different pair once each local day.");
        selection=Config.Bind("Footwear","Style",2,"0 no shoes, 1 Mary Janes, 2 canvas, 3 boots, 4 sandals, 5 retro, 7 loafers, 9 tall riding boots");
        int previous=Mathf.Clamp(selection.Value,0,9);
        longSock=Config.Bind("Footwear","LongSock",new[]{1,0,0,1,2,0,2,0,0,1}[previous],"0 off, 1 black, 2 tights, 3 white, 4 black over-knee, 5 white over-knee");
        shortSock=Config.Bind("Footwear","ShortSock",new[]{0,1,2,0,0,5,0,4,0,0}[previous],"0 off, 1 Mary Jane, 2 canvas, 3 boot, 4 slouch, 5 sport, 6 white lace");
        longSock.Value=Mathf.Clamp(longSock.Value,0,5);
        shortSock.Value=Mathf.Clamp(shortSock.Value,0,6);
        selection.Value=previous==6 || previous==8?0:previous;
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
        if(style<0 || style>=labels.Length || style==6 || style==8)return;
        Clear();
        Config.SaveOnConfigSet=false;
        try{
            selection.Value=style;
            if(!InFittingTest())footwearDay.Value=DateKey+(automatic?" auto":" manual");
            Config.Save();
        }finally{Config.SaveOnConfigSet=true;}
        next=0;shot=false;
        if(automatic)Logger.LogInfo("Daily footwear selected: "+labels[style]);
        Refresh();Logger.LogInfo("Shoe selection: "+labels[style]);
    }
    void PickSock(bool outer,int value){
        var entry=outer?shortSock:longSock;
        if(entry.Value==value)return;
        entry.Value=value;
        ApplyStyle(selection.Value,false);
    }
    void Refresh(){
        for(int i=0;i<longButtons.Length;i++)if(longButtons[i])longButtons[i].interactable=i!=longSock.Value;
        for(int i=0;i<shortButtons.Length;i++)if(shortButtons[i])shortButtons[i].interactable=i!=shortSock.Value;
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
                    if(i==6 || i==8)continue;
                    int index=i;
                    var btn=(UnityEngine.UI.Button)makeButton.Invoke(null,new object[]{holder,"Shoe"+i,36f,16,labels[i],true,new Color(.16f,.20f,.26f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                    choices[i]=btn;
                    btn.onClick.AddListener(delegate{Pick(index);});
                }
                sockRows.Clear();
                for(int group=0;group<4;group++){
                    bool outer=group>=2;
                    int start=(group%2)*3;
                    var names=outer?shortLabels:longLabels;
                    holder=(Transform)makeRow.Invoke(null,new object[]{host,"SockSelector"+group,38f});
                    sockRows.Add(holder.gameObject);
                    holder.SetSiblingIndex(row.transform.GetSiblingIndex()+3+group);
                    for(int i=start;i<(group==3?7:start+3);i++){
                        int index=i;
                        var btn=(UnityEngine.UI.Button)makeButton.Invoke(null,new object[]{holder,(outer?"ShortSock":"LongSock")+i,36f,16,names[i],true,new Color(.22f,.26f,.32f,.96f),Color.white,new Color(.40f,.52f,.59f)});
                        (outer?shortButtons:longButtons)[i]=btn;
                        btn.onClick.AddListener(delegate{PickSock(outer,index);});
                    }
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
        RestoreLeg();sockTexture=null;
        if(source && ownsSockVisibility)source.forceRenderingOff=previousVisibility;
        if(source && maskedGarment && source.sharedMesh==maskedGarment)source.sharedMesh=originalGarment;
        ownsSockVisibility=false;originalGarment=null;maskedGarment=null;
        foreach(var p in pieces) if(p){p.enabled=false;Destroy(p.gameObject);}
        foreach(var a in owned) if(a) Destroy(a);
        pieces.Clear(); standaloneFeet.Clear(); owned.Clear();source=null;sourceMesh=null;footBones=null;
    }
    void OnDestroy(){foreach(var item in sockRows)if(item)Destroy(item);Clear();if(whiteWeave)Destroy(whiteWeave);if(row)Destroy(row);if(secondRow)Destroy(secondRow);if(thirdRow)Destroy(thirdRow);}
    static Transform Unwrap(Transform t){
        return t && t.name=="Satone leg skin"?t.parent:t;
    }
    void LateUpdate(){
        if(!source || standaloneFeet.Count==0 || footBones==null)return;
        // Costume refreshes can restore the original sock renderer without replacing the mesh.
        if(ownsSockVisibility && !source.forceRenderingOff)source.forceRenderingOff=true;
        foreach(var piece in pieces){
            if(!piece || !piece.sharedMesh){Clear();next=0;return;}
            if(piece.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)continue;
            if(!piece.enabled)piece.enabled=true;
            if(!piece.gameObject.activeSelf)piece.gameObject.SetActive(true);
            if(!standaloneFeet.Contains(piece) && piece.forceRenderingOff)piece.forceRenderingOff=false;
        }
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
        if(fittedMesh && (!useContinuous || appliedLeg!=full || appliedLeg.sharedMesh!=fittedMesh))RestoreLeg();
        if(useContinuous && !appliedLeg && (SockProfile==0 || full.sharedMaterial.name.StartsWith("Ivory hosiery"))){
            appliedLeg=full;originalLeg=full.sharedMesh;originalMats=full.sharedMaterials;
            fittedMesh=Instantiate(originalLeg);fittedMesh.name=originalLeg.name;
            fittedMat=new Material(originalMats[0]);
            if(SockProfile!=0)StyleSock(fittedMesh,fittedMat);
            FitInsideShoe(fittedMesh);
            var replacements=(Material[])originalMats.Clone();
            for(int i=0;i<replacements.Length;i++)replacements[i]=fittedMat;
            full.sharedMesh=fittedMesh;full.sharedMaterials=replacements;
        }
        if(appliedLeg && appliedLeg.sharedMesh==fittedMesh && appliedLeg.sharedMaterial!=fittedMat){
            var corrected=(Material[])originalMats.Clone();
            for(int i=0;i<corrected.Length;i++)corrected[i]=fittedMat;
            appliedLeg.sharedMaterials=corrected;
        }
        foreach(var foot in standaloneFeet)
            if(foot && foot.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)foot.forceRenderingOff=useContinuous;
    }
    SkinnedMeshRenderer appliedLeg;
    Mesh originalLeg,fittedMesh;
    Material[] originalMats;
    Material fittedMat;
    Texture2D sockTexture;
    void RestoreLeg(){
        if(appliedLeg && appliedLeg.sharedMesh==fittedMesh){
            appliedLeg.sharedMesh=originalLeg;
            appliedLeg.sharedMaterials=originalMats;
        }
        if(fittedMesh)Destroy(fittedMesh);
        if(fittedMat)Destroy(fittedMat);
        appliedLeg=null;originalLeg=null;originalMats=null;
    }
    // Shape the exposed sock in bind space. Fade corrections out before the shin.
    static void ShapeSockFoot(Mesh mesh){
        var points=mesh.vertices;
        for(int i=0;i<points.Length;i++){
            var p=points[i];
            if(p.y>=.105f)continue;
            float fore=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,.139f,p.z));
            float heel=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,-.020f,p.z));
            float sole=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.016f,.002f,p.y));
            float arch=Mathf.Exp(-Mathf.Pow((p.z-.065f)/.043f,2));
            float toe=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.154f,.202f,p.z));
            float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.105f,.038f,p.y));
            float center=Mathf.Sign(p.x)*.066f;
            // Give the ball a rounded cross-section and lift the toe tip off the sole.
            p.x=center+(p.x-center)*(1-fade*(.045f+.10f*arch+.075f*heel));
            p.z-=fade*(.134f*Mathf.Max(0,p.z-.006f)+heel*.004f*Mathf.Sin(Mathf.PI*Mathf.Clamp01(p.y/.065f)));
            p.y+=fade*(fore*(p.y-.001f)*.59f+toe*.004f+sole*arch*.005f);
            // Blend the dorsal surface onto a continuous arch, leaving the sole and toe cap intact.
            float span=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.034f,.053f,p.z))
                      *Mathf.SmoothStep(0,1,Mathf.InverseLerp(.163f,.132f,p.z));
            float lateral=Mathf.Abs(p.x-center);
            float crown=.030f+.050f*Mathf.Exp(-20f*(p.z-.041f));
            float upper=Mathf.SmoothStep(0,1,Mathf.InverseLerp(crown-.019f,crown-.004f,p.y));
            float middle=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.029f,.011f,lateral));
            p.y=Mathf.Lerp(p.y,crown-13f*lateral*lateral,span*upper*middle);
            points[i]=p;
        }
        mesh.vertices=points;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }
    void FitInsideShoe(Mesh mesh){
        if(selection.Value==0){
            if(SockProfile!=0)ShapeSockFoot(mesh);
            return;
        }
        if(selection.Value==4)return;
        var points=mesh.vertices;
        for(int i=0;i<points.Length;i++){
            Vector3 p=points[i];
            if(p.y>=.097f)continue;
            float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.097f,.036f,p.y));
            float waist=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.060f,.123f,p.z));
            float cx=Mathf.Sign(p.x)*.066f;
            p.x=cx+(p.x-cx)*(1-t*(.12f+.21f*waist));
            p.y=Mathf.Lerp(p.y,.011f+(p.y-.011f)*.81f,t);
            points[i]=p;
        }
        mesh.vertices=points;
        mesh.RecalculateBounds();
    }
    float SlouchFold(float y,float angle,float side,float top){
        // Fold spacing narrows toward the instep, with tilted ridges and a rolled cuff.
        float start=selection.Value==3?.161f:selection.Value==2?.112f:
            selection.Value==5?.075f:selection.Value==4?.089f:selection.Value==0?.027f:.050f;
        float rise=Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,start+.043f,y));
        float ankle=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.038f,.123f,y));
        float u=(y-.055f)*Mathf.PI*2;
        float phase=u*(51-65*(y-.055f))+.95f*Mathf.Sin(2*angle+19*y+side*.45f)
                    +.62f*Mathf.Sin(angle-35*y)+.28f*Mathf.Sin(4*angle+10*y);
        float roll=.5f+.5f*Mathf.Cos(phase+.25f*Mathf.Sin(phase));
        float width=(.0048f+.013f*ankle)*(.46f+.78f*roll+.11f*Mathf.Cos(3*angle+29*y));
        float band=Mathf.SmoothStep(0,1,Mathf.InverseLerp(top-.024f,top-.009f,y));
        float rim=.0052f+.0007f*Mathf.Cos(20*angle);
        return Mathf.Lerp(width,rim,band)*rise*Mathf.SmoothStep(0,1,Mathf.InverseLerp(top,top-.005f,y));
    }
    void StyleSock(Mesh mesh, Material mat){
        int outer=shortSock.Value,inner=longSock.Value;
        if(inner==2 && outer==0)return;
        float top=new float[]{0,.158f,.185f,.224f,.235f,.164f,.180f}[outer];
        float knee=inner>=4?.628f:.381f;
        if(!sockTexture){
            int width=outer==6?256:32;
            sockTexture=new Texture2D(width,1024,TextureFormat.RGBA32,true);
            owned.Add(sockTexture);
            sockTexture.wrapMode=TextureWrapMode.Clamp;
            Color cotton=new Color[]{Color.white,new Color(.99f,.93f,.84f),new Color(.97f,.96f,.91f),new Color(.81f,.79f,.76f),new Color(1,.965f,.88f),Color.white,new Color(1,.99f,.965f)}[outer];
            Color skin=new Color(.93f,.756f,.68f);
            var pixels=new Color32[width*1024];
            for(int j=0;j<1024;j++){
                float y=j/1023f;
                bool cuff=y<top;
                bool tall=(inner==1 || inner>=3) && y<knee;
                Color c=cuff?cotton:tall?(inner==1 || inner==4?new Color(.10f,.125f,.17f):new Color(.98f,.975f,.95f)):inner==2?new Color(.985f,.988f,.995f):skin;
                float edge=(cuff?top:knee)-y;
                for(int i=0;i<width;i++){
                    float shade=1;
                    if(cuff || tall){
                        if(edge<.016f)shade=.91f+.04f*Mathf.Cos(i*2.4f);
                        if(edge<.003f)shade=1;
                        if(outer==5 && cuff && Mathf.Abs(edge-.019f)<.002f)shade=.65f;

                    }
                    var col=c*shade;
                    if(outer==6 && Mathf.Abs(y-top)<.017f){
                        float phase=2*Mathf.PI*12*(i+.5f)/width;
                        float scallop=.006f*Mathf.Cos(phase);
                        float h=y-top;
                        var under=tall?(inner==1 || inner==4?new Color(.10f,.125f,.17f):Color.white):inner==2?Color.white:skin;
                        bool eyelet=Mathf.Pow(Mathf.Sin(phase*.5f)/.55f,2)+Mathf.Pow((h+.002f)/.004f,2)<1;
                        if(h>.007f+scallop || eyelet)col=under;
                        else if(Mathf.Abs(h+.012f)<.0015f || Mathf.Abs(h-.005f-scallop)<.0013f)col=new Color(.82f,.80f,.78f);
                        else col=Color.white;
                    }
                    col.a=1;pixels[j*width+i]=col;
                }
            }
            sockTexture.SetPixels32(pixels);sockTexture.Apply(true,true);
        }
        var v=mesh.vertices;var uv=new Vector2[v.Length];
        for(int i=0;i<v.Length;i++){
            float y=v[i].y;
            float x=Mathf.Abs(v[i].x)-.066f,z=v[i].z+.005f;
            float a=Mathf.Atan2(x,z);
            uv[i]=new Vector2(.5f+a/(Mathf.PI*2),y);
            float extra=0;
            if(outer==4 && y<top)extra=SlouchFold(y,a,Mathf.Sign(v[i].x),top);
            else if(y>.103f && y<top){
                extra=.0018f+.0013f*Mathf.Cos(y*190+a*.3f);

                extra*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.103f,.14f,y));
                if(top-y<.014f)extra=.003f+.0006f*Mathf.Cos(24*a);
                if(selection.Value==3 && y<.177f)extra*=Mathf.InverseLerp(.165f,.177f,y);
            }
            if(outer==6 && y>.158f && y<.196f){
                float hem=top+.007f+.006f*Mathf.Cos(12*a);
                float flare=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.158f,.18f,y));
                extra=(.002f+flare*(.005f+.0025f*Mathf.Cos(12*a)))*Mathf.SmoothStep(0,1,Mathf.InverseLerp(hem+.002f,hem-.002f,y));
            }
            if((inner==1 || inner>=3) && y>knee-.018f && y<knee)extra=.0018f;
            if(selection.Value==9)extra*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.440f,.457f,y));
            v[i].x+=Mathf.Sign(v[i].x)*extra*Mathf.Sin(a);
            v[i].z+=extra*Mathf.Cos(a);
        }
        mesh.vertices=v;mesh.uv=uv;mesh.RecalculateBounds();
        if(outer==4 || outer==6 || inner>=4)mesh.RecalculateNormals();
        mat.color=Color.white;
        mat.SetTexture(mat.HasProperty("_BaseMap")?"_BaseMap":"_MainTex",sockTexture);
        if(mat.HasProperty("_EmissionColor"))mat.SetColor("_EmissionColor",Color.black);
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
        source=r;sourceMesh=template;footBones=mapped;
        if(selection.Value!=0)LoadParts(r,mapped,ModelName,false);
        LoadParts(r,mapped,FootModel,true);
        MaskSocks(r);
        Logger.LogInfo("Fitted "+labels[selection.Value]+" / "+longLabels[longSock.Value]+" / "+shortLabels[shortSock.Value]);
    }
    void LoadParts(SkinnedMeshRenderer r,Transform[] mapped,string model,bool feet){
        using(var fit=new BinaryReader(File.OpenRead(Path.Combine(Folder,(model=="Pair"?"Autumn":model)+".fit")))){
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

        using(var br=new BinaryReader(File.OpenRead(Path.Combine(Folder,model+".meshbin")))){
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
                if(!feet && (name.EndsWith("_Cotton_sock") || name.EndsWith("_White_hosiery")))continue;
                var m=new Mesh(); owned.Add(m); m.name=name; m.vertices=v;m.triangles=tris;m.boneWeights=w;m.bindposes=poses;m.RecalculateNormals();m.RecalculateBounds();
                var mat=new Material(shader);owned.Add(mat); mat.color=color;
                if(mat.HasProperty("_EmissionColor")){mat.EnableKeyword("_EMISSION");mat.SetColor("_EmissionColor",color.linear*.065f);} if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",color);
                mat.SetFloat("_Smoothness",name.Contains("White_hosiery")?.09f:name.Contains("sock")?.12f:.36f);
                if(model=="Rider"){
                    bool hardware=name.Contains("hardware") || name.Contains("eyelets") || name.Contains("pin");
                    if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",hardware?.52f:0);
                    mat.SetFloat("_Smoothness",hardware?.49f:name.Contains("laces")?.13f:.31f);
                }
                if(name.EndsWith("_Bare_foot"))FinishSkin(v,m,mat,color);
                if(name.Contains("_Nail_"))FinishNail(v,m,mat,color);
                if(name.EndsWith("_White_hosiery")){
                    if(!whiteWeave)whiteWeave=WhiteHosieryMaterial.CreateWeave();
                    WhiteHosieryMaterial.Apply(m,mat,v,whiteWeave);StyleSock(m,mat);
                }
                if(feet)FitInsideShoe(m);
                var go=new GameObject("Fitting "+name);go.layer=r.gameObject.layer;go.transform.SetParent(r.transform,false);
                var p=go.AddComponent<SkinnedMeshRenderer>(); pieces.Add(p);p.sharedMesh=m;p.sharedMaterial=mat;p.bones=mapped;p.rootBone=r.rootBone;p.localBounds=r.localBounds;p.updateWhenOffscreen=true;
                if(name.EndsWith("_Bare_foot") || name.EndsWith("_White_hosiery"))standaloneFeet.Add(p);
            }
        }
        }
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
            if(selection.Value==0 && SockProfile!=0){
                var across=footBones[1].position-footBones[3].position;
                across.y=0;
                if(across.sqrMagnitude>.001f)delta=Quaternion.AngleAxis(18,Vector3.up)*across;
            }
            delta.y=delta.magnitude*.11f;cam.transform.position=bounds.center+delta.normalized*(bounds.size.magnitude*1.25f);
            cam.transform.LookAt(bounds.center);cam.orthographic=true;cam.orthographicSize=bounds.size.magnitude*.55f;
            cam.nearClipPlane=.003f;cam.farClipPlane=20;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.56f,.54f,.55f);cam.targetTexture=rt;
            cam.Render();RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,1000,850),0,0);image.Apply();
            File.WriteAllBytes(Path.Combine(Folder,(selection.Value==1?"MaryJanes":ModelName)+"-in-game.png"),image.EncodeToPNG());Logger.LogInfo("Fitting photograph captured");
        }finally{RenderTexture.active=prior;cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);Destroy(image);Destroy(tmp);Destroy(camGo);}
    }
}













