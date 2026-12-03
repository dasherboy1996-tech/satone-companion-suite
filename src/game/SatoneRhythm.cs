using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AIChat.Utils;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.rhythm", "Satone Daily Rhythm", "0.1.0")]
[BepInDependency("com.username.chillaimod")]
public sealed class SatoneRhythm : BaseUnityPlugin
{
    internal const string DefaultSchedule = "00:00=休息|07:30=起床和早餐|09:00=上午研究|12:00=午饭和午休|" +
        "13:30=下午研究|18:00=晚饭和放松|19:30=小说写作|22:30=读书和收尾";

    private static SatoneRhythm instance;
    private static readonly string[] Weekday = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
    private Harmony harmony;
    private ConfigEntry<string> scheduleSetting;
    private SchedulePhase[] schedule;
    private string loadedSpec, lastSnapshot, lastPhase, path;
    private float nextPulse;
    private bool warned;

    internal sealed class SchedulePhase
    {
        internal TimeSpan Start;
        internal string Name;
    }

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        scheduleSetting = Config.Bind("DailySchedule", "LocalTimes", DefaultSchedule,
            "Daily local-clock slots as HH:mm=activity, separated by |. Uses the Windows timezone.");
        path = Path.Combine(Paths.BepInExRootPath, "satone-rhythm.json");
        try
        {
            var build = AccessTools.Method(typeof(LLMUtils), "BuildRequestBody", new[] { typeof(LLMRequestContext) });
            if (build == null || build.ReturnType != typeof(string)) throw new MissingMethodException("AIChat clock context entry point");
            schedule = ParseSchedule(DefaultSchedule);
            LoadConfiguredSchedule();
            harmony.Patch(build, postfix: new HarmonyMethod(typeof(SatoneRhythm), "AttachClock"));
            instance = this;
            Logger.LogInfo("Satone daily rhythm uses the host local clock. Phase changes are silent.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Satone daily rhythm failed to load: " + error.GetBaseException().GetType().Name);
        }
    }

    private void Update()
    {
        if (instance != this || Time.realtimeSinceStartup < nextPulse) return;
        nextPulse = Time.realtimeSinceStartup + 10f;
        try
        {
            var state = SampleNow();
            var json = state.ToString(Formatting.None);
            if (json == lastSnapshot) return;
            var phase = (string)state["聪音当前作息"];
            if (lastPhase != phase)
            {
                Logger.LogInfo("Daily rhythm phase updated: " + phase + ".");
                lastPhase = phase;
            }
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            lastSnapshot = json;
        }
        catch (Exception error) { Warn(error); }
    }

    public static string CurrentContext()
    {
        var rhythm = instance;
        if (rhythm == null) return null;
        try { return rhythm.SampleNow().ToString(Formatting.None); }
        catch (Exception error) { rhythm.Warn(error); return null; }
    }

    private JObject SampleNow()
    {
        LoadConfiguredSchedule();
        return Snapshot(DateTimeOffset.Now, schedule);
    }

    private void LoadConfiguredSchedule()
    {
        var spec = scheduleSetting.Value;
        if (String.Equals(loadedSpec, spec, StringComparison.Ordinal)) return;
        loadedSpec = spec;
        try { schedule = ParseSchedule(spec); }
        catch (FormatException) { Logger.LogWarning("Invalid daily schedule. Still using the last valid schedule."); }
    }

    internal static SchedulePhase[] ParseSchedule(string spec)
    {
        if (String.IsNullOrWhiteSpace(spec)) throw new FormatException("Missing schedule");
        var result = new List<SchedulePhase>();
        var starts = new HashSet<TimeSpan>();
        foreach (var slot in spec.Split('|'))
        {
            var pieces = slot.Split(new[] { '=' }, 2);
            if (pieces.Length != 2) throw new FormatException("A slot must be HH:mm=activity");
            DateTime value;
            string label = pieces[1].Trim();
            if (!DateTime.TryParseExact(pieces[0].Trim(), "HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out value) || !starts.Add(value.TimeOfDay) ||
                label.Length == 0 || label.Length > 40 || label.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new FormatException("Invalid or duplicate schedule slot");
            result.Add(new SchedulePhase { Start = value.TimeOfDay, Name = label });
        }
        if (result.Count < 2 || result.Count > 24) throw new FormatException("Expected 2 to 24 daily slots");
        result.Sort((left, right) => left.Start.CompareTo(right.Start));
        return result.ToArray();
    }

    internal static JObject Snapshot(DateTimeOffset local, SchedulePhase[] phases)
    {
        int active = phases.Length - 1;
        for (int i = phases.Length - 1; i >= 0; i--)
        {
            if (phases[i].Start > local.TimeOfDay) continue;
            active = i;
            break;
        }
        var next = phases[(active + 1) % phases.Length];
        var nextLocalDate = local.Date;
        if (next.Start <= local.TimeOfDay) nextLocalDate = nextLocalDate.AddDays(1);
        return new JObject
        {
            { "电脑本地日期", local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            { "电脑本地时间", local.ToString("HH:mm", CultureInfo.InvariantCulture) },
            { "时区偏移", "UTC" + local.ToString("zzz", CultureInfo.InvariantCulture) },
            { "星期", Weekday[(int)local.DayOfWeek] },
            { "聪音当前作息", phases[active].Name }, { "聪音下一阶段", next.Name },
            { "下一阶段本地日期时间", nextLocalDate.Add(next.Start).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) }
        };
    }

    private static void AttachClock(LLMRequestContext __0, ref string __result)
    {
        if (instance == null || __0.LogHeader != "AIChat" || __0.UseLocalOllama ||
            String.IsNullOrWhiteSpace(__0.UserPrompt) || !IsOfficialChat(__0.ApiUrl)) return;
        try
        {
            var context = CurrentContext();
            if (context != null) __result = AddClock(__result, context);
        }
        catch (Exception error) { instance.Warn(error); }
    }

    private static bool IsOfficialChat(string endpoint)
    {
        Uri uri;
        return Uri.TryCreate(endpoint, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
            uri.Host == "api.deepseek.com" && uri.UserInfo.Length == 0 &&
            (uri.AbsolutePath.TrimEnd('/') == "/chat/completions" || uri.AbsolutePath.TrimEnd('/') == "/v1/chat/completions");
    }

    private static string AddClock(string body, string context)
    {
        var request = JObject.Parse(body);
        var messages = request["messages"] as JArray;
        var system = messages == null ? null : messages.First as JObject;
        if (system == null || (string)system["role"] != "system") return body;
        system["content"] = (string)system["content"] +
            "\n\n【本地时间与聪音的作息】电脑时钟来自运行游戏的 Windows，和窗外景观或番茄钟是不同信息。" +
            "询问当前时间、日期或你的安排时据此自然回答。平时根据作息调整语气即可，不必报时。" +
            "这是日常计划，可以被通话或游戏中的实际活动打断，不要声称已经开始或完成了未观察到的事。" +
            "玩家已经发来消息时照常回复，即使作息处于休息。\n" + context;
        return request.ToString(Formatting.None);
    }

    private void Warn(Exception error)
    {
        if (warned) return;
        warned = true;
        Logger.LogWarning("Could not update local rhythm state: " + error.GetBaseException().GetType().Name);
    }

    private void OnDestroy()
    {
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
