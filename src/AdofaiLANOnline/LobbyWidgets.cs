using System;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed partial class LobbyUI
    {
        private const float Glass = 0.50f;
        private const float ControlGlass = 0.66f;
        private const float FieldGlass = 0.56f;
        private const float CardCorner = 18f;
        private const float ShellCorner = 22f;
        private static readonly Color SharedShellColor = new Color(.02f, .03f, .05f, .50f);
        private Sprite _shellSprite;
        private Texture2D _shellTexture;
        private const float ControlCorner = 10f;
        private const float MeterHeight = 8f, MeterWidth = 445f;
        private const int TextureDensity = 4;
        private static Color Gray(float value, float alpha = 1f) => new Color(value, value, value, alpha);
        internal static readonly Color Ink = new Color(.94f, .96f, 1f);
        internal static readonly Color Muted = new Color(.62f, .70f, .82f);
        internal static readonly Color Accent = new Color(.48f, .82f, 1f);
        private static readonly Color ActionInk = new Color(.38f, .88f, 1f);
        private static readonly Color Alert = new Color(1f, .46f, .48f);
        private static readonly Color VeilColor = new Color(.025f, .03f, .055f, .50f);
        internal static readonly Color ShellColor = new Color(.018f, .026f, .065f, .38f);
        internal static readonly Color CardColor = new Color(.045f, .075f, .15f, Glass);
        internal static readonly Color ControlColor = new Color(.065f, .11f, .20f, ControlGlass);
        internal static readonly Color FieldColor = new Color(.012f, .028f, .075f, FieldGlass);
        internal static readonly Color ActionColor = new Color(.08f, .31f, .48f, ControlGlass);
        private static readonly Color ScrimColor = new Color(.006f, .012f, .03f, .46f);
        private Sprite _capsule;
        private Texture2D _capsuleTexture;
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
            _rounded = BuildRounded(CardCorner, 256, out _roundedTexture);
            _roundedSmall = BuildRounded(ControlCorner, 192, out _roundedSmallTexture);
            _capsule = BuildRounded(MeterHeight / 2f, 64, out _capsuleTexture);
        }

        private static Sprite BuildRounded(float radius, int size, out Texture2D texture)
        {
            int radiusPixels = Mathf.RoundToInt(radius * TextureDensity);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, radiusPixels - Mathf.Min(x + 0.5f, size - x - 0.5f));
                float dy = Mathf.Max(0, radiusPixels - Mathf.Min(y + 0.5f, size - y - 0.5f));
                float coverage = Mathf.Clamp01(radiusPixels + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(coverage * 255));
            }
            texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                mipMapBias = 0f
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                100f * TextureDensity, 0, SpriteMeshType.FullRect,
                new Vector4(radiusPixels, radiusPixels, radiusPixels, radiusPixels));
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

        private RectTransform MeterPart(string name, Transform parent, float y, Color color)
        {
            var rect = Node(name, parent);
            Place(rect, 0, y, MeterWidth, MeterHeight);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = _capsule;
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return rect;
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
            var text = Copy(caption, button.transform, 0, 0, 0, 0, 17, primary ? ActionInk : Ink, TextAnchor.MiddleCenter, true);
            Fill(text.rectTransform, 10, 0, 10, 0);
            return button;
        }

        private Button ClickSurface(string name, Transform parent, float x, float y, float width, float height,
            Action action, bool primary = false)
        {
            var image = Surface(name, parent, primary ? ActionColor : ControlColor, x, y, width, height);
            // Every button uses the same control sprite and corner radius.
            if (_roundedSmall != null) image.sprite = _roundedSmall;
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            // Selectable multiplies the image tint; keep its alpha at 1 so the image stays at Glass.
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = Gray(.80f);
            colors.disabledColor = Gray(.58f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = UiMotion.Duration;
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
                    border = new RectOffset(0, 0, 0, 0),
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
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && interactive;
            Color color = primary ? ActionColor : ControlColor;
            if (GUI.enabled && rect.Contains(Event.current.mousePosition)) color = Tint(color, 1.12f);
            if (!GUI.enabled) color = Tint(color, .58f);
            try
            {
                // GUIStyle borders use texture pixels, while the uGUI skin is generated at 4x.
                // Draw the logical radius directly so short buttons retain their round corners.
                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                    color, 0f, ControlCorner);
                return GUI.Button(rect, caption, _gameplayButtonStyle);
            }
            finally
            {
                GUI.enabled = wasEnabled;
            }
        }

        private void SetButtonState(GUIStyleState state)
        {
            state.background = null;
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
            image.sprite = _roundedSmall;
            image.type = Image.Type.Sliced;
            image.raycastTarget = true;
            var field = image.gameObject.AddComponent<InputField>();
            var anchor = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            var placeholder = Copy(hint, image.transform, 0, 0, 0, 0, 17, Muted, anchor);
            var value = Copy("", image.transform, 0, 0, 0, 0, 17, Ink, anchor);
            int verticalInset = multiline ? 9 : 0;
            Fill(placeholder.rectTransform, 15, verticalInset, 15, verticalInset);
            Fill(value.rectTransform, 15, verticalInset, 15, verticalInset);
            field.targetGraphic = image;
            field.selectionColor = new Color(.35f, .78f, 1f, .32f);
            var colors = field.colors;
            colors.fadeDuration = UiMotion.Duration;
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
