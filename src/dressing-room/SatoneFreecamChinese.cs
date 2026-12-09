using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

[BepInPlugin("local.satone.freecam-zh-cn", "Satone Freecam Chinese", "1.0.0")]
[BepInDependency("com.sinai.unityexplorer", "4.9.0")]
public sealed class SatoneFreecamChinese : BaseUnityPlugin
{
    private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "Freecam", "自由视角" },
        { "Begin Freecam", "开启自由视角" },
        { "End Freecam", "退出自由视角" },
        { "Use Game Camera?", "使用游戏相机" },
        { "Freecam Pos:", "相机位置：" },
        { "eg. 0 0 0", "例如：0 0 0" },
        { "Reset", "重置" },
        { "Move Speed:", "移动速度：" },
        { "Default: 1", "输入移动速度" },
        { "Inspect Free Camera", "检查自由相机" }
    };

    private static Type panelType;
    private static MethodInfo rootGetter, navGetter, buttonTextGetter;
    private static FieldInfo startStopField;
    private static Font chineseFont;
    private static SatoneFreecamChinese instance;

    private void Awake()
    {
        instance = this;
        panelType = AccessTools.TypeByName("UnityExplorer.UI.Panels.FreeCamPanel");
        if (panelType == null) return;
        var basePanel = panelType.BaseType;
        rootGetter = AccessTools.PropertyGetter(basePanel.BaseType, "UIRoot");
        navGetter = AccessTools.PropertyGetter(basePanel, "NavButton");
        startStopField = AccessTools.Field(panelType, "startStopButton");
        buttonTextGetter = AccessTools.PropertyGetter(startStopField.FieldType, "ButtonText");
        var harmony = new Harmony(Info.Metadata.GUID);
        harmony.Patch(AccessTools.Method(basePanel, "LateConstructUI"),
            postfix: new HarmonyMethod(typeof(SatoneFreecamChinese), "TranslatePanel"));
        harmony.Patch(AccessTools.Method(panelType, "SetToggleButtonState"),
            postfix: new HarmonyMethod(typeof(SatoneFreecamChinese), "TranslateToggle"));
    }

    private static void TranslatePanel(object __instance)
    {
        if (__instance.GetType() != panelType) return;
        var root = rootGetter.Invoke(__instance, null) as GameObject;
        if (!root) return;
        int translated = 0;
        foreach (var text in root.GetComponentsInChildren<Text>(true))
            if (Translate(text)) translated++;
        var nav = navGetter.Invoke(__instance, null);
        if (nav != null && Translate(buttonTextGetter.Invoke(nav, null) as Text)) translated++;
        if (translated > 0) instance.Logger.LogInfo("Simplified Chinese Freecam UI applied (" + translated + " labels).");
    }

    private static void TranslateToggle()
    {
        var button = startStopField.GetValue(null);
        if (button != null) Translate(buttonTextGetter.Invoke(button, null) as Text);
    }

    private static bool Translate(Text text)
    {
        if (!text || String.IsNullOrEmpty(text.text)) return false;
        string translation;
        if (text.gameObject.name == "Instructions" && text.text.StartsWith("Controls:", StringComparison.Ordinal))
            translation = "操作说明：\n- WASD / 方向键：移动\n- 空格 / Page Up：上升\n- 左 Ctrl / Page Down：下降\n- 按住鼠标右键：转动视角\n- Shift：加速";
        else if (!Labels.TryGetValue(text.text.Trim(), out translation)) return false;
        if (!chineseFont) chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "SimSun" }, 16);
        if (chineseFont) text.font = chineseFont;
        text.text = translation;
        return true;
    }
}
