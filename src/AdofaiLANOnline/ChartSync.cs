using System;

namespace AdofaiLANOnline
{
    /// <summary>谱面读写：读当前谱面路径、按原版流程加载指定谱面。</summary>
    internal static class ChartSync
    {
        internal static string CurrentChartPath()
        {
            try
            {
                var paths = GCS.customLevelPaths;
                if (paths != null && paths.Length > 0 && !string.IsNullOrEmpty(paths[0]))
                    return paths[0].Replace("\\\\?\\", "");
            }
            catch (Exception e) { Plugin.Log("读取当前谱面失败: " + e.Message); }
            return "";
        }

        private static Action _restore;
        private static string[] _launchPaths;
        internal static bool OwnsLaunch => _launchPaths != null && ReferenceEquals(GCS.customLevelPaths, _launchPaths);

        internal static void Restore()
        {
            var restore = _restore;
            _restore = null;
            restore?.Invoke();
            _launchPaths = null;
        }

        /// <summary>照原版开局设置加载谱面；失败返回 false。</summary>
        internal static bool Load(string path, string judgment)
        {
            try
            {
                if (!ChartSelection.TryRead(path, out var chart, out var error))
                {
                    Plugin.Log("无法加载本地谱面：" + error);
                    return false;
                }
                path = chart.Path;

                var previousDifficulty = GCS.difficulty;
                var previousSpeedTrial = GCS.speedTrialMode;
                var previousSpeed = GCS.nextSpeedRun;
                var previousCheckpoint = GCS.checkpointNum;
                var previousNoFail = GCS.useNoFail;
                // 同步模式（房主设定）强制无敌；竞速模式沿用玩家自己的 No Fail 设置。
                var forcedNoFail = RoomService.Instance == null || RoomService.Instance.CurrentRoom == null
                    ? true
                    : RoomService.Instance.IsSpectator || RoomService.Instance.CurrentRoom.SyncMode;
                var previousPractice = GCS.practiceMode;
                var previousScene = GCS.sceneToLoad;
                var previousPaths = GCS.customLevelPaths;
                var previousIndex = GCS.customLevelIndex;
                var previousInternal = GCS.internalLevelName;
                var previousBundle = GCS.loadCustomFromBundle;
                var previousId = GCS.customLevelId;
                var difficulty = judgment == "wide" ? Difficulty.Lenient :
                    judgment == "strict" ? Difficulty.Strict : Difficulty.Normal;
                _restore = () =>
                {
                    // Keep any newer choice made by the stock game while leaving the chart.
                    if (GCS.difficulty == difficulty) GCS.difficulty = previousDifficulty;
                    if (!GCS.speedTrialMode) GCS.speedTrialMode = previousSpeedTrial;
                    if (GCS.nextSpeedRun == 1f) GCS.nextSpeedRun = previousSpeed;
                    if (GCS.checkpointNum == 0) GCS.checkpointNum = previousCheckpoint;
                    if (GCS.useNoFail == forcedNoFail) GCS.useNoFail = previousNoFail;
                    if (!GCS.practiceMode) GCS.practiceMode = previousPractice;
                    if (GCS.sceneToLoad == ReadyGate.GameScene) GCS.sceneToLoad = previousScene;
                    if (!OwnsLaunch) return;
                    GCS.customLevelPaths = previousPaths;
                    GCS.customLevelIndex = previousIndex;
                    GCS.internalLevelName = previousInternal;
                    GCS.loadCustomFromBundle = previousBundle;
                    GCS.customLevelId = previousId;
                };
                GCS.difficulty = difficulty;
                GCS.speedTrialMode = false;
                GCS.nextSpeedRun = 1f;
                GCS.checkpointNum = 0;
                GCS.useNoFail = forcedNoFail;
                GCS.practiceMode = false;
                GCS.sceneToLoad = ReadyGate.GameScene;
                GCS.customLevelIndex = 0;
                GCS.internalLevelName = null;
                GCS.loadCustomFromBundle = false;
                GCS.customLevelId = null;
                var controller = scrController.instance;
                if (controller == null || scrLoader.instance == null || GCS.lofiVersion)
                    throw new InvalidOperationException("原版自定义谱面加载器尚未就绪。");
                try { controller.LoadCustomLevel(path); }
                finally
                {
                    // The stock loader creates its own array. ReadyGate tracks its identity.
                    if (!ReferenceEquals(GCS.customLevelPaths, previousPaths)) _launchPaths = GCS.customLevelPaths;
                }
                Plugin.Log("通过原版加载器从大厅直接进入联机谱面: " + path);
                return true;
            }
            catch (Exception e)
            {
                Restore();
                Plugin.Log("加载谱面失败: " + e.Message);
                return false;
            }
        }
    }
}
