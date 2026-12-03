using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;

[BepInPlugin("local.satone.native-talk-probe", "Satone Native Talk Probe", "0.1.0")]
public sealed class NativeTalkProbe : BaseUnityPlugin
{
    private static NativeTalkProbe instance;
    private static FieldInfo lines, localizer, localizationId, talker, id, voice;
    private static MethodInfo getText, getScenarioType, getGroupId, getIsReplay;
    private static string captureFile;
    private Harmony hooks;
    private bool reportedError;

    private void Awake()
    {
        instance = this;
        captureFile = Path.Combine(Paths.BepInExRootPath, "satone-native-talk.jsonl");
        hooks = new Harmony(Info.Metadata.GUID);
        try
        {
            Type reader = AccessTools.TypeByName("Bulbul.ScenarioReader");
            Type novel = AccessTools.TypeByName("Bulbul.MasterData.NovelData");
            Type localization = AccessTools.TypeByName("Bulbul.MasterData.LocalizationData");
            Type wrapper = AccessTools.TypeByName("Bulbul.LocalizationMasterWrapper");
            lines = AccessTools.Field(reader, "_currentGroupLocalizations");
            localizer = AccessTools.Field(reader, "localizationMaster");
            localizationId = AccessTools.Field(novel, "LocalizationID");
            talker = AccessTools.Field(novel, "Talker");
            id = AccessTools.Field(localization, "ID");
            voice = AccessTools.Field(localization, "Voice");
            getText = AccessTools.Method(wrapper, "Get", new[] { localization });
            getScenarioType = AccessTools.PropertyGetter(reader, "PlayingScenarioType");
            getGroupId = AccessTools.PropertyGetter(reader, "PlayingScenarioGroupID");
            getIsReplay = AccessTools.PropertyGetter(reader, "IsPlayingTalkLog");
            var methods = new[] {
                AccessTools.Method(reader, "CommandVoiceText", new[] { novel }),
                AccessTools.Method(reader, "CommandText", new[] { novel }),
                AccessTools.Method(reader, "CommandPomodoroVoiceText", new[] { novel })
            };
            if (lines == null || localizer == null || localizationId == null || talker == null ||
                id == null || voice == null || getText == null || getScenarioType == null ||
                getGroupId == null || getIsReplay == null || Array.Exists(methods, method => method == null))
                throw new MissingMemberException("Native dialogue members do not match the inspected build.");
            var prefix = new HarmonyMethod(typeof(NativeTalkProbe), "Observe");
            foreach (var method in methods) hooks.Patch(method, prefix: prefix);
            Logger.LogInfo("Native self-talk observer ready (3 scenario reader hooks, local only).");
        }
        catch (Exception error)
        {
            hooks.UnpatchSelf();
            Logger.LogWarning("Native dialogue observer disabled: " + error.GetBaseException().Message);
        }
    }

    private void OnDestroy()
    {
        if (hooks != null) hooks.UnpatchSelf();
        if (instance == this) instance = null;
    }

    private static void Observe(object __instance, object __0, MethodBase __originalMethod)
    {
        var probe = instance;
        if (probe == null || __0 == null) return;
        try
        {
            var scenario = getScenarioType.Invoke(__instance, null);
            if (scenario == null || !scenario.ToString().StartsWith("HeroineSelfShortTalk", StringComparison.Ordinal) ||
                (bool)getIsReplay.Invoke(__instance, null)) return;
            var key = localizationId.GetValue(__0) as string;
            var group = getGroupId.Invoke(__instance, null) as string;
            var speaker = talker.GetValue(__0);
            var entries = lines.GetValue(__instance) as IEnumerable;
            if (String.IsNullOrEmpty(key) || entries == null) return;
            foreach (var line in entries)
            {
                if (line == null || !String.Equals(id.GetValue(line) as string, key, StringComparison.Ordinal)) continue;
                var text = getText.Invoke(localizer.GetValue(__instance), new[] { line }) as string;
                if (String.IsNullOrWhiteSpace(text)) return;
                var record = new {
                    time = DateTimeOffset.UtcNow.ToString("o"),
                    phase = "line_command",
                    scenario = scenario.ToString(),
                    group,
                    key,
                    speaker = speaker == null ? null : speaker.ToString(),
                    text,
                    voice = voice.GetValue(line) as string,
                    command = __originalMethod.Name
                };
                File.AppendAllText(captureFile, JsonConvert.SerializeObject(record, Formatting.None) + Environment.NewLine);
                probe.Logger.LogInfo("Captured native self-talk " + group + "/" + key);
                return;
            }
        }
        catch (Exception error)
        {
            if (probe.reportedError) return;
            probe.reportedError = true;
            probe.Logger.LogWarning("Capture error: " + error.GetBaseException().Message);
        }
    }
}
