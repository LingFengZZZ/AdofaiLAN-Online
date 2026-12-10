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
            GUILayout.Label("联机大厅");
            if (GUILayout.Button("打开联机大厅界面")) LobbyUI.Instance?.OpenFromMenu();
            GUILayout.Label("对局模式由房主在房间的「更多设置」里选择。");
            GUILayout.Space(8);
            GUILayout.Label("谱面下载目录");
            GUILayout.Label("留空使用游戏根目录下的 LANOnline\\score。相对路径以游戏根目录为基准。");
            _scorePathDraft = GUILayout.TextField(_scorePathDraft, 1024);
            GUILayout.Label("当前目录  " + _scoreDirectory);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存目录")) ApplyScoreDirectory(_scorePathDraft);
            if (GUILayout.Button("恢复默认目录")) ApplyScoreDirectory("");
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status);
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
