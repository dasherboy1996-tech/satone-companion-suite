using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using AIChat.Utils;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.wardrobe","Satone Daily Wardrobe","1.1.0")]
[BepInDependency("com.username.chillaimod")]
[BepInDependency("com.chillwithyou.changeofpacecostume")]
public sealed class DailyWardrobe : BaseUnityPlugin {
    static DailyWardrobe instance;
    static readonly Dictionary<string,string> Clothes=new Dictionary<string,string>{
        {"Default_1","平时的默认装束"},{"Polo_1","第一款翻领 Polo 衫"},{"Polo_2","第二款翻领 Polo 衫"},
        {"Tee_1","第一款 T 恤"},{"Tee_2","第二款 T 恤"},{"Overalls_1","背带装"}};
    readonly System.Random random=new System.Random();
    ConfigEntry<bool> enabledDaily;
    ConfigEntry<string> day,planned,applied;
    FieldInfo serviceField;
    PropertyInfo wornFootwear,selfPicked;
    bool shoesChosen;
    string lastLoggedFoot;
    PropertyInfo skin,busy;
    MethodInfo change,saveToday,permanent;
    Harmony patches;
    string outfit,foot,note;
    float next,retry;
    int attempts;
    bool checkedContext;
    static string Today {get{return DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}}
    void Awake(){
        instance=this;
        enabledDaily=Config.Bind("Wardrobe","DailyChoice",true,"Choose an outfit once per local day.");
        day=Config.Bind("State","Day","","Local date of last choice.");
        planned=Config.Bind("State","Choice","","Outfit selected for that date.");
        applied=Config.Bind("State","Status","","pending, worn or manual.");
        var injector=AccessTools.TypeByName("ChangeOfPaceCostume.CostumeButtonsInjector");
        serviceField=AccessTools.Field(injector,"_costumeService");
        var service=serviceField.FieldType;
        skin=AccessTools.Property(service,"CurrentSkinType");busy=AccessTools.Property(service,"IsChangingCostume");
        change=AccessTools.Method(service,"ChangeCostume",new[]{skin.PropertyType});
        saveToday=AccessTools.Method(injector,"SaveTodayCostume");
        permanent=AccessTools.Method(AccessTools.TypeByName("ChangeOfPaceCostume.ModSaveData"),"GetPermanentSkin");
        var shoe=AccessTools.TypeByName("ShoeFitting");
        if(shoe!=null){wornFootwear=AccessTools.Property(shoe,"WornFootwear");selfPicked=AccessTools.Property(shoe,"SelfPickedToday");}
        patches=new Harmony("local.satone.wardrobe");
        patches.Patch(AccessTools.Method(injector,"OnSkinButtonClicked"),prefix:new HarmonyMethod(typeof(DailyWardrobe),"Manual"));
        patches.Patch(AccessTools.Method(typeof(LLMUtils),"BuildRequestBody",new[]{typeof(LLMRequestContext)}),postfix:new HarmonyMethod(typeof(DailyWardrobe),"Attach"));
    }
    static void Manual(){
        if(!instance)return;
        instance.Record(Today,"","manual");
        instance.note="对方刚为你选过衣服";
    }
    void Record(string date,string choice,string status){
        Config.SaveOnConfigSet=false;
        try{day.Value=date;planned.Value=choice;applied.Value=status;Config.Save();}
        finally{Config.SaveOnConfigSet=true;}
    }
    string ReadShoes(){
        BepInEx.PluginInfo info;
        shoesChosen=false;
        if(wornFootwear==null || !BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.satone.shoetryon",out info))return null;
        shoesChosen=(bool)selfPicked.GetValue(info.Instance,null);
        return (string)wornFootwear.GetValue(info.Instance,null);
    }
    void Update(){
        if(Time.unscaledTime<next)return;
        next=Time.unscaledTime+1;
        try{Tick();}catch(Exception e){outfit=null;Logger.LogWarning("Wardrobe: "+e.GetBaseException().Message);next+=20;}
    }
    void Tick(){
        object svc=serviceField.GetValue(null);
        if(svc==null || (bool)busy.GetValue(svc,null)){outfit=null;return;}
        object actual=skin.GetValue(svc,null);
        string id=actual.ToString(),label;
        if(!Clothes.TryGetValue(id,out label)){outfit=null;return;}
        outfit=label;foot=ReadShoes();
        string today=Today;
        if(day.Value!=today){note=null;attempts=0;retry=0;}
        if(enabledDaily.Value && permanent.Invoke(null,null)==null){
            if(day.Value!=today){
                var options=new List<string>();
                foreach(string key in Enum.GetNames(skin.PropertyType))
                    if(key!=id && Clothes.ContainsKey(key))options.Add(key);
                if(options.Count>0)Record(today,options[random.Next(options.Count)],"pending");
            }
            if(day.Value==today && applied.Value=="pending"){
                if(id==planned.Value){
                    saveToday.Invoke(null,new[]{actual});
                    Record(today,id,"worn");
                    note="今天是你自己选了这身衣服";
                    Logger.LogInfo("Daily outfit confirmed: "+id);
                }else if(attempts<3 && Time.unscaledTime>=retry){
                    attempts++;retry=Time.unscaledTime+15;
                    change.Invoke(svc,new[]{Enum.Parse(skin.PropertyType,planned.Value)});
                    outfit=null;return;
                }
            }
        }
        if(!checkedContext || foot!=lastLoggedFoot){
            string sample="{\"messages\":[{\"role\":\"system\",\"content\":\"test\"}]}";
            string result=Append(sample,false);
            if(result!=null && ((string)JObject.Parse(result)["messages"][0]["content"]).Contains(outfit)){
                lastLoggedFoot=foot;checkedContext=true;Logger.LogInfo("Wardrobe context verified locally: "+outfit+" / "+foot);
            }
        }
    }
    string Append(string body,bool offer){
        if(outfit==null || string.IsNullOrEmpty(body))return null;
        var root=JObject.Parse(body);
        var messages=root["messages"] as JArray;
        var system=messages==null?null:messages.First as JObject;
        if(system==null || (string)system["role"]!="system" || system["content"].Type!=JTokenType.String)return null;
        string hint="聪音当前实际穿着："+outfit+(foot==null?"":"，脚上是"+foot)+"。";
        if(day.Value==Today && applied.Value=="worn" && Clothes.ContainsKey(planned.Value) && Clothes[planned.Value]==outfit)
            hint+="这套衣服是你今天自己挑的。";
        if(shoesChosen && foot!=null)hint+="这双鞋袜是你今天自己选的。";
        if(offer && note!=null)hint+=note+"。若适合当前话题，可以用第一人称顺口聊一句穿着感受。";
        hint+="问到衣着或鞋袜时按当前穿着自然回答，话题无关时无需反复提起，不猜未提供的颜色、图案。";
        system["content"]=(string)system["content"]+"\n"+hint;
        return root.ToString(Formatting.None);
    }
    static void Attach(LLMRequestContext __0,ref string __result){
        if(!instance || __0.LogHeader!="AIChat" || string.IsNullOrEmpty(__0.UserPrompt))return;
        try{
            bool ordinary=!__0.UserPrompt.StartsWith("【聪音主动陪伴】",StringComparison.Ordinal);
            string result=instance.Append(__result,ordinary);
            if(result!=null){__result=result;if(ordinary)instance.note=null;}
        }catch(JsonException){ }
    }
    void OnDestroy(){if(patches!=null)patches.UnpatchSelf();instance=null;}
}
