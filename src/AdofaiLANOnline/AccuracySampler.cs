using System;
using System.Runtime.CompilerServices;
using UnityEngine.SceneManagement;

namespace AdofaiLANOnline
{
    internal static class AccuracySampler
    {
        private static bool _unsupported;

        internal static bool TryRead(out AccuracySnapshot sample) => TryRead(out sample, out _);

        internal static bool TryRead(out AccuracySnapshot sample, out int xPerfect)
        {
            sample = default;
            xPerfect = 0;
            if (_unsupported) return false;

            try
            {
                return TryReadNative(out sample, out xPerfect);
            }
            catch (MissingMemberException)
            {
                // An incompatible game build should suppress accuracy, not stop progress sync.
                _unsupported = true;
                return false;
            }
            catch (TypeLoadException)
            {
                _unsupported = true;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadNative(out AccuracySnapshot sample, out int xPerfect)
        {
            sample = default;
            xPerfect = 0;
            var scene = SceneManager.GetActiveScene();
            if (scene.name != ReadyGate.GameScene || GCS.practiceMode || ADOBase.isLevelEditor || RDC.auto)
                return false;

            var game = scnGame.instance;
            var controller = scrController.instance;
            if (game == null || game.isLoading || game.gameObject.scene != scene ||
                controller == null || controller.gameObject.scene != scene)
                return false;

            // Keep terminal readings available for the last judgement and native failure penalties.
            switch (controller.currentState)
            {
                case States.PlayerControl:
                case States.Fail:
                case States.Fail2:
                case States.Won:
                    break;
                default:
                    return false;
            }

            var manager = scrPlayerManager.instance;
            var players = manager == null ? null : manager.players;
            if (players == null || players.Length == 0 || players[0] == null) return false;
            var player = controller.playerOne;
            var trackers = scrMistakesManager.marginTrackers;
            if (trackers == null || (uint)player.playerID >= (uint)trackers.Length) return false;
            var tracker = player.marginTracker;
            if (tracker == null) return false;

            // DetailedResults reads this normalized XAcc, not percentAcc or maxPossibleXAcc.
            double xAccuracy = tracker.percentXAcc;
            if (double.IsNaN(xAccuracy) || xAccuracy < 0 || xAccuracy > 1) return false;

            // The native tracker handles new runs and rolls back counts on checkpoint retries.
            // Only player timing judgements go into the seven columns, not Auto or failures.
            xPerfect = tracker.GetHits(HitMargin.XPerfect);
            sample = new AccuracySnapshot(xAccuracy * 100.0, new[]
            {
                tracker.GetHits(HitMargin.TooEarly),
                tracker.GetHits(HitMargin.VeryEarly),
                tracker.GetHits(HitMargin.EarlyPerfect),
                tracker.GetHits(HitMargin.PerfectMinus) + tracker.GetHits(HitMargin.XPerfect) +
                    tracker.GetHits(HitMargin.PerfectPlus),
                tracker.GetHits(HitMargin.LatePerfect),
                tracker.GetHits(HitMargin.VeryLate),
                tracker.GetHits(HitMargin.TooLate)
            });
            return true;
        }
    }
}
