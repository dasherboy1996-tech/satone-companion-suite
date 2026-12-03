using System;
using BepInEx;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[BepInPlugin("local.satone.call-camera", "Satone Call Camera", "0.3.10")]
[BepInDependency("com.username.chillaimod")]
[BepInDependency("local.satone.action-preview")]
public sealed partial class CallCameraBridge : BaseUnityPlugin
{
    private const string Question = "我分享了当前的通话画面。请只根据收到的图片，简短说说你能看清什么。不清楚就直接说明。";
    private const string Source = "satone-game-camera:";
    private static CallCameraBridge instance;
    private Harmony harmony;
    private WebCamTexture camera;
    private Font panelFont;
    private AIMod cameraOwner;
    private bool previewReady;
    private float cameraDeadline;
    private string status = "";
    private PendingFrame pending;

    private sealed class PendingFrame
    {
        internal string Prompt;
        internal byte[] Jpeg;
        internal float Deadline;
        internal string TurnId;
        internal bool Attached;
    }

    private void Awake()
    {
        harmony = new Harmony(Info.Metadata.GUID);
        try
        {
            var hangUp = AccessTools.Method(typeof(AIMod), "StopContinuousCall", Type.EmptyTypes);
            if (hangUp == null)
                throw new MissingMethodException("AIChat camera entry points are unavailable.");
            harmony.Patch(hangUp, postfix: new HarmonyMethod(typeof(CallCameraBridge), "OnCallEnded"));
            InstallCallHooks();
            InstallGazeHooks();
            instance = this;
            Logger.LogInfo("In-game call ready with manual recording and transcript confirmation.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogWarning("Camera bridge could not load: " + error.GetBaseException().GetType().Name);
        }
    }

    private void Update()
    {
        if (instance != this) return;
        var ai = AIMod.Instance;
        UpdateVoiceService(ai);
        UpdateCall(ai);
        UpdateCallGaze(ai);
        if (ai == null || !ai.IsContinuousCallActive)
        {
            CloseCamera();
            status = "";
            return;
        }

        if (camera && camera.didUpdateThisFrame && camera.width > 16 && camera.height > 16)
        {
            if (!previewReady) status = "";
            previewReady = true;
            cameraDeadline = Time.realtimeSinceStartup + 8f;
        }
        if (camera && Time.realtimeSinceStartup >= cameraDeadline)
        {
            CloseCamera();
            status = "摄像头没有画面，请检查权限或占用。";
        }
        if (pending != null && Time.realtimeSinceStartup >= pending.Deadline)
        {
            pending = null;
            status = "画面请求超时，请重试。";
        }
        if (pending != null && pending.TurnId == null && CanStartCameraTurn(ai)) SendQueuedFrame(ai);
        UpdateVideoInteraction(ai);
    }

    private void OnGUI()
    {
        if (instance != this) return;
        var ai = AIMod.Instance;
        if (ai == null || !ai.IsContinuousCallActive) return;

        if (!panelFont)
            panelFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Arial" }, 14);

        float previewHeight = Mathf.Clamp(Screen.height * 0.22f, 58, 142);
        var panel = CameraPanelRect();
        float x = panel.x, y = panel.y, width = panel.width;
        var oldFont = GUI.skin.font;
        if (panelFont) GUI.skin.font = panelFont;
        try
        {
            DrawCallSubtitle();
            DrawSpeechControls(ai);
            GUI.Box(panel, (camera ? "摄像头已开 · " : "语音通话 · ") + CallPhase(ai));
            var closeRect = new Rect(x + 8, y + 25, width - 16, 25);
            if (!camera)
            {
                if (GUI.Button(closeRect, "打开摄像头预览")) OpenCamera(ai);
                if (!String.IsNullOrEmpty(status)) GUI.Label(new Rect(x + 8, y + 51, width - 16, 22), status);
                return;
            }

            var preview = new Rect(x + 8, y + 25, width - 16, previewHeight);
            if (previewReady) DrawPreview(preview);
            else GUI.Box(preview, "正在打开摄像头…");

            float buttonsY = preview.yMax + 6;
            float half = (width - 22) * 0.5f;
            var share = new Rect(x + 8, buttonsY, half, 29);
            var close = new Rect(share.xMax + 6, buttonsY, half, 29);
            var wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && previewReady && pending == null && !activeRecording &&
                recognition == null && speechDraft == null;
            bool shareClicked = GUI.Button(share, "发送画面");
            GUI.enabled = wasEnabled;
            if (GUI.Button(close, "关闭摄像头"))
            {
                CloseCamera();
                status = "";
                return;
            }
            if (shareClicked) ShareFrame(ai);
            GUI.enabled = wasEnabled && previewReady;
            bool toggleVideo = GUI.Button(new Rect(x + 8, buttonsY + 34, width - 16, 24),
                videoEnabled ? "关闭视频互动" : "开启视频互动（每 6 秒发一帧）");
            GUI.enabled = wasEnabled;
            if (toggleVideo) ToggleVideoInteraction(ai);
            if (videoEnabled) GUI.Label(new Rect(x + 8, buttonsY + 59, width - 16, 21), videoStatus);
            if (!String.IsNullOrEmpty(status)) GUI.Label(new Rect(x + 8, buttonsY + 78, width - 16, 22), status);
        }
        finally { GUI.skin.font = oldFont; }
    }

    private Rect CameraPanelRect()
    {
        float width = Mathf.Min(260, Screen.width - 24);
        float previewHeight = Mathf.Clamp(Screen.height * 0.22f, 58, 142);
        return new Rect(Screen.width - width - 12, Mathf.Min(92, Screen.height * 0.12f),
            width, camera ? previewHeight + 143 : 75);
    }

    public static bool IsPointerOverCallPanels(Vector2 point)
    {
        var bridge = instance;
        if (bridge == null || AIMod.Instance == null || !AIMod.Instance.IsContinuousCallActive) return false;
        var guiPoint = new Vector2(point.x, Screen.height - point.y);
        return bridge.CameraPanelRect().Contains(guiPoint) || bridge.SpeechPanelRect().Contains(guiPoint);
    }

    private void OpenCamera(AIMod ai)
    {
        if (!ai.IsContinuousCallActive || camera) return;
        try
        {
            var devices = WebCamTexture.devices;
            if (devices.Length == 0)
            {
                status = "找不到摄像头，请检查 Windows 权限。";
                return;
            }

            var device = devices[0];
            foreach (var candidate in devices)
            {
                if (!candidate.isFrontFacing) continue;
                device = candidate;
                break;
            }
            camera = new WebCamTexture(device.name, 320, 240, 15);
            cameraOwner = ai;
            cameraDeadline = Time.realtimeSinceStartup + 12f;
            camera.Play();
            status = "";
        }
        catch (Exception error)
        {
            CloseCamera();
            status = "无法开启摄像头，请检查权限或占用。";
            Logger.LogWarning("Camera could not open: " + error.GetBaseException().GetType().Name);
        }
    }

    private void DrawPreview(Rect rect)
    {
        var matrix = GUI.matrix;
        try
        {
            int angle = CameraAngle(camera.videoRotationAngle);
            var center = rect.center;
            GUIUtility.RotateAroundPivot(angle, center);
            if (camera.videoVerticallyMirrored) GUIUtility.ScaleAroundPivot(new Vector2(1, -1), center);
            if (angle == 90 || angle == 270)
                rect = new Rect(center.x - rect.height * 0.5f, center.y - rect.width * 0.5f, rect.height, rect.width);
            GUI.DrawTexture(rect, camera, ScaleMode.ScaleToFit);
        }
        finally { GUI.matrix = matrix; }
    }

    private static bool IsVisionEndpoint(string url, string model)
    {
        Uri uri;
        return (model == "deepseek-flash" || model == "deepseek-v4-flash" || model == "deepseek-v4-flash-vision-exp") &&
            Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
            uri.Host == "api.deepseek.com" && uri.UserInfo.Length == 0 &&
            (uri.AbsolutePath.TrimEnd('/') == "/chat/completions" || uri.AbsolutePath.TrimEnd('/') == "/v1/chat/completions");
    }

    private void ShareFrame(AIMod ai)
    {
        if (!camera || !previewReady || ai != cameraOwner || !ai.IsContinuousCallActive || pending != null ||
            activeRecording || recognition != null || speechDraft != null) return;

        try
        {
            var frame = EncodeFrame();
            pending = new PendingFrame
            {
                // The inspected AIChat build passes the original string object into its request context.
                Prompt = new string(Question.ToCharArray()),
                Jpeg = frame,
                Deadline = Time.realtimeSinceStartup + 40f
            };
            status = "已取帧，等待当前对话结束…";
            Logger.LogInfo("A camera frame was queued by the player.");
            if (CanStartCameraTurn(ai)) SendQueuedFrame(ai);
        }
        catch (Exception error)
        {
            pending = null;
            status = "无法分享当前画面，请重试。";
            Logger.LogWarning("Camera frame could not be queued: " + error.GetBaseException().GetType().Name);
        }
    }

    private void SendQueuedFrame(AIMod ai)
    {
        var frame = pending;
        if (frame == null || frame.TurnId != null) return;
        frame.TurnId = Source + Guid.NewGuid().ToString("N");
        frame.Deadline = Time.realtimeSinceStartup + 175f;
        status = "正在发送画面…";
        if (StartCallTurn(ai, frame.Prompt, frame.TurnId)) return;
        frame.TurnId = null;
        frame.Deadline = Time.realtimeSinceStartup + 15f;
        status = "已取帧，等待当前对话结束…";
    }

    private static int CameraAngle(int angle)
    {
        return ((angle % 360) + 360) % 360;
    }

    private byte[] EncodeFrame()
    {
        int width = camera.width;
        int height = camera.height;
        var source = camera.GetPixels32();
        int angle = CameraAngle(camera.videoRotationAngle);
        bool rotated = angle == 90 || angle == 270;
        float scale = Mathf.Min(1, 480f / Mathf.Max(width, height));
        int outWidth = Mathf.Max(1, Mathf.RoundToInt((rotated ? height : width) * scale));
        int outHeight = Mathf.Max(1, Mathf.RoundToInt((rotated ? width : height) * scale));
        bool mirrored = camera.videoVerticallyMirrored;
        var pixels = new Color32[outWidth * outHeight];

        for (int y = 0; y < outHeight; y++)
        for (int x = 0; x < outWidth; x++)
        {
            int col = x * (rotated ? height : width) / outWidth;
            int row = y * (rotated ? width : height) / outHeight;
            int srcX = col;
            int srcY = row;
            switch (angle)
            {
                case 90: srcX = width - 1 - row; srcY = col; break;
                case 180: srcX = width - 1 - col; srcY = height - 1 - row; break;
                case 270: srcX = row; srcY = height - 1 - col; break;
            }
            if (mirrored) srcY = height - 1 - srcY;
            pixels[y * outWidth + x] = source[srcY * width + srcX];
        }

        var still = new Texture2D(outWidth, outHeight, TextureFormat.RGBA32, false);
        try
        {
            still.SetPixels32(pixels);
            still.Apply(false, false);
            return still.EncodeToJPG(76);
        }
        finally { Destroy(still); }
    }

    private static string AddImage(string body, byte[] jpeg)
    {
        var request = JObject.Parse(body);
        var messages = request["messages"] as JArray;
        var user = messages == null || messages.Count == 0 ? null : messages.Last as JObject;
        if (user == null || (string)user["role"] != "user" || user["content"] == null ||
            user["content"].Type != JTokenType.String || jpeg == null || jpeg.Length == 0)
            throw new FormatException("AIChat request does not have a text user message or a camera image.");

        user["content"] = new JArray(
            new JObject { { "type", "text" }, { "text", (string)user["content"] } },
            new JObject { { "type", "image_url" }, { "image_url", new JObject
            {
                { "url", "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) }, { "detail", "low" }
            } } });
        var system = messages.First as JObject;
        if (system != null && (string)system["role"] == "system")
            system["content"] = (string)system["content"] +
                "\n本轮有用户主动分享的画面。保留正常语音和字幕字段，并在回复 JSON 中加 vision_status，" +
                "能认出画面内容写 seen，看不清写 unclear。只描述图片中实际可见的内容。";
        return request.ToString(Formatting.None);
    }

    private static void OnCallEnded()
    {
        if (instance == null) return;
        instance.EndCall();
        instance.CloseCamera();
    }

    private void CloseCamera()
    {
        StopVideoInteraction();
        pending = null;
        AbortCameraRequest();
        previewReady = false;
        cameraOwner = null;
        if (!camera) return;
        var closing = camera;
        camera = null;
        try { closing.Stop(); }
        catch (Exception error) { Logger.LogWarning("Camera stop reported: " + error.GetBaseException().GetType().Name); }
        finally { Destroy(closing); }
        Logger.LogInfo("Call camera released.");
    }

    private void OnDisable() { EndCall(); CloseCamera(); }

    private void OnDestroy()
    {
        CloseCamera();
        if (panelFont) Destroy(panelFont);
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}
