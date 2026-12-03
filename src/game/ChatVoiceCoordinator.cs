using System;
using System.Reflection;
using BepInEx;
using ChillAIMod;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.satone.chat-voice", "Satone Chat Voice Coordinator", "0.1.0")]
[BepInDependency("com.username.chillaimod")]
public sealed class ChatVoiceCoordinator : BaseUnityPlugin
{
    private const float QuietSeconds = 12f;
    private static ChatVoiceCoordinator instance;
    private Harmony harmony;
    private FieldInfo audioSource, recording, inputWindow, nativeWindow, nativeInput;
    private FieldInfo reactionType, pendingClick;
    private MethodInfo inputFocused, nativeFinished, nativeMouth, setNativeMouth;
    private MethodInfo cancelReaction;
    private object heroineSelfReaction;
    private object voiceController;
    private Animator heroineAnimator;
    private float quietUntil = -1f;
    private bool ownsMouth, warned;

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            var ai = typeof(AIMod);
            audioSource = RequireField(ai, "_audioSource");
            recording = RequireField(ai, "_isRecording");
            inputWindow = RequireField(ai, "_showInputWindow");
            nativeWindow = RequireField(ai, "_nativeWindow");
            nativeInput = RequireField(nativeWindow.FieldType, "_input");
            inputFocused = RequireMethod(nativeInput.FieldType, "get_IsFocused");

            var voice = AccessTools.TypeByName("HeroineVoiceController");
            var heroine = AccessTools.TypeByName("HeroineAI");
            nativeFinished = RequireMethod(voice, "get_IsFinishedVoice");
            nativeMouth = RequireMethod(voice, "IsPlayingMouthTalkMotion");
            setNativeMouth = RequireMethod(voice, "ChangeEnableHeroineTalkAnimation", typeof(bool));
            var setup = RequireMethod(voice, "Setup", typeof(Animator));
            var selfTalk = RequireMethod(heroine, "<UpdateHeroineAI>g__SelfTalkToPlayer|143_0");
            var reactions = AccessTools.TypeByName("Bulbul.FacilityClickHeroine");
            var readyReaction = RequireMethod(reactions, "IsReactionStartReady");
            cancelReaction = RequireMethod(reactions, "CancelReaction");
            reactionType = RequireField(reactions, "_reactionType");
            pendingClick = RequireField(reactions, "_pendingComebackOnClick");
            heroineSelfReaction = Enum.Parse(reactionType.FieldType, "HeroineSelf");

            instance = this;
            harmony.Patch(setup, postfix: new HarmonyMethod(typeof(ChatVoiceCoordinator), "CaptureHeroine"));
            harmony.Patch(selfTalk, prefix: new HarmonyMethod(typeof(ChatVoiceCoordinator), "AllowIdleTalk"));
            harmony.Patch(readyReaction, postfix: new HarmonyMethod(typeof(ChatVoiceCoordinator), "CancelQueuedIdleTalk"));
            Logger.LogInfo("Chat voice coordinator ready: idle talk gate and playback-driven mouth motion.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            instance = null;
            Logger.LogWarning("Chat voice coordinator did not load: " + error.GetBaseException().Message);
        }
    }

    private static FieldInfo RequireField(Type type, string name)
    {
        var field = AccessTools.Field(type, name);
        if (field == null) throw new MissingFieldException(type.FullName, name);
        return field;
    }

    private static MethodInfo RequireMethod(Type type, string name, params Type[] parameters)
    {
        var method = type == null ? null : AccessTools.Method(type, name, parameters);
        if (method == null) throw new MissingMethodException(name);
        return method;
    }

    private static void CaptureHeroine(object __instance, Animator __0)
    {
        var plugin = instance;
        if (plugin == null) return;
        plugin.ReleaseMouth();
        plugin.voiceController = __instance;
        plugin.heroineAnimator = __0;
        plugin.Logger.LogInfo("Game heroine mouth controller found.");
    }

    private static bool AllowIdleTalk()
    {
        var plugin = instance;
        if (plugin == null) return true;
        try
        {
            return !plugin.ChatIsActive(AIMod.Instance);
        }
        catch (Exception error)
        {
            plugin.Warn(error);
            return true;
        }
    }

    private static void CancelQueuedIdleTalk(object __instance, ref bool __result)
    {
        var plugin = instance;
        if (!__result || plugin == null || AllowIdleTalk()) return;
        try
        {
            if (!Equals(plugin.reactionType.GetValue(__instance), plugin.heroineSelfReaction) ||
                plugin.pendingClick.GetValue(__instance) != null) return;
            // The room has not entered its reaction playback state yet.
            plugin.cancelReaction.Invoke(__instance, null);
            __result = false;
        }
        catch (Exception error)
        {
            plugin.Warn(error);
        }
    }

    private bool IsAiPlaying(AIMod ai)
    {
        var source = ai == null ? null : audioSource.GetValue(ai) as AudioSource;
        return source && source.isPlaying;
    }

    private bool ChatIsActive(AIMod ai)
    {
        if (ai == null) return false;
        var now = Time.realtimeSinceStartup;
        if (ai.IsBusy || ai.IsContinuousCallActive || (bool)recording.GetValue(ai) ||
            (bool)inputWindow.GetValue(ai) || IsAiPlaying(ai) || IsNativeInputFocused(ai))
            quietUntil = now + QuietSeconds;
        return now < quietUntil;
    }

    private bool IsNativeInputFocused(AIMod ai)
    {
        var window = nativeWindow.GetValue(ai);
        var input = window == null ? null : nativeInput.GetValue(window);
        return input != null && (bool)inputFocused.Invoke(input, null);
    }

    private void LateUpdate()
    {
        if (instance != this) return;
        try
        {
            var ai = AIMod.Instance;
            ChatIsActive(ai);
            if (!heroineAnimator || !IsAiPlaying(ai))
            {
                ReleaseMouth();
                return;
            }

            if (!(bool)nativeFinished.Invoke(voiceController, null))
            {
                ownsMouth = false;
                return;
            }

            if (!(bool)nativeMouth.Invoke(voiceController, null))
                setNativeMouth.Invoke(voiceController, new object[] { true });
            if (!ownsMouth) Logger.LogInfo("AI speech playback started. Mouth motion enabled.");
            ownsMouth = true;
        }
        catch (Exception error)
        {
            ReleaseMouth();
            Warn(error);
        }
    }

    private void ReleaseMouth()
    {
        if (!ownsMouth) return;
        ownsMouth = false;
        try
        {
            if (heroineAnimator && (bool)nativeFinished.Invoke(voiceController, null))
                setNativeMouth.Invoke(voiceController, new object[] { false });
        }
        catch (Exception error)
        {
            Warn(error);
        }
    }

    private void Warn(Exception error)
    {
        if (warned) return;
        warned = true;
        Logger.LogWarning("Chat voice hook encountered an error: " + error.GetBaseException().Message);
    }

    private void OnDestroy()
    {
        ReleaseMouth();
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
