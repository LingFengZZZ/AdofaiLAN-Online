using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace AdofaiLANOnline
{
    /// <summary>在白色水晶左侧放置原版地砖，并接入游戏的选关落点回调。</summary>
    internal static class LobbyPortal
    {
        internal const string CustomWorld = "AdofaiLANOnline";

        // scnLevelSelect 的世界格坐标。入口在白水晶左边一格，正上方是原版步道。
        private static readonly Vector2 EntryPosition = new Vector2(-1f, -3f);
        private static readonly Vector2 TemplatePosition = new Vector2(-1f, -2f);
        private static Type _islandType;
        private static Type _tileType;
        private static Type _floorType;
        private static Type _effectType;
        private static Type _portalParticlesType;
        private static Type _phaseControlType;
        private static MethodInfo _getFloorAtPosition;
        private static MethodInfo _spawnPortalParticles;
        private static object _pendingIsland;
        private static Component _pendingFloor;
        private static Component _entryTile;
        private static bool _patchesInstalled;
        private static float _retryAt;
        private static string _lastRegistrationProblem;

        private const BindingFlags PatchFlags = BindingFlags.Static | BindingFlags.NonPublic;

        internal static void Install(Harmony harmony)
        {
            if (_patchesInstalled) return;

            _islandType = AccessTools.TypeByName("LevelSelectIsland");
            _tileType = AccessTools.TypeByName("WorldSelectorTile");
            _floorType = AccessTools.TypeByName("scrFloor");
            _effectType = AccessTools.TypeByName("ffxPlusBase");
            _portalParticlesType = AccessTools.TypeByName("scrPortalParticles");
            _phaseControlType = AccessTools.TypeByName("scrShowOnlyInPhase");
            _spawnPortalParticles = _floorType == null ? null : AccessTools.Method(_floorType, "SpawnPortalParticles", Type.EmptyTypes);
            var utilsType = AccessTools.TypeByName("RDUtils");
            _getFloorAtPosition = utilsType == null ? null : AccessTools.Method(utilsType, "GetFloorAtPosition", new[] { typeof(Vector2) });
            if (_islandType == null || _tileType == null || _floorType == null || _effectType == null ||
                _getFloorAtPosition == null || _spawnPortalParticles == null || _portalParticlesType == null || _phaseControlType == null)
            {
                Plugin.Log("找不到原版地砖查询、选关组件或传送门特效接口");
                return;
            }

            var selectWorld = AccessTools.Method(_islandType, "SelectWorld");
            var awake = AccessTools.Method(_tileType, "Awake");
            if (selectWorld == null || awake == null)
            {
                Plugin.Log("原版入口方法未找到：SelectWorld / WorldSelectorTile.Awake");
                return;
            }

            harmony.Patch(selectWorld, prefix: new HarmonyMethod(typeof(LobbyPortal).GetMethod(nameof(SelectWorldPrefix), PatchFlags)));
            harmony.Patch(awake, prefix: new HarmonyMethod(typeof(LobbyPortal).GetMethod(nameof(TileAwakePrefix), PatchFlags)));
            _patchesInstalled = true;
            Plugin.Log("已接入原版 WorldSelectorTile -> LevelSelectIsland.SelectWorld 入口");
        }

        // Only try to register once the original scene's floors exist.
        internal static void Tick()
        {
            if (!_patchesInstalled || _entryTile != null || Time.unscaledTime < _retryAt) return;
            if (SceneManager.GetActiveScene().name != "scnLevelSelect") return;
            var select = CurrentLevelSelect;
            if (select == null) return;

            _retryAt = Time.unscaledTime + 1f;
            TryCreateNativeEntryTile(select);
        }

        private static readonly Type LevelSelectType = AccessTools.TypeByName("scnLevelSelect");
        private static readonly PropertyInfo LevelSelectInstance = AccessTools.Property(LevelSelectType, "instance");
        private static readonly PropertyInfo MenuPhase = AccessTools.Property(LevelSelectType, "menuPhase");
        internal static readonly PropertyInfo Responsive = AccessTools.Property(LevelSelectType, "responsive");
        internal static Component CurrentLevelSelect => LevelSelectInstance?.GetValue(null, null) as Component;

        private const int LevelSelectPhase = 1;

        private static bool IsSelecting(Component select) =>
            select != null && MenuPhase?.GetValue(select) is int phase && phase == LevelSelectPhase;

        private static bool TryCreateNativeEntryTile(Component selectInstance)
        {
            try
            {
                object mainIsland = null;

                // 正式入口：选关控制器持有的 IslandType -> LevelSelectIsland 字典。
                var islands = AccessTools.Field(LevelSelectType, "islands")?.GetValue(selectInstance) as System.Collections.IDictionary;
                if (islands != null)
                {
                    object fallbackIsland = null;
                    foreach (System.Collections.DictionaryEntry item in islands)
                    {
                        var candidate = item.Value;
                        if (candidate == null) continue;
                        fallbackIsland ??= candidate;
                        if (string.Equals(item.Key?.ToString(), "Main", StringComparison.Ordinal))
                        {
                            mainIsland = candidate;
                            break;
                        }
                    }
                    // 个别版本仅把当前展示岛放入字典，仍可将它作为 SelectWorld 接口宿主。
                    if (mainIsland == null) mainIsland = fallbackIsland;
                }

                // 回退：包含 inactive 的场景对象；优先 Main，否则取当前场景内任一岛屿作原版接口宿主。
                if (mainIsland == null)
                {
                    object fallbackIsland = null;
                    var allIslands = Resources.FindObjectsOfTypeAll(_islandType);
                    foreach (var island in allIslands)
                    {
                        var component = island as Component;
                        if (component == null || !component.gameObject.scene.IsValid()) continue;
                        fallbackIsland ??= island;
                        var kind = AccessTools.Field(_islandType, "islandType")?.GetValue(island)?.ToString();
                        if (string.Equals(kind, "Main", StringComparison.Ordinal))
                        {
                            mainIsland = island;
                            break;
                        }
                    }
                    if (mainIsland == null) mainIsland = fallbackIsland;
                }

                if (mainIsland == null)
                    return ReportRegistrationProblem("选关岛屿尚未就绪");

                if (FloorAt(EntryPosition) != null)
                    return ReportRegistrationProblem($"联机入口位置 {EntryPosition} 已被其他地砖占用");

                var source = FloorAt(TemplatePosition);
                if (source == null || source.GetComponent(_effectType) != null ||
                    (bool)AccessTools.Field(_floorType, "isportal").GetValue(source) ||
                    !(bool)AccessTools.Field(_floorType, "isLandable").GetValue(source))
                {
                    return ReportRegistrationProblem($"原版地砖模板 {TemplatePosition} 尚不可用");
                }

                var position = new Vector3(EntryPosition.x, EntryPosition.y, source.transform.position.z);
                var entry = UObject.Instantiate(source.gameObject, position, source.transform.rotation, source.transform.parent);
                try
                {
                    entry.name = "AdofaiLANOnline_Entrance";
                    var label = AddLabel(entry.transform);
                    _pendingIsland = mainIsland;
                    _pendingFloor = entry.GetComponent(_floorType);
                    if (entry.GetComponentInChildren(_portalParticlesType, true) == null)
                        _spawnPortalParticles.Invoke(_pendingFloor, null);
                    AttachPhaseControl(entry, label, IsSelecting(selectInstance));
                    _entryTile = entry.AddComponent(_tileType);
                    if (_entryTile == null)
                        throw new InvalidOperationException("无法添加 WorldSelectorTile 组件");
                }
                catch
                {
                    entry.SetActive(false);
                    UObject.Destroy(entry);
                    throw;
                }
                finally
                {
                    _pendingIsland = null;
                    _pendingFloor = null;
                }

                _lastRegistrationProblem = null;
                Plugin.Log($"已在白色水晶左侧添加带原版光圈的联机传送门 {position}");
                return true;
            }
            catch (Exception e)
            {
                return ReportRegistrationProblem("注册原版联机格失败: " + e);
            }
        }

        private static Component FloorAt(Vector2 position)
        {
            return _getFloorAtPosition.Invoke(null, new object[] { position }) as Component;
        }

        private static TMP_Text AddLabel(Transform tile)
        {
            var label = new GameObject("LAN Label", typeof(RectTransform));
            label.transform.SetParent(tile, false);
            label.transform.localPosition = new Vector3(0f, -0.78f, -0.1f);
            var text = label.AddComponent<TextMeshPro>();
            text.rectTransform.sizeDelta = new Vector2(3f, 0.8f);
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 4f;
            text.text = "LAN";
            return text;
        }

        private static void AttachPhaseControl(GameObject entry, TMP_Text label, bool visible)
        {
            // The game's Awake reads imageList, so configure all lists before enabling this object.
            var host = new GameObject("Level Select Visibility");
            host.SetActive(false);
            host.transform.SetParent(entry.transform, false);
            var phaseControl = host.AddComponent(_phaseControlType);
            var sprites = new List<SpriteRenderer>(entry.GetComponentsInChildren<SpriteRenderer>());
            AccessTools.Field(_phaseControlType, "activephase").SetValue(phaseControl, LevelSelectPhase);
            AccessTools.Field(_phaseControlType, "spriteList").SetValue(phaseControl, sprites);
            AccessTools.Field(_phaseControlType, "textList").SetValue(phaseControl, new List<Text>());
            AccessTools.Field(_phaseControlType, "TMPList").SetValue(phaseControl, new List<TMP_Text> { label });
            AccessTools.Field(_phaseControlType, "goList").SetValue(phaseControl, new List<GameObject>());
            AccessTools.Field(_phaseControlType, "imageList").SetValue(phaseControl, new List<Image>());

            // Match the current phase from the first rendered frame, then let the game animate each change.
            if (!visible)
            {
                foreach (var sprite in sprites)
                {
                    var color = sprite.color;
                    color.a = 0f;
                    sprite.color = color;
                }
                label.alpha = 0f;
                AccessTools.Field(_phaseControlType, "isVisible").SetValue(phaseControl, false);
            }
            host.SetActive(true);
        }

        private static bool ReportRegistrationProblem(string message)
        {
            if (message != _lastRegistrationProblem)
            {
                _lastRegistrationProblem = message;
                Plugin.Log(message);
            }
            return false;
        }
    
        // Awake 注册踩格入口。图标由传送门特效预制体绘制。
        private static void TileAwakePrefix(object __instance)
        {
            if (_pendingFloor == null || !(__instance is Component entryEffect) ||
                entryEffect.gameObject != _pendingFloor.gameObject) return;

            AccessTools.Field(_tileType, "world").SetValue(__instance, CustomWorld);
            AccessTools.Field(_tileType, "speedTrial").SetValue(__instance, false);
            AccessTools.Field(_tileType, "island").SetValue(__instance, _pendingIsland);
            AccessTools.Field(_tileType, "levelIcon").SetValue(__instance, null);
            AccessTools.Field(_tileType, "worldToRequireClearing").SetValue(__instance, "");
            AccessTools.Field(_effectType, "floor").SetValue(__instance, _pendingFloor);
        }

        /// <summary>原版 WorldSelectorTile.StartEffect 会调用此官方 SelectWorld 接口。</summary>
        private static bool SelectWorldPrefix(string world)
        {
            if (!string.Equals(world, CustomWorld, StringComparison.Ordinal)) return true;

            if (IsSelecting(CurrentLevelSelect)) LobbyUI.Instance?.EnterFromPortal();
            return false; // 只截获联机格；所有原版世界仍按游戏逻辑运行
        }
    }
}
