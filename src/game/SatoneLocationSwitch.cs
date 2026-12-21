using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using Bulbul;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.satone.location-switch", "Satone Location Switch", "0.1.0")]
public sealed class SatoneLocationSwitch : BaseUnityPlugin
{
    private const string PluginGuid = "local.satone.location-switch";

    private static SatoneLocationSwitch instance;
    private static FieldInfo activityField;
    private static FieldInfo locationField;
    private static FieldInfo phasesField;

    private ConfigEntry<bool> showButton;
    private Harmony harmony;
    private RoomGameManager room;
    private HeroineAI heroine;
    private HeroineActivityService activity;
    private HeroineLocationService locationService;

    private bool panelOpen;
    private string status;
    private float statusUntil;
    private Font font;
    private GUIStyle hintStyle;

    private LocationType? pendingTarget;
    private float pendingSince;
    private bool pendingStartLogged;
    private HeroineLocationService lastLoggedService;
    private bool hasLastLocation;
    private LocationType lastLocation;

    private void Awake()
    {
        instance = this;
        showButton = Config.Bind("UI", "ShowFloatingButton", true,
            "显示左上角的「聪音位置」按钮。关闭后仍可用 Ctrl+Shift+F6 打开面板。");

        activityField = AccessTools.Field(typeof(HeroineAI), "activityService");
        locationField = AccessTools.Field(typeof(HeroineAI), "heroineLocationService");
        phasesField = AccessTools.Field(typeof(HeroineScheduleGenerator), "phases");

        harmony = new Harmony(PluginGuid);
        try
        {
            MethodInfo clickMethod = AccessTools.Method(typeof(FacilityClickHeroine), "ReactionReady",
                new[] { typeof(FacilityClickHeroine.ReactionType) });
            if (clickMethod != null)
            {
                harmony.Patch(clickMethod, prefix: new HarmonyMethod(typeof(SatoneLocationSwitch), "ReserveUiClick"));
            }
            else
            {
                Logger.LogWarning("Location switcher click guard not found; clicks may pass through the panel.");
            }
        }
        catch (Exception error)
        {
            Logger.LogWarning("Location switcher click guard failed: " + error.GetBaseException().GetType().Name);
        }

        if (activityField == null || locationField == null || phasesField == null)
        {
            Logger.LogWarning("Location switcher could not find the native location members. Switching will be unavailable.");
        }
        Logger.LogInfo("Satone Location Switch ready. Ctrl+Shift+F6 or the top-left button opens the location panel.");
    }

    private void OnDestroy()
    {
        if (harmony != null)
        {
            harmony.UnpatchSelf();
        }
        if (font != null)
        {
            Destroy(font);
        }
        if (instance == this)
        {
            instance = null;
        }
    }

    private void Update()
    {
        if (!room || !room.gameObject.activeInHierarchy)
        {
            room = UnityEngine.Object.FindObjectOfType<RoomGameManager>();
        }
        if (!heroine || !heroine.gameObject.activeInHierarchy)
        {
            heroine = UnityEngine.Object.FindObjectOfType<HeroineAI>();
        }

        if (heroine)
        {
            if (activityField != null)
            {
                activity = activityField.GetValue(heroine) as HeroineActivityService;
            }
            if (locationField != null)
            {
                locationService = locationField.GetValue(heroine) as HeroineLocationService;
            }
        }
        else
        {
            activity = null;
            locationService = null;
        }

        if (status != null && Time.realtimeSinceStartup >= statusUntil)
        {
            status = null;
        }

        if (!ShowEntry())
        {
            if (panelOpen)
            {
                panelOpen = false;
            }
            return;
        }

        if (Input.GetKeyDown(KeyCode.F6) &&
            (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
        {
            panelOpen = !panelOpen;
        }

        TrackMovement();
    }

    private bool ShowEntry()
    {
        return room && room.gameObject.activeInHierarchy &&
               room.CurrentMainState == RoomGameManager.MainState.Idle;
    }

    private static Rect ButtonRect()
    {
        return new Rect(14f, 46f, 112f, 30f);
    }

    private static Rect PanelRect()
    {
        float height = 248f;
        if (height > Screen.height - 100f)
        {
            height = Mathf.Max(140f, Screen.height - 100f);
        }
        return new Rect(14f, 84f, Mathf.Min(360f, Screen.width - 28f), height);
    }

    private bool HitTest(Vector2 point)
    {
        if (showButton != null && showButton.Value && ButtonRect().Contains(point))
        {
            return true;
        }
        return panelOpen && PanelRect().Contains(point);
    }

    private static bool ReserveUiClick(FacilityClickHeroine.ReactionType __0, ref bool __result)
    {
        SatoneLocationSwitch plugin = instance;
        if (plugin == null || __0 != FacilityClickHeroine.ReactionType.Click ||
            !Input.GetMouseButtonDown(0) || !plugin.ShowEntry())
        {
            return true;
        }
        Vector3 mouse = Input.mousePosition;
        Vector2 point = new Vector2(mouse.x, Screen.height - mouse.y);
        if (!plugin.HitTest(point))
        {
            return true;
        }
        __result = true;
        return false;
    }

    private void TrackMovement()
    {
        if (locationService == null)
        {
            return;
        }

        if (!object.ReferenceEquals(lastLoggedService, locationService))
        {
            lastLoggedService = locationService;
            hasLastLocation = false;
        }
        LocationType current = locationService.CurrentLocation;
        if (!hasLastLocation || current != lastLocation)
        {
            hasLastLocation = true;
            lastLocation = current;
            Logger.LogInfo("Current location is now " + LocationSwitchLogic.Label((int)current) + " (" + current + ").");
        }

        if (!pendingTarget.HasValue)
        {
            return;
        }

        if (locationService.CurrentLocation == pendingTarget.Value)
        {
            Logger.LogInfo("Location switch arrived at " + pendingTarget.Value + ".");
            SetStatus("已到" + LocationSwitchLogic.Label((int)pendingTarget.Value) + "。");
            pendingTarget = null;
            return;
        }

        if (heroine == null)
        {
            return;
        }
        if (heroine.IsMovingLocation && !pendingStartLogged)
        {
            pendingStartLogged = true;
            Logger.LogInfo("Movement started towards " + pendingTarget.Value + ".");
        }
        else if (!pendingStartLogged && Time.realtimeSinceStartup - pendingSince > 25f)
        {
            pendingStartLogged = true;
            Logger.LogInfo("Movement has not started yet; My Pace will retry when the heroine is free.");
        }
    }

    private void SetStatus(string message)
    {
        status = message;
        statusUntil = Time.realtimeSinceStartup + 6f;
    }

    private void RequestSwitch(LocationType target)
    {
        if (heroine == null || activity == null || locationService == null)
        {
            SetStatus("正在读取游戏状态，稍等一下。");
            return;
        }

        string reason = LocationSwitchLogic.Validate(activity.IsMyPace, activity.IsInTransition, activity.Schedule != null);
        if (reason != null)
        {
            SetStatus(reason);
            return;
        }

        HeroineScheduleGenerator schedule = activity.Schedule;
        HeroineSchedulePhase currentPhase = schedule.GetPhase(activity.ElapsedSeconds);
        string targetLabel = LocationSwitchLogic.Label((int)target);

        if (currentPhase.Location == target)
        {
            SetStatus("这一段计划已经是" + targetLabel + "了。");
            return;
        }

        List<HeroineSchedulePhase> phases = phasesField.GetValue(schedule) as List<HeroineSchedulePhase>;
        if (phases == null)
        {
            Logger.LogWarning("Location switch could not read the native phase list.");
            SetStatus("读不到 My Pace 的计划数据，切换失败。");
            return;
        }

        int changed = LocationSwitchLogic.RetargetBlock<HeroineSchedulePhase>(
            phases,
            currentPhase.BlockIndex,
            (int)target,
            phase => phase.BlockIndex,
            phase => (int)phase.Location,
            (phase, location) => new HeroineSchedulePhase(
                phase.Id,
                phase.Kind,
                phase.IsWorking,
                phase.StartSeconds,
                phase.EndSeconds,
                phase.BlockIndex,
                (LocationType)location));

        if (changed == 0)
        {
            SetStatus("这一段计划已经是" + targetLabel + "了。");
            return;
        }

        Logger.LogInfo(string.Format(
            "Location switch requested for My Pace block {0}: {1} -> {2} ({3} phase(s) changed).",
            currentPhase.BlockIndex, currentPhase.Location, target, changed));

        pendingTarget = target;
        pendingSince = Time.realtimeSinceStartup;
        pendingStartLogged = false;

        if (locationService.CurrentLocation == target)
        {
            SetStatus("这一段计划已改成" + targetLabel + "，她已经在那里了。");
        }
        else
        {
            SetStatus("已切换：" + targetLabel + "。她很快就会自己过去。");
        }
    }

    private void OnGUI()
    {
        if (instance != this || !ShowEntry())
        {
            return;
        }

        if (showButton != null && showButton.Value && GUI.Button(ButtonRect(), "聪音位置"))
        {
            panelOpen = !panelOpen;
        }

        if (!panelOpen)
        {
            return;
        }

        if (font == null)
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Arial" }, 14);
        }

        Font oldFont = GUI.skin.font;
        int oldDepth = GUI.depth;
        if (font != null)
        {
            GUI.skin.font = font;
        }
        GUI.depth = -50;

        try
        {
            GUILayout.BeginArea(PanelRect(), GUI.skin.box);
            try
            {
                DrawPanel();
            }
            finally
            {
                GUILayout.EndArea();
            }
        }
        finally
        {
            GUI.skin.font = oldFont;
            GUI.depth = oldDepth;
        }
    }

    private GUIStyle HintStyle()
    {
        if (hintStyle == null)
        {
            hintStyle = new GUIStyle(GUI.skin.label);
            hintStyle.wordWrap = true;
            hintStyle.fontSize = 12;
        }
        return hintStyle;
    }

    private void DrawPanel()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("聪音的位置");
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("关闭", GUILayout.Width(56f)))
        {
            panelOpen = false;
        }
        GUILayout.EndHorizontal();

        string currentLabel = "读取中…";
        if (locationService != null)
        {
            currentLabel = LocationSwitchLogic.Label((int)locationService.CurrentLocation);
            if (heroine != null && heroine.IsMovingLocation)
            {
                currentLabel += "（正在移动…）";
            }
        }
        GUILayout.Label("现在：" + currentLabel);

        bool hasPlan = false;
        LocationType planned = LocationType.Desk;
        string reason = null;
        if (activity != null)
        {
            reason = LocationSwitchLogic.Validate(activity.IsMyPace, activity.IsInTransition, activity.Schedule != null);
            if (activity.Schedule != null)
            {
                try
                {
                    planned = activity.Schedule.GetPhase(activity.ElapsedSeconds).Location;
                    hasPlan = true;
                }
                catch (Exception)
                {
                    hasPlan = false;
                }
            }
        }

        string planLabel = hasPlan ? LocationSwitchLogic.Label((int)planned) : "读取中…";
        if (hasPlan && locationService != null && planned != locationService.CurrentLocation)
        {
            planLabel += "（这一段计划）";
        }
        GUILayout.Label("计划：" + planLabel);
        GUILayout.Label("选择地点后可固定，再选其他地点会更新固定位置。", HintStyle());

        bool wasEnabled = GUI.enabled;
        try
        {
            bool canSwitch = reason == null && hasPlan;
            GUILayout.BeginHorizontal();
            GUI.enabled = wasEnabled && canSwitch && planned != LocationType.Desk;
            if (GUILayout.Button("书桌", GUILayout.Height(28f)))
            {
                RequestSwitch(LocationType.Desk);
            }
            GUI.enabled = wasEnabled && canSwitch && planned != LocationType.Bed;
            if (GUILayout.Button("床", GUILayout.Height(28f)))
            {
                RequestSwitch(LocationType.Bed);
            }
            GUI.enabled = wasEnabled && canSwitch && planned != LocationType.Stairs;
            if (GUILayout.Button("楼梯间", GUILayout.Height(28f)))
            {
                RequestSwitch(LocationType.Stairs);
            }
            GUILayout.EndHorizontal();
        }
        finally
        {
            GUI.enabled = wasEnabled;
        }

        if (reason != null)
        {
            GUILayout.Label(reason);
        }
        else if (!string.IsNullOrEmpty(status))
        {
            GUILayout.Label(status);
        }
    }
}
