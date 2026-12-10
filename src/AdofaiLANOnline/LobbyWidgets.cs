using System;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private const float Glass = 0.50f;
        private const float ControlGlass = Glass;
        private const float CardCorner = 22f;
        private const float ControlCorner = 12f;
        private const float ScrimAlpha = 1f;
        private static readonly Color Ink = new Color(0.95f, 0.965f, 0.985f);
        private static readonly Color Muted = new Color(0.62f, 0.68f, 0.78f);
        private static readonly Color Accent = new Color(0.50f, 0.82f, 1f);
        private static readonly Color Alert = new Color(1f, 0.62f, 0.55f);
        /// <summary>压暗彩色壁纸，使半透明面板的观感不再随壁纸明暗漂移。</summary>
        private static readonly Color VeilColor = new Color(0.025f, 0.03f, 0.055f, 0.50f);
        private static readonly Color ShellColor = new Color(0.02f, 0.03f, 0.05f, Glass);
        private static readonly Color CardColor = new Color(0.16f, 0.18f, 0.24f, Glass);
        private static readonly Color ControlColor = new Color(0.11f, 0.125f, 0.17f, ControlGlass);
        private static readonly Color FieldColor = new Color(0.03f, 0.035f, 0.055f, ControlGlass);
        private static readonly Color ActionColor = new Color(0.20f, 0.45f, 0.78f, ControlGlass);
        /// <summary>统一的模态遮罩，替代此前设置面板 1.0、结算页 0.68 的两套透明度。</summary>
        private static readonly Color ScrimColor = new Color(0.015f, 0.02f, 0.035f, ScrimAlpha);
        private Font _font;
        private Sprite _rounded;
        private Sprite _roundedSmall;
        private Texture2D _roundedTexture;
        private Texture2D _roundedSmallTexture;
        private GUIStyle _gameplayButtonStyle;

        private void MakeSkin()
        {
            if (_roundedTexture != null && _roundedSmall != null && _font != null) return;
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 24);
            _rounded = BuildRounded(CardCorner, out _roundedTexture);
            _roundedSmall = BuildRounded(ControlCorner, out _roundedSmallTexture);
        }

        private static Sprite BuildRounded(float radius, out Texture2D texture)
        {
            const int size = 64;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, radius - Mathf.Min(x + 0.5f, size - x - 0.5f));
                float dy = Mathf.Max(0, radius - Mathf.Min(y + 0.5f, size - y - 0.5f));
                float coverage = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(coverage * 255));
            }
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        private static RectTransform Node(string name, Transform parent)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        private static void Place(RectTransform rt, float x, float y, float width, float height)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void Fill(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private Image Surface(string name, Transform parent, Color color, float x, float y, float width, float height)
        {
            var rect = Node(name, parent);
            Place(rect, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = _rounded;
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Text Copy(string value, Transform parent, float x, float y, float width, float height, int size,
            Color color, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
        {
            var rect = Node("Text", parent);
            Place(rect, x, y, width, height);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = size;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        private Button Click(string caption, Transform parent, float x, float y, float width, float height,
            Action action, bool primary = false)
        {
            var button = ClickSurface(caption, parent, x, y, width, height, action, primary);
            var text = Copy(caption, button.transform, 0, 0, 0, 0, 19, primary ? Accent : Ink, TextAnchor.MiddleCenter, true);
            Fill(text.rectTransform, 10, 0, 10, 0);
            return button;
        }

        private Button ClickSurface(string name, Transform parent, float x, float y, float width, float height,
            Action action, bool primary = false)
        {
            var image = Surface(name, parent, primary ? ActionColor : ControlColor, x, y, width, height);
            // Cards keep the 22px corner; controls use a tighter 12px corner so a 44px-high
            // button does not render as a pill.
            if (_roundedSmall != null) image.sprite = _roundedSmall;
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            // Selectable multiplies the image tint; keep its alpha at 1 so the image stays at Glass.
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.disabledColor = new Color(0.58f, 0.61f, 0.68f, 1f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0f;
            button.colors = colors;
            button.onClick.AddListener(() => action());
            return button;
        }

        internal bool GameplayButton(Rect rect, string caption, bool primary = false, bool interactive = true)
        {
            if (_roundedTexture == null || _roundedSmall == null || _font == null) MakeSkin();
            if (_gameplayButtonStyle == null)
            {
                _gameplayButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    alignment = TextAnchor.MiddleCenter,
                    font = _font,
                    fontSize = 19,
                    fontStyle = FontStyle.Bold,
                    border = new RectOffset(22, 22, 22, 22),
                    padding = new RectOffset(8, 8, 4, 4),
                    wordWrap = false
                };
                SetButtonState(_gameplayButtonStyle.normal);
                SetButtonState(_gameplayButtonStyle.hover);
                SetButtonState(_gameplayButtonStyle.active);
                SetButtonState(_gameplayButtonStyle.focused);
                SetButtonState(_gameplayButtonStyle.onNormal);
                SetButtonState(_gameplayButtonStyle.onHover);
                SetButtonState(_gameplayButtonStyle.onActive);
                SetButtonState(_gameplayButtonStyle.onFocused);
            }

            _gameplayButtonStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(rect.height * 0.38f));
            Color previous = GUI.backgroundColor;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && interactive;
            Color color = primary ? ActionColor : ControlColor;
            GUI.backgroundColor = interactive && rect.Contains(Event.current.mousePosition) ? Tint(color, 1.12f) : color;
            try { return GUI.Button(rect, caption, _gameplayButtonStyle); }
            finally
            {
                GUI.backgroundColor = previous;
                GUI.enabled = wasEnabled;
            }
        }

        private void SetButtonState(GUIStyleState state)
        {
            state.background = _roundedTexture;
            state.textColor = Ink;
        }

        private static Color Tint(Color color, float multiplier) => new Color(
            Mathf.Clamp01(color.r * multiplier), Mathf.Clamp01(color.g * multiplier),
            Mathf.Clamp01(color.b * multiplier), color.a);

        private InputField Field(string name, Transform parent, float x, float y, float width, float height,
            string hint, string initial = "", int limit = 128, InputField.ContentType type = InputField.ContentType.Standard,
            bool multiline = false)
        {
            var image = Surface(name, parent, FieldColor, x, y, width, height);
            image.raycastTarget = true;
            var field = image.gameObject.AddComponent<InputField>();
            var anchor = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            var placeholder = Copy(hint, image.transform, 0, 0, 0, 0, 19, Muted, anchor);
            var value = Copy("", image.transform, 0, 0, 0, 0, 19, Ink, anchor);
            int verticalInset = multiline ? 9 : 0;
            Fill(placeholder.rectTransform, 15, verticalInset, 15, verticalInset);
            Fill(value.rectTransform, 15, verticalInset, 15, verticalInset);
            field.targetGraphic = image;
            var colors = field.colors;
            colors.fadeDuration = 0f;
            field.colors = colors;
            field.textComponent = value;
            field.placeholder = placeholder;
            field.contentType = type;
            if (multiline) field.lineType = InputField.LineType.MultiLineNewline;
            field.characterLimit = limit;
            field.text = initial;
            return field;
        }

        private static void Display(Text target, string value)
        {
            if (target.text != value) target.text = value;
        }

        private static string Preview(string value, int max = 70)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            value = value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (value.Length <= max) return value;
            int end = max - 1;
            if (char.IsHighSurrogate(value[end - 1])) end--;
            return value.Substring(0, end) + "…";
        }

        private ScrollRect Scroller(string name, RectTransform parent, float x, float y, float width, float height)
        {
            var frame = Node(name, parent);
            Place(frame, x, y, width, height);
            var viewport = Node("Viewport", frame);
            Fill(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            var content = Node("Content", viewport);
            Place(content, 0, 0, width, height);
            var scroll = frame.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 48;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return scroll;
        }
    }
}
