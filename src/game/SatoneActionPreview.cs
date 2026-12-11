using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

[BepInPlugin("local.satone.action-preview", "Satone Action Preview", "0.2.12")]
[BepInDependency("com.username.chillaimod")]
public sealed class SatoneActionPreview : BaseUnityPlugin
{
    private sealed class Entry { internal int Id; internal string Name, Clip; }
    private static SatoneActionPreview instance;
    private readonly List<Entry> items = new List<Entry>();
    private readonly Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
    private FieldInfo animatorField, clockField, locationField;
    private HeroineService heroine;
    private HeroineAI ai;
    private RoomGameManager room;
    private Animator animator;
    private PlayableGraph graph;
    private AnimationClipPlayable liveClip;
    private AnimationPlayableOutput timedOutput;
    private float timedFrom;
    private AnimationMixerPlayable patMixer;
    private AnimationClipPlayable patApproach, patSeat;
    private float patStarted, patClipLength, patApproachLength, patSeatLength;
    private int patPhase;
    private const float LeanToPat = 1.48f, PatToSeat = 6.88f, HeadPatDuration = 8.85f;
    private const float PatPlaybackSeconds = 5.8f;
    private int index, oldMotion;
    private bool open, oldEvents, fallback, oldTalk, mouth;
    private bool chatClip;
    private bool chatMayOverlap;
    private int playingChatId;
    private bool earlyHeadPat, timelineAdvanced;
    private Transform[] patHands;
    private Vector3[] initialHandPositions;
    private float largestHandMotion;
    private float headPatNoticeUntil;
    private float ends;
    private string jump = "", status = "";
    private Font font;
    private JObject reviews;
    private string reviewPath, reviewNote = "", chatResult = "";
    private TransformPose[] poses;
    private Renderer[] previewRenderers;
    private bool[] rendererEnabled, rendererHidden;
    private LocationType previewLocation;
    private bool bedPreview;
    private Coroutine bedSequence;
    private RoomCameraManager bedCamera;
    private Pose originalCameraPose;
    private AnimationPlayableOutput bedOutput;
    private float bedFade;
    private bool startedInTemporaryView;
    private LocationType initialDisplay;
    private bool BedViewActive(){
        if(!bedPreview)return true;
        var location=ai && locationField!=null?locationField.GetValue(ai) as HeroineLocationService:null;
        return location!=null && location.DisplayLocation.CurrentValue == initialDisplay &&
            location.CurrentLocation == previewLocation &&
            location.IsTemporaryLocation == startedInTemporaryView;
    }

    private sealed class TransformPose
    {
        internal Transform Node;
        internal Vector3 Position, Scale;
        internal Quaternion Rotation;
    }

    private void Awake()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("satone-action-index"))
        using (var reader = new StreamReader(stream))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split('\t');
                int id;
                if (fields.Length == 3 && Int32.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    items.Add(new Entry { Id = id, Name = fields[1], Clip = fields[2] });
            }
        }
        animatorField = AccessTools.Field(typeof(HeroineService), "_animator");
        clockField = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
        locationField = AccessTools.Field(typeof(HeroineAI), "heroineLocationService");
        reviewPath = Path.Combine(Paths.ConfigPath, "SatoneActionReviews.json");
        try { reviews = File.Exists(reviewPath) ? JObject.Parse(File.ReadAllText(reviewPath)) : new JObject(); }
        catch (Exception error) { Logger.LogWarning("Action reviews could not be read: " + error.GetType().Name); }
        LoadReview();
        instance = this;
        Logger.LogInfo("Action review panel ready with " + items.Count + " entries. Toggle with Ctrl+Shift+F8.");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F8) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
        {
            open = !open;
            if (!open && !chatClip) StopPreview();
        }
        if (earlyHeadPat && patMixer.IsValid()) UpdateHeadPatSequence(Time.realtimeSinceStartup - patStarted);
        if (timedOutput.IsOutputValid())
        {
            float now = Time.realtimeSinceStartup;
            timedOutput.SetWeight(Mathf.Min(Ease((now - timedFrom) / 0.12f), Ease((ends - now) / 0.2f)));
        }
        if (chatClip && !timelineAdvanced && liveClip.IsValid() && liveClip.GetTime() >= 0.12)
        {
            timelineAdvanced = true;
            if (!patMixer.IsValid()) chatResult = playingChatId + " · 动画时间轴正在播放";
            Logger.LogInfo("Chat animation timeline advancing: " + playingChatId + ".");
        }
        if (animator && (Time.realtimeSinceStartup >= ends || !BedViewActive() || !IsSafeToPreview(chatClip, chatMayOverlap))) StopPreview();
    }

    private bool IsSafeToPreview(bool duringChat = false, bool allowBusy = false)
    {
        var chat = AIMod.Instance;
        if (chat != null && ((!allowBusy && chat.IsBusy) || (!duringChat && chat.IsContinuousCallActive))) return false;
        if (!room) room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        if (!room || room.CurrentMainState != RoomGameManager.MainState.Idle) return false;
        if (!heroine) heroine = UnityEngine.Object.FindObjectOfType<HeroineService>();
        if (!ai) ai = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        if (!heroine || !ai || clockField == null || heroine.IsMovingLocation() || heroine.IsLeaveChair()) return false;
        var timer = clockField.GetValue(ai) as TimerCoreService;
        return timer != null && !timer.IsTimerRunning();
    }

    private void LateUpdate()
    {
        if (!earlyHeadPat || !animator || patHands == null) return;
        if (patMixer.IsValid())
        {
            var elapsed = Time.realtimeSinceStartup - patStarted;
            var blend = Mathf.Min(Ease(elapsed / 0.54f), Ease((HeadPatDuration - elapsed) / 0.72f));
            if (blend < 1f && poses != null)
                foreach (var pose in poses)
                {
                    if (pose == null || !pose.Node) continue;
                    pose.Node.localPosition = Vector3.Lerp(pose.Position, pose.Node.localPosition, blend);
                    pose.Node.localRotation = Quaternion.Slerp(pose.Rotation, pose.Node.localRotation, blend);
                    pose.Node.localScale = Vector3.Lerp(pose.Scale, pose.Node.localScale, blend);
                }
            if (patPhase != 2) return;
        }
        for (int i = 0; i < patHands.Length; i++)
        {
            if (!patHands[i]) continue;
            var position = animator.transform.InverseTransformPoint(patHands[i].position);
            largestHandMotion = Mathf.Max(largestHandMotion, Vector3.Distance(initialHandPositions[i], position));
        }
    }

    private void OnGUI()
    {
        if (bedFade > 0f && Event.current.type == EventType.Repaint)
        {
            var previousColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, bedFade);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = previousColor;
        }
        if (!open && headPatNoticeUntil > Time.realtimeSinceStartup)
        {
            if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Arial" }, 14);
            var text = new GUIStyle(GUI.skin.box) { font = font ? font : GUI.skin.font };
            GUI.Box(new Rect(12, Mathf.Max(12, Screen.height - 100), Mathf.Min(294, Screen.width - 24), 25),
                chatResult, text);
        }
        if (!open || items.Count == 0) return;
        if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Arial" }, 14);
        var old = GUI.skin.font;
        if (font) GUI.skin.font = font;
        try
        {
            var item = items[index];
            var width = Mathf.Min(Screen.width - 24, 470);
            GUILayout.BeginArea(new Rect(12, 55, width, 290), GUI.skin.box);
            GUILayout.Label("聪音动作验收  " + (index + 1) + " / " + items.Count);
            GUILayout.Label(item.Id + "  " + item.Name);
            GUILayout.Label(String.IsNullOrEmpty(item.Clip) ? "原生状态试播" : item.Clip);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一项")) Select(index - 1);
            if (GUILayout.Button("试播")) Preview(item);
            if (GUILayout.Button("下一项")) Select(index + 1);
            if (GUILayout.Button("停止") && !chatClip) StopPreview();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            jump = GUILayout.TextField(jump, 12);
            if (GUILayout.Button("跳到编号", GUILayout.Width(94)))
            {
                int id;
                int found = Int32.TryParse(jump, out id) ? items.FindIndex(x => x.Id == id) : -1;
                if (found >= 0) Select(found);
                else status = "找不到这个编号。";
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(String.IsNullOrEmpty(status) ? "在房间空闲时试播。Ctrl+Shift+F8 关闭。" : status);
            var review = Review(item.Id);
            GUILayout.Label("验收记录 · " + ((string)(review == null ? null : review["结果"]) ?? "待测试"));
            reviewNote = GUILayout.TextField(reviewNote, 120);
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && reviews != null && item.Id >= 0;
            if (GUILayout.Button("效果符合")) SaveReview(item, "效果符合");
            if (GUILayout.Button("效果不同")) SaveReview(item, "效果不同");
            if (GUILayout.Button("当前姿势播不了")) SaveReview(item, "当前姿势播不了");
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (!String.IsNullOrEmpty(chatResult)) GUILayout.Label("上次聊天动作 · " + chatResult);
            GUILayout.EndArea();
        }
        finally { GUI.skin.font = old; }
    }

    private void Select(int target)
    {
        if (!chatClip) StopPreview();
        index = (target + items.Count) % items.Count;
        status = "";
        LoadReview();
    }

    private JObject Review(int id) { return reviews == null ? null : reviews[id.ToString(CultureInfo.InvariantCulture)] as JObject; }

    private void LoadReview()
    {
        var row = items.Count == 0 ? null : Review(items[index].Id);
        reviewNote = (string)(row == null ? null : row["备注"]) ?? "";
    }

    private void SaveReview(Entry item, string result)
    {
        var next = (JObject)reviews.DeepClone();
        next[item.Id.ToString(CultureInfo.InvariantCulture)] = new JObject {
            { "结果", result }, { "备注", reviewNote.Trim() }, { "片段", item.Clip },
            { "记录时间", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) }
        };
        var temp = reviewPath + ".tmp";
        try
        {
            File.WriteAllText(temp, next.ToString());
            if (File.Exists(reviewPath)) File.Replace(temp, reviewPath, null);
            else File.Move(temp, reviewPath);
            reviews = next;
            status = "已保存本条验收结果。";
        }
        catch (Exception error) { status = "无法保存验收结果。"; Logger.LogWarning(error.GetBaseException().GetType().Name); }
        finally { if (File.Exists(temp)) try { File.Delete(temp); } catch (IOException) { } }
    }

    public static bool IsVerified(int id)
    {
        if (instance == null) return false;
        var item = instance.items.Find(entry => entry.Id == id);
        return item != null && instance.HasVerifiedClip(item);
    }

    private bool HasVerifiedClip(Entry item)
    {
        var row = Review(item.Id);
        return !String.IsNullOrEmpty(item.Clip) && row != null &&
            (string)row["结果"] == "效果符合" && (string)row["片段"] == item.Clip;
    }

    public static HashSet<int> PlayableDeskClips(IEnumerable<int> requested)
    {
        var result = new HashSet<int>();
        var plugin = instance;
        if (plugin == null || plugin.animatorField == null) return result;
        if (!plugin.heroine) plugin.heroine = UnityEngine.Object.FindObjectOfType<HeroineService>();
        var current = plugin.heroine ? plugin.animatorField.GetValue(plugin.heroine) as Animator : null;
        var controller = current ? current.runtimeAnimatorController : null;
        if (!controller) return result;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in controller.animationClips)
            if (clip) names.Add(clip.name);
        var ids = new HashSet<int>(requested);
        foreach (var entry in plugin.items)
            if (ids.Contains(entry.Id) && RequiredLocation(entry.Id, entry.Clip) == LocationType.Desk &&
                names.Contains(entry.Clip) && plugin.HasVerifiedClip(entry)) result.Add(entry.Id);
        return result;
    }

    public static void ReportBlocked(int id, string reason)
    {
        if (instance == null) return;
        instance.chatResult = id + " · " + reason;
        if (id == 400) instance.headPatNoticeUntil = Time.realtimeSinceStartup + 4f;
    }

    public static string LastChatAction { get { return instance == null ? "" : instance.chatResult; } }
    public static bool IsChatClipPlaying { get { return instance != null && instance.chatClip; } }
    public static bool IsHeadPatPlaying { get { return IsChatClipPlaying && instance.earlyHeadPat; } }

    public static bool OwnsHeadPat(HeroineService actor)
    {
        return IsHeadPatPlaying && instance.heroine == actor && instance.IsSafeToPreview(true, true);
    }

    public static void StopChatClip()
    {
        if (IsChatClipPlaying) instance.StopPreview();
    }

    public static bool TryPlayChatClip(int id, bool immediate)
    {
        return TryStartChatClip(id, immediate, 0f);
    }

    public static bool TryPlayTimedChatClip(int id, float seconds)
    {
        return id != 400 && seconds > 0f && TryStartChatClip(id, false, seconds);
    }

    private static bool TryStartChatClip(int id, bool immediate, float seconds)
    {
        var plugin = instance;
        if (plugin == null || !IsVerified(id) || !plugin.IsSafeToPreview(true, immediate || seconds > 0f)) return false;
        if (plugin.animator)
        {
            if (!immediate || IsHeadPatPlaying) return false;
            plugin.StopPreview();
        }
        var item = plugin.items.Find(entry => entry.Id == id);
        if (item == null || RequiredLocation(item.Id, item.Clip) != LocationType.Desk) return false;
        plugin.Preview(item, true, immediate, seconds);
        if (!plugin.graph.IsValid()) return false;
        plugin.playingChatId = id;
        plugin.chatResult = id + (plugin.patMixer.IsValid() ? " · 正在起身前倾" : " · 已开始播放已验收片段");
        if (id == 400)
        {
            plugin.headPatNoticeUntil = plugin.ends;
            plugin.CapturePatHands();
        }
        plugin.Logger.LogInfo("Approved chat clip started: " + id + " (" + item.Clip + ").");
        return true;
    }

    private bool StartHeadPatSequence(AnimationPlayableOutput output, AnimationClip pat)
    {
        AnimationClip approach, seat;
        if (!clips.TryGetValue("anim_story_base001_sub_27_8", out approach) ||
            !clips.TryGetValue("anim_story_subbase001_base_loop", out seat)) return false;
        patMixer = AnimationMixerPlayable.Create(graph, 3);
        patApproach = AnimationClipPlayable.Create(graph, approach);
        patSeat = AnimationClipPlayable.Create(graph, seat);
        patApproach.SetSpeed(0);
        liveClip.SetSpeed(0);
        patSeat.SetSpeed(0);
        graph.Connect(patApproach, 0, patMixer, 0);
        graph.Connect(liveClip, 0, patMixer, 1);
        graph.Connect(patSeat, 0, patMixer, 2);
        output.SetSourcePlayable(patMixer);
        patApproachLength = approach.length;
        patClipLength = pat.length;
        patSeatLength = seat.length;
        patStarted = Time.realtimeSinceStartup;
        patPhase = 0;
        UpdateHeadPatSequence(0f);
        Logger.LogInfo("Head-pat choreography: 1406 approach, 400 slow pat, blended desk return.");
        return true;
    }

    private void UpdateHeadPatSequence(float elapsed)
    {
        var intoPat = Ease((elapsed - LeanToPat) / 0.64f);
        var intoSeat = Ease((elapsed - PatToSeat) / 1.23f);
        patApproach.SetTime(Mathf.Clamp(elapsed, 0f, patApproachLength - 0.02f));
        var patProgress = Mathf.Clamp01((elapsed - LeanToPat) / PatPlaybackSeconds);
        liveClip.SetTime(patProgress * (patClipLength - 0.02f));
        patSeat.SetTime(Mathf.Clamp(elapsed - PatToSeat, 0f, patSeatLength - 0.02f));
        patMixer.SetInputWeight(0, (1f - intoPat) * (1f - intoSeat));
        patMixer.SetInputWeight(1, intoPat * (1f - intoSeat));
        patMixer.SetInputWeight(2, intoSeat);

        int phase = elapsed >= PatToSeat ? 3 : elapsed >= LeanToPat + 0.35f ? 2 : 1;
        if (phase == patPhase) return;
        patPhase = phase;
        chatResult = phase == 1 ? "400 · 正在起身前倾" : phase == 2 ? "400 · 正在摸头" : "400 · 正在坐回座位";
        Logger.LogInfo("Head-pat stage: " + (phase == 1 ? "approach" : phase == 2 ? "pat" : "return") + ".");
    }

    private static float Ease(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private void CapturePatHands()
    {
        var hands = new List<Transform>();
        if (animator.isHuman)
        {
            var left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            var right = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (left) hands.Add(left);
            if (right) hands.Add(right);
        }
        if (hands.Count == 0)
        {
            foreach (var pose in poses)
            {
                var name = pose.Node.name;
                if (name.EndsWith("Hand", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("Wrist", StringComparison.OrdinalIgnoreCase)) hands.Add(pose.Node);
            }
        }
        patHands = hands.ToArray();
        initialHandPositions = new Vector3[patHands.Length];
        for (int i = 0; i < patHands.Length; i++)
            initialHandPositions[i] = animator.transform.InverseTransformPoint(patHands[i].position);
        largestHandMotion = 0;
    }

    private void Preview(Entry item, bool forChat = false, bool immediate = false, float seconds = 0f)
    {
        if (chatClip) return;
        StopPreview();
        if (item.Id < 0) { status = "此编号用于保留当前状态。"; return; }
        if (!IsSafeToPreview(forChat, immediate || seconds > 0f) || animatorField == null) { status = "请等房间空闲、通话及计时结束再试播。"; return; }
        var location = locationField == null ? null : locationField.GetValue(ai) as HeroineLocationService;
        var required = RequiredLocation(item.Id, item.Clip);
        bool manualBed=!forChat && required==LocationType.Bed;
        if (location == null) { status = "角色位置尚未就绪，请等房间加载完再试播。"; return; }
        var display = location.DisplayLocation.CurrentValue;
        if (manualBed)
        {
            if (display != LocationType.Bed && location.IsTemporaryLocation) {
                status = "游戏正在使用其他临时场景，请等这一段结束再试播。"; return;
            }
        }
        else if (location.IsTemporaryLocation || location.CurrentLocation != required)
        {
            status = required == LocationType.Stairs ? "请先在游戏内进入楼梯场景。" : "请先回到书桌。";
            return;
        }
        string clipName=item.Clip;
        if(manualBed && item.Id==100101)clipName="anim_dlc1_bed_work_002_wavetoy";
        if (required != LocationType.Desk && (String.IsNullOrEmpty(clipName) ||
            clipName.IndexOf("_end_", StringComparison.Ordinal) >= 0 ||
            clipName.IndexOf("_start_000_", StringComparison.Ordinal) >= 0))
        {
            status = "这段涉及场景切换或缺少独立片段，请在原生流程中查看。";
            return;
        }
        animator = animatorField.GetValue(heroine) as Animator;
        if (!animator || !animator.runtimeAnimatorController) { animator = null; status = "场景的动作控制器暂不可用。"; return; }
        oldEvents = animator.fireEvents;
        animator.fireEvents = false;
        try
        {
            previewLocation = location.CurrentLocation;
            startedInTemporaryView = location.IsTemporaryLocation;
            initialDisplay = display;
            CapturePreviewPose();
            clips.Clear();
            foreach (var clip in animator.runtimeAnimatorController.animationClips)
            {
                if (!clip) continue;
                AnimationClip previous;
                if (!clips.TryGetValue(clip.name, out previous) || (clip.humanMotion && !previous.humanMotion))
                    clips[clip.name] = clip;
            }
            AnimationClip chosen;
            if (item.Id == 405)
            {
                mouth = true;
                oldTalk = animator.GetBool("Enable_Talk");
                animator.SetBool("Enable_Talk", true);
                ends = Time.realtimeSinceStartup + 2f;
            }
            else if (!String.IsNullOrEmpty(clipName) && clips.TryGetValue(clipName, out chosen))
            {
                if (manualBed && display != LocationType.Bed)
                {
                    StartBedSequence(item, chosen);
                    return;
                }
                bedPreview=manualBed;
                graph = PlayableGraph.Create("Satone Clip Preview");
                graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
                var output = AnimationPlayableOutput.Create(graph, "Satone", animator);
                liveClip = AnimationClipPlayable.Create(graph, chosen);
                bool choreography = forChat && immediate && item.Id == 400 && StartHeadPatSequence(output, chosen);
                if (!choreography) output.SetSourcePlayable(liveClip);
                output.SetWeight(1f);
                graph.Play();
                if (manualBed)
                {
                    graph.Evaluate(0f);
                    Logger.LogInfo("Manual bed clip started: " + item.Id + " " + chosen.name + "; display=" + location.DisplayLocation.CurrentValue);
                }
                chatClip = forChat;
                earlyHeadPat = forChat && immediate && item.Id == 400;
                chatMayOverlap = forChat && (immediate || seconds > 0f);
                timelineAdvanced = false;
                ends = choreography ? patStarted + HeadPatDuration :
                    Time.realtimeSinceStartup + Mathf.Clamp(chosen.length, 1.5f, 8f);
                if (seconds > 0f)
                {
                    float speed = Mathf.Clamp(chosen.length / seconds, 1f, 1.5f);
                    liveClip.SetSpeed(speed);
                    timedFrom = Time.realtimeSinceStartup;
                    ends = timedFrom + Mathf.Min(seconds, chosen.length / speed);
                    timedOutput = output;
                    timedOutput.SetWeight(0f);
                }
            }
            else
            {
                if (forChat || required != LocationType.Desk)
                {
                    StopPreview();
                    status = "当前场景没有可独立试播的片段。";
                    return;
                }
                fallback = true;
                oldMotion = animator.GetInteger("MotionType");
                animator.SetInteger("MotionType", item.Id);
                ends = Time.realtimeSinceStartup + 3f;
            }
            status = manualBed ? "正在房间的床上试播，点「停止」可提前返回。" : "正在试播，几秒后自动恢复。";
        }
        catch (Exception error) { StopPreview(); status = "试播未能启动。"; Logger.LogWarning(error.GetBaseException().GetType().Name); }
    }

    private void StartBedSequence(Entry item, AnimationClip chosen)
    {
        var roomCamera = UnityEngine.Object.FindObjectOfType<RoomCameraManager>();
        var bedFrame = GameObject.Find("m_bed_wood");
        Pose bedPose;
        if (!roomCamera || !roomCamera.RoomCamera || !bedFrame ||
            !roomCamera.TryGetLocationCameraPose(LocationType.Bed, out bedPose))
        {
            StopPreview();
            status = "当前房间未加载床或床边镜头，无法在床上试播。";
            return;
        }

        graph = PlayableGraph.Create("Satone Bed Preview");
        graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
        bedOutput = AnimationPlayableOutput.Create(graph, "Satone", animator);
        graph.Play();
        bedPreview = true;
        ends = float.PositiveInfinity;
        status = "正在准备床边试播。";
        bedSequence = StartCoroutine(PlayBedSequence(roomCamera, item, chosen));
    }

    private IEnumerator PlayBedSequence(RoomCameraManager roomCamera, Entry item, AnimationClip chosen)
    {
        yield return null;
        AnimationClip departure, arrival, comeback;
        if (initialDisplay == LocationType.Desk &&
            clips.TryGetValue("anim_wild_leavechair_normal_go", out departure) && departure.humanMotion)
        {
            status = "正在从椅子起身。";
            SetBedClip(departure, 0f);
            yield return new WaitForSecondsRealtime(Mathf.Min(2.4f, departure.length));
        }
        yield return FadeBed(1f);
        var view = roomCamera.RoomCamera.transform;
        originalCameraPose = new Pose(view.position, view.rotation);
        if (!roomCamera.TrySwitchLocationCamera(LocationType.Bed))
        {
            bedSequence = null;
            StopPreview();
            status = "床边镜头切换失败。";
            yield break;
        }
        bedCamera = roomCamera;
        Logger.LogInfo("Bed preview camera switched; gameplay location remains " + previewLocation + ".");

        // This authored clip moves from the edge to the bed's base pose.
        if (clips.TryGetValue("anim_dlc1_bed_start_000_end", out arrival) && chosen != arrival)
        {
            status = "已到床边，正在坐上床。";
            SetBedClip(arrival, 0f);
            yield return FadeBed(0f);
            yield return new WaitForSecondsRealtime(Mathf.Max(0f, arrival.length - 0.45f));
        }
        SetBedClip(chosen, 0f);
        status = "正在房间的床上试播，点「停止」可提前返回。";
        if (bedFade > 0f) yield return FadeBed(0f);
        var hips = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        if (!hips)
            foreach (var pose in poses)
                if (pose.Node && pose.Node.name == "Character_Hips") { hips = pose.Node; break; }
        Logger.LogInfo("Manual bed clip started at bed: " + item.Id + " " + chosen.name +
            (hips ? "; hips=" + hips.position.ToString("F2") +
                "; camera viewport=" + roomCamera.RoomCamera.WorldToViewportPoint(hips.position).ToString("F2") : "") + ".");
        yield return new WaitForSecondsRealtime(Mathf.Clamp(chosen.length, 1.5f, 8f));

        yield return FadeBed(1f);
        RestoreBedCamera();
        if (initialDisplay == LocationType.Desk &&
            clips.TryGetValue("anim_wild_leavechair_normal_comeback", out comeback) && comeback.humanMotion)
        {
            status = "正在回到椅子。";
            float returnTime = Mathf.Min(2.2f, comeback.length);
            SetBedClip(comeback, comeback.length - returnTime);
            yield return FadeBed(0f);
            yield return new WaitForSecondsRealtime(Mathf.Max(0f, returnTime - 0.22f));
        }
        bedSequence = null;
        StopPreview();
        status = "试播已结束。";
    }

    private void SetBedClip(AnimationClip clip, float start)
    {
        var previous = liveClip;
        liveClip = AnimationClipPlayable.Create(graph, clip);
        liveClip.SetTime(start);
        bedOutput.SetSourcePlayable(liveClip);
        if (previous.IsValid()) graph.DestroyPlayable(previous);
        graph.Evaluate(0f);
    }

    private IEnumerator FadeBed(float target)
    {
        float initial = bedFade;
        float start = Time.realtimeSinceStartup;
        const float duration = 0.22f;
        while (Time.realtimeSinceStartup - start < duration)
        {
            bedFade = Mathf.Lerp(initial, target, Ease((Time.realtimeSinceStartup - start) / duration));
            yield return null;
        }
        bedFade = target;
    }

    private void RestoreBedCamera()
    {
        if (!bedCamera) return;
        var camera = bedCamera;
        bedCamera = null;
        camera.RestoreCameraControlAndSetPose(originalCameraPose);
        Logger.LogInfo("Bed preview camera restored.");
    }

    internal static LocationType RequiredLocation(int id, string clip)
    {
        if ((id >= 100000 && id < 200000) || (id >= 1001000 && id <= 1001004) ||
            (!String.IsNullOrEmpty(clip) && clip.StartsWith("anim_dlc1_bed_", StringComparison.Ordinal)))
            return LocationType.Bed;
        if ((id >= 200000 && id < 300000) ||
            (!String.IsNullOrEmpty(clip) && clip.StartsWith("anim_dlc1_stairs_", StringComparison.Ordinal)))
            return LocationType.Stairs;
        return LocationType.Desk;
    }

    private void CapturePreviewPose()
    {
        var nodes = animator.GetComponentsInChildren<Transform>(true);
        poses = new TransformPose[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            poses[i] = new TransformPose { Node = node, Position = node.localPosition,
                Rotation = node.localRotation, Scale = node.localScale };
        }
        previewRenderers = animator.GetComponentsInChildren<Renderer>(true);
        rendererEnabled = new bool[previewRenderers.Length];
        rendererHidden = new bool[previewRenderers.Length];
        for (int i = 0; i < previewRenderers.Length; i++)
        {
            rendererEnabled[i] = previewRenderers[i].enabled;
            rendererHidden[i] = previewRenderers[i].forceRenderingOff;
        }
    }

    private void RestorePreviewPose()
    {
        var location = !ai || locationField == null ? null : locationField.GetValue(ai) as HeroineLocationService;
        if (location != null && location.CurrentLocation == previewLocation &&
            location.IsTemporaryLocation == startedInTemporaryView && location.DisplayLocation.CurrentValue == initialDisplay &&
            heroine && !heroine.IsMovingLocation())
        {
            if (poses != null) foreach (var pose in poses)
            {
                if (pose == null || !pose.Node) continue;
                pose.Node.localPosition = pose.Position;
                pose.Node.localRotation = pose.Rotation;
                pose.Node.localScale = pose.Scale;
            }
            if (previewRenderers != null) for (int i = 0; i < previewRenderers.Length; i++)
            {
                var renderer = previewRenderers[i];
                if (!renderer) continue;
                renderer.enabled = rendererEnabled[i];
                renderer.forceRenderingOff = rendererHidden[i];
            }
        }
        poses = null;
        previewRenderers = null;
    }

    private void StopPreview()
    {
        if (bedSequence != null)
        {
            StopCoroutine(bedSequence);
            bedSequence = null;
        }
        bedFade = 0f;
        bool completed = chatClip && timelineAdvanced && Time.realtimeSinceStartup >= ends;
        if (graph.IsValid()) graph.Destroy();
        timedOutput = default(AnimationPlayableOutput);
        patMixer = default(AnimationMixerPlayable);
        if (animator)
        {
            if (fallback) animator.SetInteger("MotionType", oldMotion);
            if (mouth) animator.SetBool("Enable_Talk", oldTalk);
            animator.fireEvents = oldEvents;
        }
        try { RestoreBedCamera(); }
        catch (Exception ex) { Logger.LogWarning("Bed camera restore: " + ex.GetBaseException().Message); }
        if (bedPreview && status.StartsWith("正在", StringComparison.Ordinal)) status = "试播已结束。";
        bedPreview = false;
        if (poses != null) RestorePreviewPose();
        animator = null;
        fallback = mouth = false;
        if (chatClip)
        {
            chatResult = playingChatId + (completed ? " · 已播放完成" : " · 播放中断");
            if (earlyHeadPat) headPatNoticeUntil = Time.realtimeSinceStartup + 3f;
            Logger.LogInfo((completed ? "Chat animation completed: " : "Chat animation stopped: ") + playingChatId + ".");
            if (earlyHeadPat && patHands != null)
                Logger.LogInfo("Head-pat model movement: bones=" + patHands.Length + ", maxHandShift=" +
                    largestHandMotion.ToString("0.000", CultureInfo.InvariantCulture) + ".");
        }
        patHands = null;
        initialHandPositions = null;
        chatClip = chatMayOverlap = earlyHeadPat = timelineAdvanced = false;
        if (status == "正在试播，几秒后自动恢复。") status = "试播已结束。";
    }

    private void OnDisable() { StopPreview(); }
    private void OnDestroy() { StopPreview(); if (font) Destroy(font); if (instance == this) instance = null; }
}
