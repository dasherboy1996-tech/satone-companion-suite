using System;
using System.Reflection;
using AIChat.Interop;
using AIChat.Utils;
using BepInEx.Logging;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal sealed class SceneActionContext : IDisposable
{
    internal const string Instruction = "\n【书桌小动作】保留原有回复字段。可在回复 JSON 中额外给出 scene_action，" +
        "只可为 stretch_shoulders（活动肩膀）、stretch_body（伸懒腰）、sip_tea（喝茶）或 wait（继续原活动）。" +
        "只有话题或情境自然适合时才选动作，其他情况填 wait 或省略。游戏在合适时才可能执行，别在对话里提前声称已经执行。";

    private static SceneActionContext instance;
    private readonly FieldInfo timer;
    private readonly ManualLogSource logger;
    private AIMod chat;
    private string offeredPrompt;
    private float offerDeadline;
    private HeroineAI.ActionStateType pending = HeroineAI.ActionStateType.None;
    private float actionDeadline;
    private bool warned;

    internal SceneActionContext(Harmony patches, ManualLogSource logger)
    {
        this.logger = logger;
        var selector = typeof(NextActionSelector);
        timer = AccessTools.Field(selector, "_timerCoreService");
        var choose = AccessTools.Method(selector, "GetNextWildState", Type.EmptyTypes);
        if (choose == null || choose.ReturnType != typeof(HeroineAI.ActionStateType) || timer == null)
            throw new MissingMemberException("Desk action selector");
        patches.Patch(choose, postfix: new HarmonyMethod(typeof(SceneActionContext), "ChooseAtNativeSlot"));
        instance = this;
    }

    internal void Update()
    {
        var active = AIMod.Instance;
        if (!ReferenceEquals(chat, active))
        {
            Unsubscribe();
            chat = active;
            if (chat != null) chat.ConversationCompleted += OnReply;
        }

        if (chat != null && chat.IsContinuousCallActive) Reset();
        var now = Time.realtimeSinceStartup;
        if (offeredPrompt != null && now >= offerDeadline) offeredPrompt = null;
        if (pending != HeroineAI.ActionStateType.None && now >= actionDeadline) pending = HeroineAI.ActionStateType.None;
    }

    internal bool ShouldOffer(LLMRequestContext context, JObject snapshot)
    {
        return chat != null && !chat.IsContinuousCallActive && context.UseStructuredResponse &&
            (string)snapshot.SelectToken("pomodoro.status") == "未开始";
    }

    internal void MarkOffer(string prompt, float now)
    {
        offeredPrompt = prompt;
        offerDeadline = now + 180f;
        pending = HeroineAI.ActionStateType.None;
    }

    private void OnReply(AIChatApiConversationResult result)
    {
        if (result == null || offeredPrompt == null || !ReferenceEquals(result.UserPrompt, offeredPrompt)) return;
        offeredPrompt = null;
        if (!result.Success || result.IsApiError || Time.realtimeSinceStartup >= offerDeadline ||
            chat == null || chat.IsContinuousCallActive) return;

        pending = ReadChoice(result.RawResponse);
        if (pending == HeroineAI.ActionStateType.None) return;
        actionDeadline = Time.realtimeSinceStartup + 300f;
        logger.LogInfo("Model proposed a desk action: " + pending + ". Waiting for a native action slot.");
    }

    internal static HeroineAI.ActionStateType ReadChoice(string response)
    {
        if (String.IsNullOrWhiteSpace(response)) return HeroineAI.ActionStateType.None;
        try
        {
            var content = JObject.Parse(response.Trim());
            var apiMessage = content.SelectToken("choices[0].message.content") as JValue;
            if (apiMessage != null && apiMessage.Type == JTokenType.String)
                content = JObject.Parse(((string)apiMessage).Trim());
            var value = content["scene_action"];
            if (value == null || value.Type != JTokenType.String) return HeroineAI.ActionStateType.None;
            switch ((string)value)
            {
                case "stretch_body": return HeroineAI.ActionStateType.WildStretchFullBody;
                case "stretch_shoulders": return HeroineAI.ActionStateType.WildStretchShoulder;
                case "sip_tea": return HeroineAI.ActionStateType.WildTea;
                default: return HeroineAI.ActionStateType.None;
            }
        }
        catch (JsonException) { return HeroineAI.ActionStateType.None; }
    }

    private static bool IsOrdinaryDeskAction(HeroineAI.ActionStateType action)
    {
        return action == HeroineAI.ActionStateType.WildStretchFullBody ||
            action == HeroineAI.ActionStateType.WildStretchShoulder || action == HeroineAI.ActionStateType.WildTea;
    }

    private static void ChooseAtNativeSlot(NextActionSelector __instance, ref HeroineAI.ActionStateType __result)
    {
        var current = instance;
        if (current == null || current.pending == HeroineAI.ActionStateType.None || !IsOrdinaryDeskAction(__result)) return;
        if (current.chat == null || current.chat.IsContinuousCallActive || current.chat.IsBusy ||
            Time.realtimeSinceStartup >= current.actionDeadline) return;
        try
        {
            var clock = current.timer.GetValue(__instance) as TimerCoreService;
            if (clock == null) return;
            if (clock.IsTimerRunning())
            {
                current.pending = HeroineAI.ActionStateType.None;
                return;
            }
            __result = current.pending;
            current.pending = HeroineAI.ActionStateType.None;
            current.logger.LogInfo("Native desk selector accepted model choice: " + __result + ".");
        }
        catch (Exception error)
        {
            if (current.warned) return;
            current.warned = true;
            current.logger.LogWarning("Scene action selection skipped: " + error.GetBaseException().GetType().Name);
        }
    }

    internal void Reset() { offeredPrompt = null; pending = HeroineAI.ActionStateType.None; }

    public void Dispose()
    {
        Unsubscribe();
        if (instance == this) instance = null;
    }

    private void Unsubscribe()
    {
        if (!ReferenceEquals(chat, null)) chat.ConversationCompleted -= OnReply;
        chat = null;
        Reset();
    }
}
