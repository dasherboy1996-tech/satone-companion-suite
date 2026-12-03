using System;
using System.Collections;
using System.Reflection;
using Bulbul;
using ChillAIMod;
using HarmonyLib;
using UnityEngine;

public sealed partial class SatoneChatGestures
{
    private enum Cue { Before, WithSpeech, After }
    private FieldInfo abortReply, heroineLook;
    private SpeechCue speechCue;
    private Transform animatedHead;
    private Quaternion originalHead, appliedHead;

    private sealed class SpeechCue
    {
        internal AIMod Chat;
        internal AudioClip Audio;
        internal GestureChoice Choice;
        internal Cue Timing;
        internal bool Heard, Played;
        internal float Started, Duration;
    }

    private void InstallReplyTiming()
    {
        var show = AccessTools.Method(typeof(AIMod), "ShowReply", new[] { typeof(string), typeof(AudioClip), typeof(string) });
        abortReply = AccessTools.Field(typeof(AIMod), "_abortCurrentConversation");
        heroineLook = AccessTools.Field(typeof(HeroineService), "_lookDirectionService");
        if (show == null || abortReply == null || heroineLook == null) throw new MissingMemberException("Reply motion timing");
        harmony.Patch(show, postfix: new HarmonyMethod(typeof(SatoneChatGestures), "ScheduleReplyGesture"));
    }

    private static Cue TimingFor(int id)
    {
        var motion = Array.Find(Options, option => option.Id == id);
        if (motion == null) return Cue.After;
        switch (motion.Mood)
        {
            case Mood.Surprise: case Mood.Shy: return Cue.Before;
            case Mood.Agree: case Mood.Disagree: case Mood.Curious: return Cue.WithSpeech;
            default: return Cue.After;
        }
    }

    private static void ScheduleReplyGesture(AIMod __instance, AudioClip __1, ref IEnumerator __result)
    {
        var plugin = instance;
        var choice = plugin == null ? null : plugin.pending;
        if (choice == null || choice.Id == 400 || activeTurn == null || choice.Turn != activeTurn || __result == null) return;
        plugin.pending = null;
        __result = plugin.PlayWithReply(__instance, __1, __result, choice);
    }

    private IEnumerator PlayWithReply(AIMod chat, AudioClip clip, IEnumerator reply, GestureChoice choice)
    {
        Cue timing = TimingFor(choice.Id);
        if (timing == Cue.Before)
        {
            if (PlayTimed(chat, choice, 0.64f, "before speech"))
                yield return new WaitForSecondsRealtime(0.65f);
            if (!ReplyCancelled(chat, choice)) yield return reply;
            yield break;
        }

        var cue = new SpeechCue { Chat = chat, Audio = clip, Choice = choice, Timing = timing };
        speechCue = cue;
        try
        {
            yield return reply;
            if (!cue.Played && !ReplyCancelled(chat, choice))
                PlayTimed(chat, choice, 2.3f, "at reply end");
        }
        finally
        {
            if (speechCue == cue)
            {
                speechCue = null;
                ReleaseSpokenMotion();
            }
        }
    }

    private bool ReplyCancelled(AIMod chat, GestureChoice choice)
    {
        return chat == null || (choice.InCall && !chat.IsContinuousCallActive) || (bool)abortReply.GetValue(chat);
    }

    private bool PlayTimed(AIMod chat, GestureChoice choice, float limit, string phase)
    {
        if (ReplyCancelled(chat, choice) || SceneBlockReason(false) != null ||
            !SatoneActionPreview.TryPlayTimedChatClip(choice.Id, limit)) return false;
        RememberPlayback(choice);
        Logger.LogInfo("Reply gesture " + choice.Id + " started " + phase + ".");
        return true;
    }

    private void RememberPlayback(GestureChoice choice)
    {
        if (recentActions.Count == 3) recentActions.RemoveAt(0);
        recentActions.Add(choice.Id);
        if (choice.Voluntary) nextVoluntaryAction = Time.realtimeSinceStartup + 8f;
    }

    private void LateUpdate()
    {
        try { UpdateReplyMotion(); }
        catch (Exception error) { speechCue = null; ReleaseSpokenMotion(); Warn(error); }
    }

    private void UpdateReplyMotion()
    {
        ReleaseSpokenMotion();
        var cue = speechCue;
        if (cue == null || !cue.Audio) return;
        if (ReplyCancelled(cue.Chat, cue.Choice)) { speechCue = null; return; }
        var audio = audioField.GetValue(cue.Chat) as AudioSource;
        bool playing = audio && audio.isPlaying && audio.clip == cue.Audio;
        if (!playing)
        {
            if (cue.Heard && !cue.Played && cue.Timing == Cue.After)
                cue.Played = PlayTimed(cue.Chat, cue.Choice, 2.3f, "after audio");
            return;
        }
        cue.Heard = true;
        float now = Time.realtimeSinceStartup;
        if (cue.Timing != Cue.WithSpeech || (cue.Played && now >= cue.Started + cue.Duration) ||
            SceneBlockReason(false) != null || SatoneActionPreview.IsChatClipPlaying) return;
        if (!cue.Played && audio.time >= Mathf.Min(0.4f, cue.Audio.length * 0.2f))
        {
            cue.Duration = Mathf.Min(0.8f, cue.Audio.length - audio.time);
            if (cue.Duration < 0.16f || !PoseSpokenHead(cue.Choice.Id, 0.02f)) return;
            cue.Started = now;
            cue.Played = true;
            RememberPlayback(cue.Choice);
            Logger.LogInfo("Reply gesture " + cue.Choice.Id + " synced to voice playback.");
        }
        if (!cue.Played || now >= cue.Started + cue.Duration) return;
        PoseSpokenHead(cue.Choice.Id, Mathf.Clamp01((now - cue.Started) / cue.Duration));
    }

    private bool PoseSpokenHead(int id, float progress)
    {
        var look = service ? heroineLook.GetValue(service) as HeroineLookDirectionService : null;
        var head = look == null ? null : look.HeadTransform;
        var camera = Camera.main;
        if (!head || !camera) return false;
        var motion = Array.Find(Options, option => option.Id == id);
        if (motion == null) return false;
        float fade = Mathf.Sin(progress * Mathf.PI);
        var view = camera.transform;
        Quaternion rotation;
        if (motion.Mood == Mood.Agree)
            rotation = Quaternion.AngleAxis(-9f * fade * Mathf.Sin(progress * Mathf.PI * 2f), view.right);
        else if (motion.Mood == Mood.Disagree)
            rotation = Quaternion.AngleAxis(10f * fade * Mathf.Sin(progress * Mathf.PI * 3f), view.up);
        else
            rotation = Quaternion.AngleAxis((id == 2 ? -1f : 1f) * 8f * fade, view.forward);
        animatedHead = head;
        originalHead = head.localRotation;
        head.rotation = rotation * head.rotation;
        appliedHead = head.localRotation;
        return true;
    }

    private void ReleaseSpokenMotion()
    {
        if (animatedHead && Quaternion.Angle(animatedHead.localRotation, appliedHead) < 0.1f)
            animatedHead.localRotation = originalHead;
        animatedHead = null;
    }
}
