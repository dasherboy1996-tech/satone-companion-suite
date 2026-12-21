using System;
using System.Collections.Generic;
using System.Reflection;

using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;
using HarmonyLib;
using Bulbul;
using Skin=Bulbul.CostumeChangeService.CostumeSkinType;

public sealed partial class SatoneShorts {
 Harmony festival;
 ConfigEntry<string>[] looks=new ConfigEntry<string>[5];
 ConfigEntry<bool> autoDress,study,savedShoes;
 ConfigEntry<int> pin,baseLook;
 bool preserveShoes,synced;
 readonly List<GameObject> rackRows=new List<GameObject>();
 readonly Button[] wear=new Button[5],save=new Button[5];
 Button autoButton;
 float due,confirmUntil;
 int confirming=-1;
 Type locationType,injector;
 HeroineActivityService lastActivity;
 HeroineScheduleGenerator lastSchedule;
 static BaseUnityPlugin Plugin(string id){
  PluginInfo p;
  return BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(id,out p)?p.Instance:null;
 }
 void Hook(Type type,string name,string handler,bool before=false){
  if(type==null)return;
  var m=AccessTools.Method(type,name);
  if(m==null){Logger.LogWarning("Missing "+name);return;}
  var h=new HarmonyMethod(typeof(SatoneShorts),handler);
  try{festival.Patch(m,before?h:null,before?null:h);}
  catch(Exception e){Logger.LogError(name+" "+e);}
 }
 void SetupFestival(){
  for(int i=0;i<5;i++)looks[i]=Config.Bind("Rack","Look"+(i+1),"","Saved outfit");
  savedShoes=Config.Bind("Rack","CustomSuitShoes",false,"Keep custom footwear with a saved suit");
  preserveShoes=savedShoes.Value;
  autoDress=Config.Bind("Rack","Automatic",false,"Allow daily outfits and shoes");
  baseLook=Config.Bind("Rack","BaseSkin",-1,"Last chosen base");
  pin=Config.Bind("Place","Pinned",-1,"-1 random, 0 desk, 1 bed, 2 stairs");
  study=Config.Bind("Place","StudyTogether",true,"Match work timer in My Pace");
  festival=new Harmony("local.satone.shorts.festival");
  locationType=AccessTools.TypeByName("SatoneLocationSwitch");
  injector=AccessTools.TypeByName("ChangeOfPaceCostume.CostumeButtonsInjector");
  var shoes=AccessTools.TypeByName("ShoeFitting");
  Hook(shoes,"FitInsideShoe","CoverShoe");
  Hook(shoes,"LoadParts","MatchBones",true);
  Hook(shoes,"DailyPick","AllowDaily",true);
  if(Plugin("local.satone.wardrobe"))Hook(AccessTools.TypeByName("DailyWardrobe"),"Tick","AllowDaily",true);
  Hook(injector,"OnSkinButtonClicked","Remember");
  Hook(AccessTools.TypeByName("ChangeOfPaceCostume.ModSaveData"),"GetPermanentSkin","KeepLook");
  Hook(locationType,"DrawPanel","PanelExtra");
  Hook(locationType,"RequestSwitch","MovePin");
  Hook(typeof(HeroineActivityService),"get_Current","Working");
  Hook(typeof(StairsLocationBehavior),"SelectCleaning","NoCleaning",true);
  SyncAuto();
  Logger.LogInfo("Festival ready: rack, focus, shoe fit, location");
 }
 void StopFestival(){
  if(festival!=null)festival.UnpatchSelf();
  if(lastActivity!=null && pin!=null && pin.Value>=0 && lastActivity.LocationOverride==(LocationType)pin.Value)lastActivity.SetLocationOverride(null);
 }
 static bool AllowDaily(){return !Instance||Instance.autoDress.Value;}
 static void Remember(Skin __0){if(Instance)Instance.baseLook.Value=(int)__0;}
 static void KeepLook(ref Skin? __result){
  if(!AllowDaily() && Instance.baseLook.Value>=0 && Enum.IsDefined(typeof(Skin),Instance.baseLook.Value))__result=(Skin)Instance.baseLook.Value;
 }
 void SyncAuto(){
  foreach(string id in new[]{"local.satone.shoetryon","local.satone.wardrobe"}){
   var plug=Plugin(id);ConfigEntry<bool> cfg;
   if(plug && plug.Config.TryGetEntry(new ConfigDefinition(id.EndsWith("wardrobe")?"Wardrobe":"Footwear","DailyChoice"),out cfg) && cfg.Value!=autoDress.Value)cfg.Value=autoDress.Value;
  }
 }
 // Shoes and both leg sources must use the same transform, even when LegFit has installed proxies.
 static void MatchBones(ref Transform[] __1){
  if(__1==null)return;
  __1=(Transform[])__1.Clone();
  for(int i=0;i<__1.Length;i++)__1[i]=BaseBone(__1[i]);
 }
 static float EaseFit(float t){return Mathf.SmoothStep(0,1,Mathf.Clamp01(t));}
 static void CoverShoe(Mesh __0,ConfigEntry<int> ___selection){
  int id=___selection.Value;
  if(!__0||id==0||id==6||id==8)return;
  bool boot=id==3||id==9||id==2;
  float edge=boot?.099f:id==5?.069f:id==7?.054f:.039f;
  var v=__0.vertices;var w=__0.boneWeights;
  bool leg=__0.bindposes.Length==15;
  if(!leg && __0.bindposes.Length!=4)return;
  var hide=new bool[v.Length];
  for(int i=0;i<v.Length;i++){
   var p=v[i];if(p.y>.139f)continue;
   int shin=leg?(p.x<0?4:8):(p.x<0?0:2);
   float f=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.107f,.056f,p.y));
   f=Mathf.Max(f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.013f,.062f,p.z)));
   w[i]=new BoneWeight{boneIndex0=shin+1,boneIndex1=shin,weight0=f,weight1=1-f};
   if(id==4){
    f=Mathf.Max(EaseFit((.103f-p.y)/.052f),EaseFit((p.z-.02f)/.042f));
    w[i]=new BoneWeight{boneIndex0=shin+1,boneIndex1=shin,weight0=f,weight1=1-f};
    float toe=EaseFit((p.z-.08f)/.039f)*EaseFit((.19f-p.z)/.03f);
    float ankle=EaseFit((p.y-.033f)/.05f)*EaseFit((.142f-p.y)/.048f);
    p.x+=(Mathf.Sign(p.x)*.067f-p.x)*(.15f*toe+.14f*ankle);
    p.z+=(.006f-p.z)*.19f*ankle+Mathf.Max(0,-.021f-p.z)*.78f;
    p.y+=.0017f*EaseFit((.014f-p.y)/.012f)-(__0.vertexCount>28000?.018f:.005f)*toe*EaseFit((p.y-.006f)/.034f);
    v[i]=p;continue;
   }
   float front=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.022f,.072f,p.z));
   float fit=Mathf.SmoothStep(0,1,Mathf.InverseLerp(edge+.044f,edge-.008f,p.y));
   float taper=id==1?Mathf.InverseLerp(.082f,.13f,p.z):front;
   float cx=Mathf.Sign(p.x)*.0674f;
   p.x=Mathf.Lerp(p.x,cx,fit*(boot?.19f:.10f));
   p.z=Mathf.Lerp(p.z,.035f,fit*(p.z<0?.29f:.048f));
   p.y=Mathf.Lerp(p.y,.014f,fit*taper*(id==7?.38f:.22f));
   if(id==1 && __0.vertexCount>28000)p.y-=.007f*EaseFit((p.z-.022f)/.034f)*EaseFit((.15f-p.z)/.035f)*EaseFit((p.y-.012f)/.021f);
   v[i]=p;
   hide[i]=boot?p.y<edge:id==1?p.z>.134f||p.y<.016f:p.y<.023f||p.z>(id==7?.066f:.052f);
  }
  __0.vertices=v;__0.boneWeights=w;
  for(int j=0;j<__0.subMeshCount;j++){
   var t=__0.GetTriangles(j);var keep=new List<int>(t.Length);
   for(int k=0;k<t.Length;k+=3){
    if(hide[t[k]]&&hide[t[k+1]]&&hide[t[k+2]])continue;
    keep.Add(t[k]);keep.Add(t[k+1]);keep.Add(t[k+2]);
   }
   __0.SetTriangles(keep,j,false);
  }
  __0.RecalculateBounds();
 }
 static bool Focus(TimerCoreService timer){
  return Instance && Instance.study.Value && timer!=null && timer.IsWorkTimerRunning() && timer.IsCurrentWorking();
 }
 static void Working(TimerCoreService ___timer,ref HeroineActivitySnapshot __result){
  var r=__result;
  if(!r.IsMyPace||r.IsWorking||r.Kind==HeroinePhaseKind.Transition||!Focus(___timer))return;
  __result=new HeroineActivitySnapshot(r.Generation,r.PhaseId,true,true,r.RemainingSeconds,HeroinePhaseKind.Work,r.Location,r.TransitionId);
 }
 static readonly FieldInfo TimerField=AccessTools.Field(typeof(HeroineActivityService),"timer");
 static bool NoCleaning(HeroineActivityService ___activityService,ref bool __result){
  if(___activityService==null||!Focus(TimerField.GetValue(___activityService) as TimerCoreService))return true;
  __result=false;return false;
 }
 static bool Ready(HeroineActivityService a){return a!=null&&a.IsMyPace&&!a.IsInTransition&&a.Schedule!=null;}
 static void PanelExtra(HeroineActivityService ___activity){
  var s=Instance;if(!s)return;
  GUILayout.BeginHorizontal();
  bool old=GUI.enabled;GUI.enabled=old&&(Ready(___activity)||s.pin.Value>=0);
  if(GUILayout.Button(s.pin.Value<0?"固定此位置":"已固定 · 解除")){
   int next=s.pin.Value>=0?-1:(int)___activity.Current.Location;
   s.SetPin(___activity,next);
  }
  GUI.enabled=old;
  if(GUILayout.Button(s.study.Value?"同步学习：开":"同步学习：关"))s.study.Value=!s.study.Value;
  GUILayout.EndHorizontal();
 }
 void SetPin(HeroineActivityService a,int id){
  pin.Value=id;
  if(a!=null)a.SetLocationOverride(id<0?(LocationType?)null:(LocationType)id);
  lastActivity=a;lastSchedule=a==null?null:a.Schedule;
 }
 static void MovePin(HeroineActivityService ___activity,LocationType __0){
  if(Instance && Instance.pin.Value>=0&&Ready(___activity)&&___activity.Current.Location==__0)Instance.SetPin(___activity,(int)__0);
 }
 CostumeChangeService Service(){return AccessTools.Field(injector,"_costumeService").GetValue(null) as CostumeChangeService;}
 void FestivalTick(){
  if(festival==null || Time.unscaledTime<due)return;due=Time.unscaledTime+.6f;
  if(!synced && row){SyncAuto();synced=true;}
  if(confirming>=0&&Time.unscaledTime>confirmUntil){confirming=-1;RefreshRack();}
  if(row && baseLook.Value<0){var svc=Service();if(svc!=null&&!svc.IsChangingCostume)Remember(svc.CurrentSkinType);}
  var loc=Plugin("local.satone.location-switch");
  if(!loc||locationType==null||pin.Value<0||pin.Value>2)return;
  var a=AccessTools.Field(locationType,"activity").GetValue(loc) as HeroineActivityService;
  if(!Ready(a)||a==lastActivity&&a.Schedule==lastSchedule)return;
  var target=(LocationType)pin.Value;
  if(a.Current.Location!=target)AccessTools.Method(locationType,"RequestSwitch").Invoke(loc,new object[]{target});
  SetPin(a,pin.Value);
 }

 void ClearRack(){
  foreach(var r in rackRows)if(r)Destroy(r);
  rackRows.Clear();confirming=-1;
 }
 Button RackButton(MethodInfo create,Transform parent,string key,string text){
  return (Button)create.Invoke(null,new object[]{parent,key,36f,16,text,true,new Color(.17f,.27f,.34f,.96f),Color.white,new Color(.40f,.52f,.59f)});
 }
 static void Caption(Button b,string text){
  if(!b)return;
  foreach(var comp in b.GetComponentsInChildren<Component>(true)){
   if(!comp || !comp.GetType().Name.StartsWith("TextMeshPro"))continue;
   comp.GetType().GetProperty("text").SetValue(comp,text,null);break;
  }
 }
 int[] ReadLook(int i){return ParseLook(looks[i].Value);}
 static int[] ParseLook(string text){
  var v=text.Split(',');int[] max={int.MaxValue,7,10,1,9,5,6,1,1};var r=new int[max.Length];
  if(v.Length!=max.Length)return null;
  for(int j=0;j<r.Length;j++)if(!int.TryParse(v[j],out r[j])||r[j]<0||r[j]>max[j])return null;
  return r[4]==6||r[4]==8||!Enum.IsDefined(typeof(Skin),r[0])?null:r;
 }
 void RefreshRack(){
  for(int i=0;i<5;i++){
   if(!wear[i])continue;
   var v=ReadLook(i);
   string label="空位";
   if(v!=null){
    int b=v[2];label=b==4||b==6||b==8||b==10?labels[b]:topNames[v[1]]+" / "+labels[b];
   }
   Caption(wear[i],(i+1)+"   "+label);
   wear[i].interactable=v!=null;
   Caption(save[i],confirming==i?"确认覆盖":v==null?"保存当前":"覆盖");
  }
  Caption(autoButton,"自主更衣（含鞋袜）  "+(autoDress.Value?"开启":"关闭"));
 }
 void BuildRack(Transform host,Type type,MethodInfo create){
  var make=type.GetMethod("CreateHorizontalRow",StaticMembers);
  for(int i=0;i<6;i++){
   int slot=i;
   var r=(Transform)make.Invoke(null,new object[]{host,i==5?"RackMode":"Rack"+i,38f});
   rackRows.Add(r.gameObject);
   if(i==5){
    autoButton=RackButton(create,r,"AutoDress","自主更衣");
    autoButton.onClick.AddListener(delegate{autoDress.Value=!autoDress.Value;SyncAuto();RefreshRack();});
   }else{
    wear[i]=RackButton(create,r,"Wear"+i,"穿上");
    wear[i].GetComponent<LayoutElement>().flexibleWidth=3;
    save[i]=RackButton(create,r,"Save"+i,"保存当前");
    wear[i].onClick.AddListener(delegate{Dress(slot);});
    save[i].onClick.AddListener(delegate{SaveLook(slot);});
   }
  }
  RefreshRack();
 }
 void SaveLook(int i){
  FootProfile();var svc=Service();
  if(svc==null||svc.IsChangingCostume||footwearStyle==null||longSock==null||shortSock==null){Caption(save[i],"稍后重试");return;}
  if(ReadLook(i)!=null&&(confirming!=i||Time.unscaledTime>confirmUntil)){
   confirming=i;confirmUntil=Time.unscaledTime+4;RefreshRack();return;
  }
  confirming=-1;
  looks[i].Value=string.Join(",",new[]{(int)svc.CurrentSkinType,TopIndex,selected.Value,innerChoice.Value,footwearStyle.Value,longSock.Value,shortSock.Value,fish.Value?1:0,antlers.Value?1:0});
  RefreshRack();Logger.LogInfo("Saved rack "+(i+1));
 }
 void Dress(int i){
  var v=ReadLook(i);var svc=Service();FootProfile();
  var api=Plugin("local.satone.shoetryon");
  if(v==null||svc==null||svc.IsChangingCostume||!api||longSock==null||shortSock==null)return;
  confirming=-1;
  var wanted=(Skin)v[0];
  if(svc.CurrentSkinType!=wanted)AccessTools.Method(injector,"OnSkinButtonClicked").Invoke(null,new object[]{wanted});
  Remember(wanted);
  Restore();
  if(!InSuit)lastBottom.Value=selected.Value;
  selected.Value=v[2];saturn.Value=v[1]==1;separates.Value=v[1]>1?v[1]:0;
  innerChoice.Value=v[3];fish.Value=v[7]==1;
  if(v[8]==1)OtherHat(true);
  antlers.Value=v[8]==1;hatPoll=0;
  savedShoes.Value=preserveShoes=v[2]==8||v[2]==10;
  if(previousShoes==null)previousShoes=Config.Bind("Clothes","NoelPreviousFootwear",-1,"Footwear before Noel");
  if(!preserveShoes)previousShoes.Value=-1;
  else if(previousShoes.Value<0)previousShoes.Value=footwearStyle.Value*100+longSock.Value*10+shortSock.Value;
  shoeSuit=v[2];
  longSock.Value=v[5];shortSock.Value=v[6];
  AccessTools.Method(api.GetType(),"Pick").Invoke(api,new object[]{v[4]});
  next=noelCheck=0;Refresh();RefreshRack();Logger.LogInfo("Wearing rack "+(i+1));
 }
}





