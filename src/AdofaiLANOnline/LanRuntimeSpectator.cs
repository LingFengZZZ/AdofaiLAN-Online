using System.Collections.Generic;
using UnityEngine;

namespace AdofaiLANOnline
{
    internal sealed partial class LanRuntime
    {
        private float _spectatorEnteredAt = -1f;
        private float _spectatorMenuFrom, _spectatorMenuAt;
        private bool _spectatorMenuOpen;
        private Vector2 _spectatorMenuScroll;

        private void ResetSpectatorControls()
        {
            _spectatorEnteredAt = -1f;
            _spectatorMenuFrom = 0f;
            _spectatorMenuAt = 0f;
            _spectatorMenuOpen = false;
            _spectatorMenuScroll = Vector2.zero;
        }

        private float SpectatorMenuBlend()
        {
            float t = UiMotion.Ease((Time.unscaledTime - _spectatorMenuAt) / UiMotion.Duration);
            return Mathf.Lerp(_spectatorMenuFrom, _spectatorMenuOpen ? 1f : 0f, t);
        }

        private void ToggleSpectatorMenu(bool open)
        {
            _spectatorMenuFrom = SpectatorMenuBlend();
            _spectatorMenuAt = Time.unscaledTime;
            _spectatorMenuOpen = open;
        }

        private void DrawSpectatorControls()
        {
            var lobby = LobbyUI.Instance;
            var room = _rooms.CurrentRoom;
            if (lobby == null || room == null || _gate?.LoadedForLan != true) return;
            if (_spectatorEnteredAt < 0f) _spectatorEnteredAt = Time.unscaledTime;

            float alpha = UiMotion.Ease((Time.unscaledTime - _spectatorEnteredAt) / UiMotion.Duration);
            float scale = Mathf.Clamp(Mathf.Min(Screen.height / 1080f, Screen.width / 1500f), .6f, 2f);
            float width = 380f * scale;
            float height = 146f * scale;
            var panel = new Rect(Screen.width - width - 24f * scale,
                Screen.height - height - 24f * scale + (1f - alpha) * 42f * scale, width, height);
            Color previousColor = GUI.color;
            bool previousEnabled = GUI.enabled;
            try
            {
                GUI.color = new Color(previousColor.r, previousColor.g, previousColor.b, previousColor.a * alpha);
                GUI.enabled = previousEnabled && alpha >= .99f;
                lobby.GameplayPanel(panel, scale);
                string target = _rooms.SelectedWatchPlayer;
                lobby.GameplayLabel(new Rect(panel.x + 16f * scale, panel.y + 9f * scale, width - 32f * scale, 26f * scale),
                    "正在观战 · " + (string.IsNullOrEmpty(target) ? "等待参赛玩家" : target),
                    Mathf.RoundToInt(18f * scale), LobbyUI.Ink, true);
                lobby.GameplayLabel(new Rect(panel.x + 16f * scale, panel.y + 38f * scale, width - 32f * scale, 24f * scale),
                    "按键  " + SpectatorPlayback.KeysLabel, Mathf.RoundToInt(16f * scale), LobbyUI.Accent);
                lobby.GameplayLabel(new Rect(panel.x + 16f * scale, panel.y + 66f * scale, width - 32f * scale, 22f * scale),
                    _rooms.AwaitingReady ? "等待参赛玩家准备 · 本地打谱输入已禁用" : SpectatorPlayback.Status,
                    Mathf.RoundToInt(13f * scale), LobbyUI.Muted);
                if (lobby.GameplayButton(new Rect(panel.x + 16f * scale, panel.y + 96f * scale, width - 32f * scale, 38f * scale),
                    _spectatorMenuOpen ? "收起玩家列表" : "切换观战玩家", primary: true))
                    ToggleSpectatorMenu(!_spectatorMenuOpen);

                float blend = SpectatorMenuBlend();
                if (blend <= .001f) return;
                var candidates = new List<RoomPlayer>();
                foreach (var player in room.Players)
                    if (!player.Spectator && player.Name != _rooms.LocalPlayerName) candidates.Add(player);
                float fullHeight = Mathf.Min(308f * scale, Mathf.Max(58f * scale, candidates.Count * 44f * scale + 16f * scale));
                var menu = new Rect(panel.x, panel.y - fullHeight - 10f * scale + (1f - blend) * 24f * scale, width, fullHeight);
                GUI.color = new Color(previousColor.r, previousColor.g, previousColor.b, previousColor.a * alpha * blend);
                GUI.enabled = previousEnabled && _spectatorMenuOpen && blend >= .99f;
                lobby.GameplayPanel(menu, scale);
                if (candidates.Count == 0)
                {
                    lobby.GameplayLabel(new Rect(menu.x + 16f * scale, menu.y + 12f * scale, width - 32f * scale, 32f * scale),
                        "暂无可观战的参赛玩家", Mathf.RoundToInt(16f * scale), LobbyUI.Muted);
                    return;
                }

                var viewport = new Rect(menu.x + 8f * scale, menu.y + 8f * scale, width - 16f * scale, fullHeight - 16f * scale);
                var content = new Rect(0f, 0f, viewport.width - 20f * scale, candidates.Count * 44f * scale);
                _spectatorMenuScroll = GUI.BeginScrollView(viewport, _spectatorMenuScroll, content);
                try
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var player = candidates[i];
                        string status = player.Finished ? " · 已完成" : player.Playing ? " · 游玩中" : " · 等待";
                        if (!lobby.GameplayButton(new Rect(0f, i * 44f * scale, content.width, 38f * scale),
                            player.Name + status, player.Name == target)) continue;
                        _rooms.SelectWatchPlayer(player.Name);
                        ToggleSpectatorMenu(false);
                    }
                }
                finally { GUI.EndScrollView(); }
            }
            finally
            {
                GUI.color = previousColor;
                GUI.enabled = previousEnabled;
            }
        }
    }
}
