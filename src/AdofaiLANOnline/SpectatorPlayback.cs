using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AdofaiLANOnline
{
    // Main thread only. The room's monotone sequence orders batches; SeqId may travel
    // backward on a restart. Neither the leaderboard percent nor packet arrival is a beat clock.
    internal static class SpectatorPlayback
    {
        private const string PatchId = "adofai.lan.online.spectator";
        private static readonly Queue<ReplayFrame> Pending = new Queue<ReplayFrame>();
        private static RoomService Rooms => RoomService.Instance;
        private static Harmony _patches;
        private static int _round, _sequence, _edge;
        private static bool _recording, _wasPaused, _wasFailed, _finished, _loggedError;
        private static double _nextFrame;
        private static string _target;
        private static ReplayFrame _latest;
        private static scrPlayer _player;
        private static AudioSource _source;
        private static float _originalPitch, _originalScale;
        private static bool _originalPause, _frozen, _seek;
        private static double _receivedAt, _nextSeek, _divergedAt;

        internal static bool IsInstalled => _patches != null;
        internal static bool IsActive { get; private set; }
        internal static string Status { get; private set; } = "等待观战数据";
        internal static string KeysLabel => SpectatorInput.KeysLabel;
        internal static bool BlockLocal => IsActive && ReadyGate.IsLanSceneActive;
        internal static bool Capturing => _recording && !_finished && Rooms.InRound && Rooms.CurrentRound == _round &&
            !Rooms.AwaitingReady && ReadyGate.IsLanSceneActive && scrController.instance != null &&
            scrController.instance.currentState == States.PlayerControl && !scrController.instance.paused;

        internal static void Install()
        {
            if (IsInstalled) return;
            var harmony = new Harmony(PatchId);
            try
            {
                SpectatorInput.Install(harmony);
                _patches = harmony;
            }
            catch
            {
                harmony.UnpatchAll(PatchId);
                throw;
            }
        }

        internal static void Uninstall()
        {
            End();
            _patches?.UnpatchAll(PatchId);
            _patches = null;
        }

        internal static void Begin()
        {
            End();
            if (!IsInstalled || !Rooms.InRound) return;
            _round = Rooms.CurrentRound;
            _loggedError = false;
            IsActive = Rooms.Watching;
            _recording = !IsActive;
            if (IsActive) Rooms.ReplayReceived += Receive;
        }

        internal static void End()
        {
            if (IsActive) Rooms.ReplayReceived -= Receive;
            IsActive = _recording = _wasPaused = _wasFailed = _finished = false;
            _sequence = _round = 0;
            _nextFrame = 0;
            SpectatorInput.ResetCapture();
            ResetTarget(null);
            _player = null;
            if (_source != null) _source.pitch = _originalPitch;
            _source = null;
            ResumeClock();
        }

        private static void ResetTarget(string target)
        {
            _target = target;
            _latest = null;
            _nextSeek = _receivedAt = 0;
            Invalidate();
            Status = "等待观战数据";
        }

        private static void Invalidate()
        {
            Pending.Clear();
            _edge = 0;
            _seek = true;
            _divergedAt = -1;
            SpectatorInput.Release(_player);
        }

        internal static void Tick()
        {
            if (!_recording && !IsActive) return;
            if (!Rooms.InRound || Rooms.CurrentRound != _round || Rooms.AwaitingReady || !ReadyGate.IsLanSceneActive)
            {
                if (IsActive && (_frozen || _player != null)) { Invalidate(); ResumeClock(); _player = null; }
                return;
            }
            try
            {
                var controller = scrController.instance;
                var song = scrConductor.instance;
                if (controller == null || song == null || song.song == null) return;
                double now = Time.unscaledTimeAsDouble;
                if (_recording) Publish(controller, song, now);
                else Watch(controller, song, now);
            }
            catch (Exception e)
            {
                if (!_loggedError) Plugin.Log("联机观战演播异常: " + e);
                _loggedError = true;
                if (!IsActive) return;
                Invalidate();
                ResumeClock();
                _nextSeek = Time.unscaledTimeAsDouble + 1;
                Status = "演播中断，正在重新同步";
            }
        }

        private static void Publish(scrController controller, scrConductor song, double now)
        {
            if (_finished) return;
            var state = controller.currentState;
            bool failed = state == States.Fail || state == States.Fail2;
            bool finished = state == States.Won;
            if (state != States.PlayerControl && !failed && !finished) return;
            if (now < _nextFrame && controller.paused == _wasPaused && failed == _wasFailed && !finished) return;
            if (controller.currFloor == null) return;
            double position = Math.Max(0, song.songposition_minusi);
            float speed = song.song.pitch;
            if (double.IsNaN(position) || position > 86400 || !(speed >= .01f && speed <= 20)) return;
            _wasPaused = controller.paused;
            _wasFailed = failed;
            _finished = finished;
            _nextFrame = now + .05;
            Rooms.SendReplay(SpectatorInput.Drain(_round, ++_sequence, Rooms.LocalPlayerName,
                controller.currFloor.seqID, position, controller.paused, failed, speed, finished));
        }

        private static void Receive(ReplayFrame frame)
        {
            if (!IsActive || frame == null || frame.Round != _round || frame.Player != Rooms.SelectedWatchPlayer) return;
            if (_target != frame.Player) ResetTarget(frame.Player);
            if (_latest != null)
            {
                if (frame.Sequence <= _latest.Sequence) return;
                if (frame.Sequence != _latest.Sequence + 1 || frame.SongTime < _latest.SongTime - .025 ||
                    frame.Paused != _latest.Paused || frame.Failed != _latest.Failed ||
                    Math.Abs(frame.Speed - _latest.Speed) > .001f || Pending.Count >= 20)
                    Invalidate();
            }
            _latest = frame;
            _receivedAt = Time.unscaledTimeAsDouble;
            if (!_seek && !frame.Paused && !frame.Failed) Pending.Enqueue(frame);
        }

        private static void Watch(scrController controller, scrConductor song, double now)
        {
            if (_target != Rooms.SelectedWatchPlayer) ResetTarget(Rooms.SelectedWatchPlayer);
            if (_latest == null && !string.IsNullOrEmpty(_target)) Receive(Rooms.LatestReplay(_target));
            if (controller.paused)
            {
                // The stock menu now owns both pause flags; TogglePauseGame restores them.
                _frozen = false;
                if (!_seek) Invalidate();
                Status = "本地暂停 · 继续后自动追上";
                return;
            }
            if (controller.currentState != States.PlayerControl || controller.isCutscene)
            {
                if (!_seek) Invalidate();
                ResumeClock();
                Status = "正在等待开局";
                return;
            }
            var player = controller.playerOne;
            if (player == null || player.planetarySystem == null || player.planetarySystem.chosenPlanet == null ||
                player.currFloor == null || ADOBase.lm == null || ADOBase.lm.listFloors.Count == 0) return;
            if (_player != player || _source != song.song)
            {
                Invalidate();
                _player = player;
                if (_source != song.song) { _source = song.song; _originalPitch = _source.pitch; }
            }

            bool finished = TargetFinished();
            if (_latest == null || (!finished && now - _receivedAt > .8))
            {
                if (!_seek) Invalidate();
                FreezeClock();
                Status = finished ? "玩家已完赛" : _latest == null ? "等待观战数据" : "连接中断 · 等待重新同步";
                return;
            }
            if (_seek)
            {
                if (now < _nextSeek) return;
                ResumeClock();
                Seek(controller, song, _latest);
                _nextSeek = now + .45;
                _seek = false;
            }
            if (_latest.Paused || _latest.Failed || (finished && Pending.Count == 0))
            {
                if (!_frozen) SpectatorInput.Release(player);
                FreezeClock();
                Status = finished ? "玩家已完赛 · 可切换观战目标" : _latest.Failed ? "玩家挑战失败 · 等待重试" : "玩家已暂停";
                return;
            }
            ResumeClock();
            double position = song.songposition_minusi;
            // Native audio starts ~100 ms after ScrubMusicToTime, leaving a short jitter
            // buffer. Hard re-anchors discard history rather than bursting missed taps.
            double drift = (position - _latest.SongTime) / _latest.Speed;
            if (now >= _nextSeek && (drift < -.45 || drift > .3 || (_divergedAt >= 0 && now - _divergedAt > .2)))
            {
                Invalidate();
                Status = "正在校准进度";
                return;
            }
            PlayDue(player, song, now, position);
            Status = "实时演播 · 第 " + (player.currFloor.seqID + 1) + " 格 · 本地打谱已禁用";
        }

        private static bool TargetFinished()
        {
            var room = Rooms.CurrentRoom;
            if (room != null) foreach (var p in room.Players) if (p.Name == _target) return p.Finished;
            return false;
        }

        private static void PlayDue(scrPlayer player, scrConductor song, double now, double position)
        {
            while (Pending.Count != 0)
            {
                var frame = Pending.Peek();
                while (_edge < frame.Inputs.Count)
                {
                    int offset = frame.Inputs[_edge].OffsetMs;
                    double when = frame.SongTime - offset * .001;
                    if (when > position) break;
                    // One original simulation per timestamp, keeping simultaneous chords
                    // together but never merging successive down/up transitions on one key.
                    bool down = frame.Inputs[_edge].Down;
                    do { SpectatorInput.Edge(frame.Inputs[_edge++]); }
                    while (_edge < frame.Inputs.Count && frame.Inputs[_edge].OffsetMs == offset && frame.Inputs[_edge].Down == down);
                    SpectatorInput.Simulate(player, song, when);
                }
                if (position < frame.SongTime) break;
                SpectatorInput.Snapshot(player, frame, false);
                // HitTiles are confirmations, not another source of synthetic key presses.
                int count = frame.HitTiles.Count;
                int expected = count == 0 ? frame.SeqId : frame.HitTiles[count - 1];
                if (player.currFloor.seqID == frame.SeqId || player.currFloor.seqID == expected) _divergedAt = -1;
                else if (_divergedAt < 0) _divergedAt = now;
                Pending.Dequeue();
                _edge = 0;
            }
            // Run a normal no-edge step for held notes, mid-spins and chart-authored auto tiles.
            SpectatorInput.Simulate(player, song, position);
        }

        private static void Seek(scrController controller, scrConductor song, ReplayFrame frame)
        {
            var floors = ADOBase.lm.listFloors;
            int tile = Math.Max(0, Math.Min(floors.Count - 1, frame.SeqId));
            // The native freeroam scrub loop tests the original floor throughout. Select its
            // nearest safe entrance before invoking Scrub; never pass an untrusted list index.
            while (tile > 0 && floors[tile].freeroam) tile--;
            bool pause = AudioListener.pause;
            try
            {
                SpectatorInput.Release(_player);
                _player.UnlockInput();
                song.song.pitch = frame.Speed;
                SpectatorInput.Scrub(controller, tile);
                // Scrub resets lastHit to the tile's reference time. A sub-tile music seek
                // also overwrites lastHit; restore the tile anchor to keep the orbital angle.
                double anchor = _player.lastHit;
                double seekTime = frame.SongTime + scrConductor.calibration_i * song.song.pitch;
                double intro = song.separateCountdownTime ? song.crotchetAtStart * song.countdownTicks : 0;
                double clipTime = seekTime + song.addoffset - intro;
                if (song.song.clip == null || (clipTime >= 0 && clipTime < song.song.clip.length))
                {
                    song.ScrubMusicToTime(seekTime);
                    _player.lastHit = anchor;
                    song.PlayHitTimes();
                }
                song.songposition_minusi = frame.SongTime - .1 * song.song.pitch;
                _player.planetarySystem.chosenPlanet.Update_RefreshAngles();
                var camera = controller.camy;
                if (camera != null && camera.followMode)
                {
                    // Stock Scrub snaps the camera only in debug mode. Anchor a follow
                    // camera to the new target once, preserving authored camera offsets.
                    camera.UpdateFollowCam(force: true);
                    camera.ViewObjectInstant(_player.planetarySystem.chosenPlanet.transform, includeOffset: true);
                    camera.pos = camera.frompos;
                    scrPlayer.shouldReplaceCamyToPos = false;
                }
                SpectatorInput.Snapshot(_player, frame, true);
            }
            finally { AudioListener.pause = pause; }
        }

        private static void FreezeClock()
        {
            if (_frozen) return;
            _originalPause = AudioListener.pause;
            _originalScale = Time.timeScale;
            _frozen = true;
            AudioListener.pause = true;
            Time.timeScale = 0;
        }

        private static void ResumeClock()
        {
            if (!_frozen) return;
            _frozen = false;
            if (scrController.instance != null && scrController.instance.paused) return;
            if (AudioListener.pause) AudioListener.pause = _originalPause;
            if (Time.timeScale == 0) Time.timeScale = _originalScale;
        }
    }
}
