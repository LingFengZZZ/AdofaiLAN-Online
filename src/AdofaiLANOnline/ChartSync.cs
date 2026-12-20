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

        private static Action<string> _restore;
        private static string[] _launchPaths;
        private static string _launchPath;
        // The game may copy the playlist. Only accept the single chart we actually launched.
        internal static bool OwnsLaunch => _launchPaths != null && !string.IsNullOrEmpty(_launchPath) &&
            GCS.customLevelIndex == 0 && GCS.customLevelPaths is string[] paths && paths.Length == 1 &&
            string.Equals(paths[0], _launchPath, StringComparison.Ordinal);

        internal static void Restore(string returnScene = null)
        {
            var restore = _restore;
            _restore = null;
            restore?.Invoke(returnScene);
            _launchPaths = null;
            _launchPath = null;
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
                _restore = returnScene =>
                {
                    // Keep any newer choice made by the stock game while leaving the chart.
                    // Reading a copied playlist is safe; restoring over another owner's array isn't.
                    bool ownsLaunch = OwnsLaunch && ReferenceEquals(GCS.customLevelPaths, _launchPaths);
                    bool launchNotReplaced = _launchPaths == null && ReferenceEquals(GCS.customLevelPaths, previousPaths);
                    if (GCS.difficulty == difficulty) GCS.difficulty = previousDifficulty;
                    if (!GCS.speedTrialMode) GCS.speedTrialMode = previousSpeedTrial;
                    if (GCS.nextSpeedRun == 1f) GCS.nextSpeedRun = previousSpeed;
                    if (GCS.checkpointNum == 0) GCS.checkpointNum = previousCheckpoint;
                    if (GCS.useNoFail == forcedNoFail) GCS.useNoFail = previousNoFail;
                    if (!GCS.practiceMode) GCS.practiceMode = previousPractice;
                    if (!ownsLaunch && !launchNotReplaced) return;
                    // An aborted start may never have reached the stock return loader.
                    if (GCS.sceneToLoad == ReadyGate.GameScene) GCS.sceneToLoad = returnScene ?? previousScene;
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
                    if (!ReferenceEquals(GCS.customLevelPaths, previousPaths))
                    {
                        _launchPaths = GCS.customLevelPaths;
                        _launchPath = path;
                    }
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
