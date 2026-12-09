using System;
using System.Reflection;
using BepInEx;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.satone.gaze-follow", "Satone Gaze Follow", "1.0.1")]
[BepInDependency("com.username.chillaimod")]
[BepInDependency("local.satone.touch")]
[BepInDependency("com.sinai.unityexplorer", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class SatoneGazeFollow : BaseUnityPlugin
{
    private static SatoneGazeFollow instance;
    private Harmony harmony;
    private FieldInfo timerField, shyOwnerField, pressedPartField, pressOwnerField, eyesClosedField;
    private FieldInfo freecamActive, freecamCamera;
    private PropertyInfo scriptedHeadPat;
    private HeroineAI heroineAi;
    private RoomGameManager room;
    private HeroineService touchActor;
    private object touchPlugin;
    private float touchUntil;
    private HeroineLookDirectionService currentLook;
    private float yaw, pitch, yawVelocity, pitchVelocity, influence, influenceVelocity;
    private int sampledFrame = -1;
    private bool loggedFollow, warnedSample;

    private struct NativeState
    {
        internal Transform Target;
        internal Vector3 Position;
        internal float Weight, HeadWeight;
    }

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            var touch = AccessTools.TypeByName("SatoneTouch");
            var preview = AccessTools.TypeByName("SatoneActionPreview");
            timerField = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
            shyOwnerField = AccessTools.Field(touch, "shyOwner");
            pressedPartField = AccessTools.Field(touch, "pressedPart");
            pressOwnerField = AccessTools.Field(touch, "touchPress");
            eyesClosedField = AccessTools.Field(touch, "wantEyesClosed");
            touchPlugin = AccessTools.Field(touch, "instance").GetValue(null);
            scriptedHeadPat = preview == null ? null : AccessTools.Property(preview, "IsHeadPatPlaying");
            var freecam = AccessTools.TypeByName("UnityExplorer.UI.Panels.FreeCamPanel");
            if (freecam != null)
            {
                freecamActive = AccessTools.Field(freecam, "inFreeCamMode");
                freecamCamera = AccessTools.Field(freecam, "ourCamera");
            }
            var markTouch = AccessTools.Method(touch, "LookTowardUser");
            var nativeIk = AccessTools.Method(typeof(HeroineLookDirectionService), "ApplyValue", new[] { typeof(int) });
            var nativeEyes = AccessTools.Method(typeof(HeroineLookDirectionService), "ManualLateUpdate", Type.EmptyTypes);
            if (timerField == null || markTouch == null || nativeIk == null || nativeEyes == null ||
                shyOwnerField == null || pressedPartField == null || pressOwnerField == null || eyesClosedField == null)
                throw new MissingMemberException("Satone gaze hooks");
            harmony.Patch(markTouch, postfix: new HarmonyMethod(typeof(SatoneGazeFollow), "ObserveTouch"));
            var prefix = new HarmonyMethod(typeof(SatoneGazeFollow), "BeforeNativeLook");
            var restore = new HarmonyMethod(typeof(SatoneGazeFollow), "RestoreNativeLook");
            harmony.Patch(nativeIk, prefix: prefix, finalizer: restore);
            harmony.Patch(nativeEyes, prefix: prefix, finalizer: restore);
            instance = this;
            Logger.LogInfo("Camera gaze follow ready for head pats and calls; native head and eye IK retained.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Camera gaze follow skipped: " + error.GetBaseException().GetType().Name);
        }
    }

    private static void ObserveTouch(object __instance, HeroineService __0, float __3)
    {
        if (!instance || !__0) return;
        instance.touchPlugin = __instance;
        instance.touchActor = __0;
        var now = Time.realtimeSinceStartup;
        instance.touchUntil = Single.IsInfinity(__3) ? now + 0.8f : Mathf.Max(now + 0.25f, __3);
    }

    private static void BeforeNativeLook(HeroineLookDirectionService __instance, HeroineService ____heroineService,
        Transform ____lookAtTarget, Transform ____eyeTransform, Transform ____bodyTransform, ref float ____lookAtWeight,
        ref float ____lookAtHeadWeight, out NativeState __state)
    {
        __state = default(NativeState);
        var plugin = instance;
        if (!plugin || !____heroineService || !____lookAtTarget || !____eyeTransform) return;
        try
        {
            if (!plugin.Sample(__instance, ____heroineService, ____eyeTransform, ____bodyTransform, ____lookAtTarget)) return;
        }
        catch (Exception error)
        {
            plugin.ResetBlend();
            if (!plugin.warnedSample)
            {
                plugin.warnedSample = true;
                plugin.Logger.LogWarning("Camera gaze frame skipped: " + error.GetBaseException().GetType().Name);
            }
            return;
        }

        __state = new NativeState { Target = ____lookAtTarget, Position = ____lookAtTarget.position,
            Weight = ____lookAtWeight, HeadWeight = ____lookAtHeadWeight };
        var toward = __state.Position - ____eyeTransform.position;
        var right = Vector3.Cross(Vector3.up, toward).normalized;
        if (right.sqrMagnitude > 0.01f)
            ____lookAtTarget.position = ____eyeTransform.position + Quaternion.AngleAxis(plugin.yaw, Vector3.up) *
                Quaternion.AngleAxis(-plugin.pitch, right) * toward;
        ____lookAtWeight = Mathf.Max(____lookAtWeight, 0.72f * plugin.influence);
        ____lookAtHeadWeight = Mathf.Max(____lookAtHeadWeight, 0.72f * plugin.influence);
    }

    private static void RestoreNativeLook(NativeState __state, ref float ____lookAtWeight, ref float ____lookAtHeadWeight)
    {
        if (!__state.Target) return;
        __state.Target.position = __state.Position;
        ____lookAtWeight = __state.Weight;
        ____lookAtHeadWeight = __state.HeadWeight;
    }

    private bool Sample(HeroineLookDirectionService look, HeroineService actor, Transform eye, Transform body, Transform target)
    {
        if (currentLook != look)
        {
            currentLook = look;
            sampledFrame = -1;
            ResetBlend();
        }
        if (sampledFrame == Time.frameCount) return influence > 0.005f;
        sampledFrame = Time.frameCount;

        var ai = AIMod.Instance;
        bool inCall = ai != null && ai.IsContinuousCallActive;
        var pressedActor = touchPlugin == null ? null : pressOwnerField.GetValue(touchPlugin) as HeroineService;
        bool heldHead = pressedActor == actor && (string)pressedPartField.GetValue(touchPlugin) == "头部" && Input.GetMouseButton(0);
        bool touching = heldHead || (touchActor == actor && touchPlugin != null &&
            (Time.realtimeSinceStartup < touchUntil || (bool)eyesClosedField.GetValue(touchPlugin)));
        if (!inCall && !touching && influence <= 0.005f) return false;
        if (!CanFollow(actor)) { ResetBlend(); return false; }

        float desiredYaw = 0f, desiredPitch = 0f, desiredInfluence = 0f;
        var camera = ViewCamera();
        if ((inCall || touching) && camera && camera.isActiveAndEnabled)
        {
            var screen = camera.WorldToViewportPoint(eye.position);
            var toCamera = camera.transform.position - eye.position;
            if (screen.z > 0.25f && screen.x > -0.12f && screen.x < 1.12f && screen.y > -0.12f && screen.y < 1.12f &&
                toCamera.sqrMagnitude > 0.16f)
            {
                bool leaning = scriptedHeadPat != null && (bool)scriptedHeadPat.GetValue(null, null);
                var headForward = look.HeadTransform ? look.HeadTransform.forward : eye.forward;
                var forward = body ? body.forward : headForward;
                // Some rigs orient the body marker backward. Use the game's head axis to pick its forward hemisphere.
                if (Vector3.Dot(Vector3.ProjectOnPlane(forward, Vector3.up),
                    Vector3.ProjectOnPlane(headForward, Vector3.up)) < -0.1f) forward = -forward;
                MeasureCorrection(target.position - eye.position, forward, toCamera, touching || leaning,
                    out desiredYaw, out desiredPitch, out desiredInfluence);
            }
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.08f);
        yaw = Mathf.SmoothDamp(yaw, desiredYaw, ref yawVelocity, 0.24f, 44f, dt);
        pitch = Mathf.SmoothDamp(pitch, desiredPitch, ref pitchVelocity, 0.24f, 32f, dt);
        influence = Mathf.SmoothDamp(influence, desiredInfluence, ref influenceVelocity, 0.28f, 4f, dt);
        if (!loggedFollow && influence > 0.15f && Mathf.Abs(yaw) + Mathf.Abs(pitch) > 1f)
        {
            loggedFollow = true;
            Logger.LogInfo("Active camera is guiding a bounded head/eye correction.");
        }
        return influence > 0.005f;
    }

    private Camera ViewCamera()
    {
        if (freecamActive != null && freecamCamera != null && (bool)freecamActive.GetValue(null))
        {
            var custom = freecamCamera.GetValue(null) as Camera;
            if (custom && custom.isActiveAndEnabled) return custom;
        }
        return Camera.main;
    }

    internal static void MeasureCorrection(Vector3 baseline, Vector3 bodyForward, Vector3 camera, bool gentle,
        out float yaw, out float pitch, out float influence)
    {
        yaw = pitch = influence = 0f;
        var originalFlat = Vector3.ProjectOnPlane(baseline, Vector3.up);
        var cameraFlat = Vector3.ProjectOnPlane(camera, Vector3.up);
        if (originalFlat.sqrMagnitude < 0.01f || cameraFlat.sqrMagnitude < 0.01f) return;
        var front = Vector3.ProjectOnPlane(bodyForward, Vector3.up);
        if (front.sqrMagnitude < 0.01f) front = originalFlat;

        var fromFront = Vector3.Angle(front, cameraFlat);
        var horizontal = Vector3.SignedAngle(originalFlat, cameraFlat, Vector3.up);
        var elevation = Elevation(camera, cameraFlat) - Elevation(baseline, originalFlat);
        influence = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(63f, 108f, fromFront))) *
            (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(32f, 55f, Mathf.Abs(elevation))));
        yaw = Mathf.Sin(Mathf.Clamp(horizontal / 90f, -1f, 1f) * Mathf.PI * 0.5f) *
            (gentle ? 8f : 12f) * influence;
        pitch = Mathf.Clamp(elevation * 0.60f, gentle ? -4f : -6f, gentle ? 4f : 6f) * influence;
    }

    private static float Elevation(Vector3 direction, Vector3 horizontal)
    {
        return Mathf.Atan2(direction.y, horizontal.magnitude) * Mathf.Rad2Deg;
    }

    private bool CanFollow(HeroineService actor)
    {
        if (!room) room = FindObjectOfType<RoomGameManager>();
        if (!heroineAi) heroineAi = FindObjectOfType<HeroineAI>();
        if (!room || room.CurrentMainState != RoomGameManager.MainState.Idle || !heroineAi ||
            actor.IsLeaveChair() || actor.IsMovingLocation() || actor.IsSleeping() || actor.IsPlayingPomodoroAction()) return false;
        if (touchPlugin != null && shyOwnerField.GetValue(touchPlugin) as HeroineService == actor) return false;
        var timer = timerField.GetValue(heroineAi) as TimerCoreService;
        var state = actor.GetCurrentAIState();
        return timer != null && !timer.IsTimerRunning() && state != HeroineAI.ActionStateType.MainStory &&
            state != HeroineAI.ActionStateType.WantTalk && state != HeroineAI.ActionStateType.GameStartDirection &&
            state != HeroineAI.ActionStateType.GameEndTalk;
    }

    private void ResetBlend()
    {
        yaw = pitch = influence = yawVelocity = pitchVelocity = influenceVelocity = 0f;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (harmony != null) harmony.UnpatchSelf();
    }
}
