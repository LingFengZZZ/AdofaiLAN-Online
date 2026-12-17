using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using ModEntry = UnityModManagerNet.UnityModManager.ModEntry;

namespace AdofaiLANOnline
{
    internal static class ModSettings
    {
        private const string LegacyNicknameKey = "AdofaiLANOnline.Nickname";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static string _gameRoot;
        private static string _settingsFile;
        private static SettingsData _data = new SettingsData();
        private static string _scorePathDraft = "";
        private static string _status = "";
        private static volatile string _scoreDirectory;
        private static GUIStyle _sectionStyle;
        private static GUIStyle _mutedStyle;
        private static GUIStyle _pathStyle;
        private static GUIStyle _actionStyle;
        private static GUIStyle _buttonStyle;
        private static GUIStyle _panelStyle;
        private static Texture2D _buttonTexture;
        private static Texture2D _actionTexture;
        private static Texture2D _fieldTexture;
        private static Texture2D _panelTexture;

        internal static string ScoreDirectory => _scoreDirectory;
        internal static string Nickname => _data.Nickname;

        private sealed class SettingsData
        {
            public string Nickname { get; set; } = "Player";
            public string ScorePath { get; set; } = "";
        }

        internal static void Initialize()
        {
            _gameRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            _settingsFile = Path.Combine(_gameRoot, "LANOnline", "Settings", "config.json");
            _scoreDirectory = Path.Combine(_gameRoot, "LANOnline", "score");
            try
            {
                if (File.Exists(_settingsFile))
                {
                    if (new FileInfo(_settingsFile).Length > 65536) throw new IOException("配置文件过大。");
                    _data = JsonConvert.DeserializeObject<SettingsData>(File.ReadAllText(_settingsFile, Utf8)) ?? new SettingsData();
                }
                else
                {
                    _data.Nickname = PlayerPrefs.GetString(LegacyNicknameKey, "Player");
                    Write(_data);
                }
                _data.Nickname = string.IsNullOrWhiteSpace(_data.Nickname) ? "Player" : _data.Nickname.Trim();
                _scoreDirectory = ResolveScoreDirectory(_data.ScorePath);
                Directory.CreateDirectory(_scoreDirectory);
            }
            catch (Exception e)
            {
                _scoreDirectory = Path.Combine(_gameRoot, "LANOnline", "score");
                _data.ScorePath = "";
                _status = "读取配置或创建目录失败，已选回默认谱面目录。";
                Plugin.Log(_status + " " + e.Message);
            }
            _scorePathDraft = _data.ScorePath ?? "";
        }

        internal static bool SaveNickname(string nickname, out string error)
        {
            return TrySave(new SettingsData { Nickname = nickname, ScorePath = _data.ScorePath }, out error);
        }

        internal static void Draw(ModEntry entry)
        {
            EnsureStyles();
            GUILayout.BeginVertical(_panelStyle);
            GUILayout.Space(4);
            GUILayout.Label("ADOFAI LAN ONLINE", _sectionStyle);
            GUILayout.Label("局域网房间与谱面同步", _mutedStyle);
            GUILayout.Space(8);
            if (GUILayout.Button("打开联机大厅", _actionStyle, GUILayout.Height(34))) LobbyUI.Instance?.OpenFromMenu();
            GUILayout.Label("对局模式由房主在房间的「高级设置」中选择。", _mutedStyle);
            GUILayout.Space(12);
            GUILayout.Label("谱面下载目录", _sectionStyle);
            GUILayout.Label("留空使用游戏根目录下的 LANOnline\\score。相对路径以游戏根目录为基准。", _mutedStyle);
            _scorePathDraft = GUILayout.TextField(_scorePathDraft, 1024, _pathStyle, GUILayout.MinHeight(28));
            GUILayout.Label("当前目录", _mutedStyle);
            GUILayout.Label(_scoreDirectory ?? "", _pathStyle, GUILayout.MinHeight(28));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存目录", _buttonStyle, GUILayout.Height(30))) ApplyScoreDirectory(_scorePathDraft);
            if (GUILayout.Button("恢复默认", _buttonStyle, GUILayout.Height(30))) ApplyScoreDirectory("");
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Space(4);
                GUILayout.Label(_status, _mutedStyle);
            }
            GUILayout.EndVertical();
        }

        private static void EnsureStyles()
        {
            if (_sectionStyle != null) return;
            _sectionStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15, wordWrap = false };
            _sectionStyle.normal.textColor = LobbyUI.Accent;
            _mutedStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 };
            _mutedStyle.normal.textColor = LobbyUI.Muted;
            _panelTexture = BuildRounded(LobbyUI.ShellColor);
            _buttonTexture = BuildRounded(LobbyUI.ControlColor);
            _actionTexture = BuildRounded(LobbyUI.ActionColor);
            _fieldTexture = BuildRounded(LobbyUI.FieldColor);
            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(12, 12, 8, 10),
                border = new RectOffset(10, 10, 10, 10)
            };
            _panelStyle.normal.background = _panelTexture;
            _panelStyle.hover.background = _panelTexture;
            _buttonStyle = BuildButtonStyle(_buttonTexture, false);
            _actionStyle = BuildButtonStyle(_actionTexture, true);
            _pathStyle = new GUIStyle(GUI.skin.textField) { wordWrap = false, fontSize = 12, padding = new RectOffset(10, 10, 5, 5) };
            _pathStyle.normal.background = _pathStyle.hover.background = _pathStyle.active.background = _fieldTexture;
            _pathStyle.normal.textColor = _pathStyle.hover.textColor = _pathStyle.focused.textColor = Color.white;
            _pathStyle.focused.background = _fieldTexture;
        }

        private static GUIStyle BuildButtonStyle(Texture2D background, bool bold)
        {
            var style = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(10, 10, 10, 10),
                padding = new RectOffset(10, 10, 4, 4)
            };
            style.normal.background = background;
            style.hover.background = background;
            style.active.background = background;
            style.focused.background = background;
            style.normal.textColor = LobbyUI.Ink;
            style.hover.textColor = Color.white;
            style.active.textColor = Color.white;
            return style;
        }

        private static Texture2D BuildRounded(Color32 color)
        {
            const int size = 64;
            const float radius = 10f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float coverage = 0f;
                for (int sy = 0; sy < 4; sy++)
                for (int sx = 0; sx < 4; sx++)
                {
                    float px = x + (sx + 0.5f) / 4f;
                    float py = y + (sy + 0.5f) / 4f;
                    float dx = Mathf.Max(0f, radius - Mathf.Min(px, size - px));
                    float dy = Mathf.Max(0f, radius - Mathf.Min(py, size - py));
                    coverage += Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                }
                coverage /= 16f;
                pixels[y * size + x] = new Color32(color.r, color.g, color.b, (byte)(color.a * coverage));
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static void ApplyScoreDirectory(string value)
        {
            try
            {
                value = value?.Trim() ?? "";
                var target = ResolveScoreDirectory(value);
                Directory.CreateDirectory(target);
                if (!TrySave(new SettingsData { Nickname = _data.Nickname, ScorePath = value }, out _status)) return;
                _scoreDirectory = target;
                _scorePathDraft = value;
                _status = "谱面目录已保存。下一次下载使用新路径。";
            }
            catch (Exception e)
            {
                _status = "无法使用该目录。";
                Plugin.Log(_status + " " + e.Message);
            }
        }

        private static string ResolveScoreDirectory(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return Path.Combine(_gameRoot, "LANOnline", "score");
            var path = Environment.ExpandEnvironmentVariables(value.Trim());
            if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                (Path.IsPathRooted(path) && (path.Length < 3 || path[1] != ':' || (path[2] != '\\' && path[2] != '/'))))
                throw new ArgumentException("请使用完整的本机路径或相对于游戏目录的路径。");
            return Path.GetFullPath(Path.Combine(_gameRoot, path));
        }

        private static bool TrySave(SettingsData value, out string error)
        {
            try
            {
                Write(value);
                _data = value;
                error = "";
                return true;
            }
            catch (Exception e)
            {
                error = "保存设置失败。";
                Plugin.Log(error + " " + e.Message);
                return false;
            }
        }

        private static void Write(SettingsData value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile));
            var temporary = _settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonConvert.SerializeObject(value, Formatting.Indented), Utf8);
                if (File.Exists(_settingsFile)) File.Replace(temporary, _settingsFile, null);
                else File.Move(temporary, _settingsFile);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
