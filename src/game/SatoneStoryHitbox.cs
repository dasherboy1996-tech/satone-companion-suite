using System;
using System.Reflection;
using Bulbul;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class SatoneTouch
{
    private FieldInfo storyImageField, storyCanvasGroupField, focusServiceField;
    private WantTalkUI storyIcon;
    private FacilityClickHeroine storyClickFrom;
    private readonly Vector3[] iconCorners = new Vector3[4];
    private float nextIconDiscovery;

    private void InstallStoryHitbox()
    {
        var ui = typeof(WantTalkUI);
        storyImageField = AccessTools.Field(ui, "_wantTalkImage");
        storyCanvasGroupField = AccessTools.Field(ui, "_canvasGroup");
        focusServiceField = AccessTools.Field(typeof(FacilityClickHeroine), "_applicationFocusService");
        var setup = AccessTools.Method(ui, "Setup", Type.EmptyTypes);
        var click = AccessTools.Method(typeof(FacilityClickHeroine), "ClickHeroine", Type.EmptyTypes);
        if (storyImageField == null || storyCanvasGroupField == null || focusServiceField == null || setup == null || click == null)
            throw new MissingMemberException("Native story guide hit area");
        harmony.Patch(setup, postfix: new HarmonyMethod(typeof(SatoneTouch), "TrackStoryIcon"));
        harmony.Patch(click, prefix: new HarmonyMethod(typeof(SatoneTouch), "TryNativeStoryClick"));
    }

    private static void TrackStoryIcon(WantTalkUI __instance)
    {
        if (instance != null) instance.storyIcon = __instance;
    }

    private static bool TryNativeStoryClick(FacilityClickHeroine __instance)
    {
        var plugin = instance;
        if (plugin == null || !Input.GetMouseButtonDown(0) || !Application.isFocused || !plugin.IsNormalRoom()) return true;
        var pointer = (Vector2)Input.mousePosition;
        if (OverCallControls(pointer)) return true;
        try
        {
            Image image;
            Rect hitbox;
            if (!plugin.TryGetStoryHitbox(out image, out hitbox) || !hitbox.Contains(pointer) || !plugin.IconHasPointerPriority(image))
                return true;

            var focus = plugin.focusServiceField.GetValue(__instance) as ApplicationFocusService;
            if (focus != null && focus.IsJustAfterFocusChanged()) return false;
            plugin.storyClickFrom = __instance;
            try
            {
                // Release the touch override only for this native icon click.
                if (__instance.ReactionReady(FacilityClickHeroine.ReactionType.Click))
                {
                    plugin.nextTouchTurn = Mathf.Max(plugin.nextTouchTurn, Time.realtimeSinceStartup + 1f);
                    plugin.Logger.LogInfo("Native story prompt accepted a click from its visible icon.");
                }
            }
            finally { plugin.storyClickFrom = null; }
        }
        catch (Exception error) { plugin.WarnTouch(error); return true; }
        return false;
    }

    private bool TryGetStoryHitbox(out Image image, out Rect hitbox)
    {
        image = null;
        hitbox = new Rect();
        if (!storyIcon && Time.realtimeSinceStartup >= nextIconDiscovery)
        {
            nextIconDiscovery = Time.realtimeSinceStartup + 1f;
            storyIcon = UnityEngine.Object.FindObjectOfType<WantTalkUI>();
        }
        if (!storyIcon || !storyIcon.isActiveAndEnabled || !storyIcon.IsActive()) return false;
        var opacity = storyCanvasGroupField.GetValue(storyIcon) as CanvasGroup;
        if (opacity && opacity.alpha < 0.15f) return false;
        image = storyImageField.GetValue(storyIcon) as Image;
        if (!image || !image.isActiveAndEnabled || !image.sprite || image.color.a < 0.15f) return false;
        var canvas = image.canvas;
        if (!canvas || !canvas.isActiveAndEnabled) return false;
        var rootCanvas = canvas.rootCanvas;
        Camera camera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        if (rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay && !camera) camera = Camera.main;
        image.rectTransform.GetWorldCorners(iconCorners);
        var a = RectTransformUtility.WorldToScreenPoint(camera, iconCorners[0]);
        var b = RectTransformUtility.WorldToScreenPoint(camera, iconCorners[1]);
        var c = RectTransformUtility.WorldToScreenPoint(camera, iconCorners[2]);
        var d = RectTransformUtility.WorldToScreenPoint(camera, iconCorners[3]);
        var visible = Rect.MinMaxRect(Mathf.Min(a.x, b.x, c.x, d.x), Mathf.Min(a.y, b.y, c.y, d.y),
            Mathf.Max(a.x, b.x, c.x, d.x), Mathf.Max(a.y, b.y, c.y, d.y));
        if (visible.width < 4 || visible.height < 4) return false;
        hitbox = PadStoryIcon(visible);
        return true;
    }

    private static Rect PadStoryIcon(Rect rect)
    {
        float padding = Mathf.Clamp(Mathf.Min(rect.width, rect.height) * 0.14f, 5f, 13f);
        return Rect.MinMaxRect(rect.xMin - padding, rect.yMin - padding, rect.xMax + padding, rect.yMax + padding);
    }

    private bool IconHasPointerPriority(Image image)
    {
        var input = InputController.Instance;
        var hit = input == null ? null : input.CurrentFrameEventSystemRaycastHitObject;
        return !hit || hit == image.gameObject || hit.transform.IsChildOf(storyIcon.transform);
    }

    private void DrawStoryHitbox()
    {
        if (instance != this || Event.current.type != EventType.Repaint || !Application.isFocused) return;
        var pointer = (Vector2)Input.mousePosition;
        if (OverCallControls(pointer)) return;
        Image image;
        Rect hitbox;
        if (!TryGetStoryHitbox(out image, out hitbox) || !hitbox.Contains(pointer) || !IsNormalRoom() || !IconHasPointerPriority(image)) return;

        float x = hitbox.xMin, y = Screen.height - hitbox.yMax;
        float w = hitbox.width, h = hitbox.height;
        var old = GUI.color;
        try
        {
            GUI.color = new Color(0.98f, 0.88f, 0.64f, 0.75f);
            var pixel = Texture2D.whiteTexture;
            GUI.DrawTexture(new Rect(x, y, w, 1f), pixel);
            GUI.DrawTexture(new Rect(x, y + h - 1f, w, 1f), pixel);
            GUI.DrawTexture(new Rect(x, y, 1f, h), pixel);
            GUI.DrawTexture(new Rect(x + w - 1f, y, 1f, h), pixel);
        }
        finally { GUI.color = old; }
    }
}
