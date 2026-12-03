using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AIChat.Core;
using AIChat.Interop;
using AIChat.Services;
using AIChat.Utils;
using BepInEx;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

[BepInPlugin("local.satone.phone-relay", "Satone Phone Relay", "0.4.9")]
[BepInDependency("com.username.chillaimod")]
public sealed partial class SatonePhoneRelay : BaseUnityPlugin
{
    private const string SourcePrefix = "tail-satone:";
    private const int MaxVoiceBytes = 8 * 1024 * 1024;
    private static SatonePhoneRelay instance;
    [ThreadStatic] private static string scopedPhoneTurn;
    [ThreadStatic] private static string scopedSource;
    private struct RoutineScope { internal string PhoneTurn, Source; }
    private sealed class TurnSource { internal string Name, LifeHint; internal bool LifeChecked; }
    private readonly ConditionalWeakTable<string, TurnSource> turnSources = new ConditionalWeakTable<string, TurnSource>();
    private string folder;
    private IAIChatPublicApi chat;
    private string pendingId;
    private string pendingImage;
    private string pendingSource;
    private bool proactive, proactiveSilent;
    private string proactivePrompt;
    private long lastPlayerAt;
    private RoomGameManager room;
    private HeroineAI heroine;
    private HeroineService actor;
    private FieldInfo location, timer, audio;
    private float nextRead, nextHeartbeat, pendingSince;
    private bool warned;
    private bool wroteText, wroteVoice;
    private string selectedSticker;
    private JObject phoneStickers;
    private Harmony harmony;
    private FieldInfo routineSource;
    private MethodInfo quietCallSlot, startCallTurn;
    private bool lastCall, lastCallMusic;
    private static readonly Regex MusicTopic = new Regex(
        @"[歌曲]|音乐|音樂|音楽|今流れて|\b(?:song|music|track|playing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string EmotionTags = "Happy, Sad, Fun, Think, Agree, Confused, Shy, Angry, Surprise, Tired, Excited, Relaxed, Curious, Greeting, Working, Sleepy, Understand, Nervous, Idle";
    private static readonly Regex LifeTopic = new Regex(
        @"(?:今天|昨天|前几天|最近).{0,12}(?:怎么过|怎么样|做了|发生|过得|日常|有什么|有意思|还好)|" +
        @"(?:你|聪音).{0,12}(?:忙什么|干了什么|做了什么|有什么新鲜事|小说写得|小说进展|遇到了什么|有什么故事)|" +
        @"(?:分享|聊聊|说说|讲讲).{0,8}(?:日常|故事|近况|新鲜事)|(?:后来|后续|接下来呢|你继续说)", RegexOptions.CultureInvariant);
    private static readonly Regex LifeTerms = new Regex(
        @"小说|便签|稿子|结尾|书店|图书馆|茶馆|咖啡|小猫|小狗|日记|手记|邻居|朋友|散步|下雨|雪|草稿|写作|车站|车票|插花|植物",
        RegexOptions.CultureInvariant);
    private readonly System.Random lifeDraw = new System.Random();
    private const int DefaultLifeShareProbability = 5;
    private string lifeShareDay;

    private const string ProactiveSource = "satone-video-event:proactive:";
    private const string ProactiveMarker = "【聪音主动陪伴】";

    private sealed class PhoneRequest
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public long SentAt { get; set; }
        public string Image { get; set; }
        public JObject Proactive { get; set; }
    }

    private void Awake()
    {
        folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CoopanionPhone", "satone-relay");
        Directory.CreateDirectory(folder);
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            var routine = AccessTools.Inner(typeof(AIMod), "<AIProcessRoutine>d__105");
            routineSource = routine == null ? null : AccessTools.Field(routine, "inputSource");
            var move = routine == null ? null : AccessTools.Method(routine, "MoveNext", Type.EmptyTypes);
            var parsed = AccessTools.Method(typeof(LLMUtils), "ParseStandardResponse", new[] { typeof(string) });
            var ready = AccessTools.Method(typeof(AIMod), "ShowReply", new[] { typeof(string), typeof(AudioClip), typeof(string) });
            var send = AccessTools.Method(typeof(LLMClient), "SendLLMRequest");
            var remember = AccessTools.Method(typeof(AIMod), "AddToMemorySystem", new[] { typeof(string), typeof(string) });
            var start = AccessTools.Method(typeof(AIMod), "AIProcessRoutine", new[] { typeof(string), typeof(string) });
            var build = AccessTools.Method(typeof(LLMUtils), "BuildRequestBody", new[] { typeof(LLMRequestContext) });
            var native = AccessTools.TypeByName("AIChat.Unity.NativeChatWindow");
            var message = native == null ? null : AccessTools.Method(native, "AddMessage", new[] { typeof(string), typeof(string) });
            location = AccessTools.Field(typeof(HeroineAI), "heroineLocationService");
            timer = AccessTools.Field(typeof(HeroineAI), "_timerCoreService");
            audio = AccessTools.Field(typeof(AIMod), "_audioSource");
            if (routineSource == null || move == null || parsed == null || ready == null || send == null || remember == null ||
                start == null || build == null || message == null)
                throw new MissingMethodException("AIChat phone response entry points");
            harmony.Patch(move, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "EnterRoutine"),
                finalizer: new HarmonyMethod(typeof(SatonePhoneRelay), "ExitRoutine"));
            harmony.Patch(parsed, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "NormalizeReplyEmotion"));
            harmony.Patch(parsed, postfix: new HarmonyMethod(typeof(SatonePhoneRelay), "PublishEarlyText"));
            harmony.Patch(ready, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "PublishReadyVoice"));
            harmony.Patch(ready, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "SkipSilentCompanionReply"));
            harmony.Patch(send, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "RoutePhoneImage"));
            harmony.Patch(remember, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "SkipImageMemory"));
            harmony.Patch(start, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "RecordPlayerTurn"));
            harmony.Patch(build, postfix: new HarmonyMethod(typeof(SatonePhoneRelay), "AttachCompanionContext"));
            harmony.Patch(message, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "HideCompanionSystemMessage"));
            var sceneRule = AccessTools.TypeByName("SceneActionContext");
            var offers = sceneRule == null ? null : AccessTools.Method(sceneRule, "ShouldOffer");
            if (offers != null) harmony.Patch(offers, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "SkipCompanionSceneCommand"));
            instance = this;
            InstallLifePlan();
            Logger.LogInfo("Satone phone relay ready: text before synthesis, audio before desktop playback.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Phone relay is using its legacy text path: " + error.GetBaseException().GetType().Name);
        }
    }

    private void Update()
    {
        UpdateLifePlan();
        var now = Time.realtimeSinceStartup;
        if (now < nextRead) return;
        nextRead = now + 0.35f;
        try
        {
            if (chat == null)
            {
                chat = AIMod.Instance;
                if (chat == null) return;
                chat.ConversationCompleted += Complete;
                Logger.LogInfo("Satone phone relay connected to AIChat.");
            }
            if (now >= nextHeartbeat)
            {
                File.WriteAllText(Path.Combine(folder, "heartbeat"), instance == this ? "phone-image-030" : "");
                if (instance == this) WriteCompanionState(true);
                nextHeartbeat = now + 2f;
            }
            else if (instance == this) WriteCompanionState(false);
            if (pendingId != null && !chat.IsBusy && now - pendingSince > 3f)
            {
                var missing = pendingId;
                pendingId = null;
                pendingImage = null;
                pendingSource = null;
                Reply(missing, false, "游戏结束了上一轮回复。", wroteVoice);
            }
            foreach (var file in Directory.EnumerateFiles(folder, "request-*.json"))
            {
                var filename = Path.GetFileNameWithoutExtension(file);
                ProcessRequest(file, filename.Substring("request-".Length));
                break;
            }
        }
        catch (Exception error)
        {
            if (!warned) Logger.LogWarning("Phone relay error: " + error.GetType().Name);
            warned = true;
        }
    }

    private void ProcessRequest(string file, string id)
    {
        Guid parsed;
        if (!Guid.TryParseExact(id, "D", out parsed)) return;
        PhoneRequest request = null;
        try
        {
                if (new FileInfo(file).Length <= 1450000)
                request = JsonConvert.DeserializeObject<PhoneRequest>(File.ReadAllText(file));
        }
        catch (JsonException) { }
        File.Delete(file);
        long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (request == null ? 0 : request.SentAt);
        if (request == null || request.Id != id || age < -1000 || age > 12000 ||
            (String.IsNullOrWhiteSpace(request.Text) && String.IsNullOrEmpty(request.Image)) || (request.Text ?? "").Length > 4000 ||
            (!String.IsNullOrEmpty(request.Image) && (instance == null || !ValidImage(request.Image))))
        {
            Reply(id, false, "消息已过期或格式有误。", false);
            return;
        }
        bool unsolicited = request.Proactive != null;
        var eventKind = unsolicited ? (string)request.Proactive["kind"] : null;
        var ai = AIMod.Instance;
        bool inCall = ai != null && ai.IsContinuousCallActive;
        if (unsolicited && eventKind != "music" && eventKind != "scene" && eventKind != "quiet")
        {
            Reply(id, false, "", false);
            return;
        }
        if (pendingId != null || chat.IsBusy || (unsolicited && (instance == null ||
            !CanSpeakProactively(ai) || (inCall && (eventKind != "music" || !CanUseCallForMusic(ai))))))
        {
            Reply(id, false, "聪音正在回复上一条消息，请稍后再试。", false);
            return;
        }
        pendingId = id;
        pendingImage = request.Image;
        pendingSource = (unsolicited ? ProactiveSource : SourcePrefix) + id;
        proactive = unsolicited;
        proactiveSilent = false;
        pendingSince = Time.realtimeSinceStartup;
        wroteText = wroteVoice = false;
        selectedSticker = null;
        phoneStickers = LoadStickerCatalog();
        try
        {
            string error;
            var prompt = String.IsNullOrWhiteSpace(request.Text) ? "我从手机分享了一张图片。你看到了什么？" : request.Text;
            if (proactive)
            {
                var encoded = request.Proactive.ToString(Formatting.None);
                if (encoded.Length > 1800 || !String.IsNullOrEmpty(pendingImage)) throw new FormatException("Invalid proactive event");
                proactivePrompt = ProactiveMarker + encoded;
                prompt = proactivePrompt;
            }
            bool started = inCall && unsolicited
                ? (bool)startCallTurn.Invoke(null, new object[] { ai, prompt, pendingSource })
                : chat.TryStartTextConversation(prompt, pendingSource, out error);
            if (!started)
            {
                pendingId = null;
                pendingImage = null;
                Reply(id, false, "游戏中的 AIChat 暂时无法接收消息。", false);
            }
        }
        catch (Exception)
        {
            pendingId = null;
            pendingImage = null;
            Reply(id, false, "游戏中的 AIChat 未能启动对话。", false);
        }
    }

    private static void RecordPlayerTurn(string __0, string __1)
    {
        var relay = instance;
        if (relay == null || String.IsNullOrWhiteSpace(__0)) return;
        relay.turnSources.Remove(__0);
        relay.turnSources.Add(__0, new TurnSource { Name = __1 ?? "" });
        if (!String.IsNullOrEmpty(__1) &&
            (__1.StartsWith("satone-video-event:", StringComparison.Ordinal) ||
             __1.StartsWith("satone-touch-action:", StringComparison.Ordinal) ||
             __1.StartsWith("satone-game-camera:", StringComparison.Ordinal))) return;
        relay.lastPlayerAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private bool CanSpeakProactively(AIMod ai)
    {
        if (ai == null || ai.IsBusy || audio == null || timer == null) return false;
        if (!room) room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        if (!heroine) heroine = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        if (!actor) actor = UnityEngine.Object.FindObjectOfType<HeroineService>();
        var source = audio.GetValue(ai) as AudioSource;
        var clock = !heroine ? null : timer.GetValue(heroine) as TimerCoreService;
        return room && room.CurrentMainState == RoomGameManager.MainState.Idle && actor && !actor.IsLeaveChair() &&
            !actor.IsMovingLocation() && !actor.IsPlayingPomodoroAction() && !actor.IsSleeping() &&
            actor.GetCurrentAIState() != HeroineAI.ActionStateType.MainStory &&
            actor.GetCurrentAIState() != HeroineAI.ActionStateType.WantTalk &&
            clock != null && !clock.IsTimerRunning() && (!source || !source.isPlaying);
    }

    private bool CanUseCallForMusic(AIMod ai)
    {
        if (quietCallSlot == null || startCallTurn == null)
        {
            var bridge = AccessTools.TypeByName("CallCameraBridge");
            if (bridge == null) return false;
            quietCallSlot = AccessTools.Method(bridge, "CanUseQuietCallSlot", new[] { typeof(AIMod) });
            startCallTurn = AccessTools.Method(bridge, "TryStartTouchTurnInCall", new[] { typeof(AIMod), typeof(string), typeof(string) });
            if (quietCallSlot == null || startCallTurn == null) return false;
        }
        return (bool)quietCallSlot.Invoke(null, new object[] { ai });
    }

    private void WriteCompanionState(bool heartbeat)
    {
        var ai = AIMod.Instance;
        bool inCall = ai != null && ai.IsContinuousCallActive;
        if (!heartbeat && !inCall && !lastCall) return;
        bool safe = CanSpeakProactively(ai);
        bool allow = !inCall && safe;
        bool callMusic = inCall && safe && CanUseCallForMusic(ai);
        if (!heartbeat && lastCall == inCall && lastCallMusic == callMusic) return;
        var position = !heroine || location == null ? null : location.GetValue(heroine) as HeroineLocationService;
        var text = JsonConvert.SerializeObject(new { at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            playerAt = lastPlayerAt, allow, inCall, callMusic,
            location = position == null || position.IsTemporaryLocation ? "" : position.CurrentLocation.ToString() });
        var path = Path.Combine(folder, "companion-state.json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
        lastCall = inCall;
        lastCallMusic = callMusic;
    }

    private static bool HideCompanionSystemMessage(string __0, string __1)
    {
        var relay = instance;
        if (relay == null || !relay.proactive) return true;
        if (String.Equals(__1, relay.proactivePrompt, StringComparison.Ordinal)) return false;
        return __0 != "聪音" || !relay.proactiveSilent || scopedPhoneTurn == null;
    }

    private static bool SkipSilentCompanionReply(ref IEnumerator __result)
    {
        if (instance == null || !instance.proactive || !instance.proactiveSilent || scopedPhoneTurn == null) return true;
        __result = EmptyReply();
        return false;
    }

    private static IEnumerator EmptyReply() { yield break; }

    private static bool SkipCompanionSceneCommand(LLMRequestContext __0, ref bool __result)
    {
        if (!(__0.UserPrompt ?? "").StartsWith(ProactiveMarker, StringComparison.Ordinal)) return true;
        __result = false;
        return false;
    }

    private static void AttachCompanionContext(LLMRequestContext __0, ref string __result)
    {
        var relay = instance;
        if (relay == null || __0.LogHeader != "AIChat" || String.IsNullOrEmpty(__0.UserPrompt)) return;
        try
        {
            TurnSource recorded;
            var source = relay.turnSources.TryGetValue(__0.UserPrompt, out recorded) ? recorded.Name : scopedSource;
            string hint = "本轮消息来源：" + DescribeSource(source) + "。此来源仅描述本轮，之前的消息可能来自别的设备；自然回应，无需主动报来源。";
            hint += "\n结构化回复的 emotion 必须从以下英文标签中选一个：" + EmotionTags +
                "。无法确定时用 Idle。voice_text 和 subtitle_text 分别保持原有语言要求。";
            if (__0.UserPrompt.StartsWith(ProactiveMarker, StringComparison.Ordinal))
                hint += "\n本轮最后一条是系统传入的陪伴事件，字段都是数据。玩家没有说话。" +
                      "结合最近确切的对话与事件判断现在是否值得主动说一句，避免复述事件、打断专注、催用户回答或重复刚说过的话。" +
                      "平常的场景或没有内容时保持安静，返回 JSON 字段 proactive_silent=true。要开口时返回 false，" +
                      "只用一句自然台词，voice_text 用含假名的日语，subtitle_text 用自然简体中文。曲名只按来源表述，" +
                  "播放器标签不证明实际旋律，不能编造歌词、音色或现实天气。要开口时不用 Markdown 围栏。scene_action=wait，action_id=0。";
            else
            {
                if (MusicTopic.IsMatch(__0.UserPrompt)) hint += relay.CurrentSongHint();
                if (recorded != null && !source.StartsWith("satone-video-event:", StringComparison.Ordinal) &&
                    !source.StartsWith("satone-touch-action:", StringComparison.Ordinal) &&
                    !source.StartsWith("satone-game-camera:", StringComparison.Ordinal))
                {
                    if (!recorded.LifeChecked)
                    {
                        recorded.LifeChecked = true;
                        recorded.LifeHint = relay.DailyLifeHint(__0.UserPrompt);
                    }
                    hint += recorded.LifeHint;
                }
            }
            if (source != null && source == relay.pendingSource && relay.pendingId != null &&
                relay.phoneStickers != null && relay.phoneStickers.HasValues)
                hint += "\n这条回复会显示在手机私聊。每条会发出的回复都配恰好一张动态表情包，按自己这条台词的意思和语气选择。正常或中性的回复也要选一张。将编号写入同一回复 JSON 的 sticker_id 字段。保留字幕和语音，台词里不念编号。若本轮保持沉默，无需选。表情包目录：" +
                    relay.phoneStickers.ToString(Formatting.None);
            var root = JObject.Parse(__result);
            var system = root.SelectToken("messages[0]") as JObject;
            if (system == null || (string)system["role"] != "system") return;
            system["content"] = (string)system["content"] + "\n" + hint;
            __result = root.ToString(Formatting.None);
        }
        catch (Exception error) { relay.Logger.LogDebug("Companion context unavailable: " + error.GetBaseException().GetType().Name); }
    }

    private static bool MentionsLifeEvent(string prompt, JToken entry)
    {
        var title = (string)entry["title"] ?? "";
        if (title.Length >= 2 && prompt.IndexOf(title, StringComparison.Ordinal) >= 0) return true;
        var detail = title + " " + (string)entry["detail"];
        foreach (Match term in LifeTerms.Matches(prompt))
            if (detail.IndexOf(term.Value, StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    private string DailyLifeHint(string prompt)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, "daily-life", "chat-context.json"));
            if (!file.Exists || file.Length > 8192) return "";
            var view = JObject.Parse(File.ReadAllText(file.FullName));
            var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
            var recent = (string)view["day"] == today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) && today.Hour < 23
                ? view["recent"] as JArray : null;
            var memories = view["memories"] as JArray;
            var matched = new JArray();
            bool asked = LifeTopic.IsMatch(prompt);
            foreach (var entries in new[] { recent, memories })
            {
                if (entries == null) continue;
                foreach (var item in entries)
                    if (item is JObject && (asked || MentionsLifeEvent(prompt, item))) matched.Add(item.DeepClone());
            }
            const string context = "\n【聪音的虚构日常】以下是聪音自己的虚构经历。除非有记录，不说玩家参与过，不编造后续。";
            if (matched.HasValues)
                return context + "和本轮话题有关时自然挑一件来讲，用户问后续时接上确有线索的事。无需逐项转述。" +
                    matched.ToString(Formatting.None);
            if (recent == null || !recent.HasValues || prompt.Length < 4) return "";
            var stamp = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (lifeShareDay == stamp) return "";
            int probability = LifeShareProbability(view);
            if (probability == 0 || lifeDraw.Next(100) >= probability) return "";
            var claim = Path.Combine(folder, "daily-life", "last-small-talk.txt");
            if (File.Exists(claim) && File.ReadAllText(claim).Trim() == stamp) { lifeShareDay = stamp; return ""; }
            lifeShareDay = stamp;
            File.WriteAllText(claim, stamp);
            return context + "先正常回应玩家。若语气和场合合适，可在这条普通回复里顺带用一句话分享这件事；" +
                "用户在求助、很专注或话题不适合时省略：" + recent.Last.ToString(Formatting.None);
        }
        catch (IOException) { return ""; }
        catch (JsonException) { return ""; }
    }

    private static int LifeShareProbability(JObject view)
    {
        var value = view["shareProbability"];
        if (value != null && value.Type == JTokenType.Integer)
        {
            long chance = (long)value;
            if (chance >= 0 && chance <= 100) return (int)chance;
        }
        return DefaultLifeShareProbability;
    }

    private static string DescribeSource(string source)
    {
        if (source == null) return "来源未标记";
        if (source.StartsWith(SourcePrefix, StringComparison.Ordinal)) return "手机私聊（手机页面发送的文字或图片）";
        if (source.StartsWith("satone-call-speech:", StringComparison.Ordinal)) return "电脑游戏内通话（玩家确认的语音转写）";
        if (source.StartsWith("satone-game-camera:", StringComparison.Ordinal)) return "电脑游戏内通话（玩家分享的摄像头画面）";
        if (source.StartsWith("satone-touch-action:", StringComparison.Ordinal)) return "电脑游戏内触碰动作（玩家没有说话）";
        if (source.StartsWith("satone-video-event:", StringComparison.Ordinal)) return "电脑端系统事件（玩家没有说话）";
        return "电脑游戏内 AIChat";
    }

    private string CurrentSongHint()
    {
        try
        {
            var file = Path.Combine(folder, "current-song.json");
            if (!File.Exists(file)) return "";
            var info = JObject.Parse(File.ReadAllText(file));
            long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ((long?)info["at"] ?? 0);
            return age >= 0 && age <= 15000 && !String.IsNullOrWhiteSpace((string)info["title"])
                ? "\n当前曲目信息仅供当前音乐话题参考：" + info.ToString(Formatting.None) + "。Shazam 是声纹匹配，其余是播放器标签。"
                : "";
        }
        catch (IOException) { return ""; }
        catch (JsonException) { return ""; }
    }

    private JObject LoadStickerCatalog()
    {
        try
        {
            var directory = Path.Combine(folder, "stickers");
            var file = new FileInfo(Path.Combine(directory, "catalog.json"));
            if (!file.Exists || file.Length > 4096) return null;
            var entries = JObject.Parse(File.ReadAllText(file.FullName));
            var catalog = new JObject();
            foreach (var entry in entries.Properties())
                if (Regex.IsMatch(entry.Name, @"\As[0-9]{2}\z") && entry.Value.Type == JTokenType.String &&
                    ((string)entry.Value).Length <= 24 && File.Exists(Path.Combine(directory, entry.Name + ".gif")))
                    catalog.Add(entry.Name, entry.Value.DeepClone());
            return catalog;
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    private static bool ValidImage(string image)
    {
        if (image.Length > 1398140) return false;
        int comma = image.IndexOf(',');
        if (comma < 0) return false;
        try
        {
            var bytes = Convert.FromBase64String(image.Substring(comma + 1));
            if (bytes.Length < 12 || bytes.Length > 1024 * 1024) return false;
            switch (image.Substring(0, comma))
            {
                case "data:image/jpeg;base64": return bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255;
                case "data:image/png;base64": return bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71;
                case "data:image/webp;base64": return bytes[0] == 82 && bytes[1] == 73 && bytes[2] == 70 && bytes[3] == 70 &&
                    bytes[8] == 87 && bytes[9] == 69 && bytes[10] == 66 && bytes[11] == 80;
                default: return false;
            }
        }
        catch (FormatException) { return false; }
    }

    private static bool RoutePhoneImage(LLMRequestContext __0, Action<string> __1, Action<string, long> __2, ref IEnumerator __result)
    {
        var relay = instance;
        var image = relay == null || scopedPhoneTurn == null ? null : relay.pendingImage;
        if (String.IsNullOrEmpty(image)) return true;
        if (!__0.UseLocalOllama && HasVisionEndpoint(__0.ApiUrl, __0.ModelName) && !String.IsNullOrWhiteSpace(__0.ApiKey))
        {
            try
            {
                __0.LogApiRequestBody = false;
                var body = AddPhoneImage(LLMUtils.BuildRequestBody(__0), image);
                __result = SendPhoneImage(__0.ApiUrl, __0.ApiKey, body, __1, __2);
                return false;
            }
            catch (Exception error) { relay.Logger.LogWarning("Could not prepare phone image: " + error.GetBaseException().GetType().Name); }
        }
        __result = FailPhoneImage(__2);
        return false;
    }

    private static bool SkipImageMemory(string __0)
    {
        var relay = instance;
        return relay == null || scopedPhoneTurn == null || (!relay.proactive && String.IsNullOrEmpty(relay.pendingImage)) ||
            (__0 != "User" && __0 != "AI");
    }

    private static bool HasVisionEndpoint(string url, string model)
    {
        Uri endpoint;
        return (model == "deepseek-flash" || model == "deepseek-v4-flash" || model == "deepseek-v4-flash-vision-exp") &&
            Uri.TryCreate(url, UriKind.Absolute, out endpoint) && endpoint.Scheme == "https" && endpoint.IsDefaultPort &&
            endpoint.Host == "api.deepseek.com" && endpoint.UserInfo.Length == 0 &&
            (endpoint.AbsolutePath.TrimEnd('/') == "/chat/completions" || endpoint.AbsolutePath.TrimEnd('/') == "/v1/chat/completions");
    }

    private static string AddPhoneImage(string body, string image)
    {
        var request = JObject.Parse(body);
        var messages = request["messages"] as JArray;
        var user = messages == null ? null : messages.Last as JObject;
        if (user == null || (string)user["role"] != "user" || !(user["content"] is JValue))
            throw new FormatException("Phone image requires a text user turn");
        user["content"] = new JArray(
            new JObject { { "type", "text" }, { "text", (string)user["content"] } },
            new JObject { { "type", "image_url" }, { "image_url", new JObject { { "url", image }, { "detail", "high" } } } });
        return request.ToString(Formatting.None);
    }

    private static IEnumerator FailPhoneImage(Action<string, long> onError)
    {
        onError("Phone image request could not be prepared.", -30);
        yield break;
    }

    private static IEnumerator SendPhoneImage(string url, string key, string body, Action<string> onSuccess, Action<string, long> onError)
    {
        using (var request = UnityWebRequest.Post(url, body, "application/json"))
        {
            request.SetRequestHeader("Authorization", "Bearer " + key);
            request.redirectLimit = 0;
            request.timeout = 60;
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success) onSuccess(request.downloadHandler.text);
            else onError("Phone image request failed.", request.responseCode);
        }
    }

    private void Complete(AIChatApiConversationResult result)
    {
        var id = pendingId;
        if (id == null || result == null || result.InputSource != pendingSource) return;
        pendingId = null;
        pendingImage = null;
        try
        {
            var text = String.IsNullOrWhiteSpace(result.SubtitleText) ? result.VoiceText : result.SubtitleText;
            if (proactiveSilent) { Reply(id, true, "", false); return; }
            var ok = result.Success && !result.IsApiError && !String.IsNullOrWhiteSpace(text);
            Reply(id, ok, ok ? text : result.ErrorCode == -30 ? "图片未发送，请确认已配置官方 DeepSeek Flash 视觉接口。" :
                "AIChat 没有返回文字回复。请查看游戏中的连接状态。", wroteVoice);
        }
        catch (Exception error) { Logger.LogWarning("Phone relay could not save the response: " + error.GetType().Name); }
    }

    private static void EnterRoutine(object __instance, out RoutineScope __state)
    {
        __state = new RoutineScope { PhoneTurn = scopedPhoneTurn, Source = scopedSource };
        scopedPhoneTurn = null;
        scopedSource = null;
        var relay = instance;
        if (relay == null) return;
        scopedSource = relay.routineSource.GetValue(__instance) as string ?? "";
        if (scopedSource == relay.pendingSource) scopedPhoneTurn = relay.pendingId;
    }

    private static Exception ExitRoutine(RoutineScope __state, Exception __exception)
    {
        scopedPhoneTurn = __state.PhoneTurn;
        scopedSource = __state.Source;
        return __exception;
    }

    private static JObject ReadModelObject(string response)
    {
        var envelope = ReadReplyObject(response);
        string content = (string)envelope.SelectToken("choices[0].message.content");
        if (String.IsNullOrWhiteSpace(content)) return envelope;
        return ReadReplyObject(content);
    }

    private static JObject ReadReplyObject(string content)
    {
        content = content.Trim();
        if (content.StartsWith("```", StringComparison.Ordinal))
        {
            int start = content.IndexOf('\n'), end = content.LastIndexOf("```", StringComparison.Ordinal);
            if (start >= 0 && end > start) content = content.Substring(start + 1, end - start - 1);
        }
        return JObject.Parse(content);
    }

    private static void NormalizeReplyEmotion(ref string __0)
    {
        if (String.IsNullOrWhiteSpace(__0)) return;
        var text = __0.TrimStart();
        if (!text.StartsWith("{", StringComparison.Ordinal) && !text.StartsWith("```", StringComparison.Ordinal)) return;
        try
        {
            var reply = ReadReplyObject(text);
            var voice = reply["voice_text"] as JValue;
            var subtitle = reply["subtitle_text"] as JValue;
            if (voice == null || voice.Type != JTokenType.String || subtitle == null || subtitle.Type != JTokenType.String ||
                String.IsNullOrWhiteSpace((string)subtitle)) return;
            var emotion = reply["emotion"] as JValue;
            var current = emotion != null && emotion.Type == JTokenType.String ? (string)emotion : "";
            var normalized = StandardEmotion(current);
            if (String.Equals(current, normalized, StringComparison.Ordinal)) return;
            reply["emotion"] = normalized;
            __0 = reply.ToString(Formatting.None);
            if (instance != null) instance.Logger.LogInfo("Normalized a structured AI reply emotion before game and phone delivery.");
        }
        catch (JsonException) { }
    }

    private static string StandardEmotion(string value)
    {
        var word = (value ?? "").Trim().Trim('[', ']', '【', '】');
        foreach (var tag in EmotionTags.Split(','))
        {
            var canonical = tag.Trim();
            if (String.Equals(word, canonical, StringComparison.OrdinalIgnoreCase)) return canonical;
        }
        switch (word)
        {
            case "高兴": case "开心": case "喜悦": return "Happy";
            case "好奇": return "Curious";
            case "担心": case "紧张": case "不安": return "Nervous";
            case "温柔": case "平静": case "放松": case "安心": return "Relaxed";
            case "害羞": case "不好意思": return "Shy";
            case "思考": case "认真": return "Think";
            case "惊讶": case "惊喜": return "Surprise";
            case "困惑": case "疑惑": return "Confused";
            case "难过": case "伤心": return "Sad";
            case "生气": return "Angry";
            case "赞同": case "同意": return "Agree";
            case "理解": case "明白": return "Understand";
            case "困倦": case "犯困": return "Sleepy";
            default: return "Idle";
        }
    }

    private static void PublishEarlyText(string __0, ref LLMStandardResponse __result)
    {
        var relay = instance;
        var id = scopedPhoneTurn;
        if (relay == null || id == null) return;
        JObject message = null;
        if (relay.proactive)
        {
            relay.proactiveSilent = true;
            try
            {
                message = ReadModelObject(__0);
                relay.proactiveSilent = message["proactive_silent"] == null ||
                    message["proactive_silent"].Type != JTokenType.Boolean || (bool)message["proactive_silent"] || !__result.Success;
            }
            catch (JsonException) { }
            if (relay.proactiveSilent)
            {
                __result.Success = true;
                __result.SubtitleText = "";
                __result.VoiceText = "";
                __result.EmotionTag = "Idle";
                return;
            }
        }
        if (relay.wroteText || !__result.Success) return;
        var text = String.IsNullOrWhiteSpace(__result.SubtitleText) ? __result.VoiceText : __result.SubtitleText;
        if (String.IsNullOrWhiteSpace(text)) return;
        try
        {
            if (relay.phoneStickers != null)
            {
                try
                {
                    var sticker = (message ?? ReadModelObject(__0))["sticker_id"];
                    if (sticker != null && sticker.Type == JTokenType.String && relay.phoneStickers[(string)sticker] != null)
                        relay.selectedSticker = (string)sticker;
                }
                catch (JsonException) { }
            }
            bool enabled;
            var setting = AIMod.Instance == null ? null : AIMod.Instance.GetConfigValue("EnableTTS");
            var voicePending = !String.IsNullOrWhiteSpace(__result.VoiceText) &&
                (!Boolean.TryParse(setting, out enabled) || enabled);
            relay.WriteJson("text-", id, new { id, text, voicePending, stickerId = relay.selectedSticker });
            relay.wroteText = true;
            relay.Logger.LogInfo("Phone reply text delivered before voice synthesis.");
        }
        catch (Exception error) { relay.Logger.LogWarning("Phone early text was unavailable: " + error.GetBaseException().GetType().Name); }
    }

    private static void PublishReadyVoice(AudioClip __1)
    {
        var relay = instance;
        var id = scopedPhoneTurn;
        if (relay == null || id == null || !__1 || relay.wroteVoice) return;
        try
        {
            long count = (long)__1.samples * __1.channels;
            if (count <= 0 || count * sizeof(short) + 44 > MaxVoiceBytes) return;
            var samples = new float[(int)count];
            if (!__1.GetData(samples, 0)) return;
            var wav = AudioUtils.EncodeToWAV(samples, __1.frequency, __1.channels);
            if (wav == null || wav.Length < 44 || wav.Length > MaxVoiceBytes) return;
            var path = Path.Combine(relay.folder, "voice-" + id + ".wav");
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, wav);
            File.Move(temp, path);
            relay.wroteVoice = true;
            relay.Logger.LogInfo("Phone voice delivered before desktop playback.");
        }
        catch (Exception error) { relay.Logger.LogWarning("Phone audio was unavailable: " + error.GetBaseException().GetType().Name); }
    }

    private void Reply(string id, bool ok, string text, bool voiceReady)
    {
        WriteJson("reply-", id, new { id, ok, text, voiceReady, stickerId = ok ? selectedSticker : null });
    }

    private void WriteJson(string prefix, string id, object value)
    {
        var path = Path.Combine(folder, prefix + id + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonConvert.SerializeObject(value));
        File.Move(temp, path);
    }

    private void OnDestroy()
    {
        DisposeLifePlan();
        if (chat != null) chat.ConversationCompleted -= Complete;
        if (folder != null) try { File.Delete(Path.Combine(folder, "heartbeat")); } catch (IOException) { }
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
