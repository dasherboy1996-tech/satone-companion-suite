using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using AIChat.Utils;
using BepInEx;
using Bulbul;
using ChillAIMod;
using DG.Tweening;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.touch", "Satone Touch", "0.8.0")]
[BepInDependency("com.username.chillaimod")]
[DefaultExecutionOrder(500)]
public sealed partial class SatoneTouch : BaseUnityPlugin
{
    private const float HoldTime = 0.42f;
    private const float HandHoldTime = 0.62f;
    private const float CloseEyesAt = 1.15f;
    private const float PetSessionGap = 1.6f;
    private const float PetPoseGrace = 0.65f;
    private const float ContextSeconds = 40f;
    private const float TouchTurnDelay = 0.65f;
    private static SatoneTouch instance;
    private Harmony harmony;
    private RoomGameManager room;
    private FieldInfo serviceField, animatorField, layerField, lookField, lookRequestField, faceField;
    private HeroineService touchPress;
    private int touchLayers;
    private string pressedPart;
    private bool gestureCommitted, eyesRequested;
    private Vector2 pressPoint;
    private Vector2 previousHeadPoint, headTravel;
    private float headStrokeLeft, headStrokeRight;
    private float pressedAt, hintUntil, restoreAt;
    private string hint;
    private Vector2 hintPoint;
    private Font font;
    private long? gazeRequest;
    private HeroineService gazeOwner;
    private readonly List<TouchEvent> touches = new List<TouchEvent>();
    private TouchEvent headPetSession;
    private Animator cachedAnimator;
    private Transform rigHead;
    private Transform[] rig;
    private SkinnedMeshRenderer faceModel;
    private Mesh faceMesh;
    private Camera faceCamera;
    private Rect faceRect;
    private float faceDepth, faceRefreshAt;
    private bool hasFaceRect;
    private readonly List<Vector3> faceVertices = new List<Vector3>();
    private bool warned;
    private float nextTouchTurn;
    private float nextDeliberateReply;
    private string dedicatedPrompt;
    private TouchEvent[] dedicatedBatch;
    private MethodInfo startInCall;
    private static MethodInfo callUiHit;
    private FieldInfo timerField;
    private HeroineAI heroineAi;
    private readonly ConditionalWeakTable<string, TurnSource> turnSources = new ConditionalWeakTable<string, TurnSource>();
    private HeroineService lastTouchedHeroine;
    private readonly Dictionary<HumanBodyBones, Transform> bones = new Dictionary<HumanBodyBones, Transform>();

    private sealed class TouchEvent
    {
        internal string Part, Gesture;
        internal float Time, Seconds;
        internal int Count = 1;
        internal bool AllowStandalone = true;
    }

    private sealed class TurnSource { internal string Name; }

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            serviceField = AccessTools.Field(typeof(FacilityClickHeroine), "_heroineService");
            layerField = AccessTools.Field(typeof(FacilityClickHeroine), "_heroineLayerMask");
            animatorField = AccessTools.Field(typeof(HeroineService), "_animator");
            lookField = AccessTools.Field(typeof(HeroineService), "_lookDirectionService");
            lookRequestField = AccessTools.Field(typeof(HeroineLookDirectionService), "lookRequestId");
            faceField = AccessTools.Field(typeof(HeroineLookDirectionService), "_faceSkin");
            timerField = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
            var click = AccessTools.Method(typeof(FacilityClickHeroine), "ReactionReady", new[] { typeof(FacilityClickHeroine.ReactionType) });
            var hitTest = AccessTools.Method(typeof(FacilityClickHeroine), "UpdateHeroineClickFlag", Type.EmptyTypes);
            var build = AccessTools.Method(typeof(LLMUtils), "BuildRequestBody", new[] { typeof(LLMRequestContext) });
            var start = AccessTools.Method(typeof(AIMod), "AIProcessRoutine", new[] { typeof(string), typeof(string) });
            if (click == null || click.ReturnType != typeof(bool) || hitTest == null || build == null || serviceField == null ||
                start == null || animatorField == null || layerField == null || lookField == null) throw new MissingMemberException("Room touch entry points");

            harmony.Patch(hitTest, postfix: new HarmonyMethod(typeof(SatoneTouch), "ExtendDetailedHit"));
            harmony.Patch(click, prefix: new HarmonyMethod(typeof(SatoneTouch), "ReplaceRoomClick") { priority = Priority.First });
            harmony.Patch(build, postfix: new HarmonyMethod(typeof(SatoneTouch), "AttachTouchContext"));
            harmony.Patch(start, prefix: new HarmonyMethod(typeof(SatoneTouch), "TrackTouchTurnSource"));
            InstallStoryHitbox();
            instance = this;
            Logger.LogInfo("Room touch ready with head strokes, held head pats and shy reactions.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Room touch module could not start: " + error.GetBaseException().GetType().Name);
        }
    }

    private bool IsNormalRoom()
    {
        if (!room) room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        return room && room.CurrentMainState == RoomGameManager.MainState.Idle;
    }

    private static bool ReplaceRoomClick(FacilityClickHeroine __instance, FacilityClickHeroine.ReactionType __0, ref bool __result)
    {
        var plugin = instance;
        if (plugin == null || __0 != FacilityClickHeroine.ReactionType.Click ||
            ReferenceEquals(plugin.storyClickFrom, __instance) || !plugin.IsNormalRoom()) return true;
        __result = true;
        try
        {
            if (!Input.GetMouseButtonDown(0) || !Application.isFocused) return false;
            var point = (Vector2)Input.mousePosition;
            if (OverCallControls(point)) return false;
            var service = plugin.serviceField.GetValue(__instance) as HeroineService;
            int layers = (int)plugin.layerField.GetValue(__instance);
            var part = plugin.FindPart(service, layers, point);
            if (part == null) return false;

            if (!CanTouch(service)) return false;
            plugin.touchPress = service;
            plugin.touchLayers = layers;
            plugin.pressedPart = part;
            plugin.gestureCommitted = plugin.eyesRequested = false;
            plugin.pressedAt = Time.realtimeSinceStartup;
            plugin.pressPoint = point;
            plugin.previousHeadPoint = point;
            plugin.headTravel = Vector2.zero;
            plugin.headStrokeLeft = plugin.headStrokeRight = point.x;
            if (part == "头部")
            {
                if (plugin.wantEyesClosed && plugin.releaseHeadPoseAt > 0f)
                    plugin.releaseHeadPoseAt = Mathf.Max(plugin.releaseHeadPoseAt, plugin.pressedAt + HoldTime + 0.05f);
                if (plugin.headPetSession == null) plugin.ShowHint("按住或左右滑动", point, HoldTime);
            }
            else if (IsHand(part)) plugin.ShowHint("按住片刻握手", point, HandHoldTime);
        }
        catch (Exception error) { plugin.WarnTouch(error); }
        return false;
    }

    private static void ExtendDetailedHit(FacilityClickHeroine __instance)
    {
        var plugin = instance;
        if (plugin == null || __instance.IsClickedHeroineCurrentFrame || !Input.GetMouseButtonDown(0) || !plugin.IsNormalRoom()) return;
        try
        {
            var point = (Vector2)Input.mousePosition;
            if (OverCallControls(point)) return;
            var service = plugin.serviceField.GetValue(__instance) as HeroineService;
            if (!CanTouch(service)) return;
            // The game's click path still validates focus and UI before a detailed hit becomes a touch.
            if (IsSmallPart(plugin.FindPart(service, (int)plugin.layerField.GetValue(__instance), point)))
                __instance.IsClickedHeroineCurrentFrame = true;
        }
        catch (Exception error) { plugin.WarnTouch(error); }
    }

    private static bool OverCallControls(Vector2 point)
    {
        var ai = AIMod.Instance;
        if (ai == null || !ai.IsContinuousCallActive) return false;
        if (callUiHit == null)
        {
            var bridge = AccessTools.TypeByName("CallCameraBridge");
            if (bridge != null) callUiHit = AccessTools.Method(bridge, "IsPointerOverCallPanels");
        }
        if (callUiHit != null) return (bool)callUiHit.Invoke(null, new object[] { point });
        float top = Mathf.Min(92, Screen.height * 0.12f);
        float height = Mathf.Clamp(Screen.height * 0.22f, 58, 142) + 143;
        return point.x > Screen.width - 272 && Screen.height - point.y >= top && Screen.height - point.y <= top + height;
    }

    private void Update()
    {
        if (instance != this) return;
        float now = Time.realtimeSinceStartup;
        if (gazeRequest.HasValue && now >= restoreAt) RestoreGaze();
        if (!touchPress)
        {
            if (headPetSession != null && PetSessionReady(headPetSession.Time, now)) FinishHeadPet(now);
            if (touches.Count > 0 && now >= nextTouchTurn && !Input.GetMouseButton(0))
                TryStartTouchTurn(now);
            return;
        }
        var service = touchPress;
        var current = (Vector2)Input.mousePosition;
        if (!IsNormalRoom() || !Application.isFocused || !CanTouch(service) || OverCallControls(current))
        {
            EndTouchPress();
            return;
        }
        bool held = Input.GetMouseButton(0);
        float elapsed = now - pressedAt;
        if (!held && gestureCommitted) { EndTouchPress(true); return; }
        try
        {
            if (pressedPart == "头部")
            {
                UpdateHeadTouch(service, current, held, elapsed);
                return;
            }
            if ((current - pressPoint).sqrMagnitude > DragToleranceSquared(Screen.height)) { EndTouchPress(); return; }
            if (held && !(elapsed >= HandHoldTime && IsHand(pressedPart))) return;
            var gesture = ResolveGesture(pressedPart, FindPart(service, touchLayers, current), elapsed);
            if (gesture != null) RecordTouch(service, pressedPart, gesture, current);
            EndTouchPress();
        }
        catch (Exception error) { EndTouchPress(); WarnTouch(error); }
    }

    private void UpdateHeadTouch(HeroineService service, Vector2 current, bool held, float elapsed)
    {
        var part = FindPart(service, touchLayers, current);
        if (!IsHeadPart(part)) { EndTouchPress(); return; }
        var step = current - previousHeadPoint;
        previousHeadPoint = current;
        headTravel += new Vector2(Mathf.Abs(step.x), Mathf.Abs(step.y));
        headStrokeLeft = Mathf.Min(headStrokeLeft, current.x);
        headStrokeRight = Mathf.Max(headStrokeRight, current.x);
        var offset = current - pressPoint;
        float span = hasFaceRect ? faceRect.width : 0f;
        float excursion = headStrokeRight - headStrokeLeft;
        bool stroke = IsHeadStroke(headTravel, excursion, span, Screen.height);
        bool leftHoldArea = Mathf.Max(excursion, Mathf.Abs(offset.y)) >= HeadStrokeThreshold(span, Screen.height);
        bool steady = offset.sqrMagnitude <= DragToleranceSquared(Screen.height) && !leftHoldArea;
        if (!gestureCommitted && (stroke || (held && steady && part == "头部" && elapsed >= HoldTime)))
        {
            RecordTouch(service, "头部", "摸头", current);
            gestureCommitted = true;
        }
        if (gestureCommitted && !eyesRequested && (stroke || elapsed >= CloseEyesAt || wantEyesClosed))
        {
            eyesRequested = true;
            BeginEyeClose(service);
        }
        if (held) return;
        if (!gestureCommitted && steady && ResolveGesture("头部", part, elapsed) == "轻碰")
            RecordTouch(service, "头部", "轻碰", current);
        EndTouchPress(true);
    }

    private static float HeadStrokeThreshold(float faceWidth, int screenHeight)
    {
        return Mathf.Max(8f, Mathf.Min(screenHeight * 0.022f, faceWidth * 0.19f));
    }

    internal static bool PetSessionReady(float lastContact, float now)
    {
        return now - lastContact >= PetSessionGap;
    }

    internal static bool IsHeadStroke(Vector2 travel, float excursion, float faceWidth, int screenHeight)
    {
        float threshold = HeadStrokeThreshold(faceWidth, screenHeight);
        return travel.x >= threshold && excursion >= threshold * 0.65f && travel.x >= travel.y * 1.35f;
    }

    private void EndTouchPress(bool released = false)
    {
        float now = Time.realtimeSinceStartup;
        if (gestureCommitted && pressedPart == "头部" && headPetSession != null)
        {
            headPetSession.Seconds += Mathf.Max(0f, now - pressedAt);
            headPetSession.Time = now;
            if (released && wantEyesClosed) releaseHeadPoseAt = now + PetPoseGrace;
        }
        touchPress = null;
        gestureCommitted = eyesRequested = false;
        if (!released || releaseHeadPoseAt <= now) EndEyeClose();
    }

    private static bool CanTouch(HeroineService service)
    {
        return service && !service.IsLeaveChair() && !service.IsMovingLocation();
    }

    private static float DragToleranceSquared(int height)
    {
        float tolerance = Mathf.Clamp(height * 0.015f, 8f, 26f);
        return tolerance * tolerance;
    }

    internal static string ResolveGesture(string down, string up, float elapsed)
    {
        if (down == null || down != up) return null;
        if (down == "头部" && elapsed >= HoldTime) return "摸头";
        if (IsHand(down) && elapsed >= HandHoldTime) return "握手";
        return elapsed < 0.8f ? "轻碰" : null;
    }

    private static bool IsHeadPart(string part) { return part == "头部" || part == "脸颊"; }

    private static bool IsHand(string part) { return part == "左手" || part == "右手"; }

    private static bool IsSmallPart(string part) { return IsHeadPart(part) || IsHand(part); }

    private string FindPart(HeroineService service, int layers, Vector2 point)
    {
        var camera = Camera.main;
        if (!service || !camera || layers == 0) return null;
        var ray = camera.ScreenPointToRay(point);
        RaycastHit hit;
        bool nativeHit = Physics.Raycast(ray, out hit, Mathf.Infinity, layers);

        var animator = animatorField.GetValue(service) as Animator;
        var look = lookField.GetValue(service) as HeroineLookDirectionService;
        var nativeHead = look == null ? null : look.HeadTransform;
        if (animator != cachedAnimator || nativeHead != rigHead)
        {
            cachedAnimator = animator;
            rigHead = nativeHead;
            bones.Clear();
            faceModel = look == null || faceField == null ? null : faceField.GetValue(look) as SkinnedMeshRenderer;
            // The scene contains several copies of these bone names. Use the rig that actually skins the active face.
            var rigRoot = FindCharacterHips(faceModel && faceModel.rootBone ? faceModel.rootBone : nativeHead);
            if (!rigRoot && animator) rigRoot = animator.transform;
            rig = rigRoot ? rigRoot.GetComponentsInChildren<Transform>(true) : new Transform[0];
            faceRefreshAt = 0;
            hasFaceRect = false;
        }

        var head = FindBone(HumanBodyBones.Head);
        if (!head) head = nativeHead;
        var neck = FindBone(HumanBodyBones.Neck);
        if (!neck && head) neck = head.parent;
        var leftShoulder = FindBone(HumanBodyBones.LeftUpperArm);
        var rightShoulder = FindBone(HumanBodyBones.RightUpperArm);
        float shoulderWidth = ProjectedLength(camera, leftShoulder, rightShoulder);
        float minimum = Mathf.Max(8f, Screen.height * 0.011f);
        bool allowSmallParts = nativeHit || (!service.IsLeaveChair() && !service.IsMovingLocation());
        var leftHand = FindBone(HumanBodyBones.LeftHand);
        var rightHand = FindBone(HumanBodyBones.RightHand);
        if (allowSmallParts)
        {
            Rect face;
            float headDepth;
            string headPart = TryGetFaceRegion(camera, head, neck, shoulderWidth, minimum, out face, out headDepth)
                ? PickHeadPart(point, face) : null;
            float leftDepth, rightDepth;
            bool left = HitHand(camera, point, leftHand, true, minimum, shoulderWidth, out leftDepth);
            bool right = HitHand(camera, point, rightHand, false, minimum, shoulderWidth, out rightDepth);
            if (left || right)
            {
                bool useLeft = left && (!right || leftDepth <= rightDepth);
                if (headPart == null || (useLeft ? leftDepth : rightDepth) < headDepth)
                    return useLeft ? "左手" : "右手";
            }
            if (headPart != null) return headPart;
        }

        if (!nativeHit) return null;

        float limb = Mathf.Max(minimum * 0.65f, shoulderWidth * 0.14f);
        var pick = new BodyPick(camera.WorldToScreenPoint(hit.point).z);
        pick.Consider(camera, point, leftShoulder, leftShoulder, limb * 0.88f, "左肩", 0.02f);
        pick.Consider(camera, point, rightShoulder, rightShoulder, limb * 0.88f, "右肩", 0.02f);
        var leftElbow = FindBone(HumanBodyBones.LeftLowerArm);
        var rightElbow = FindBone(HumanBodyBones.RightLowerArm);
        pick.ConsiderLimb(camera, point, leftShoulder, leftElbow, leftHand, limb, "左臂", 0.12f);
        pick.ConsiderLimb(camera, point, rightShoulder, rightElbow, rightHand, limb, "右臂", 0.12f);
        pick.ConsiderLimb(camera, point, FindBone(HumanBodyBones.LeftUpperLeg), FindBone(HumanBodyBones.LeftLowerLeg),
            FindBone(HumanBodyBones.LeftFoot), limb * 1.25f, "左腿", 0.14f);
        pick.ConsiderLimb(camera, point, FindBone(HumanBodyBones.RightUpperLeg), FindBone(HumanBodyBones.RightLowerLeg),
            FindBone(HumanBodyBones.RightFoot), limb * 1.25f, "右腿", 0.14f);
        pick.ConsiderLimb(camera, point, neck, FindBone(HumanBodyBones.Spine), FindBone(HumanBodyBones.Hips),
            Mathf.Max(minimum, shoulderWidth * 0.36f), "上身", 0.24f);
        return pick.Part;
    }

    private sealed class BodyPick
    {
        private float score = Single.PositiveInfinity;
        private readonly float colliderDepth;
        internal string Part { get; private set; }

        internal BodyPick(float colliderDepth) { this.colliderDepth = colliderDepth; }

        internal void ConsiderLimb(Camera camera, Vector2 point, Transform start, Transform joint, Transform end,
            float radius, string name, float bias)
        {
            Consider(camera, point, start, joint, radius, name, bias);
            Consider(camera, point, joint, end, radius, name, bias);
        }

        internal void Consider(Camera camera, Vector2 point, Transform a, Transform b, float radius, string name, float bias)
        {
            float distance, depth;
            if (!SegmentDistance(camera, point, a, b, out distance, out depth) || distance > radius) return;
            var candidate = distance / radius + bias + Mathf.Clamp((depth - colliderDepth) * 0.65f, -0.22f, 0.42f);
            if (candidate >= score) return;
            score = candidate;
            Part = name;
        }
    }

    private static Transform FindCharacterHips(Transform start)
    {
        for (var current = start; current; current = current.parent)
            if (String.Equals(current.name, "Character_Hips", StringComparison.OrdinalIgnoreCase)) return current;
        return null;
    }

    private Transform FindBone(HumanBodyBones bone)
    {
        Transform found;
        if (bones.TryGetValue(bone, out found)) return found;
        string expected = "Character_" + RigBoneName(bone);
        if (rig != null)
            foreach (var candidate in rig)
                if (candidate && String.Equals(candidate.name, expected, StringComparison.OrdinalIgnoreCase))
                {
                    found = candidate;
                    break;
                }
        if (!found && cachedAnimator && cachedAnimator.isHuman && cachedAnimator.avatar && cachedAnimator.avatar.isValid)
            found = cachedAnimator.GetBoneTransform(bone);
        if (!found && rig != null)
        {
            foreach (var candidate in rig)
            {
                if (!candidate || !NameMatchesBone(candidate.name, bone.ToString())) continue;
                found = candidate;
                break;
            }
        }
        bones[bone] = found;
        return found;
    }

    private static string RigBoneName(HumanBodyBones bone)
    {
        switch (bone)
        {
            case HumanBodyBones.LeftUpperArm: return "LeftArm";
            case HumanBodyBones.RightUpperArm: return "RightArm";
            case HumanBodyBones.LeftLowerArm: return "LeftForeArm";
            case HumanBodyBones.RightLowerArm: return "RightForeArm";
            case HumanBodyBones.LeftUpperLeg: return "LeftUpLeg";
            case HumanBodyBones.RightUpperLeg: return "RightUpLeg";
            case HumanBodyBones.LeftLowerLeg: return "LeftLeg";
            case HumanBodyBones.RightLowerLeg: return "RightLeg";
            case HumanBodyBones.LeftIndexProximal: return "LeftHandIndex1";
            case HumanBodyBones.RightIndexProximal: return "RightHandIndex1";
            case HumanBodyBones.LeftIndexDistal: return "LeftHandIndex4";
            case HumanBodyBones.RightIndexDistal: return "RightHandIndex4";
            case HumanBodyBones.LeftMiddleProximal: return "LeftHandMiddle1";
            case HumanBodyBones.RightMiddleProximal: return "RightHandMiddle1";
            case HumanBodyBones.LeftMiddleDistal: return "LeftHandMiddle4";
            case HumanBodyBones.RightMiddleDistal: return "RightHandMiddle4";
            default: return bone.ToString();
        }
    }

    private static bool NameMatchesBone(string raw, string canonical)
    {
        string name = raw.Replace("_", "").Replace(" ", "").Replace("-", "").Replace(".", "").ToLowerInvariant();
        string simple = canonical.ToLowerInvariant();
        if (name.EndsWith(simple, StringComparison.Ordinal)) return true;
        bool left = simple.StartsWith("left", StringComparison.Ordinal);
        bool right = simple.StartsWith("right", StringComparison.Ordinal);
        if (!left && !right) return false;
        string part = simple.Substring(left ? 4 : 5);
        string side = left ? "l" : "r";
        return name.EndsWith(side + part, StringComparison.Ordinal) || name.EndsWith(part + side, StringComparison.Ordinal);
    }

    private static string PickHeadPart(Vector2 point, Rect face)
    {
        if (face.width <= 1 || face.height <= 1) return null;
        float u = (point.x - face.xMin) / face.width;
        float v = (point.y - face.yMin) / face.height;
        // The cheek ellipses leave the middle of the face for an ordinary head touch.
        float cheekY = (v - 0.38f) / 0.18f;
        float cheekX = (u - (u < 0.5f ? 0.25f : 0.75f)) / 0.17f;
        if (cheekX * cheekX + cheekY * cheekY <= 1) return "脸颊";
        float headX = (u - 0.5f) / 0.68f;
        float headY = (v - 0.67f) / 0.75f;
        return headX * headX + headY * headY <= 1 ? "头部" : null;
    }

    private bool TryGetFaceRegion(Camera camera, Transform head, Transform neck, float shoulders, float minimum,
        out Rect face, out float depth)
    {
        var leftEye = FindBone(HumanBodyBones.LeftEye);
        var rightEye = FindBone(HumanBodyBones.RightEye);
        float eyeSpan = ProjectedLength(camera, leftEye, rightEye);
        float unit = Mathf.Max(minimum, Mathf.Max(eyeSpan, Mathf.Max(shoulders * 0.36f, ProjectedLength(camera, head, neck) * 0.9f)));
        if (TryProjectFaceMesh(camera, unit, out face, out depth)) return true;
        if (leftEye && rightEye)
        {
            var eye = camera.WorldToScreenPoint((leftEye.position + rightEye.position) * 0.5f);
            face = new Rect(eye.x - unit * 0.99f, eye.y - unit * 1.02f, unit * 1.98f, unit * 1.73f);
            depth = eye.z;
            return depth > 0;
        }
        if (head)
        {
            var upright = neck ? (head.position - neck.position).normalized : head.up;
            var anchor = camera.WorldToScreenPoint(head.position + upright * (neck ? Vector3.Distance(head.position, neck.position) * 0.47f : 0));
            face = new Rect(anchor.x - unit, anchor.y - unit * 0.65f, unit * 2, unit * 1.65f);
            depth = anchor.z;
            return depth > 0;
        }
        face = new Rect();
        depth = 0;
        return false;
    }

    private bool TryProjectFaceMesh(Camera camera, float unit, out Rect face, out float depth)
    {
        float now = Time.realtimeSinceStartup;
        if (faceCamera != camera || now >= faceRefreshAt)
        {
            faceCamera = camera;
            faceRefreshAt = now + 0.07f;
            hasFaceRect = false;
            if (faceModel && faceModel.enabled && faceModel.gameObject.activeInHierarchy && faceModel.sharedMesh)
            {
                try
                {
                    if (!faceMesh) faceMesh = new Mesh();
                    faceModel.BakeMesh(faceMesh);
                    faceMesh.GetVertices(faceVertices);
                }
                catch (Exception error)
                {
                    faceVertices.Clear();
                    WarnTouch(error);
                }
                float minX = Single.PositiveInfinity, minY = Single.PositiveInfinity;
                float maxX = Single.NegativeInfinity, maxY = Single.NegativeInfinity;
                float closest = Single.PositiveInfinity;
                foreach (var vertex in faceVertices)
                {
                    var screen = camera.WorldToScreenPoint(faceModel.transform.TransformPoint(vertex));
                    if (screen.z <= 0) continue;
                    minX = Mathf.Min(minX, screen.x);
                    maxX = Mathf.Max(maxX, screen.x);
                    minY = Mathf.Min(minY, screen.y);
                    maxY = Mathf.Max(maxY, screen.y);
                    closest = Mathf.Min(closest, screen.z);
                }
                float width = maxX - minX, height = maxY - minY;
                if (width >= unit * 0.55f && height >= unit * 0.55f && width <= unit * 7f && height <= unit * 6f)
                {
                    faceRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
                    faceDepth = closest;
                    hasFaceRect = true;
                }
            }
        }
        face = faceRect;
        depth = faceDepth;
        return hasFaceRect;
    }

    private bool HitHand(Camera camera, Vector2 point, Transform wrist, bool left, float minimum, float shoulders,
        out float depth)
    {
        depth = Single.PositiveInfinity;
        if (!wrist) return false;
        var wristView = camera.WorldToScreenPoint(wrist.position);
        if (wristView.z <= 0) return false;
        var middle = FindBone(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
        var index = FindBone(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
        var middleTip = FindBone(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
        var indexTip = FindBone(left ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
        float size = Mathf.Max(minimum * 0.70f, Mathf.Max(shoulders * 0.095f, ProjectedLength(camera, wrist, middle) * 0.48f));
        if (!NearSegment(camera, point, wrist, middle, size) && !NearSegment(camera, point, wrist, index, size) &&
            !NearSegment(camera, point, middle, middleTip, size * 0.70f) && !NearSegment(camera, point, index, indexTip, size * 0.60f) &&
            !NearBone(camera, point, wrist, size)) return false;
        depth = middle ? Mathf.Min(wristView.z, camera.WorldToScreenPoint(middle.position).z) : wristView.z;
        return depth > 0;
    }

    private static float ProjectedLength(Camera camera, Transform a, Transform b)
    {
        if (!a || !b) return 0;
        return Vector2.Distance(camera.WorldToScreenPoint(a.position), camera.WorldToScreenPoint(b.position));
    }

    private static bool NearBone(Camera camera, Vector2 point, Transform bone, float radius)
    {
        if (!bone) return false;
        var screen = camera.WorldToScreenPoint(bone.position);
        return screen.z > 0 && (point - (Vector2)screen).sqrMagnitude <= radius * radius;
    }

    private static bool NearSegment(Camera camera, Vector2 point, Transform a, Transform b, float radius)
    {
        float distance, depth;
        return SegmentDistance(camera, point, a, b, out distance, out depth) && distance <= radius;
    }

    private static bool SegmentDistance(Camera camera, Vector2 point, Transform a, Transform b, out float distance, out float depth)
    {
        distance = depth = 0;
        if (!a || !b) return false;
        var start = camera.WorldToScreenPoint(a.position);
        var end = camera.WorldToScreenPoint(b.position);
        if (start.z <= 0 || end.z <= 0) return false;
        var segment = (Vector2)(end - start);
        var toPoint = point - (Vector2)start;
        float fraction = segment.sqrMagnitude > 0.01f ? Mathf.Clamp01(Vector2.Dot(toPoint, segment) / segment.sqrMagnitude) : 0;
        distance = (toPoint - segment * fraction).magnitude;
        depth = Mathf.Lerp(start.z, end.z, fraction);
        return true;
    }

    private void RecordTouch(HeroineService service, string part, string gesture, Vector2 point)
    {
        float now = Time.realtimeSinceStartup;
        lastTouchedHeroine = service;
        if (gesture == "摸头")
        {
            if (headPetSession == null)
            {
                headPetSession = new TouchEvent { Part = part, Gesture = gesture, Time = now,
                    AllowStandalone = CanStartTouchReply() };
                ShowHint("正在摸头", point, 1.4f);
                var chat = AIMod.Instance;
                if (service.IsFinishedVoice && !service.IsSleeping() &&
                    (chat == null || (!chat.IsBusy && !chat.IsContinuousCallActive)))
                    LookTowardUser(service, 0.8f, -5f, now + 1.05f);
            }
            else
            {
                headPetSession.Count++;
                headPetSession.Time = now;
            }
            return;
        }
        RemoveExpired(now);
        bool deliberate = (gesture != "轻碰" || part == "上身") && CanStartTouchReply();
        var recent = touches.Count == 0 ? null : touches[touches.Count - 1];
        if (recent != null && (recent.Part != part || recent.Gesture != gesture || now - recent.Time > 1.25f))
            recent = null;
        if (recent == null)
        {
            if (touches.Count == 4) touches.RemoveAt(0);
            touches.Add(new TouchEvent { Part = part, Gesture = gesture, Time = now, AllowStandalone = deliberate });
        }
        else
        {
            recent.Count = Mathf.Min(5, recent.Count + 1);
            recent.Time = now;
            recent.AllowStandalone = deliberate;
        }
        if (deliberate) nextTouchTurn = Mathf.Max(now + TouchTurnDelay, nextDeliberateReply);
        ShowHint(gesture + " · " + part, point, 1.4f);
        if (recent == null) Logger.LogInfo("Player room touch: " + gesture + " " + part + ".");
        if (IsHand(part)) BeginArmReach(service, part == "左手");
        else if (part == "上身") BeginShyReaction(service);

    }

    private void FinishHeadPet(float now)
    {
        var completed = headPetSession;
        headPetSession = null;
        if (!IsNormalRoom() || !CanTouch(lastTouchedHeroine)) return;
        RemoveExpired(now);
        if (touches.Count == 4) touches.RemoveAt(0);
        touches.Add(completed);
        if (completed.AllowStandalone) nextTouchTurn = Mathf.Max(now, nextDeliberateReply);
        Logger.LogInfo("Head pet recorded as one interaction (" + completed.Count + " strokes/holds).");
    }

    private void LookTowardUser(HeroineService service, float strength, float pitch, float until)
    {
        RestoreGaze();
        try
        {
            var look = lookField.GetValue(service);
            if (look == null || lookRequestField == null) return;
            long priorToken = (long)lookRequestField.GetValue(look);
            var token = service.ChangeLookScaleAnimation(strength, 0.24f, Ease.OutSine, pitch, false);
            if (token < 0 || token == priorToken) return;
            gazeOwner = service;
            gazeRequest = token;
            restoreAt = until;
        }
        catch (Exception error) { Logger.LogWarning("Head-pet gaze was skipped: " + error.GetBaseException().GetType().Name); }
    }

    private void ShowHint(string text, Vector2 position, float duration)
    {
        hint = text;
        hintPoint = position;
        hintUntil = Time.realtimeSinceStartup + duration;
    }

    private void OnGUI()
    {
        DrawStoryHitbox();
        if (hint == null || Time.realtimeSinceStartup >= hintUntil) return;
        if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Arial" }, 14);
        var old = GUI.skin.font;
        if (font) GUI.skin.font = font;
        try
        {
            float x = Mathf.Clamp(hintPoint.x + 16f, 0, Screen.width - 126f);
            float y = Mathf.Clamp(Screen.height - hintPoint.y - 35f, 0, Screen.height - 25f);
            GUI.Box(new Rect(x, y, 126, 25), hint);
        }
        finally { GUI.skin.font = old; }
    }

    private void RemoveExpired(float now) { touches.RemoveAll(item => now - item.Time > ContextSeconds); }
    private bool HasDeliberateTouch(float now)
    {
        RemoveExpired(now);
        return touches.Exists(item => item.AllowStandalone);
    }

    private bool CanStartTouchReply()
    {
        if (!heroineAi) heroineAi = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        var clock = !heroineAi || timerField == null ? null : timerField.GetValue(heroineAi) as TimerCoreService;
        return clock != null && !clock.IsTimerRunning();
    }

    private void TryStartTouchTurn(float now)
    {
        nextTouchTurn = now + 0.5f;
        if (!HasDeliberateTouch(now) || !IsNormalRoom()) return;
        if (!CanTouch(lastTouchedHeroine))
        {
            foreach (var item in touches) item.AllowStandalone = false;
            return;
        }
        var chat = AIMod.Instance;
        if (chat == null || chat.IsBusy || (lastTouchedHeroine && !lastTouchedHeroine.IsFinishedVoice) ||
            !IsChatEndpoint(chat.GetConfigValue("API_URL"))) return;
        if (!CanStartTouchReply())
        {
            // A touch in a focus session can inform the next player turn, but does not speak on its own.
            foreach (var item in touches) item.AllowStandalone = false;
            return;
        }
        bool local;
        if (Boolean.TryParse(chat.GetConfigValue("Use_Ollama_API"), out local) && local) return;

        var source = "satone-touch-action:" + Guid.NewGuid().ToString("N");
        var batch = touches.ToArray();
        dedicatedPrompt = DescribeTouchTurn(batch);
        dedicatedBatch = batch;
        bool started = false;
        try
        {
            if (chat.IsContinuousCallActive)
            {
                if (startInCall == null)
                {
                    var cameraBridge = AccessTools.TypeByName("CallCameraBridge");
                    if (cameraBridge != null) startInCall = AccessTools.Method(cameraBridge, "TryStartTouchTurnInCall");
                }
                if (startInCall == null) return;
                started = (bool)startInCall.Invoke(null, new object[] { chat, dedicatedPrompt, source });
            }
            else
            {
                string error;
                started = chat.TryStartTextConversation(dedicatedPrompt, source, out error);
            }
            if (started)
            {
                // The gesture description is also the text of the turn. Retire it even if request augmentation is unavailable.
                foreach (var item in batch) touches.Remove(item);
                nextDeliberateReply = now + 9f;
                Logger.LogInfo("Started one independent response to player touch.");
            }
        }
        catch (Exception error)
        {
            nextTouchTurn = now + 3f;
            WarnTouch(error);
        }
        finally { if (!started) ClearDedicatedTouch(); }
    }

    private void ClearDedicatedTouch() { dedicatedPrompt = null; dedicatedBatch = null; }

    private static string DescribeTouchTurn(TouchEvent[] batch)
    {
        var actions = new List<string>();
        foreach (var item in batch)
        {
            string text = item.Gesture == "摸头" ? (item.Count > 1 ? "连续摸了摸你的头" : "摸了摸你的头") :
                item.Gesture == "握手" ? "握住了你的" + item.Part : "轻碰了你的" + item.Part;
            if (!actions.Contains(text)) actions.Add(text);
        }
        return "（游戏内动作：玩家" + String.Join("、", actions.ToArray()) + "。）";
    }

    private static void TrackTouchTurnSource(string __0, string __1)
    {
        var plugin = instance;
        if (plugin == null || String.IsNullOrEmpty(__0)) return;
        plugin.turnSources.Remove(__0);
        plugin.turnSources.Add(__0, new TurnSource { Name = __1 });
    }

    private static void AttachTouchContext(LLMRequestContext __0, ref string __result)
    {
        var plugin = instance;
        if (plugin == null || __0.LogHeader != "AIChat" || __0.UseLocalOllama || String.IsNullOrWhiteSpace(__0.UserPrompt) ||
            __0.UserPrompt.StartsWith("【聪音主动陪伴】", StringComparison.Ordinal) || !IsChatEndpoint(__0.ApiUrl)) return;
        bool separate = ReferenceEquals(plugin.dedicatedPrompt, __0.UserPrompt);
        TurnSource source;
        if (!separate && plugin.turnSources.TryGetValue(__0.UserPrompt, out source) &&
            !String.IsNullOrEmpty(source.Name) && (source.Name.StartsWith("satone-video-event:", StringComparison.Ordinal) ||
            source.Name.StartsWith("satone-game-camera:", StringComparison.Ordinal) ||
            source.Name.StartsWith("satone-touch-action:", StringComparison.Ordinal))) return;
        plugin.RemoveExpired(Time.realtimeSinceStartup);
        var batch = separate ? plugin.dedicatedBatch : plugin.touches.ToArray();
        if (batch == null || batch.Length == 0) return;
        try
        {
            var events = new JArray();
            foreach (var item in batch)
            {
                var touch = new JObject { { "部位", item.Part }, { "动作", item.Gesture }, { "次数", item.Count } };
                if (item.Gesture == "摸头") touch["总抚摸秒数"] = Math.Round(item.Seconds, 1);
                if (item.Part == "上身") touch["角色反应"] = "愣一下，微微缩肩低头，害羞地回到原姿势";
                events.Add(touch);
            }
            var amended = AddTouchContext(__result, events, separate);
            if (String.Equals(amended, __result, StringComparison.Ordinal)) return;
            __result = amended;
            foreach (var item in batch) plugin.touches.Remove(item);
            if (separate) plugin.ClearDedicatedTouch();
            plugin.Logger.LogInfo("Attached player touches to " + (separate ? "a dedicated action turn." : "the current chat turn."));
        }
        catch (JsonException) { }
    }

    internal static bool IsChatEndpoint(string endpoint)
    {
        Uri uri;
        return Uri.TryCreate(endpoint, UriKind.Absolute, out uri) && uri.UserInfo.Length == 0 &&
            (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback));
    }

    private static string AddTouchContext(string body, JArray events, bool separate)
    {
        var root = JObject.Parse(body);
        var messages = root["messages"] as JArray;
        var system = messages == null ? null : messages.First as JObject;
        if (system == null || (string)system["role"] != "system") return body;
        string instruction = separate ?
            "这轮由玩家在游戏内的触碰动作触发，玩家没有说话。用一两句符合角色语气的话直接回应这个动作。若是轻碰上身，参考她已经做出的局促反应，可短暂停顿、略带害羞地回应或自然说清自己的感受。只说台词，不念动作提示，不另发动作指令。" :
            "这些是玩家在游戏里的动作，按时间顺序排列。玩家提起时据实回答。按当前话题交流，不必逐项汇报。";
        system["content"] = (string)system["content"] + "\n\n【刚才的游戏内触碰】" + instruction + "\n" + events.ToString(Formatting.None);
        return root.ToString(Formatting.None);
    }

    private void RestoreGaze()
    {
        var game = gazeOwner;
        var request = gazeRequest;
        gazeOwner = null;
        gazeRequest = null;
        if (!request.HasValue || !game) return;
        try { game.LookInitSlowly(request); }
        catch (Exception error) { Logger.LogWarning("Head-pet gaze could not reset: " + error.GetBaseException().GetType().Name); }
    }

    private void WarnTouch(Exception error)
    {
        if (warned) return;
        warned = true;
        Logger.LogWarning("Room touch could not be resolved: " + error.GetBaseException().GetType().Name);
    }

    private void OnDestroy()
    {
        StopTouchVisuals();
        RestoreGaze();
        if (faceMesh) Destroy(faceMesh);
        if (font) Destroy(font);
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
