using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AdofaiLANOnline
{
    internal sealed class ReadyGate
    {
        private const string PatchId = "adofai.lan.online.ready";
        internal const string GameScene = "scnGame";
        private static ReadyGate _active;
        private static readonly AccessTools.FieldRef<scnGame, string> SongKey =
            AccessTools.FieldRefAccess<scnGame, string>("currentSongKey");
        private readonly float _loadStartedAt = Time.realtimeSinceStartup;
        private int? _sceneHandle;
        private scrController _controller;
        private scrPressToStart _prompt;
        private bool _permitted, _returning, _reportedWait, _reportedEditor;
        private float _clickedAt = -1f;

        private ReadyGate() { }

        internal bool Started { get; private set; }
        internal string Failure { get; private set; }
        internal bool LoadedForLan => Loaded && OwnsScene(SceneManager.GetActiveScene()) && ChartSync.OwnsLaunch;
        internal bool LoadTimedOut => !Loaded && Time.realtimeSinceStartup - _loadStartedAt >= 60f;
        private bool Loaded { get; set; }

        internal static Harmony Install()
        {
            var harmony = new Harmony(PatchId);
            try
            {
                var editorGetter = AccessTools.PropertyGetter(typeof(ADOBase), "isLevelEditor");
                if (editorGetter == null) throw new MissingMethodException(typeof(ADOBase).FullName, "get_isLevelEditor");
                harmony.Patch(editorGetter, postfix: Hook(nameof(IgnoreStaleEditor)));
                var iterator = AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(scrController), nameof(scrController.WaitForStartCo)));
                harmony.Patch(iterator, transpiler: Hook(nameof(PatchWaitForStart)), finalizer: Hook(nameof(WaitFailed)));
                harmony.Patch(AccessTools.Method(typeof(scnGame), nameof(scnGame.LoadAndPlayLevel)), finalizer: Hook(nameof(LoadFailed)));
                var guard = Hook(nameof(AllowLocalGameplayChange));
                harmony.Patch(AccessTools.Method(typeof(scrController), nameof(scrController.Restart)), prefix: guard);
                harmony.Patch(AccessTools.Method(typeof(scrController), nameof(scrController.Scrub)), prefix: guard);
                harmony.Patch(AccessTools.Method(typeof(scrController), nameof(scrController.SetPracticeMode)), prefix: guard);
                harmony.Patch(AccessTools.Method(typeof(scrController), "Won_Update"), prefix: Hook(nameof(AllowNativeFinishExit)));
                var blockLanTravel = Hook(nameof(AllowNativeLanTravel));
                harmony.Patch(AccessTools.Method(typeof(scrController), nameof(scrController.QuitToMainMenu)), prefix: blockLanTravel);
                harmony.Patch(AccessTools.Method(typeof(scrController), nameof(scrController.PortalTravelAction)), prefix: blockLanTravel);
                return harmony;
            }
            catch
            {
                harmony.UnpatchAll(PatchId);
                throw;
            }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(ReadyGate), name));

        internal static bool IsLanSceneActive
        {
            get
            {
                var gate = _active;
                var chart = scnGame.instance;
                var scene = SceneManager.GetActiveScene();
                return gate != null && gate.OwnsScene(scene) && ChartSync.OwnsLaunch &&
                    chart != null && chart.gameObject.scene == scene;
            }
        }

        private static bool AllowNativeFinishExit(scrController __instance) =>
            __instance.currentState != States.Won || AllowNativeLanTravel(__instance);

        private static bool AllowNativeLanTravel(scrController __instance)
        {
            // The loader may clear the playlist before it unloads the old chart.
            var gate = _active;
            if (gate != null && gate._returning && gate.OwnsScene(__instance.gameObject.scene)) return false;
            return !IsLanSceneActive;
        }

        private static void IgnoreStaleEditor(ref bool __result)
        {
            var gate = _active;
            if (!__result || gate == null || !IsLanSceneActive) return;
            __result = false;
            if (gate._reportedEditor) return;
            gate._reportedEditor = true;
            Plugin.Log("联机谱面检测到残留的编辑器标志，沿用普通开局流程。");
        }

        internal static ReadyGate Arm() => _active = new ReadyGate();

        internal bool ObserveScene(Scene scene)
        {
            if (_sceneHandle.HasValue) return _sceneHandle == scene.handle;
            if (scene.name != GameScene) return false;
            _sceneHandle = scene.handle;
            return true;
        }

        internal bool OwnsScene(Scene scene) => _sceneHandle == scene.handle;
        internal void Permit() => _permitted = true;
        internal void CancelStart() => _returning = true;
        internal void Fail(string error) => Failure = error;

        internal void ReportSlowLoad(bool awaitingReady)
        {
            if (_reportedWait || Loaded || Time.realtimeSinceStartup - _loadStartedAt < 10f) return;
            _reportedWait = true;
            var chart = scnGame.instance;
            Plugin.Log("联机准备等待超过 10 秒：场景=" + SceneManager.GetActiveScene().name +
                ", 目标=" + GCS.sceneToLoad + ", 谱面匹配=" + ChartSync.OwnsLaunch +
                ", 控制器已绑定=" + (_controller != null) + ", 房间等待准备=" + awaitingReady +
                ", 加载中=" + (chart == null || chart.isLoading) + ", 编辑器标志已忽略=" + _reportedEditor +
                ", 音频键=" + (chart == null ? "--" : SongKey(chart)));
        }

        internal void Clear(bool restorePrompt)
        {
            if (_active == this) _active = null;
            if (restorePrompt && Loaded && !Started && _prompt != null) _prompt.ShowText();
        }

        private static ReadyGate ForChart(scnGame chart)
        {
            var gate = _active;
            return gate != null && !gate.Started && chart != null &&
                gate.OwnsScene(chart.gameObject.scene) && chart.gameObject.scene == SceneManager.GetActiveScene() &&
                ChartSync.OwnsLaunch ? gate : null;
        }

        private static ReadyGate ForController(scrController controller)
        {
            var gate = ForChart(scnGame.instance);
            return gate != null && controller != null && !ADOBase.isLevelEditor && !ADOBase.isInternalLevel &&
                controller.gameObject.scene.handle == gate._sceneHandle ? gate : null;
        }

        // ADOFAI 3.4 WaitForStartCo finishes scene/FX preparation and clears scnGame.isLoading
        // immediately before the press-to-start loop. Preserve the original countdown and audio path.
        private static IEnumerable<CodeInstruction> PatchWaitForStart(IEnumerable<CodeInstruction> source)
        {
            var skip = AccessTools.Field(typeof(scrController), nameof(scrController.levelWasSkipped));
            var input = AccessTools.Method(typeof(scrPlayerManager), nameof(scrPlayerManager.AnyValidInputWasTriggered));
            var prompt = AccessTools.Method(typeof(scrPressToStart), nameof(scrPressToStart.ShowText));
            int skips = 0, inputs = 0, prompts = 0;
            var result = new List<CodeInstruction>();
            foreach (var instruction in source)
            {
                string replacement = null;
                if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, skip))
                {
                    replacement = nameof(AllowSkip);
                    skips++;
                }
                else if (instruction.Calls(input))
                {
                    replacement = nameof(AllowStart);
                    inputs++;
                }
                else if (instruction.Calls(prompt))
                {
                    replacement = nameof(ShowVanillaPrompt);
                    prompts++;
                }
                if (replacement != null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(ReadyGate), replacement);
                }
                result.Add(instruction);
            }
            if (skips != 1 || inputs != 1 || prompts != 1)
                throw new InvalidOperationException("Unsupported scrController.WaitForStartCo layout.");
            return result;
        }

        private static bool AllowLocalGameplayChange(scrController __instance) => ForController(__instance) == null;

        private static bool AllowSkip(scrController controller) => ForController(controller) == null && controller.levelWasSkipped;

        private static void ShowVanillaPrompt(scrPressToStart prompt)
        {
            var controller = scrController.instance;
            var gate = ForController(controller);
            if (gate == null)
            {
                prompt.ShowText();
                return;
            }
            gate._controller = controller;
            gate._prompt = prompt;
        }

        private static bool AllowStart(scrPlayerManager players)
        {
            var controller = scrController.instance;
            var gate = ForController(controller);
            if (gate == null) return players.AnyValidInputWasTriggered();
            var chart = scnGame.instance;
            if (gate._returning || chart.isLoading) return false;
            // Do not require ShowText to have run before the stock input loop.
            gate._controller = controller;
            // ReloadSongCo assigns the key only after installing the clip. Silent charts have no key.
            if (!string.IsNullOrEmpty(chart.levelData.songFilename) &&
                SongKey(chart) != chart.levelData.songFilename + "*external") return false;

            if (!gate.Loaded)
            {
                gate.Loaded = true;
                Plugin.Log("联机谱面和音频已就绪，等待玩家准备。");
            }
            if (!gate._permitted || gate.Failure != null || controller.isCutscene || controller.paused) return false;
            gate.Started = true;
            Plugin.Log("全员准备完成，已进入原版开局流程。");
            return true;
        }

        private static Exception LoadFailed(scnGame __instance, bool __result, Exception __exception)
        {
            if (!__result || __exception != null)
                ForChart(__instance)?.Fail(__exception?.Message ?? "原版谱面加载失败");
            return __exception;
        }

        private static Exception WaitFailed(Exception __exception)
        {
            if (__exception != null) ForController(scrController.instance)?.Fail(__exception.Message);
            return __exception;
        }

        internal void DrawButton(Func<bool> markReady, bool awaitingReady)
        {
            if (_returning || Failure != null || !OwnsScene(SceneManager.GetActiveScene())) return;
            var controller = _controller != null ? _controller : scrController.instance;
            if (controller != null && controller.paused) return;
            const float duration = UiMotion.Duration;
            float t = _clickedAt < 0f ? 0f : Mathf.Clamp01((Time.realtimeSinceStartup - _clickedAt) / duration);
            if (t >= 1f || (_clickedAt < 0f && (!awaitingReady || _permitted))) return;

            float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 2f);
            float motion = UiMotion.Ease(t);
            var rect = new Rect(Screen.width - 202f * scale, Screen.height - (77f - 88f * motion) * scale,
                174f * scale, 48f * scale);
            if (!LoadedForLan || _controller == null)
            {
                var chart = scnGame.instance;
                string status = !ChartSync.OwnsLaunch ? "等待谱面匹配" :
                    chart == null || chart.isLoading ? "载入谱面中" :
                    _controller == null ? "等待开局流程" : "等待音频";
                LobbyUI.Instance?.GameplayButton(rect, status, interactive: false);
                return;
            }
            bool sent = _clickedAt >= 0f;
            if (LobbyUI.Instance?.GameplayButton(rect, sent ? "已准备" : "准备", primary: true, interactive: !sent) == true && markReady())
            {
                _clickedAt = Time.realtimeSinceStartup;
                Plugin.Log("本机玩家已准备。");
            }
        }
    }
}
