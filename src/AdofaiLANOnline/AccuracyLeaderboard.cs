using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AdofaiLANOnline
{
    internal sealed class AccuracyLeaderboard
    {
        private const int DragHint = 0x411C;
        private static readonly Color Purple = new Color(0.62f, 0.55f, 1f);
        private static readonly Color Red = new Color(1f, 0.42f, 0.52f);
        private static readonly Color YellowGreen = new Color(0.74f, 0.92f, 0.44f);
        private static readonly Color Green = new Color(0.30f, 0.94f, 0.72f);
        private static readonly Color Panel = LobbyUI.ShellColor;
        private static readonly Color PanelRow = LobbyUI.CardColor;
        private static readonly Color Accent = LobbyUI.Accent;
        private static readonly Color[] JudgmentColors = { Purple, Red, YellowGreen, Green, YellowGreen, Red, Purple };
        private readonly Dictionary<string, AccuracySnapshot> _samples = new Dictionary<string, AccuracySnapshot>(StringComparer.Ordinal);
        private readonly List<string> _ranked = new List<string>();
        private IReadOnlyList<RoomPlayer> _players;
        private bool _sortPending;
        private Vector2 _position = new Vector2(24f, 132f);
        private Vector2 _dragStart;
        private int _dragControl;
        private float _scroll;
        private float _scrollTarget;
        private float _scrollStart;
        private float _scrollMotionStart;
        private GUIStyle _nameStyle;
        private GUIStyle _accuracyStyle;
        private GUIStyle _countStyle;
        private GUIStyle _headerStyle;

        internal void SetRoster(IReadOnlyList<RoomPlayer> players)
        {
            if (ReferenceEquals(players, _players)) return;
            _players = players;
            _sortPending = true;
        }

        internal void SetSample(string player, AccuracySnapshot sample)
        {
            if (string.IsNullOrEmpty(player) || sample == null) return;
            _samples[player] = sample;
            _sortPending = true;
        }

        internal void Clear()
        {
            _players = null;
            _samples.Clear();
            _ranked.Clear();
            _sortPending = false;
            _scroll = _scrollTarget = _scrollStart = 0f;
            _scrollMotionStart = Time.unscaledTime;
            CancelDrag();
        }

        internal void CancelDrag()
        {
            if (_dragControl != 0 && GUIUtility.hotControl == _dragControl) GUIUtility.hotControl = 0;
            _dragControl = 0;
        }

        internal void Tick()
        {
            _scroll = Mathf.Lerp(_scrollStart, _scrollTarget, UiMotion.Ease((Time.unscaledTime - _scrollMotionStart) / UiMotion.Duration));
            if (Time.unscaledTime - _scrollMotionStart >= UiMotion.Duration) _scroll = _scrollTarget;
        }

        internal void Draw()
        {
            if (_players == null || _players.Count == 0) return;
            if (_sortPending) SortRows();
            if (Screen.width <= 0 || Screen.height <= 0) return;

            float scale = Mathf.Clamp(Screen.height / 1080f, 0.65f, 2f);
            float width = Mathf.Min(Screen.width, 332f * scale);
            float height = Mathf.Min(Screen.height, 382f * scale);
            float rowHeight = 56f * scale;
            float maxScroll = Mathf.Max(0f, _ranked.Count * rowHeight - (height - 54f * scale));
            _position.x = Mathf.Clamp(_position.x, 0f, Screen.width - width);
            _position.y = Mathf.Clamp(_position.y, 0f, Screen.height - height);
            _scroll = Mathf.Clamp(_scroll, 0f, maxScroll);
            _scrollTarget = Mathf.Clamp(_scrollTarget, 0f, maxScroll);
            var viewport = new Rect(_position.x, _position.y, width, height);
            HandleInput(viewport, rowHeight, maxScroll);
            if (Event.current.type != EventType.Repaint) return;

            SetStyles(scale);
            GUI.BeginGroup(viewport);
            try
            {
                DrawPanelBackground(width, height, scale);
                int first = Mathf.FloorToInt(_scroll / rowHeight);
                int end = Mathf.Min(_ranked.Count, Mathf.CeilToInt((_scroll + height - 54f * scale) / rowHeight));
                for (int i = first; i < end; i++)
                    DrawRow(_ranked[i], i * rowHeight - _scroll + 42f * scale, width, scale);
                GUI.Label(new Rect(14f * scale, height - 22f * scale, width - 28f * scale, 16f * scale),
                    "拖动面板移动  ·  滚轮查看", _headerStyle);
            }
            finally { GUI.EndGroup(); }
        }

        private void SortRows()
        {
            _ranked.Clear();
            foreach (var player in _players) if (!player.Spectator) _ranked.Add(player.Name);
            _ranked.Sort((left, right) =>
            {
                double a = _samples.TryGetValue(left, out var l) ? l.XAccuracy : -1d;
                double b = _samples.TryGetValue(right, out var r) ? r.XAccuracy : -1d;
                int byAccuracy = b.CompareTo(a);
                return byAccuracy != 0 ? byAccuracy : StringComparer.Ordinal.Compare(left, right);
            });
            _sortPending = false;
        }

        private void HandleInput(Rect viewport, float rowHeight, float maxScroll)
        {
            var input = Event.current;
            int control = GUIUtility.GetControlID(DragHint, FocusType.Passive);
            if (_dragControl != 0 && GUIUtility.hotControl != _dragControl) _dragControl = 0;
            if (_dragControl == 0 && input.type == EventType.MouseDown && input.button == 0 &&
                GUIUtility.hotControl == 0 && viewport.Contains(input.mousePosition))
            {
                _dragStart = input.mousePosition - _position;
                _dragControl = control;
                GUIUtility.hotControl = control;
                input.Use();
            }
            else if (_dragControl != 0 && input.type == EventType.MouseDrag && input.button == 0)
            {
                Vector2 destination = input.mousePosition - _dragStart;
                _position = new Vector2(Mathf.Clamp(destination.x, 0f, Screen.width - viewport.width),
                    Mathf.Clamp(destination.y, 0f, Screen.height - viewport.height));
                input.Use();
            }
            else if (_dragControl != 0 && input.type == EventType.MouseUp && input.button == 0)
            {
                CancelDrag();
                input.Use();
            }
            else if (input.type == EventType.ScrollWheel && maxScroll > 0f && viewport.Contains(input.mousePosition))
            {
                _scrollStart = _scroll;
                _scrollTarget = Mathf.Clamp(_scrollTarget + input.delta.y * rowHeight, 0f, maxScroll);
                _scrollMotionStart = Time.unscaledTime;
                input.Use();
            }
        }

        private void SetStyles(float scale)
        {
            if (_nameStyle == null)
            {
                _nameStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, richText = false, clipping = TextClipping.Clip };
                _accuracyStyle = new GUIStyle(_nameStyle) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold };
                _countStyle = new GUIStyle(_nameStyle) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _headerStyle = new GUIStyle(_nameStyle) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold };
            }
            _nameStyle.fontSize = Mathf.RoundToInt(18f * scale);
            _accuracyStyle.fontSize = Mathf.RoundToInt(19f * scale);
            _countStyle.fontSize = Mathf.RoundToInt(14f * scale);
            _headerStyle.fontSize = Mathf.RoundToInt(10f * scale);
            _headerStyle.normal.textColor = LobbyUI.Muted;
        }

        private static void DrawPanelBackground(float width, float height, float scale)
        {
            Color previous = GUI.color;
            GUI.color = Panel;
            GUI.DrawTexture(new Rect(0f, 0f, width, height), Texture2D.whiteTexture);
            GUI.color = Accent;
            GUI.DrawTexture(new Rect(0f, 0f, width, 3f * scale), Texture2D.whiteTexture);
            GUI.color = new Color(.42f, .72f, .95f, .48f);
            GUI.DrawTexture(new Rect(12f * scale, 34f * scale, width - 24f * scale, 1f * scale), Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void DrawRow(string name, float y, float width, float scale)
        {
            _samples.TryGetValue(name, out var sample);
            float inset = 10f * scale;
            float right = 112f * scale;
            float headline = 27f * scale;
            Color previous = GUI.color;
            GUI.color = PanelRow;
            GUI.DrawTexture(new Rect(8f * scale, y + 1f * scale, width - 16f * scale, 49f * scale), Texture2D.whiteTexture);
            GUI.color = Accent;
            GUI.DrawTexture(new Rect(8f * scale, y + 1f * scale, 2f * scale, 49f * scale), Texture2D.whiteTexture);
            GUI.color = previous;
            Label(new Rect(inset, y, Mathf.Max(0f, width - right - inset), headline), name, _nameStyle, Color.white);
            string accuracy = sample == null ? "—" : RDUtils.XAccuracyToString(sample.XAccuracy / 100d);
            Label(new Rect(Mathf.Max(inset, width - right), y, Mathf.Max(0f, right - inset), headline), accuracy, _accuracyStyle, Accent);

            float column = width / JudgmentColors.Length;
            for (int i = 0; i < JudgmentColors.Length; i++)
            {
                string count = (sample?.Counts[i] ?? 0).ToString(CultureInfo.InvariantCulture);
                Label(new Rect(i * column, y + headline, column, 20f * scale), count, _countStyle, JudgmentColors[i]);
            }
        }

        private static void Label(Rect rect, string text, GUIStyle style, Color color)
        {
            var previous = style.normal.textColor;
            style.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, style);
            style.normal.textColor = color;
            GUI.Label(rect, text, style);
            style.normal.textColor = previous;
        }
    }
}
