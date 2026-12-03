using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AIChat.Utils;
using BepInEx;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.chat-gestures", "Satone Chat Gestures", "0.5.1")]
[BepInDependency("com.username.chillaimod")]
[BepInDependency("local.satone.action-preview", "0.2.7")]
[DefaultExecutionOrder(450)]
public sealed partial class SatoneChatGestures : BaseUnityPlugin
{
    private static readonly Regex PolitePrefix = new Regex(@"^(?:聪音[，,:：\s]*)?(?:你\s*)?(?:(?:请|可以|能不能|能否|能|麻烦)\s*)?(?:你\s*)?(?:(?:给我|向我|对我)\s*)?");
    private static readonly Regex PoliteSuffix = new Regex(@"(?:好吗|可以吗|行吗|一下|吧|吗)?[。！？!?.，,\s]*$");
    private const string PatVerb = @"(?:摸(?:一摸|摸|一下)?|揉(?:一揉|揉|一下)?|拍(?:一拍|拍|一下)?)";
    private const string PatTarget = @"(?:小?脑袋|头顶|头发|头)";
    private const string PatTail = @"(?:一下|好不好|能不能|可以吗|好吗|行吗|吧|吗|嘛|呢|啦|呀|啊|哦|喔|呗|了)*";
    private static readonly Regex DirectPat = new Regex(
        PatVerb + @"我(?:的)?" + PatTarget + PatTail + "$", RegexOptions.CultureInvariant);
    private static readonly Regex PatCommand = new Regex(
        @"^(?:(?:嘿嘿|哈哈|那个|好啦|聪音|你|我(?:现在)?(?:好想|想要|想)(?:被你?|让你|你)|想被你?|求求你|再|现在|试着|试试|能不能|能否|可以|能|请|麻烦|给我|帮我|对我))*" +
        PatVerb + @"(?:我(?:的)?)?" + PatTarget + PatTail + "$", RegexOptions.CultureInvariant);
    private static readonly Regex GentlePat = new Regex(
        @"^(?:(?:聪音|嘿嘿|这次(?:呢|的话)?|那这次|然后|现在|你|也|再|能不能|能否|可以|能|请|麻烦|求求你))*" +
        @"(?:摸(?:一摸|摸|一下)我|我(?:也|现在)?(?:想|好想|想要)被你?摸(?:一摸|摸|一下))" + PatTail + "$",
        RegexOptions.CultureInvariant);
    private static readonly Regex DeclinedOrReported = new Regex(
        @"别(?:再|让|被|试|摸|拍|揉)|不要|不想|不许|不需要|不能|不喜欢|不希望|讨厌|说过|假如|如果|什么叫|动作名称|我(?:来|给你|帮你|想)?(?:摸|拍|揉)你(?:的)?|^(?:他|她)(?:会|想|打算|要)?(?:摸|拍|揉)|^我(?:自己|来|要|去|会|应该|想)(?:摸|拍|揉)|(?:别|不要|停止)(?:继续|试)", RegexOptions.CultureInvariant);
    private static readonly Regex PatRetry = new Regex(
        @"^(?:聪音|你|好啦|那|现在|这次|试着|麻烦|请|拜托|可以|能不能|能否|能)*(?:再(?:来|做|试|摸)(?:一次|一下|一遍)?|重新试(?:一次|一下)?|试一下|再试试)" +
        PatTail + "$", RegexOptions.CultureInvariant);
    private static readonly char[] ClauseBreaks = { '，', ',', '。', '.', '！', '!', '？', '?', '、', '…', '；', ';', '\n' };
    private static readonly Dictionary<string, int> Gestures = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        { "点头", 12 }, { "点点头", 12 }, { "点个头", 12 }, { "点一下头", 12 },
        { "摇头", 13 }, { "摇摇头", 13 }, { "摇个头", 13 }, { "摇一下头", 13 },
        { "挥手", -5001 }, { "挥挥手", -5001 }, { "挥一下手", -5001 },
        { "鼓劲动作", 5001 }, { "做个鼓劲动作", 5001 },
        { "思考", 8 }, { "做个思考动作", 8 }, { "做一下思考动作", 8 },
        { "害羞", 5 }, { "做个害羞动作", 5 },
        { "看看企鹅", 14 }, { "看企鹅", 14 }, { "看一眼企鹅", 14 }
    };

    private static SatoneChatGestures instance;
    [ThreadStatic] private static ChatTurn activeTurn;
    private enum Mood { Agree, Disagree, Think, Curious, Shy, Encourage, Happy, Surprise, Concern, Rest, Farewell }

    private sealed class Motion
    {
        internal readonly int Id;
        internal readonly string Label;
        internal readonly Mood Mood;
        internal Motion(int id, string label, Mood mood) { Id = id; Label = label; Mood = mood; }
    }

    // Names describe the observed pose in the player's review, not the animator state name.
    private static readonly Motion[] Options = {
        new Motion(12, "轻点一下头", Mood.Agree),
        new Motion(1001, "看着你点头", Mood.Agree),
        new Motion(1201, "向你靠近并颔首", Mood.Agree),
        new Motion(1404, "看着你微微点头", Mood.Agree),
        new Motion(13, "轻轻摇头", Mood.Disagree),
        new Motion(1403, "看着你微微摇头", Mood.Disagree),
        new Motion(8, "安静地想一想", Mood.Think),
        new Motion(62, "坐在原处短暂思索", Mood.Think),
        new Motion(1302, "歪着头琢磨", Mood.Think),
        new Motion(1, "微微右歪头", Mood.Curious),
        new Motion(2, "微微左歪头", Mood.Curious),
        new Motion(1003, "看着你歪头", Mood.Curious),
        new Motion(1500, "俏皮地歪头看你", Mood.Curious),
        new Motion(5, "露出害羞神情", Mood.Shy),
        new Motion(1401, "看着你露出害羞神情", Mood.Shy),
        new Motion(20, "期待地鼓劲", Mood.Encourage),
        new Motion(60, "看着你给你鼓劲", Mood.Encourage),
        new Motion(61, "俏皮地加油", Mood.Encourage),
        new Motion(71, "看着你一起加油", Mood.Encourage),
        new Motion(7, "露出小得意的神情", Mood.Happy),
        new Motion(1103, "靠在桌上笑着看你", Mood.Happy),
        new Motion(18, "突然被惊了一下", Mood.Surprise),
        new Motion(602, "轻微地吃了一惊", Mood.Surprise),
        new Motion(4, "有点苦恼地垂肩", Mood.Concern),
        new Motion(22, "无奈地摊手", Mood.Concern),
        new Motion(1002, "关切地靠近看你", Mood.Concern),
        new Motion(14, "转头看窗外", Mood.Rest),
        new Motion(51, "舒展肩胸", Mood.Rest),
        new Motion(59, "做个深呼吸", Mood.Rest),
        new Motion(64, "张嘴打个哈欠", Mood.Rest),
        new Motion(70, "揉揉眼睛", Mood.Rest),
        new Motion(72, "轻轻打个哈欠", Mood.Rest),
        new Motion(73, "闭眼打个哈欠", Mood.Rest),
        new Motion(7000, "看着你告别", Mood.Farewell)
    };
    private readonly List<int> recentActions = new List<int>(3);
    private readonly ConditionalWeakTable<object, ChatTurn> byRoutine = new ConditionalWeakTable<object, ChatTurn>();
    private readonly ConditionalWeakTable<string, ChatTurn> byPrompt = new ConditionalWeakTable<string, ChatTurn>();
    private Harmony harmony;
    private FieldInfo turnPrompt, turnSource, locationField, timerField, audioField;
    private RoomGameManager room;
    private HeroineAI heroine;
    private HeroineService service;
    private bool warned;
    private float nextVoluntaryAction;
    private static readonly TimeSpan PatRetryWindow = TimeSpan.FromMinutes(30);
    private DateTime lastRequestedPat;
    private string patReferencePath;
    private GestureChoice pending;

    private sealed class GestureChoice { internal int Id; internal bool Voluntary, InCall; internal float Since; internal ChatTurn Turn; }
    private sealed class ChatTurn { internal int Explicit; internal bool Proposed; internal List<Motion> Offered; }

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            patReferencePath = Path.Combine(Paths.ConfigPath, "SatoneLastHeadPat.txt");
            RestorePatReference();
            var type = AccessTools.Inner(typeof(AIMod), "<AIProcessRoutine>d__105");
            var move = type == null ? null : AccessTools.Method(type, "MoveNext", Type.EmptyTypes);
            turnPrompt = type == null ? null : AccessTools.Field(type, "prompt");
            turnSource = type == null ? null : AccessTools.Field(type, "inputSource");
            locationField = AccessTools.Field(typeof(HeroineAI), "heroineLocationService");
            timerField = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
            audioField = AccessTools.Field(typeof(AIMod), "_audioSource");
            var build = AccessTools.Method(typeof(LLMUtils), "BuildRequestBody", new[] { typeof(LLMRequestContext) });
            var parse = AccessTools.Method(typeof(LLMUtils), "ParseStandardResponse", new[] { typeof(string) });
            if (move == null || build == null || parse == null || turnPrompt == null || turnSource == null ||
                locationField == null || timerField == null || audioField == null) throw new MissingMemberException("Chat gesture entry points");

            harmony.Patch(move, prefix: new HarmonyMethod(typeof(SatoneChatGestures), "EnterTurn"),
                finalizer: new HarmonyMethod(typeof(SatoneChatGestures), "ExitTurn"));
            harmony.Patch(build, postfix: new HarmonyMethod(typeof(SatoneChatGestures), "AttachActionStatus"));
            harmony.Patch(parse, postfix: new HarmonyMethod(typeof(SatoneChatGestures), "ReadChosenAction"));
            InstallReplyTiming();
            instance = this;
            Logger.LogInfo("Verified gesture catalog ready: " + Options.Length + " voluntary actions with context and recent-play filtering.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Chat gesture hook unavailable: " + error.GetBaseException().GetType().Name);
        }
    }

    private static void EnterTurn(object __instance, out ChatTurn __state)
    {
        __state = activeTurn;
        activeTurn = null;
        var plugin = instance;
        if (plugin == null) return;
        try
        {
            ChatTurn saved;
            if (plugin.byRoutine.TryGetValue(__instance, out saved)) { activeTurn = saved; return; }
            var source = plugin.turnSource.GetValue(__instance) as string;
            if (source != null && (source.StartsWith("satone-touch-action:", StringComparison.Ordinal) ||
                source.StartsWith("satone-video-event:", StringComparison.Ordinal) ||
                source.StartsWith("satone-game-camera", StringComparison.Ordinal)))
                return;
            var prompt = plugin.turnPrompt.GetValue(__instance) as string;
            if (String.IsNullOrWhiteSpace(prompt)) return;
            int id = RecognizeGesture(prompt);
            var now = DateTime.UtcNow;
            if (id == 0 && IsRecentHeadPat(now, plugin.lastRequestedPat) && IsPatRetry(prompt))
                id = 400;
            activeTurn = new ChatTurn { Explicit = id };
            plugin.byRoutine.Add(__instance, activeTurn);
            plugin.byPrompt.Remove(prompt);
            plugin.byPrompt.Add(prompt, activeTurn);
            if (id == 400) plugin.SavePatReference(now);
            else if (plugin.lastRequestedPat != default(DateTime) && !IsPatIssueReport(prompt))
                plugin.SavePatReference(default(DateTime));
            if (id != 0) plugin.Queue(id, false);
        }
        catch (Exception error) { plugin.Warn(error); }
    }

    private static Exception ExitTurn(ChatTurn __state, Exception __exception)
    {
        activeTurn = __state;
        return __exception;
    }

    internal static int RecognizeGesture(string text)
    {
        if (String.IsNullOrWhiteSpace(text) || text.Length > 140) return 0;
        var words = text.Trim().TrimEnd('。', '！', '？', '.', '!', '?');
        var action = PolitePrefix.Replace(words, "", 1);
        var pieces = words.Split(ClauseBreaks, StringSplitOptions.RemoveEmptyEntries);
        foreach (var piece in pieces)
        {
            var normalized = NormalizePat(piece);
            var positiveModal = normalized.Replace("能不能", "能").Replace("可不可以", "可以").Replace("能否", "能");
            if (!DeclinedOrReported.IsMatch(positiveModal) &&
                (PatCommand.IsMatch(normalized) || DirectPat.IsMatch(positiveModal) || GentlePat.IsMatch(positiveModal)))
                return 400;
        }
        var fullAction = action;
        action = PoliteSuffix.Replace(action, "", 1);
        int id;
        if (Gestures.TryGetValue(action, out id)) return id;
        foreach (var option in Options)
            if (String.Equals(option.Label, action, StringComparison.Ordinal) ||
                String.Equals(option.Label, fullAction, StringComparison.Ordinal)) return option.Id;
        switch (action)
        {
            case "看向窗外": case "看看窗外": return 14;
            case "歪头": case "歪歪头": return 1003;
            case "摊手": case "摊摊手": return 22;
            case "打哈欠": case "打个哈欠": return 64;
            case "深呼吸": case "做个深呼吸": return 59;
            case "揉眼睛": case "揉揉眼睛": return 70;
            case "告别动作": case "做个告别动作": return 7000;
            default: return 0;
        }
    }

    private static string NormalizePat(string text)
    {
        return Regex.Replace(text.Trim().TrimEnd('。', '！', '？', '.', '!', '?'), @"\s+", "")
            .Replace('頭', '头').Replace('腦', '脑').Replace('髮', '发').Replace('發', '发').Replace('妳', '你')
            .Replace('讓', '让').Replace('給', '给').Replace('幫', '帮').Replace('試', '试')
            .Replace('麼', '么').Replace('應', '应').Replace('該', '该').Replace('別', '别');
    }

    internal static bool IsPatRetry(string text)
    {
        var normal = NormalizePat(text);
        var positive = normal.Replace("能不能", "能").Replace("可不可以", "可以").Replace("能否", "能");
        if (DeclinedOrReported.IsMatch(positive)) return false;
        foreach (var clause in positive.Split(ClauseBreaks, StringSplitOptions.RemoveEmptyEntries))
            if (PatRetry.IsMatch(clause) && (clause.Contains("再") || clause.Contains("重新") ||
                normal.Contains("摸头") || normal.Contains("刚才"))) return true;
        return false;
    }

    internal static bool IsRecentHeadPat(DateTime now, DateTime previous)
    {
        return previous <= now && now - previous <= PatRetryWindow;
    }

    private static bool IsPatIssueReport(string text)
    {
        string normal = NormalizePat(text);
        return Regex.IsMatch(normal, @"^(?:(?:刚才|之前|前几次|这次|还|仍然|还是|又|都)*(?:没有|没能|没|失败|不成功|不行|看不到|看不见|没看到|未触发)[^，。；]{0,15}|(?:刚才|这次)(?:真的)?(?:可以了|成功了|做到了)(?:吗|呢)?|我(?:再)?(?:看看|观察)(?:一下)?(?:呢|吧)?)$");
    }

    private void RestorePatReference()
    {
        try
        {
            DateTime saved;
            if (File.Exists(patReferencePath) && DateTime.TryParseExact(File.ReadAllText(patReferencePath),
                "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out saved) &&
                IsRecentHeadPat(DateTime.UtcNow, saved))
                lastRequestedPat = saved;
        }
        catch (Exception error) { Warn(error); }
    }

    private void SavePatReference(DateTime time)
    {
        lastRequestedPat = time;
        try
        {
            if (time == default(DateTime))
            {
                if (File.Exists(patReferencePath)) File.Delete(patReferencePath);
                return;
            }
            var temp = patReferencePath + ".tmp";
            File.WriteAllText(temp, time.ToString("o", CultureInfo.InvariantCulture));
            if (File.Exists(patReferencePath)) File.Replace(temp, patReferencePath, null);
            else File.Move(temp, patReferencePath);
        }
        catch (Exception error) { Warn(error); }
    }

    private void Queue(int id, bool voluntary)
    {
        if (voluntary && (pending != null || Time.realtimeSinceStartup < nextVoluntaryAction)) return;
        if (!voluntary) Logger.LogInfo("Matched explicit action request: " + Math.Abs(id) + ".");
        string reason = BlockReason(id);
        if (reason != null)
        {
            if (!voluntary) ReportBlocked(id, reason);
            return;
        }
        if (id == 400 && !voluntary)
        {
            pending = null;
            if (!SatoneActionPreview.IsHeadPatPlaying && SatoneActionPreview.TryPlayChatClip(id, true))
            {
                Logger.LogInfo("Requested head pat accepted for immediate playback.");
                return;
            }
        }
        var chat = AIMod.Instance;
        pending = new GestureChoice { Id = id, Voluntary = voluntary,
            InCall = chat != null && chat.IsContinuousCallActive, Since = Time.realtimeSinceStartup, Turn = activeTurn };
        SatoneActionPreview.ReportBlocked(id, id == 400 ? "已排队，当前动作结束后再摸头" :
            "等待本轮台词时机");
        Logger.LogInfo((voluntary ? "Model-selected" : "Requested") + " action queued: " + id + ".");
    }

    private void Update()
    {
        var choice = pending;
        if (choice == null) return;
        try
        {
            var chat = AIMod.Instance;
            float age = Time.realtimeSinceStartup - choice.Since;
            if (age < 0.3f) return;
            if (chat == null || (choice.InCall && !chat.IsContinuousCallActive) || age >= 75f)
            {
                pending = null;
                ReportBlocked(choice.Id, "动作已取消或等待超时");
                return;
            }
            var audio = audioField.GetValue(chat) as AudioSource;
            bool headPat = choice.Id == 400 && !choice.Voluntary;
            if (!headPat)
            {
                // The reply coroutine consumes this choice. Do not play an orphaned motion after a failed turn.
                if (!chat.IsBusy && !(audio && audio.isPlaying) && age >= 2f) pending = null;
                return;
            }
            if (SatoneActionPreview.IsChatClipPlaying) return;
            pending = null;
            var reason = BlockReason(choice.Id);
            if (reason != null || !SatoneActionPreview.TryPlayChatClip(choice.Id, headPat))
            {
                ReportBlocked(choice.Id, reason ?? "当前角色没有可以播放的目标片段");
                return;
            }
            RememberPlayback(choice);
        }
        catch (Exception error) { pending = null; Warn(error); }
    }

    private string BlockReason(int id)
    {
        if (id < 0) return "还未确认适合的挥手片段";
        if (!SatoneActionPreview.IsVerified(id)) return "此片段尚未通过试播验收";
        var scene = SceneBlockReason(id == 400);
        if (scene != null) return scene;
        return SatoneActionPreview.PlayableDeskClips(new[] { id }).Contains(id) ? null : "当前角色没有可独立播放的片段";
    }

    private void ReportBlocked(int id, string reason)
    {
        SatoneActionPreview.ReportBlocked(Math.Abs(id), reason);
        Logger.LogInfo("Action " + Math.Abs(id) + " blocked: " + reason + ".");
    }

    private static void AttachActionStatus(LLMRequestContext __0, ref string __result)
    {
        var plugin = instance;
        if (plugin == null || __0.UserPrompt == null || __0.LogHeader != "AIChat") return;
        ChatTurn turn;
        if (!plugin.byPrompt.TryGetValue(__0.UserPrompt, out turn) && (turn = activeTurn) == null) return;
        int id = turn.Explicit;
        try
        {
            bool asksForResult = !String.IsNullOrEmpty(__0.UserPrompt) &&
                (__0.UserPrompt.Contains("动作") || __0.UserPrompt.Contains("刚才有做"));
            string latest = id != 0 || asksForResult ? SatoneActionPreview.LastChatAction : "";
            string hint = id == 0 ? "" : "本轮动作状态：" + (plugin.BlockReason(id) ??
                (id == 400 ? "游戏已接手摸头动作。说一句自然简短的回应，不要改选动作，不要编造用户的触感、表情或动作效果" :
                    "已通过验收，会跟随本轮台词，当前还未执行")) + "。";
            if (id == 0 && plugin.pending == null && !SatoneActionPreview.IsChatClipPlaying &&
                Time.realtimeSinceStartup >= plugin.nextVoluntaryAction && plugin.SceneBlockReason(false) == null)
            {
                var ids = Array.ConvertAll(Options, option => option.Id);
                var playable = SatoneActionPreview.PlayableDeskClips(ids);
                turn.Offered = AvailableMotions(playable, plugin.recentActions);
                var choices = new List<string>();
                foreach (var option in turn.Offered) choices.Add(option.Id + "=" + option.Label);
                if (choices.Count > 0)
                    hint = "回复仍使用约定的 JSON。可以新增一个整数 action_id，从这些已验收的动作中" +
                        "选一个贴合本轮情绪和话题的动作。比如鼓励、惊讶、好奇、不同意、道别可以各用不同动作。不要把每条普通肯定都变成点头。" +
                        "无合适动作或需要安静时填 0。每轮只选一种动作：如果选了 scene_action 的活动，action_id 填 0，否则 scene_action 填 wait。" +
                        "不要在台词中报告已经做了什么。以下均为本轮可选，最近播过的已为你避开：" +
                        String.Join("、", choices.ToArray()) + "。";
            }
            else turn.Offered = null;
            if (!String.IsNullOrEmpty(latest)) hint += "上一条游戏动作记录：" + latest + "。";
            var body = JObject.Parse(__result);
            var messages = body["messages"] as JArray;
            var system = messages == null ? null : messages.First as JObject;
            if (system == null || (string)system["role"] != "system") return;
            var language = "\n【语音和字幕】按既定格式返回完整 JSON。voice_text 只放实际朗读的自然日语口语，" +
                "保留假名，省去旁白、动作描写、括号和重复语气词。subtitle_text 用简洁自然的简体中文表达同一意思，" +
                "按中文习惯重写语序，避免逐字翻译、混用语言和生造搭配。两项都应有完整台词。";
            if (hint.Length > 0)
                language += "\n【游戏动作状态】" + hint + "动作被阻止时说明原因，只有检测到目标片段才可说动作已播放。";
            system["content"] = (string)system["content"] + language;
            __result = body.ToString(Formatting.None);
        }
        catch (Exception error) { plugin.Warn(error); }
    }

    internal static int ReadActionId(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return -1;
        var body = JObject.Parse(raw);
        var choices = body["choices"] as JArray;
        var first = choices == null ? null : choices.First as JObject;
        var message = first == null ? null : first["message"] as JObject;
        var contentValue = message == null ? null : message["content"] as JValue;
        string content = contentValue != null && contentValue.Type == JTokenType.String ? (string)contentValue : null;
        if (!String.IsNullOrWhiteSpace(content))
        {
            content = content.Trim();
            if (content.StartsWith("```", StringComparison.Ordinal))
            {
                int line = content.IndexOf('\n');
                int end = content.LastIndexOf("```", StringComparison.Ordinal);
                if (line >= 0 && end > line) content = content.Substring(line + 1, end - line - 1);
            }
            if (!content.StartsWith("{", StringComparison.Ordinal)) return -1;
            body = JObject.Parse(content);
        }
        var sceneAction = (string)body["scene_action"];
        if (sceneAction == "stretch_body" || sceneAction == "stretch_shoulders" || sceneAction == "sip_tea") return 0;
        var value = body["action_id"] as JValue;
        int id;
        if (value == null) return body["action_id"] == null ? -1 : 0;
        if (value.Type != JTokenType.Integer && value.Type != JTokenType.String) return 0;
        var rawId = value.ToString().Trim();
        if (!Int32.TryParse(rawId, NumberStyles.None, CultureInfo.InvariantCulture, out id)) id = 0;
        foreach (var option in Options)
            if (option.Id == id || (value.Type == JTokenType.String && String.Equals(option.Label, rawId, StringComparison.Ordinal)))
                return option.Id;
        return 0;
    }

    private static List<Motion> AvailableMotions(HashSet<int> playable, List<int> recent)
    {
        var offered = new List<Motion>();
        foreach (var option in Options)
            if (playable.Contains(option.Id) && !recent.Contains(option.Id)) offered.Add(option);
        return offered;
    }

    private static Mood? FallbackMood(string emotion)
    {
        switch (emotion)
        {
            case "Agree": case "Understand": return Mood.Agree;
            case "Think": return Mood.Think;
            case "Curious": case "Confused": return Mood.Curious;
            case "Shy": return Mood.Shy;
            case "Happy": case "Fun": return Mood.Happy;
            case "Surprise": return Mood.Surprise;
            case "Sad": return Mood.Concern;
            default: return null;
        }
    }

    private static int ChooseOfferedAction(int requested, string emotion, List<Motion> offered)
    {
        if (requested == 0 || offered == null) return 0;
        if (requested > 0)
        {
            var offeredMotion = offered.Find(option => option.Id == requested);
            if (offeredMotion != null) return offeredMotion.Id;
        }
        var original = requested > 0 ? Array.Find(Options, option => option.Id == requested) : null;
        Mood? mood = original == null ? FallbackMood(emotion) : original.Mood;
        if (!mood.HasValue) return 0;
        var alternative = offered.Find(option => option.Mood == mood.Value);
        return alternative == null ? 0 : alternative.Id;
    }

    private static void ReadChosenAction(string __0, LLMStandardResponse __result)
    {
        var plugin = instance;
        var turn = activeTurn;
        if (plugin == null || turn == null || turn.Proposed || turn.Explicit != 0 || !__result.Success) return;
        turn.Proposed = true;
        try
        {
            int id = ChooseOfferedAction(ReadActionId(__0), __result.EmotionTag, turn.Offered);
            if (id > 0) plugin.Queue(id, true);
        }
        catch (JsonException) { }
    }

    private string SceneBlockReason(bool headPat)
    {
        if (!room) room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        if (!room) return "房间尚未准备好";
        if (room.CurrentMainState != RoomGameManager.MainState.Idle)
            return "房间当前无法播放动作（" + room.CurrentMainState + "）";
        if (!heroine) heroine = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        if (!service) service = UnityEngine.Object.FindObjectOfType<HeroineService>();
        if (!heroine || !service) return "聪音尚未进入房间";
        if (service.IsLeaveChair() || service.IsMovingLocation()) return "聪音暂时离开了座位";
        var state = service.GetCurrentAIState();
        if (state == HeroineAI.ActionStateType.MainStory || state == HeroineAI.ActionStateType.GameStartDirection ||
            state == HeroineAI.ActionStateType.GameEndTalk) return "游戏正在播放剧情";
        var location = locationField.GetValue(heroine) as HeroineLocationService;
        if (location == null || location.IsTemporaryLocation) return "聪音正在切换场景";
        if (location.CurrentLocation != LocationType.Desk)
            return location.CurrentLocation == LocationType.Bed ? "聪音在床上，这组动作需要在书桌播放" :
                "聪音在楼梯，这组动作需要在书桌播放";
        var timer = timerField.GetValue(heroine) as TimerCoreService;
        if (timer == null) return "计时器尚未准备好";
        if (timer.IsTimerRunning() || service.IsPlayingPomodoroAction()) return "等专注或休息动作结束后再试";
        if (!headPat && (service.IsSleeping() || state == HeroineAI.ActionStateType.WantTalk))
            return "聪音正休息或等你打开剧情";
        return null;
    }

    private void Warn(Exception error)
    {
        if (warned) return;
        warned = true;
        Logger.LogWarning("Explicit gesture was skipped: " + error.GetBaseException().GetType().Name);
    }

    private void OnDestroy()
    {
        ReleaseSpokenMotion();
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
