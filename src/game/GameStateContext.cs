using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AIChat.Utils;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.game-state", "Satone Game State", "0.2.0")]
[BepInDependency("com.username.chillaimod")]
public sealed class GameStateContext : BaseUnityPlugin
{
    private static GameStateContext instance;
    private static readonly string[] SceneryLabels = {
        "烟花", "深海", "书籍", "风铃", "樱花", "雪", "小雨", "大雨", "雷雨", "喷气式飞机", "热气球",
        "白天", "黄昏", "夜晚", "阴天", "鲸鱼", "温泉", "太空", "蒸汽火车", "蓝蝴蝶", "城市", "水母",
        "情人节点心", "极光", "郁金香", "摩天轮", "新绿", "太空 B", "地平线", "流星雨"
    };
    private Harmony patches;
    private object pomodoro;
    private Behaviour window;
    private FieldInfo mainState, timer, phase, workMinutes, breakMinutes;
    private MethodInfo totalTime, remainTime, isActiveWindow, saveManager, pomoData;
    private Array windowTypes;
    private Type windowType;
    private float nextPoll;
    private string path;
    private string priorSnapshot;
    private readonly SceneryChanges sceneryChanges = new SceneryChanges();
    private SceneActionContext sceneAction;
    private bool warned;

    private void Awake()
    {
        instance = this;
        patches = new Harmony(Info.Metadata.GUID);
        path = Path.Combine(Paths.BepInExRootPath, "satone-game-state.json");
        try
        {
            var pomo = Need(AccessTools.TypeByName("Bulbul.PomodoroService"), "PomodoroService");
            var clock = Need(AccessTools.TypeByName("Bulbul.PomodoroTimerService"), "PomodoroTimerService");
            windowType = Need(AccessTools.TypeByName("Bulbul.WindowViewService"), "WindowViewService");
            var sceneType = Need(AccessTools.TypeByName("Bulbul.WindowViewType"), "WindowViewType");
            var save = Need(AccessTools.TypeByName("Bulbul.SaveDataManager"), "SaveDataManager");
            var config = Need(AccessTools.TypeByName("Bulbul.PomodoroData"), "PomodoroData");
            mainState = Field(pomo, "_mainState");
            phase = Field(pomo, "_currentPomodoroType");
            timer = Field(pomo, "_pomodoroTimerService");
            totalTime = Method(clock, "CurrentTimeSpan");
            remainTime = Method(clock, "RemainTimeSpan");
            saveManager = Method(save, "get_Instance");
            pomoData = Method(save, "get_PomodoroData");
            workMinutes = Field(config, "WorkMinutes");
            breakMinutes = Field(config, "BreakMinutes");
            isActiveWindow = Method(windowType, "IsActiveWindow", sceneType);
            windowTypes = Enum.GetValues(sceneType);
            PatchAfter(Method(pomo, "Setup"), "TrackPomodoro");
            PatchAfter(Method(pomo, "Dispose"), "ReleasePomodoro");
            PatchAfter(Method(windowType, "Setup"), "TrackWindow");
            PatchAfter(Method(typeof(LLMUtils), "BuildRequestBody", typeof(LLMRequestContext)), "AttachState");
            try { sceneAction = new SceneActionContext(patches, Logger); }
            catch (Exception error) { Logger.LogWarning("Native scene action hook could not start: " + error.GetBaseException().GetType().Name); }
            Logger.LogInfo("Satone game state reader ready.");
        }
        catch (Exception error)
        {
            instance = null;
            patches.UnpatchSelf();
            Logger.LogWarning("Game state reader disabled: " + error.GetBaseException().Message);
        }
    }

    private static T Need<T>(T member, string name) where T : class
    {
        if (member == null) throw new MissingMemberException(name);
        return member;
    }

    private static FieldInfo Field(Type type, string name)
    {
        return Need(AccessTools.Field(type, name), type.Name + "." + name);
    }

    private static MethodInfo Method(Type type, string name, params Type[] parameters)
    {
        return Need(AccessTools.Method(type, name, parameters), type.Name + "." + name);
    }

    private void PatchAfter(MethodInfo target, string callback)
    {
        patches.Patch(target, postfix: new HarmonyMethod(typeof(GameStateContext), callback));
    }

    private static void TrackPomodoro(object __instance)
    {
        if (instance != null) instance.pomodoro = __instance;
    }

    private static void ReleasePomodoro(object __instance)
    {
        if (instance != null && ReferenceEquals(instance.pomodoro, __instance)) instance.pomodoro = null;
    }

    private static void TrackWindow(object __instance)
    {
        if (instance != null) instance.SetWindow(__instance as Behaviour);
    }

    private void SetWindow(Behaviour current)
    {
        if (ReferenceEquals(window, current)) return;
        window = current;
        sceneryChanges.Reset();
        if (sceneAction != null) sceneAction.Reset();
    }

    private JObject Sample()
    {
        var timerData = new JObject();
        var scenery = new JObject();
        try
        {
            if (pomodoro != null)
            {
                var state = mainState.GetValue(pomodoro).ToString();
                var currentPhase = phase.GetValue(pomodoro).ToString();
                timerData["status"] = state == "Idle" ? "未开始" : state == "Pause" ? "已暂停" :
                    state == "Work" ? "专注中" : state == "Rest" ? "休息中" : "状态未知";
                if (state == "Work" || state == "Rest" || state == "Pause")
                    timerData["phase"] = currentPhase == "Work" ? "专注" : currentPhase == "Break" ? "休息" : "未知";
                var runtime = timer.GetValue(pomodoro);
                if (runtime != null && timerData["phase"] != null)
                {
                    timerData["remainingSeconds"] = (int)Math.Ceiling(((TimeSpan)remainTime.Invoke(runtime, null)).TotalSeconds);
                    timerData["phaseTotalSeconds"] = (int)Math.Ceiling(((TimeSpan)totalTime.Invoke(runtime, null)).TotalSeconds);
                }
                var manager = saveManager.Invoke(null, null);
                var saved = manager == null ? null : pomoData.Invoke(manager, null);
                if (saved != null)
                {
                    PutMinutes(timerData, "configuredWorkMinutes", workMinutes.GetValue(saved));
                    PutMinutes(timerData, "configuredBreakMinutes", breakMinutes.GetValue(saved));
                }
            }
        }
        catch (Exception error) { Warn(error); }
        try
        {
            if (window == null) SetWindow(UnityEngine.Object.FindObjectOfType(windowType) as Behaviour);
            if (window != null && window.gameObject.activeInHierarchy)
            {
                var layers = new JArray();
                var skipped = new List<string>();
                foreach (var item in windowTypes)
                {
                    var index = Convert.ToInt32(item);
                    var label = index >= 0 && index < SceneryLabels.Length ? SceneryLabels[index] : item.ToString();
                    try
                    {
                        if ((bool)isActiveWindow.Invoke(window, new[] { item })) layers.Add(label);
                    }
                    catch (TargetInvocationException) { skipped.Add(label); }
                }
                scenery["activeWindowLayers"] = layers;
                if (skipped.Count > 0) scenery["partial"] = true;
            }
        }
        catch (Exception error) { Warn(error); }
        var snapshot = new JObject();
        snapshot["pomodoro"] = timerData.HasValues ? (JToken)timerData : JValue.CreateNull();
        snapshot["scenery"] = scenery.HasValues ? (JToken)scenery : JValue.CreateNull();
        return snapshot;
    }

    private static void PutMinutes(JObject data, string key, object reactive)
    {
        if (reactive == null) return;
        var getter = AccessTools.PropertyGetter(reactive.GetType(), "Value");
        var value = getter == null ? null : getter.Invoke(reactive, null);
        if (value is int) data[key] = (int)value;
    }

    private void Update()
    {
        if (instance != this) return;
        if (sceneAction != null) sceneAction.Update();
        if (Time.realtimeSinceStartup < nextPoll) return;
        nextPoll = Time.realtimeSinceStartup + 1.5f;
        try
        {
            var data = Sample();
            sceneryChanges.Observe(data["scenery"] as JObject, Time.realtimeSinceStartup);
            var stable = data.ToString(Formatting.None);
            if (stable == priorSnapshot) return;
            data["observedAt"] = DateTimeOffset.Now.ToString("o");
            var temp = path + ".tmp";
            File.WriteAllText(temp, data.ToString(Formatting.None));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            if (priorSnapshot == null) Logger.LogInfo("First game state snapshot written.");
            priorSnapshot = stable;
        }
        catch (Exception error) { Warn(error); }
    }

    private static void AttachState(LLMRequestContext __0, ref string __result)
    {
        var reader = instance;
        if (reader == null || __0.LogHeader != "AIChat" || __0.UseLocalOllama ||
            String.IsNullOrWhiteSpace(__0.UserPrompt)) return;
        Uri endpoint;
        if (!Uri.TryCreate(__0.ApiUrl, UriKind.Absolute, out endpoint) || endpoint.Scheme != "https" ||
            endpoint.Host != "api.deepseek.com" || !endpoint.IsDefaultPort ||
            (endpoint.AbsolutePath.TrimEnd('/') != "/chat/completions" &&
             endpoint.AbsolutePath.TrimEnd('/') != "/v1/chat/completions")) return;
        try
        {
            var snapshot = reader.Sample();
            float now = Time.realtimeSinceStartup;
            var scenery = snapshot["scenery"] as JObject;
            reader.sceneryChanges.Observe(scenery, now);
            bool mentioned = SceneryChanges.IsMentioned(__0.UserPrompt);
            var change = SceneryChanges.IsComplete(scenery) ? reader.sceneryChanges.Pending(now) : null;
            bool offerAction = reader.sceneAction != null && reader.sceneAction.ShouldOffer(__0, snapshot);
            var amended = AddSnapshot(__result, snapshot, mentioned, change, offerAction);
            if (String.Equals(amended, __result, StringComparison.Ordinal)) return;
            __result = amended;
            if (change != null) reader.sceneryChanges.Consume();
            if (offerAction) reader.sceneAction.MarkOffer(__0.UserPrompt, now);
            reader.Logger.LogInfo("Attached live game state to chat (timer=" +
                (snapshot["pomodoro"].Type != JTokenType.Null) + ", scenery=" +
                (mentioned || change != null) + ", change=" + (change != null) + ").");
        }
        catch (Exception error) { reader.Warn(error); }
    }

    private static string AddSnapshot(string body, JObject snapshot, bool mentioned, JObject change, bool offerAction)
    {
        var req = JObject.Parse(body);
        var messages = req["messages"] as JArray;
        if (messages == null || messages.Count < 2 || (string)messages[0]["role"] != "system") return body;
        var context = new JObject { { "pomodoro", snapshot["pomodoro"].DeepClone() } };
        string guidance = "\n\n【当前游戏状态】番茄钟是只读数据。问到时自然回答，剩余时间用 remainingSeconds，未开始时不要说正在倒计时。" +
            "景观只在玩家本轮确实聊到它，或本轮有 sceneryChange 时才提。过去聊天记忆中的景观不能当成当前画面。";
        if (mentioned || change != null)
        {
            context["scenery"] = snapshot["scenery"].DeepClone();
            guidance += "activeWindowLayers 是当前启用的游戏景观，可叠加。null 或 partial 表示信息有限，不补猜，也不把游戏景观当成现实天气。";
        }
        if (change != null)
        {
            context["sceneryChange"] = change;
            guidance += "这是新切换，仅可顺带简短回应一次，优先接住玩家当前话题。";
        }
        if (offerAction) guidance += SceneActionContext.Instruction;
        messages[0]["content"] = (string)messages[0]["content"] + guidance + "\n" + context.ToString(Formatting.None);
        return req.ToString(Formatting.None);
    }

    private void Warn(Exception error)
    {
        if (warned) return;
        warned = true;
        Logger.LogWarning("Game state read degraded: " + error.GetBaseException().GetType().Name);
    }

    private void OnDestroy()
    {
        if (sceneAction != null) sceneAction.Dispose();
        if (patches != null) patches.UnpatchSelf();
        if (instance == this) instance = null;
    }
}

internal sealed class SceneryChanges
{
    private static readonly Regex Mention = new Regex(
        @"景观|景色|风景|窗外|窗景|外面的景|背景里|切[换个].{0,4}景|换景|落日|黄昏|夕阳|夜景|雪景|下雪|飘雪|下雨|雨声|樱花|风铃|烟花|蒸汽火车|极光|流星雨|热气球|摩天轮|郁金香|蓝蝴蝶|水母|窓の外|桜|雪が|雨が|夕焼け|\b(scenery|landscape|window view|out(?:side)? the window|view outside|sunset|night sky|cherry blossoms?|snowfall|aurora|fireworks|steam train)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private JArray current, before;
    private float changedAt;

    internal static bool IsMentioned(string text) { return !String.IsNullOrWhiteSpace(text) && Mention.IsMatch(text); }

    internal static bool IsComplete(JObject scenery)
    {
        return scenery != null && scenery["activeWindowLayers"] is JArray && (bool?)scenery["partial"] != true;
    }

    internal void Reset() { current = null; before = null; }

    internal void Observe(JObject scenery, float now)
    {
        Expire(now);
        if (!IsComplete(scenery)) return;
        var layers = (JArray)scenery["activeWindowLayers"];
        if (current != null && JToken.DeepEquals(current, layers)) return;
        if (before == null) before = current;
        current = (JArray)layers.DeepClone();
        changedAt = now;
        if (JToken.DeepEquals(before, current)) before = null;
    }

    internal JObject Pending(float now)
    {
        Expire(now);
        if (before == null) return null;
        var added = new JArray();
        var removed = new JArray();
        foreach (var layer in current) if (!before.Contains(layer, JToken.EqualityComparer)) added.Add(layer);
        foreach (var layer in before) if (!current.Contains(layer, JToken.EqualityComparer)) removed.Add(layer);
        return new JObject { { "added", added }, { "removed", removed } };
    }

    internal void Consume() { before = null; }

    private void Expire(float now) { if (before != null && now - changedAt > 120f) before = null; }
}
