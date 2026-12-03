using System;
using System.Reflection;
using AIChat.Unity;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using UnityEngine;

public sealed partial class CallCameraBridge
{
    private static readonly int[] CallPoseIds = { 1000, 1100, 1200 };
    private static readonly string[] CallPoseStates = {
        "HeroineBaseAnimation.Story_SubBase_001.Story_SubBase001",
        "HeroineBaseAnimation.Story_SubBase_002.Story_SubBase002",
        "HeroineBaseAnimation.Story_SubBase_003.Story_SubBase003"
    };
    private static readonly float[] PoseSeconds = { 12f, 15f, 11f };
    private FieldInfo gazeTimer, gazeLocation, gazeAnimatorField;
    private RoomGameManager gazeRoom;
    private HeroineAI gazeAI;
    private HeroineService gazeActor;
    private Animator callAnimator;
    private bool gazeActive, ownNativeWrite, previousEvents, gestureWasPlaying;
    private int previousMotion, poseIndex;
    private float nextGazeCheck, nextGazePose;

    private void InstallGazeHooks()
    {
        gazeTimer = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
        gazeLocation = AccessTools.Field(typeof(HeroineAI), "heroineLocationService");
        gazeAnimatorField = AccessTools.Field(typeof(HeroineService), "_animator");
        if (gazeTimer == null || gazeLocation == null || gazeAnimatorField == null)
            throw new MissingMemberException("Call pose fields");
        AddCallHook(typeof(HeroineAI), "AutoActionChange", "AllowNativeIdleAction", true);
        AddCallHook(typeof(HeroineAI), "ChangeCurrentMatcheAction", "AllowNativeIdleAction", true);
        AddCallHook(typeof(HeroineService), "ChangeHeroineAnimationForInteger", "AllowNativeBodyChange", true);
        AddCallHook(typeof(HeroineService), "ChangeHeroineAnimationForTrigger", "AllowNativeBodyChange", true);
        AddCallHook(typeof(GameBridge), "PlayAnimation", "AllowReplyBodyChange", true);
        AddCallHook(typeof(GameBridge), "CallNativeChangeAnim", "AllowReplyBodyChange", true);
        AddCallHook(typeof(GameBridge), "RestoreLookAt", "AllowLookReset", true);
        Logger.LogInfo("Call-only idle poses 1000/1100/1200 and native action gate ready.");
    }

    private bool CanHoldGaze(AIMod ai)
    {
        if (ai == null || !ai.IsContinuousCallActive) return false;
        if (!gazeRoom) gazeRoom = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        if (!gazeRoom || gazeRoom.CurrentMainState != RoomGameManager.MainState.Idle) return false;
        if (!gazeAI) gazeAI = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        if (!gazeActor) gazeActor = UnityEngine.Object.FindObjectOfType<HeroineService>();
        if (!gazeAI || !gazeActor || gazeActor.IsLeaveChair() || gazeActor.IsMovingLocation() ||
            gazeActor.IsSleeping() || gazeActor.IsPlayingPomodoroAction()) return false;
        var timer = gazeTimer.GetValue(gazeAI) as TimerCoreService;
        var location = gazeLocation.GetValue(gazeAI) as HeroineLocationService;
        var state = gazeActor.GetCurrentAIState();
        return timer != null && !timer.IsTimerRunning() && location != null && !location.IsTemporaryLocation &&
            state != HeroineAI.ActionStateType.MainStory && state != HeroineAI.ActionStateType.WantTalk &&
            state != HeroineAI.ActionStateType.GameStartDirection && state != HeroineAI.ActionStateType.GameEndTalk;
    }

    private bool AtCallDesk()
    {
        var location = !gazeAI ? null : gazeLocation.GetValue(gazeAI) as HeroineLocationService;
        return location != null && location.CurrentLocation == LocationType.Desk && !location.IsTemporaryLocation;
    }

    private void UpdateCallGaze(AIMod ai)
    {
        var now = Time.realtimeSinceStartup;
        if (now < nextGazeCheck && ai != null && ai.IsContinuousCallActive) return;
        nextGazeCheck = now + 0.23f;
        if (!CanHoldGaze(ai))
        {
            ReleaseCallGaze();
            return;
        }
        if (!gazeActive)
        {
            gazeActive = true;
            poseIndex = 0;
            nextGazePose = now;
            GameBridge.ControlLookAt(1f, 0.35f);
            Logger.LogInfo("Call gaze enabled.");
        }
        if (SatoneActionPreview.IsChatClipPlaying)
        {
            if (!gestureWasPlaying && SatoneActionPreview.IsHeadPatPlaying)
                GameBridge.RestoreLookAt();
            gestureWasPlaying = true;
            return;
        }
        if (ai.IsBusy || IsPlaying(ai) || activeRecording || recognition != null ||
            speechDraft != null || gazeActor.IsPlayingClickReactionAnimation()) return;
        if (!callAnimator)
        {
            callAnimator = gazeAnimatorField.GetValue(gazeActor) as Animator;
            if (!callAnimator) return;
            previousEvents = callAnimator.fireEvents;
            previousMotion = callAnimator.GetInteger("MotionType");
            callAnimator.fireEvents = false;
            gazeAI.CancelChangeAction();
            if (AtCallDesk()) SetCallPose(now);
            return;
        }
        if (!AtCallDesk()) return;
        if (gestureWasPlaying)
        {
            gestureWasPlaying = false;
            SetCallPose(now);
            return;
        }
        if (now < nextGazePose) return;
        poseIndex = (poseIndex + 1) % CallPoseIds.Length;
        SetCallPose(now);
    }

    private void SetCallPose(float now)
    {
        if (SatoneActionPreview.IsChatClipPlaying) return;
        int id = CallPoseIds[poseIndex];
        ownNativeWrite = true;
        try
        {
            gazeActor.ChangeHeroineAnimationForInteger(id);
            int state = Animator.StringToHash(CallPoseStates[poseIndex]);
            if (callAnimator.HasState(0, state)) callAnimator.CrossFadeInFixedTime(state, 0.42f, 0);
            GameBridge.ControlLookAt(1f, 0.35f);
            nextGazePose = now + PoseSeconds[poseIndex];
            Logger.LogInfo("Call idle pose selected: " + id + ".");
        }
        finally { ownNativeWrite = false; }
    }

    private void ReleaseCallGaze()
    {
        if (!gazeActive) return;
        gazeActive = false;
        if (callAnimator)
        {
            SatoneActionPreview.StopChatClip();
            callAnimator.fireEvents = previousEvents;
            var timer = !gazeAI ? null : gazeTimer.GetValue(gazeAI) as TimerCoreService;
            if (timer != null && !timer.IsTimerRunning() && AtCallDesk() && gazeActor &&
                !gazeActor.IsMovingLocation() && gazeRoom && gazeRoom.CurrentMainState == RoomGameManager.MainState.Idle)
                gazeActor.ChangeHeroineAnimationForInteger(previousMotion);
        }
        callAnimator = null;
        gestureWasPlaying = false;
        GameBridge.RestoreLookAt();
        Logger.LogInfo("Call gaze released.");
    }

    private static bool AllowNativeIdleAction(HeroineAI __instance)
    {
        var bridge = instance;
        return bridge == null || !bridge.CanHoldGaze(AIMod.Instance) || bridge.gazeAI != __instance;
    }

    private static bool AllowNativeBodyChange(HeroineService __instance)
    {
        if (SatoneActionPreview.OwnsHeadPat(__instance)) return false;
        var bridge = instance;
        return bridge == null || bridge.ownNativeWrite || !bridge.callAnimator || bridge.gazeActor != __instance ||
            !bridge.CanHoldGaze(AIMod.Instance);
    }

    private static bool AllowReplyBodyChange()
    {
        if (SatoneActionPreview.IsHeadPatPlaying) return false;
        var bridge = instance;
        return bridge == null || !bridge.CanHoldGaze(AIMod.Instance);
    }

    private static bool AllowLookReset()
    {
        var bridge = instance;
        return bridge == null || SatoneActionPreview.IsHeadPatPlaying ||
            !bridge.gazeActive || !bridge.CanHoldGaze(AIMod.Instance);
    }
}
