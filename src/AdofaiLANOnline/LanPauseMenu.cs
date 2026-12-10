using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    /// <summary>限于本地通过 RoomService 启动的 LAN 谱面。</summary>
    internal static class LanPauseMenu
    {
        private const string PatchId = "adofai.lan.online.pause";
        private static Type _type, _buttonType;
        private static FieldInfo _buttonArray, _dictionary, _allButtons, _currentButtons, _selectedIndex, _verticalIndex;
        private static GeneralPauseButton _continueButton, _quitButton;
        private static Array _originalButtons;
        private static Harmony _harmony;
        private static readonly Dictionary<int, Tuple<GameObject, bool>> _hidden = new Dictionary<int, Tuple<GameObject, bool>>();
        internal static Harmony Install()
        {
            if (_harmony != null) return _harmony;
            _type = AccessTools.TypeByName("PauseMenu");
            _buttonType = AccessTools.TypeByName("PauseMenu+ButtonType");
            if (_type == null || _buttonType == null) throw new MissingMemberException("PauseMenu/ButtonType");
            _buttonArray = AccessTools.Field(_type, "pauseButtons");
            _dictionary = AccessTools.Field(_type, "buttonDictionary");
            _allButtons = AccessTools.Field(_type, "allPauseButtons");
            _currentButtons = AccessTools.Field(_type, "currentButtons");
            _selectedIndex = AccessTools.Field(_type, "selectedIndex");
            _verticalIndex = AccessTools.Field(_type, "selectedVerticalIndex");
            if (_buttonArray == null || _dictionary == null || _currentButtons == null || _allButtons == null)
                throw new MissingMemberException("PauseMenu layout fields");

            var h = new Harmony(PatchId);
            h.Patch(AccessTools.Method(_type, "RefreshLayout"), postfix: Hook(nameof(RefreshPostfix)));
            h.Patch(AccessTools.Method(_type, "ShowMainMenu", new[] { typeof(int) }),
                prefix: Hook(nameof(ShowMainPrefix)), postfix: Hook(nameof(ShowMainPostfix)));
            h.Patch(AccessTools.Method(_type, "Choose"), prefix: Hook(nameof(ChoosePrefix)));
            var controllerType = AccessTools.TypeByName("scrController");
            var togglePause = controllerType == null ? null : AccessTools.Method(controllerType, "TogglePauseGame");
            if (togglePause != null) h.Patch(togglePause, prefix: Hook(nameof(TogglePausePrefix)));
            _harmony = h;
            return h;
        }

        internal static void ShowOfficial()
        {
            var menu = AccessTools.Property(_type, "instance")?.GetValue(null, null);
            if (menu == null) return;
            var submenuType = AccessTools.TypeByName("PauseMenu+Submenu");
            var show = AccessTools.Method(_type, "Show", new[] { submenuType, typeof(bool) });
            if (show != null) show.Invoke(menu, new[] { Enum.Parse(submenuType, "Main"), (object)false });
        }

        internal static void RestoreCurrent()
        {
            var menu = _type == null ? null : AccessTools.Property(_type, "instance")?.GetValue(null, null);
            if (menu != null) Restore(menu);
        }

        internal static void Uninstall()
        {
            RestoreCurrent();
            _harmony?.UnpatchAll(PatchId);
            _harmony = null;
        }

        private static bool TogglePausePrefix() => LobbyUI.Instance?.IsOpen != true;

        private static HarmonyMethod Hook(string method) => new HarmonyMethod(AccessTools.Method(typeof(LanPauseMenu), method));

        private static bool InLanScope => ReadyGate.IsLanSceneActive || LobbyUI.Instance?.IsOpen == true;

        private static void RefreshPostfix(object __instance)
        {
            if (InLanScope) Configure(__instance);
            else Restore(__instance);
        }

        private static void ShowMainPrefix(object __instance)
        {
            if (InLanScope) Configure(__instance);
            else Restore(__instance);
        }

        private static void ShowMainPostfix(object __instance)
        {
            if (!InLanScope) return;
            Configure(__instance);
            if (_selectedIndex != null) _selectedIndex.SetValue(__instance, 0);
            if (_verticalIndex != null) _verticalIndex.SetValue(__instance, 0);
            AccessTools.Method(_type, "UpdateButtonsContainer")?.Invoke(__instance, null);
        }

        private static void Configure(object menu)
        {
            var dict = _dictionary.GetValue(menu) as IDictionary;
            if (dict == null) return;
            var keep = dict[Enum.Parse(_buttonType, "Continue")] as GeneralPauseButton;
            var exit = dict[Enum.Parse(_buttonType, "Quit")] as GeneralPauseButton;
            if (keep == null || exit == null) return;

            var arrayFieldType = _buttonArray.FieldType.GetElementType();
            var choices = Array.CreateInstance(arrayFieldType, 2);
            choices.SetValue(keep, 0);
            choices.SetValue(exit, 1);
            _originalButtons ??= _buttonArray.GetValue(menu) as Array;
            _buttonArray.SetValue(menu, choices);
            _continueButton = keep;
            _quitButton = exit;
            SetButtonLabel(keep, "继续");
            SetButtonLabel(exit, "退出");

            foreach (DictionaryEntry entry in dict)
            {
                var button = entry.Value as GeneralPauseButton;
                var go = ButtonObject(entry.Value);
                if (go == null) continue;
                Remember(go);
                go.SetActive(ReferenceEquals(button, keep) || ReferenceEquals(button, exit));
            }
            if (_allButtons.GetValue(menu) is IList all)
            {
                foreach (var item in all)
                {
                    var button = item as GeneralPauseButton;
                    var go = ButtonObject(item);
                    if (go == null) continue;
                    Remember(go);
                    go.SetActive(ReferenceEquals(button, keep) || ReferenceEquals(button, exit));
                }
            }
            if (_currentButtons.GetValue(menu) is IList current)
            {
                current.Clear(); current.Add(keep); current.Add(exit);
                SetIndex(keep, 0); SetIndex(exit, 1);
            }
            HideAuxiliaries(menu);
        }

        private static void HideAuxiliaries(object menu)
        {
            foreach (var name in new[] { "pauseButton", "practiceTimeline", "pauseMedals", "pauseLevel", "playerSelect", "settingsMenu", "sbgButton", "blueskyButton", "twitterButton", "youtubeButton", "backButton", "subtitle" })
            {
                var value = AccessTools.Field(_type, name)?.GetValue(menu);
                var component = value as Component;
                var go = component != null ? component.gameObject : value as GameObject;
                if (go == null) continue;
                Remember(go);
                go.SetActive(false);
            }
        }

        private static void Remember(GameObject go)
        {
            int key = go.GetInstanceID();
            if (!_hidden.ContainsKey(key)) _hidden[key] = Tuple.Create(go, go.activeSelf);
        }

        private static void Restore(object menu)
        {
            if (_hidden.Count == 0) return;
            if (_buttonArray != null && menu != null && _originalButtons != null)
                _buttonArray.SetValue(menu, _originalButtons);
            foreach (var pair in _hidden.Values)
                if (pair.Item1 != null) pair.Item1.SetActive(pair.Item2);
            _hidden.Clear();
            _originalButtons = null;
            _continueButton = _quitButton = null;
        }

        private static GameObject ButtonObject(object value)
        {
            if (value is Component component) return component.gameObject;
            if (value is GameObject gameObject) return gameObject;
            return null;
        }

        private static void SetButtonLabel(GeneralPauseButton button, string text)
        {
            if (!(button is Component component)) return;
            var label = AccessTools.Field(button.GetType(), "label")?.GetValue(button) as TMP_Text;
            if (label != null) { label.text = text; return; }
            foreach (var t in component.GetComponentsInChildren<Text>(true)) t.text = text;
        }

        private static void SetIndex(GeneralPauseButton button, int value)
        {
            AccessTools.Field(button.GetType().BaseType, "index")?.SetValue(button, value);
        }

        private static bool ChoosePrefix(object __instance)
        {
            bool lanGame = ReadyGate.IsLanSceneActive;
            bool modUi = LobbyUI.Instance?.IsOpen == true;
            if (!lanGame && !modUi) return true;
            if (_verticalIndex?.GetValue(__instance) is int vertical && vertical != 0) return false;
            if (!(_currentButtons.GetValue(__instance) is IList current) ||
                !(_selectedIndex?.GetValue(__instance) is int index) || index < 0 || index >= current.Count) return false;

            var button = current[index];
            var identity = button == null ? null : AccessTools.Field(button.GetType(), "buttonType")?.GetValue(button)?.ToString();
            if (identity == "Continue")
            {
                if (modUi && !lanGame)
                {
                    var pauseMenu = AccessTools.Property(_type, "instance")?.GetValue(null, null);
                    AccessTools.Method(_type, "Hide")?.Invoke(pauseMenu, null);
                    return false;
                }
                return true;
            }
            if (identity == "Quit")
            {
                if (modUi) LobbyUI.Instance?.ReturnToGameFromPause();
                else if (lanGame) LanRuntime.Instance?.ExitToRoomFromPause();
                return false;
            }
            return false;
        }
    }
}
