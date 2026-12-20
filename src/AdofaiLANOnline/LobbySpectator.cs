using UnityEngine;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private GUIStyle _spectatorLabelStyle;

        internal void GameplayPanel(Rect rect, float scale)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                CardColor, 0f, CardCorner * scale);
        }

        internal void GameplayLabel(Rect rect, string caption, int size, Color color, bool bold = false)
        {
            MakeSkin();
            if (_spectatorLabelStyle == null)
                _spectatorLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    font = _font,
                    alignment = TextAnchor.MiddleLeft,
                    wordWrap = false,
                    richText = false,
                    clipping = TextClipping.Clip,
                    padding = new RectOffset(0, 0, 0, 0)
                };
            _spectatorLabelStyle.fontSize = size;
            _spectatorLabelStyle.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            _spectatorLabelStyle.normal.textColor = color;
            GUI.Label(rect, caption ?? "", _spectatorLabelStyle);
        }
    }
}
