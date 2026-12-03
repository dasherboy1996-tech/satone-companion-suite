using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using AIChat.Core;
using AIChat.Interop;
using AIChat.Services;
using AIChat.Unity;
using AIChat.Utils;
using ChillAIMod;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class CallCameraBridge
{
    private const float EchoTail = 0.7f;
    private static readonly Regex TranscriptPunctuation = new Regex(@"[\p{P}\p{Z}\s]+", RegexOptions.CultureInvariant);
    private FieldInfo microphoneDevice, nativeRecording, audioField, ttsReady, voiceTurnAborted;
    private MethodInfo cancelConversation;
    private AIMod callChat;
    private UnityWebRequest recognition, cameraRequest;
    private string currentTurn;
    private int callGeneration;
    private float listenAfter, subtitleUntil;
    private string callSubtitle;
    private GUIStyle subtitleStyle;
    private AudioClip activeRecording;
    private string recordingDevice, speechDraft, speechNotice;
    private List<float> recordedSamples;
    private int recordPosition;
    private float recordStarted, inputLevel;
    private float nextVoiceProbe;
    private int consecutiveVoiceFailures;
    private bool voiceProbeRunning, voiceHealthy;
    private const int MaxRecordSeconds = 25;

    private void InstallCallHooks()
    {
        var chat = typeof(AIMod);
        microphoneDevice = AccessTools.Field(chat, "_microphoneDevice");
        nativeRecording = AccessTools.Field(chat, "_isRecording");
        audioField = AccessTools.Field(chat, "_audioSource");
        ttsReady = AccessTools.Field(chat, "_isTTSServiceReady");
        voiceTurnAborted = AccessTools.Field(chat, "_abortCurrentConversation");
        cancelConversation = AccessTools.Method(chat, "InterruptCurrentConversation", Type.EmptyTypes);
        if (microphoneDevice == null || nativeRecording == null || audioField == null ||
            ttsReady == null || cancelConversation == null)
            throw new MissingMemberException("AIChat continuous call fields");
        AddCallHook(typeof(LLMClient), "SendLLMRequest", "RouteCameraRequest", true);
        AddCallHook(chat, "TTSHealthCheckLoop", "SkipSynthesisWarmup", true);
        var startupProbe = AccessTools.Inner(chat, "<TTSHealthCheckLoop>d__106");
        if (startupProbe != null) AddCallHook(startupProbe, "MoveNext", "StopLegacyWarmup", true);
        AddCallHook(typeof(TTSClient), "DownloadVoiceWithRetry", "WaitForLocalVoiceWorker", false);
        AddCallHook(chat, "StartRecording", "DisableNativeCallRecording", true);
        AddCallHook(chat, "PollContinuousMicrophone", "DisableNativeCallRecording", true);
        AddCallHook(chat, "OnVadSpeechSegmentReady", "AcceptSpeech", true);
        AddCallHook(chat, "ShowReply", "CaptureSubtitle", true);
        AddCallHook(typeof(UIHelper), "CreateOverlayText", "HideNativeCallOverlay", false);
        AddCallHook(typeof(GameBridge), "PickRandomAnimation", "ChooseVideoMotion", true);
        AddCallHook(chat, "AddToMemorySystem", "IgnoreVideoEventInMemory", true);
        var nativeChat = AccessTools.TypeByName("AIChat.Unity.NativeChatWindow");
        if (nativeChat != null) AddCallHook(nativeChat, "AddMessage", "HideAutomaticVideoPrompt", true);
    }

    private void AddCallHook(Type owner, string method, string patch, bool prefix)
    {
        var original = AccessTools.Method(owner, method);
        if (original == null) throw new MissingMethodException(owner.FullName, method);
        var hook = new HarmonyMethod(typeof(CallCameraBridge), patch);
        if (prefix) harmony.Patch(original, prefix: hook);
        else harmony.Patch(original, postfix: hook);
    }

    private void UpdateCall(AIMod ai)
    {
        if (ai == null || !ai.IsContinuousCallActive)
        {
            if (callChat != null) EndCall();
            return;
        }
        if (ReferenceEquals(callChat, ai))
        {
            if (ai.IsBusy || IsPlaying(ai) || recognition != null)
                listenAfter = Time.realtimeSinceStartup + EchoTail;
            if (activeRecording)
            {
                if (ai.IsBusy || IsPlaying(ai)) FinishRecording(ai, false);
                else if (ReadRecording() && Time.realtimeSinceStartup - recordStarted >= MaxRecordSeconds)
                    FinishRecording(ai, true);
            }
            if (currentTurn != null && !ai.IsBusy && !IsPlaying(ai))
            {
                if (pending != null && pending.TurnId == currentTurn)
                {
                    pending = null;
                    status = "画面请求中断，请重试。";
                }
                currentTurn = null;
                ClearVideoPlayback();
            }
            return;
        }
        EndCall();
        if ((bool)nativeRecording.GetValue(ai))
        {
            var device = microphoneDevice.GetValue(ai) as string;
            if (!String.IsNullOrEmpty(device)) Microphone.End(device);
            nativeRecording.SetValue(ai, false);
        }
        callChat = ai;
        ai.ConversationCompleted += OnCallReply;
        listenAfter = Time.realtimeSinceStartup + EchoTail;
    }

    private bool IsPlaying(AIMod ai)
    {
        var source = audioField.GetValue(ai) as AudioSource;
        return source && source.isPlaying;
    }

    private bool CanStartCameraTurn(AIMod ai)
    {
        return ai != null && ai.IsContinuousCallActive && ReferenceEquals(ai, callChat) &&
            recognition == null && !activeRecording && speechDraft == null &&
            currentTurn == null && !ai.IsBusy && !IsPlaying(ai);
    }

    public static bool TryStartTouchTurnInCall(AIMod ai, string prompt, string source)
    {
        return CanUseQuietCallSlot(ai) && instance.StartCallTurn(ai, prompt, source);
    }

    public static bool CanUseQuietCallSlot(AIMod ai)
    {
        var bridge = instance;
        return bridge != null && bridge.pending == null && bridge.CanStartCameraTurn(ai) &&
            Time.realtimeSinceStartup >= bridge.listenAfter;
    }

    private string CallPhase(AIMod ai)
    {
        if (activeRecording) return "录音中";
        if (recognition != null) return "识别中";
        if (speechDraft != null) return "待确认文字";
        if (IsPlaying(ai)) return "聪音正在说话";
        if (ai.IsBusy || currentTurn != null || (pending != null && pending.TurnId == null)) return "等待回复";
        return Time.realtimeSinceStartup < listenAfter ? "等声音结束" : "麦克风未录入";
    }

    private static bool DisableNativeCallRecording(AIMod __instance)
    {
        return instance == null || !__instance.IsContinuousCallActive;
    }

    private static bool AcceptSpeech(AIMod __instance, float[] __0)
    {
        return instance == null || !__instance.IsContinuousCallActive;
    }

    private void StartRecording(AIMod ai)
    {
        var devices = Microphone.devices;
        var device = microphoneDevice.GetValue(ai) as string;
        if (devices.Length == 0)
        {
            speechNotice = "找不到麦克风，请检查设备后重试。";
            return;
        }
        if (Array.IndexOf(devices, device) < 0) device = devices[0];
        try { activeRecording = Microphone.Start(device, false, MaxRecordSeconds + 1, 16000); }
        catch (Exception error) { Logger.LogWarning("Microphone start failed: " + error.GetType().Name); }
        if (!activeRecording)
        {
            speechNotice = "无法打开麦克风，请检查权限或设备占用。";
            return;
        }
        recordingDevice = device;
        recordPosition = 0;
        recordStarted = Time.realtimeSinceStartup;
        recordedSamples = new List<float>();
        inputLevel = 0;
        speechNotice = null;
    }

    private bool ReadRecording()
    {
        var clip = activeRecording;
        int position = Microphone.GetPosition(recordingDevice);
        if (!clip || position < 0 || position >= clip.samples ||
            (position == 0 && Time.realtimeSinceStartup - recordStarted > 2.5f))
        {
            ResetRecording();
            speechNotice = "麦克风中断，这段录音已丢弃。";
            return false;
        }
        int count = position - recordPosition;
        if (count <= 0) return true;
        var chunk = new float[count * clip.channels];
        if (!clip.GetData(chunk, recordPosition))
        {
            ResetRecording();
            speechNotice = "无法读取麦克风，这段录音已丢弃。";
            return false;
        }
        recordPosition = position;
        float peak = 0;
        int limit = Math.Min(count, clip.frequency * MaxRecordSeconds - recordedSamples.Count);
        for (int frame = 0; frame < limit; frame++)
        {
            float mono = 0;
            for (int channel = 0; channel < clip.channels; channel++) mono += chunk[frame * clip.channels + channel];
            mono /= clip.channels;
            recordedSamples.Add(mono);
            peak = Mathf.Max(peak, Mathf.Abs(mono));
        }
        inputLevel = Mathf.Max(peak, inputLevel * 0.84f);
        return true;
    }

    private void ResetRecording()
    {
        if (recordingDevice != null) Microphone.End(recordingDevice);
        if (activeRecording) Destroy(activeRecording);
        activeRecording = null;
        recordingDevice = null;
        recordedSamples = null;
        inputLevel = 0;
    }

    private void FinishRecording(AIMod ai, bool keep)
    {
        if (!keep)
        {
            ResetRecording();
            speechNotice = "录音已丢弃。";
            return;
        }
        if (!ReadRecording()) return;
        int frequency = activeRecording.frequency;
        var samples = recordedSamples;
        ResetRecording();
        if (samples.Count < frequency / 4)
        {
            speechNotice = "录音太短，请再录一次。";
            return;
        }
        StartCoroutine(Recognize(ai, AudioUtils.EncodeToWAV(samples.ToArray(), frequency, 1)));
    }

    private IEnumerator Recognize(AIMod ai, byte[] wav)
    {
        Uri root;
        if (!Uri.TryCreate(ai.GetConfigValue("TTS_Service_URL"), UriKind.Absolute, out root) ||
            (root.Scheme != "http" && root.Scheme != "https"))
        {
            speechNotice = "语音识别地址不可用。";
            yield break;
        }

        var form = new WWWForm();
        form.AddBinaryData("file", wav, "voice.wav", "audio/wav");
        var request = UnityWebRequest.Post(root.AbsoluteUri.TrimEnd('/') + "/asr", form);
        var generation = callGeneration;
        recognition = request;
        request.timeout = 20;
        try
        {
            yield return request.SendWebRequest();
            if (generation != callGeneration || !ReferenceEquals(recognition, request) ||
                ai == null || !ai.IsContinuousCallActive) yield break;
            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogWarning("Call recognition did not complete (HTTP " + request.responseCode + ").");
                speechNotice = "语音识别失败，请重新录音。";
                yield break;
            }

            var text = ReadTranscript(request.downloadHandler.text);
            if (text == null) speechNotice = "没有识别到可用文字，请重新录音。";
            else
            {
                speechDraft = text;
                speechNotice = "识别完成。确认文字后再发送。";
            }
        }
        finally
        {
            if (ReferenceEquals(recognition, request)) recognition = null;
            request.Dispose();
        }
    }

    private Rect SpeechPanelRect()
    {
        float width = Mathf.Min(340, Screen.width - Mathf.Min(260, Screen.width - 24) - 36);
        bool narrow = width < 205;
        if (narrow) width = Mathf.Min(340, Screen.width - 24);
        float y = narrow ? Mathf.Max(12, Screen.height - 286) : Mathf.Min(92, Screen.height * 0.12f);
        return new Rect(12, y, width, speechDraft == null ? 115 : 201);
    }

    private void DrawSpeechControls(AIMod ai)
    {
        var panel = SpeechPanelRect();
        GUILayout.BeginArea(panel, GUI.skin.box);
        try
        {
            if (activeRecording)
            {
                GUILayout.Label(recordPosition == 0 ? "正在开启麦克风…" :
                    "录音中  " + ((float)recordPosition / activeRecording.frequency).ToString("0.0") + " 秒");
                var bar = GUILayoutUtility.GetRect(panel.width - 20, 7);
                GUI.Box(bar, GUIContent.none);
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(inputLevel * 4), bar.height), Texture2D.whiteTexture);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("停止并识别")) FinishRecording(ai, true);
                if (GUILayout.Button("丢弃录音")) FinishRecording(ai, false);
                GUILayout.EndHorizontal();
            }
            else if (recognition != null)
            {
                GUILayout.Label("正在识别语音，尚未发送给聪音");
                if (GUILayout.Button("取消识别"))
                {
                    var request = recognition;
                    recognition = null;
                    request.Abort();
                    speechNotice = "已取消识别。";
                }
            }
            else if (speechDraft != null)
            {
                GUILayout.Label("识别文字 · 可编辑");
                speechDraft = GUILayout.TextArea(speechDraft, 4000, GUILayout.Height(64));
                GUILayout.BeginHorizontal();
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && !String.IsNullOrWhiteSpace(speechDraft) && !ai.IsBusy &&
                    !IsPlaying(ai) && currentTurn == null && pending == null && Time.realtimeSinceStartup >= listenAfter;
                bool send = GUILayout.Button("确认发送");
                GUI.enabled = enabled;
                bool discard = GUILayout.Button("丢弃文字");
                GUILayout.EndHorizontal();
                if (send)
                {
                    if (StartCallTurn(ai, speechDraft.Trim(), "satone-call-speech:" + Guid.NewGuid().ToString("N")))
                    {
                        speechDraft = null;
                        speechNotice = "已发送给聪音。";
                    }
                    else speechNotice = "发送失败，文字已保留，可以重试。";
                }
                if (discard) { speechDraft = null; speechNotice = "识别文字已丢弃。"; }
            }
            else
            {
                GUILayout.Label("麦克风未录入");
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && pending == null && CanStartCameraTurn(ai) && Time.realtimeSinceStartup >= listenAfter;
                bool start = GUILayout.Button("开始录音");
                GUI.enabled = enabled;
                if (start) StartRecording(ai);
            }
            if (speechNotice != null) GUILayout.Label(speechNotice, GUI.skin.label);
        }
        finally { GUILayout.EndArea(); }
    }

    private static string ReadTranscript(string body)
    {
        var content = ReadObject(body);
        var value = content == null ? null : content["text"] as JValue;
        if (value == null || value.Type != JTokenType.String) return null;
        var text = ((string)value).Trim();
        var plain = TranscriptPunctuation.Replace(text, "");
        switch (plain)
        {
            case "": case "谢谢大家收看": case "謝謝大家收看": case "感谢大家收看": case "感謝大家收看":
            case "谢谢观看": case "謝謝觀看": case "我们下次见": case "我們下次見":
                return null;
            default: return text;
        }
    }

    private bool StartCallTurn(AIMod ai, string prompt, string source)
    {
        currentTurn = source;
        callSubtitle = null;
        string error;
        try { if (ai.TryStartTextConversation(prompt, source, out error)) return true; }
        catch (Exception failure) { Logger.LogWarning("Could not start call turn: " + failure.GetBaseException().GetType().Name); }
        currentTurn = null;
        return false;
    }

    private static bool RouteCameraRequest(LLMRequestContext __0, Action<string> __1, Action<string, long> __2, ref IEnumerator __result)
    {
        var bridge = instance;
        IEnumerator videoReply;
        if (bridge != null && bridge.TryReturnVideoReply(__0.UserPrompt, __1, out videoReply))
        {
            __result = videoReply;
            return false;
        }
        var frame = bridge == null ? null : bridge.pending;
        if (frame == null || !ReferenceEquals(frame.Prompt, __0.UserPrompt)) return true;
        var endpoint = LLMUtils.GetApiUrlForThinkMode(__0);
        if (frame.Jpeg != null && __0.LogHeader == "AIChat" && !__0.UseLocalOllama &&
            IsVisionEndpoint(endpoint, __0.ModelName) && !String.IsNullOrWhiteSpace(__0.ApiKey))
        {
            try
            {
                __0.LogApiRequestBody = false;
                var body = AddImage(LLMUtils.BuildRequestBody(__0), frame.Jpeg);
                frame.Jpeg = null;
                __result = bridge.SendCameraRequest(frame, endpoint, __0.ApiKey, body, __1, __2);
                return false;
            }
            catch (Exception error) { bridge.Logger.LogWarning("Camera request could not be built: " + error.GetBaseException().GetType().Name); }
        }
        frame.Jpeg = null;
        __result = RejectCameraRequest(__2);
        return false;
    }

    private IEnumerator SendCameraRequest(PendingFrame frame, string endpoint, string key, string body,
        Action<string> onSuccess, Action<string, long> onError)
    {
        if (pending != frame || callChat == null || !callChat.IsContinuousCallActive)
        {
            if (onError != null) onError("画面分享已取消。", -1);
            yield break;
        }
        var request = UnityWebRequest.Post(endpoint, body, "application/json");
        body = null;
        cameraRequest = request;
        try
        {
            request.SetRequestHeader("Authorization", "Bearer " + key);
            key = null;
            request.timeout = 45;
            request.redirectLimit = 0;
            var response = request.SendWebRequest();
            frame.Attached = true;
            status = "画面已提交，等待聪音确认…";
            Logger.LogInfo("One manually shared camera frame was sent to DeepSeek.");
            yield return response;
            if (pending != frame || callChat == null || !callChat.IsContinuousCallActive)
            {
                if (onError != null) onError("画面分享已取消。", -1);
            }
            else if (request.result == UnityWebRequest.Result.Success)
            {
                var reply = request.downloadHandler.text;
                status = VisionMessage(reply);
                if (onSuccess != null) onSuccess(reply);
            }
            else
            {
                status = "画面请求失败，请重试。";
                if (onError != null) onError("画面请求失败。", request.responseCode);
            }
        }
        finally
        {
            if (ReferenceEquals(cameraRequest, request)) cameraRequest = null;
            request.Dispose();
        }
    }

    private static bool SkipSynthesisWarmup(AIMod __instance, ref IEnumerator __result)
    {
        if (instance == null) return true;
        __result = instance.ProbeVoiceService(__instance);
        return false;
    }

    private static bool StopLegacyWarmup(ref bool __result)
    {
        var bridge = instance;
        if (bridge == null) return true;
        // AIChat.Awake may have created its iterator before this plugin loaded.
        var ai = AIMod.Instance;
        if (ai != null) bridge.StartCoroutine(bridge.ProbeVoiceService(ai));
        __result = false;
        return false;
    }

    private static void WaitForLocalVoiceWorker(string __0, ref IEnumerator __result)
    {
        var bridge = instance;
        Uri endpoint;
        if (bridge == null || __result == null || !Uri.TryCreate(__0, UriKind.Absolute, out endpoint) ||
            endpoint.Scheme != "http" || !endpoint.IsLoopback || endpoint.Port != 9880 ||
            endpoint.AbsolutePath.TrimEnd('/') != "/tts") return;
        var health = new Uri(endpoint, "/openapi.json").AbsoluteUri;
        __result = bridge.AwaitVoiceWorker(AIMod.Instance, health, __result);
    }

    private IEnumerator AwaitVoiceWorker(AIMod ai, string health, IEnumerator original)
    {
        const float RecoverySeconds = 42f;
        float deadline = Time.realtimeSinceStartup + RecoverySeconds;
        bool waiting = false;
        while (ai != null && Time.realtimeSinceStartup < deadline)
        {
            if (voiceTurnAborted != null && (bool)voiceTurnAborted.GetValue(ai)) yield break;
            using (var request = UnityWebRequest.Get(health))
            {
                request.timeout = 2;
                yield return request.SendWebRequest();
                if (ai == null || (voiceTurnAborted != null && (bool)voiceTurnAborted.GetValue(ai))) yield break;
                if (request.result == UnityWebRequest.Result.Success)
                {
                    if (waiting) Logger.LogInfo("Local voice worker recovered; continuing queued synthesis.");
                    yield return original;
                    yield break;
                }
            }
            if (!waiting)
            {
                waiting = true;
                Logger.LogInfo("Waiting for the local voice worker before synthesis.");
            }
            yield return new WaitForSecondsRealtime(1.25f);
        }
        if (ai != null && (voiceTurnAborted == null || !(bool)voiceTurnAborted.GetValue(ai)))
            yield return original;
    }

    private IEnumerator ProbeVoiceService(AIMod ai)
    {
        if (voiceProbeRunning || ai == null) yield break;
        Uri root;
        if (!Uri.TryCreate(ai.GetConfigValue("TTS_Service_URL"), UriKind.Absolute, out root) ||
            (root.Scheme != "http" && root.Scheme != "https")) yield break;
        voiceProbeRunning = true;
        try
        {
            using (var request = UnityWebRequest.Get(root.AbsoluteUri.TrimEnd('/') + "/openapi.json"))
            {
                request.timeout = 3;
                yield return request.SendWebRequest();
                if (ai == null) yield break;
                bool ready = request.result == UnityWebRequest.Result.Success;
                if (ready)
                {
                    ttsReady.SetValue(ai, true);
                    nextVoiceProbe = Time.realtimeSinceStartup + 22f;
                    if (!voiceHealthy) Logger.LogInfo("Local voice service is ready.");
                    consecutiveVoiceFailures = 0;
                    voiceHealthy = true;
                }
                else
                {
                    nextVoiceProbe = Time.realtimeSinceStartup + 7f;
                    consecutiveVoiceFailures++;
                    if (voiceHealthy && consecutiveVoiceFailures >= 2)
                    {
                        voiceHealthy = false;
                        Logger.LogWarning("Local voice service is temporarily unavailable; retrying automatically.");
                    }
                }
            }
        }
        finally { voiceProbeRunning = false; }
    }

    private void UpdateVoiceService(AIMod ai)
    {
        if (ai == null || voiceProbeRunning || Time.realtimeSinceStartup < nextVoiceProbe) return;
        nextVoiceProbe = Time.realtimeSinceStartup + 7f;
        bool enabled;
        if (Boolean.TryParse(ai.GetConfigValue("EnableTTS"), out enabled) && !enabled) return;
        StartCoroutine(ProbeVoiceService(ai));
    }

    private static IEnumerator RejectCameraRequest(Action<string, long> onError)
    {
        if (onError != null) onError("当前接口不能发送画面。", -1);
        yield break;
    }

    private void OnCallReply(AIChatApiConversationResult reply)
    {
        if (reply == null || currentTurn == null || reply.InputSource != currentTurn) return;
        if (reply.InputSource == videoTurn) ClearVideoPlayback();
        currentTurn = null;
        listenAfter = Time.realtimeSinceStartup + EchoTail;
        var frame = pending;
        if (frame == null || frame.TurnId != reply.InputSource) return;
        pending = null;
        if (!frame.Attached)
            status = "画面未发出，请检查模型或重试。";
        else if (!reply.Success || reply.IsApiError)
            status = "画面请求未完成，请重试。";
        else status = VisionMessage(reply.RawResponse);
        Logger.LogInfo("Camera turn completed. Image attached=" + frame.Attached + ", model reply=" +
            (reply.Success && !reply.IsApiError) + ".");
    }

    private static string VisionMessage(string raw)
    {
        string vision = ReadVisionStatus(raw);
        return vision == "seen" ? "聪音已收到并识别画面。" : vision == "unclear" ?
            "聪音已收到画面，但没有看清。" : "聪音已回复，未确认看清画面。";
    }

    private static JObject ReadObject(string json)
    {
        if (String.IsNullOrWhiteSpace(json)) return null;
        try { return JObject.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static string ReadVisionStatus(string raw)
    {
        var response = ReadObject(raw);
        if (response == null) return null;
        var choices = response["choices"] as JArray;
        var choice = choices == null ? null : choices.First as JObject;
        var message = choice == null ? null : choice["message"] as JObject;
        var content = message == null ? null : message["content"] as JValue;
        if (content != null && content.Type == JTokenType.String) response = ReadObject((string)content);
        var marker = response == null ? null : response["vision_status"] as JValue;
        return marker != null && marker.Type == JTokenType.String ? (string)marker : null;
    }

    private static void HideNativeCallOverlay(GameObject __result)
    {
        var ai = AIMod.Instance;
        if (instance != null && ai != null && ai.IsContinuousCallActive && __result) __result.SetActive(false);
    }

    private static void CaptureSubtitle(AIMod __instance, string __0, AudioClip __1)
    {
        var bridge = instance;
        if (bridge == null || !__instance.IsContinuousCallActive) return;
        string text = String.IsNullOrWhiteSpace(__0) ? null : __0.Trim();
        bridge.callSubtitle = text;
        if (text == null) return;
        float duration = __1 ? __1.length + 0.65f : Mathf.Clamp(text.Length * 0.075f, 2.5f, 7f);
        bridge.subtitleUntil = Time.realtimeSinceStartup + duration;
    }

    private void DrawCallSubtitle()
    {
        if (callSubtitle == null || Time.realtimeSinceStartup >= subtitleUntil) return;
        if (subtitleStyle == null)
        {
            subtitleStyle = new GUIStyle(GUI.skin.label);
            subtitleStyle.font = panelFont;
            subtitleStyle.fontSize = 17;
            subtitleStyle.wordWrap = true;
            subtitleStyle.alignment = TextAnchor.MiddleCenter;
        }
        var text = new GUIContent(callSubtitle);
        float width = Mathf.Min(Screen.width - 24, 750);
        float height = Mathf.Min(Screen.height * 0.28f, subtitleStyle.CalcHeight(text, width - 24) + 16);
        var box = new Rect((Screen.width - width) * 0.5f, Screen.height - height - 48, width, height);
        GUI.Box(box, GUIContent.none);
        GUI.Label(new Rect(box.x + 12, box.y + 4, box.width - 24, box.height - 8), text, subtitleStyle);
    }

    private void EndCall()
    {
        ReleaseCallGaze();
        callGeneration++;
        var ai = callChat;
        callChat = null;
        if (ai != null) ai.ConversationCompleted -= OnCallReply;
        if (recognition != null)
        {
            recognition.Abort();
            recognition = null;
        }
        AbortCameraRequest();
        bool ownedTurn = currentTurn != null;
        currentTurn = null;
        ClearVideoPlayback();
        callSubtitle = null;
        ResetRecording();
        speechDraft = speechNotice = null;
        if (ownedTurn && ai != null && (ai.IsBusy || IsPlaying(ai)))
        {
            try { cancelConversation.Invoke(ai, null); }
            catch (Exception error) { Logger.LogWarning("Call cleanup reported: " + error.GetBaseException().GetType().Name); }
        }
    }

    private void AbortCameraRequest()
    {
        var request = cameraRequest;
        cameraRequest = null;
        if (request != null) request.Abort();
    }
}
