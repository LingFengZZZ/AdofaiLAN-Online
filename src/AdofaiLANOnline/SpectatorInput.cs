using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AdofaiLANOnline
{
    // One bridge at the game's shared sync/async simulation boundary. Never synthesize OS
    // input, change RDInput's mapping, or touch the game's physical keyboard masks.
    internal static class SpectatorInput
    {
        private static readonly List<AnyKeyCode> NativeKeys = new List<AnyKeyCode>();
        private static readonly List<int> LocalHeld = new List<int>();
        private static readonly List<int> Pressed = new List<int>();
        private static readonly List<int> Hits = new List<int>();
        private static readonly List<(double SongTime, int Key, bool Down)> Events =
            new List<(double, int, bool)>();

        private static readonly List<int> Down = new List<int>();
        private static readonly List<int> Up = new List<int>();
        private static readonly List<int> Held = new List<int>();
        private static readonly List<(int Key, double Until)> Flashed = new List<(int, double)>();
        private static bool _injecting, _scrubbing;
        private static bool _captureError;
        internal static string KeysLabel { get; private set; } = "—";

        internal static void Install(Harmony harmony)
        {
            void Patch(Type type, string name, string before, string after = null)
            {
                var method = AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name);
                HarmonyMethod Hook(string hook) => hook == null ? null : new HarmonyMethod(AccessTools.Method(typeof(SpectatorInput), hook));
                harmony.Patch(method, prefix: Hook(before), postfix: Hook(after));
            }

            Patch(typeof(scrPlayer), nameof(scrPlayer.Simulated_PlayerControl_Update), nameof(AllowSimulation));
            Patch(typeof(scrPlayer), "HitAutoFloors", nameof(BeforePress), nameof(AfterPress));
            Patch(typeof(scrPlayer), nameof(scrPlayer.Hit), nameof(AllowHit), nameof(AfterHit));
            Patch(typeof(scrPlayer), nameof(scrPlayer.Die), nameof(AllowLocal));
            Patch(typeof(scrController), nameof(scrController.OnLandOnPortal), nameof(AllowLocal));
            Patch(typeof(scrController), nameof(scrController.Restart), nameof(AllowLocal));
            Patch(typeof(scrController), nameof(scrController.SetPracticeMode), nameof(AllowLocal));
            Patch(typeof(scrController), nameof(scrController.Scrub), nameof(AllowScrub));
            Patch(typeof(scrPlayer), nameof(scrPlayer.ValidInputWasTriggered), nameof(Triggered));
            Patch(typeof(RDInput), nameof(RDInput.GetMain), nameof(MainCount));
            Patch(typeof(RDInput), nameof(RDInput.GetStateKeys), nameof(MainKeys));
            Patch(typeof(RDInput), nameof(RDInput.GetState), nameof(ActionState));
        }

        // Capture after the stock game's filtering (including UI, per-device bindings and
        // key limits). HitAutoFloors is the single place that enqueues actual press counts.
        private static void BeforePress(scrPlayer __instance, out int __state) =>
            __state = SpectatorPlayback.Capturing && __instance.playerID == 0 ? __instance.keyTimes.Count : -1;

        private static void AfterPress(scrPlayer __instance, long? targetTick, int __state)
        {
            if (__state < 0) return;
            try
            {
                var song = scrConductor.instance;
                double position = targetTick.HasValue && AsyncInputManager.offsetTickUpdated
                    ? AsyncInputUtils.GetSongPosition(song, targetTick.Value - AsyncInputManager.offsetTick)
                    : song.songposition_minusi;
                int count = __instance.keyTimes.Count - __state;
                if (count > 0)
                {
                    RDInput.GetMainPressKeys(NativeKeys);
                    foreach (var value in NativeKeys)
                    {
                        if (count-- <= 0) break;
                        int key = Code(value);
                        if (key <= 0 || key > 509 || key == (int)KeyCode.Escape) continue;
                        if (Pressed.Count < 64 && !Pressed.Contains(key)) Pressed.Add(key);
                        if (Events.Count < 128) Events.Add((position, key, true));
                        if (LocalHeld.Count < 64 && !LocalHeld.Contains(key)) LocalHeld.Add(key);
                    }
                }

                // Only release keys that were actually accepted as gameplay presses. Reading
                // held state alone would also export pause shortcuts and unrelated key input.
                if (LocalHeld.Count == 0) return;
                RDInput.GetMainHeldKeys(NativeKeys);
                for (int i = LocalHeld.Count - 1; i >= 0; i--)
                {
                    int key = LocalHeld[i];
                    bool held = false;
                    foreach (var value in NativeKeys) if (Code(value) == key) { held = true; break; }
                    if (held) continue;
                    if (Events.Count < 128) Events.Add((position, key, false));
                    LocalHeld.RemoveAt(i);
                }
            }
            catch (Exception e)
            {
                // A third-party input adapter must not be able to interrupt a player's run.
                if (!_captureError) Plugin.Log("观战输入采集失败: " + e);
                _captureError = true;
            }
        }

        private static int Code(AnyKeyCode key)
        {
            if (key.value is KeyCode unity) return (int)unity;
            if (!(key.value is AsyncKeyCode asyncKey)) return 0;
            // The shipped mapper omits Apostrophe and maps Semicolon to shifted Colon.
            if (asyncKey.label == SkyHook.KeyLabel.Apostrophe) return (int)KeyCode.Quote;
            if (asyncKey.label == SkyHook.KeyLabel.Semicolon) return (int)KeyCode.Semicolon;
            return (int)SkyHook.SkyHookKeyMapper.SkyHookKeyToUnityKey(asyncKey.label);
        }

        private static void AfterHit(scrPlayer __instance, bool __result)
        {
            if (__result && SpectatorPlayback.Capturing && __instance.playerID == 0 && Hits.Count < 64 && __instance.currFloor != null)
                Hits.Add(__instance.currFloor.seqID);
        }

        internal static ReplayFrame Drain(int round, int sequence, string name, int tile, double position,
            bool paused, bool failed, float speed, bool finished)
        {
            var batch = new ReplayKeyEvent[Events.Count];
            int limit = 50;
            for (int i = 0; i < Events.Count; i++)
            {
                var edge = Events[i];
                limit = Math.Min(limit, Math.Max(0, (int)Math.Round((position - edge.SongTime) * 1000)));
                batch[i] = new ReplayKeyEvent(limit, edge.Key, edge.Down);
            }
            if (failed || finished) LocalHeld.Clear();
            var frame = new ReplayFrame(round, sequence, name, tile, position, paused, failed,
                speed, Pressed, paused ? null : LocalHeld, batch, Hits);
            Events.Clear();
            Pressed.Clear();
            Hits.Clear();
            return frame;
        }

        internal static void ResetCapture()
        {
            Events.Clear();
            Pressed.Clear();
            Hits.Clear();
            LocalHeld.Clear();
            NativeKeys.Clear();
            _captureError = false;
        }

        // No-fail calls Hit(null) from Die even when no key arrived. Block that path and
        // prevent spectator-only portal landings from entering Won / saving a local result.
        private static bool AllowLocal() => !SpectatorPlayback.BlockLocal;
        private static bool AllowSimulation() => _injecting || AllowLocal();
        private static bool AllowScrub() => _scrubbing || AllowLocal();

        internal static void Scrub(scrController controller, int tile)
        {
            _scrubbing = true;
            try { controller.Scrub(tile, true); }
            finally { _scrubbing = false; }
        }

        private static bool AllowHit(scrPlayer __instance, bool isAuto)
        {
            if (AllowLocal()) return true;
            if (!_injecting || scrController.instance.noFailInfiniteMargin) return false;
            var floor = __instance.currFloor;
            return !isAuto || floor.auto || (floor.nextfloor != null && floor.nextfloor.auto);
        }

        // The stock gate consults Input.anyKeyDown before RDInput; redirect only inside our
        // simulation, not while interacting with the real pause menu or ready prompt.
        private static bool Triggered(ref bool __result)
        {
            if (!_injecting) return true;
            __result = Down.Count > 0;
            return false;
        }

        private static List<int> Keys(ButtonState state) => state == ButtonState.WentDown ? Down :
            state == ButtonState.IsDown ? Held : state == ButtonState.WentUp ? Up : null;

        private static bool MainCount(ButtonState state, ref int __result)
        {
            if (!_injecting) return true;
            __result = Keys(state)?.Count ?? 0;
            return false;
        }

        private static void CopyKeys(List<AnyKeyCode> destination, List<int> keys)
        {
            destination.Clear();
            if (keys != null) foreach (int key in keys) destination.Add(new AnyKeyCode((KeyCode)key));
        }

        private static bool MainKeys(List<AnyKeyCode> keys, ButtonState state)
        {
            if (!_injecting) return true;
            CopyKeys(keys, Keys(state));
            return false;
        }

        private static bool ActionState(InputAction inputAction, ButtonState state, ref bool __result)
        {
            if (!_injecting) return true;
            var keys = Keys(state);
            if (keys == null) return true;
            KeyCode[] group;
            switch (inputAction)
            {
                case InputAction.Action1: group = RDInputType_Keyboard.LeftKeys; break;
                case InputAction.Action2: group = RDInputType_Keyboard.RightKeys; break;
                case InputAction.Confirm: group = RDInputType_Keyboard.ConfirmKeys; break;
                case InputAction.Left: __result = keys.Contains((int)KeyCode.LeftArrow); return false;
                case InputAction.Right: __result = keys.Contains((int)KeyCode.RightArrow); return false;
                case InputAction.Up: __result = keys.Contains((int)KeyCode.UpArrow); return false;
                case InputAction.Down: __result = keys.Contains((int)KeyCode.DownArrow); return false;
                default: return true; // Cancel, Back, Quit etc. stay local.
            }
            __result = false;
            foreach (var key in group) if (keys.Contains((int)key)) { __result = true; break; }
            return false;
        }

        internal static void Release(scrPlayer player)
        {
            Held.Clear();
            Down.Clear();
            Up.Clear();
            Flashed.Clear();
            KeysLabel = "—";
            if (player == null) return;
            player.holdKeys.Clear();
            player.keyTimes.Clear();
            player.midspinInfiniteMargin = false;
            player.tapsOnThisFloor = 0;
            player.consecMultipressCounter = 0;
        }

        internal static void Snapshot(scrPlayer player, ReplayFrame frame, bool seeking)
        {
            Held.Clear();
            foreach (int key in frame.HeldKeys) if (key > 0 && !Held.Contains(key)) Held.Add(key);
            // A seek consumes the target's current tile state, not its historical presses.
            // Keep short taps visible in the HUD without enqueueing a second Hit.
            if (seeking) foreach (int key in frame.PressedKeys) Flash(key);
            if (seeking && player.currFloor != null && player.currFloor.holdLength >= 0)
                CopyKeys(player.holdKeys, Held);
            RefreshLabel();
        }

        internal static void Edge(ReplayKeyEvent edge)
        {
            if (edge.Down)
            {
                Down.Add(edge.Key);
                if (!Held.Contains(edge.Key)) Held.Add(edge.Key);
                Flash(edge.Key);
            }
            else
            {
                Up.Add(edge.Key);
                Held.Remove(edge.Key);
            }
        }

        private static void Flash(int key)
        {
            // Expire each key independently: a rapid alternating run must not keep every
            // previously pressed key lit until the player stops tapping.
            for (int i = Flashed.Count - 1; i >= 0; i--)
                if (Flashed[i].Key == key) Flashed.RemoveAt(i);
            Flashed.Add((key, Time.unscaledTimeAsDouble + .12));
        }

        private static void RefreshLabel()
        {
            var labels = new List<string>();
            foreach (int key in Held) labels.Add(((KeyCode)key).ToString());
            foreach (var flash in Flashed) if (!Held.Contains(flash.Key)) labels.Add(((KeyCode)flash.Key).ToString());
            KeysLabel = labels.Count == 0 ? "—" : string.Join("  ", labels);
        }

        internal static void Simulate(scrPlayer player, scrConductor song, double position)
        {
            int previous = Flashed.Count;
            while (Flashed.Count > 0 && Time.unscaledTimeAsDouble >= Flashed[0].Until) Flashed.RemoveAt(0);
            if (previous != Flashed.Count || Down.Count != 0 || Up.Count != 0) RefreshLabel();
            double original = song.songposition_minusi;
            long previousTick = AsyncInputManager.targetSongTick;
            bool auto = RDC.auto;
            try
            {
                _injecting = true;
                RDC.auto = false;
                // Match the game's native timestamp comparison even if several edges share a
                // render frame. Only the local simulation sees this event-time clock.
                long tick = (long)(AsyncInputUtils.GetSongPositionAt(song, position) * TimeSpan.TicksPerSecond)
                    + AsyncInputManager.offsetTick;
                song.songposition_minusi = position;
                player.planetarySystem.chosenPlanet.Update_RefreshAngles();
                player.Simulated_PlayerControl_Update(tick);
            }
            finally
            {
                _injecting = false;
                Down.Clear();
                Up.Clear();
                AsyncInputManager.targetSongTick = previousTick;
                song.songposition_minusi = original;
                RDC.auto = auto;
            }
        }
    }
}
