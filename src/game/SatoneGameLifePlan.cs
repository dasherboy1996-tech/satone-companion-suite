using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Bulbul;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public sealed partial class SatonePhoneRelay
{
    private const string PlanOrigin = "http://127.0.0.1:18978";
    private HttpClient planClient;
    private Task<PlanResult> planWork;
    private Font planFont;
    private bool planOpen, planDirty, planSaving, planConflict, planClearFocus;
    private int planSelected;
    private Vector2 planScroll;
    private PlanData plan;
    private string planStatus;

    private sealed class PlanDay
    {
        public string Date { get; set; }
        public string Note { get; set; }
    }

    private sealed class PlanData
    {
        public long Version { get; set; }
        public bool AutoGenerate { get; set; }
        public int ShareProbability { get; set; }
        public PlanDay[] Days { get; set; }
        public PlanData() { ShareProbability = DefaultLifeShareProbability; }
    }

    private sealed class PlanResult
    {
        internal PlanData Data;
        internal bool Conflict;
    }

    private void InstallLifePlan()
    {
        try
        {
            planClient = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            planClient.Timeout = TimeSpan.FromSeconds(5);
            var click = AccessTools.Method(typeof(FacilityClickHeroine), "ReactionReady",
                new[] { typeof(FacilityClickHeroine.ReactionType) });
            if (click != null)
                harmony.Patch(click, prefix: new HarmonyMethod(typeof(SatonePhoneRelay), "ReserveLifePlanClick") { priority = Priority.First + 1 });
            Logger.LogInfo("In-game daily plan panel ready (Ctrl+Shift+F7).");
        }
        catch (Exception error) { Logger.LogWarning("Daily plan panel unavailable: " + error.GetBaseException().GetType().Name); }
    }

    private bool ShowLifePlanEntry()
    {
        if (!room) room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        return room && room.CurrentMainState == RoomGameManager.MainState.Idle;
    }

    private static Rect LifePlanButton() { return new Rect(14, 12, 112, 30); }

    private static Rect LifePlanRect()
    {
        float width = Mathf.Min(620, Screen.width - 28);
        float height = Mathf.Min(400, Screen.height - 28);
        return new Rect((Screen.width - width) / 2, Mathf.Max(14, (Screen.height - height) / 2), width, height);
    }

    private static bool ReserveLifePlanClick(FacilityClickHeroine.ReactionType __0, ref bool __result)
    {
        var relay = instance;
        if (relay == null || relay.planClient == null || __0 != FacilityClickHeroine.ReactionType.Click ||
            !Input.GetMouseButtonDown(0) || !relay.ShowLifePlanEntry()) return true;
        var mouse = Input.mousePosition;
        var point = new Vector2(mouse.x, Screen.height - mouse.y);
        if (!(relay.planOpen ? LifePlanRect() : LifePlanButton()).Contains(point)) return true;
        __result = true;
        return false;
    }

    private void OpenLifePlan(bool open)
    {
        planOpen = open;
        if (!open) { planClearFocus = true; return; }
        if (planWork == null && !planDirty) RequestLifePlan(false);
    }

    private void UpdateLifePlan()
    {
        if (planClient == null) return;
        if (Input.GetKeyDown(KeyCode.F7) &&
            (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && ShowLifePlanEntry())
            OpenLifePlan(!planOpen);
        if (planOpen && !ShowLifePlanEntry()) OpenLifePlan(false);
        if (planWork == null || !planWork.IsCompleted) return;
        var result = planWork.GetAwaiter().GetResult();
        planWork = null;
        if (result.Data != null)
        {
            plan = result.Data;
            planDirty = planConflict = false;
            planStatus = planSaving ? "计划已保存。" : "";
        }
        else
        {
            planConflict = result.Conflict;
            planStatus = result.Conflict ? "计划已在另一个窗口更新。请先复制草稿，再重新读取。" :
                planSaving ? "保存失败。草稿还在，可以重试。" : "暂时无法读取，请确认电脑后台已启动。";
        }
    }

    private void RequestLifePlan(bool save)
    {
        if (planWork != null) return;
        string body = null;
        if (save)
        {
            var notes = new JObject();
            foreach (var day in plan.Days) notes.Add(day.Date, day.Note ?? "");
            body = new JObject { { "version", plan.Version }, { "autoGenerate", plan.AutoGenerate },
                { "shareProbability", plan.ShareProbability }, { "notes", notes } }
                .ToString(Formatting.None);
        }
        planSaving = save;
        planStatus = save ? "正在保存…" : "正在读取计划…";
        planWork = ReadOrSavePlan(planClient, body);
    }

    private static async Task<PlanResult> ReadOrSavePlan(HttpClient client, string body)
    {
        try
        {
            using (var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, PlanOrigin + "/api/plan"))
            {
                if (body != null)
                {
                    request.Headers.TryAddWithoutValidation("Origin", PlanOrigin);
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }
                using (var response = await client.SendAsync(request).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.Conflict) return new PlanResult { Conflict = true };
                    if (!response.IsSuccessStatusCode) return new PlanResult();
                    var data = JsonConvert.DeserializeObject<PlanData>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (data == null || data.Days == null || data.Days.Length != 7 || data.Version < 0 ||
                        data.ShareProbability < 0 || data.ShareProbability > 100) return new PlanResult();
                    foreach (var day in data.Days)
                    {
                        DateTime parsed;
                        if (day == null || !DateTime.TryParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                            return new PlanResult();
                    }
                    return new PlanResult { Data = data };
                }
            }
        }
        catch (Exception) { return new PlanResult(); }
    }

    private void OnGUI()
    {
        if (planClient == null) return;
        if (planClearFocus) { GUIUtility.keyboardControl = 0; planClearFocus = false; }
        if (!ShowLifePlanEntry()) return;
        if (!planFont) planFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Arial" }, 14);
        var oldFont = GUI.skin.font;
        var oldDepth = GUI.depth;
        if (planFont) GUI.skin.font = planFont;
        GUI.depth = -50;
        try
        {
            if (GUI.Button(LifePlanButton(), "日常计划")) OpenLifePlan(!planOpen);
            if (!planOpen) return;
            GUILayout.BeginArea(LifePlanRect(), GUI.skin.box);
            try { DrawLifePlan(); }
            finally { GUILayout.EndArea(); }
        }
        finally { GUI.depth = oldDepth; GUI.skin.font = oldFont; }
    }

    private void DrawLifePlan()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("聪音的日常计划");
        if (GUILayout.Button("关闭", GUILayout.Width(65))) OpenLifePlan(false);
        GUILayout.EndHorizontal();
        GUILayout.Label("北京时间 08:00 起准备当天事件，23:00 筛选记忆。");
        if (plan == null)
        {
            GUILayout.Label(planStatus ?? "");
            if (planWork == null && GUILayout.Button("重新读取", GUILayout.Width(96))) RequestLifePlan(false);
            return;
        }
        var prior = GUI.enabled;
        GUI.enabled = prior && planWork == null;
        try
        {
            GUILayout.Space(6);
            bool generate = GUILayout.Toggle(plan.AutoGenerate, "自动生成空白日期的日常");
            if (generate != plan.AutoGenerate) { plan.AutoGenerate = generate; planDirty = true; }
            GUILayout.BeginHorizontal();
            GUILayout.Label("主动提及概率", GUILayout.Width(116));
            int probability = Mathf.RoundToInt(GUILayout.HorizontalSlider(plan.ShareProbability, 0f, 100f));
            if (GUILayout.Button("−", GUILayout.Width(30))) probability--;
            if (GUILayout.Button("+", GUILayout.Width(30))) probability++;
            probability = Mathf.Clamp(probability, 0, 100);
            GUILayout.Label(probability + "%", GUILayout.Width(44));
            GUILayout.EndHorizontal();
            if (probability != plan.ShareProbability) { plan.ShareProbability = probability; planDirty = true; }
            GUILayout.Label("仅平常聊天抽取，每天最多一次；设为 0% 就关闭。");
            GUILayout.Label("手填事件当天 08:00 起可聊，自动事件到各自的时刻后可聊。");
            string[] tabs = Array.ConvertAll(plan.Days, day => day.Date.Substring(5).Replace('-', '/'));
            int selected = GUILayout.Toolbar(planSelected, tabs);
            if (selected != planSelected) { planSelected = selected; planScroll = Vector2.zero; GUIUtility.keyboardControl = 0; }
            var current = plan.Days[planSelected];
            planScroll = GUILayout.BeginScrollView(planScroll, GUILayout.ExpandHeight(true));
            var note = GUILayout.TextArea(current.Note ?? "", GUILayout.MinHeight(138));
            GUILayout.EndScrollView();
            if (note != (current.Note ?? "")) { current.Note = note; planDirty = true; }
            GUILayout.BeginHorizontal();
            GUI.enabled = prior && planWork == null && planDirty && !planConflict;
            if (GUILayout.Button("保存计划", GUILayout.Width(95))) RequestLifePlan(true);
            GUI.enabled = prior && planWork == null;
            if (GUILayout.Button(planDirty ? "放弃草稿并读取" : "重新读取", GUILayout.Width(128))) RequestLifePlan(false);
            GUILayout.FlexibleSpace();
            GUILayout.Label((current.Note ?? "").Length + " 字");
            GUILayout.EndHorizontal();
            GUILayout.Label(planStatus ?? "");
        }
        finally { GUI.enabled = prior; }
    }

    private void DisposeLifePlan()
    {
        if (planClient != null) planClient.Dispose();
        if (planFont) Destroy(planFont);
    }
}
