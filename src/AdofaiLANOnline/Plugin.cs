using System;
using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;
using UnityModManagerNet;
using ModEntry = UnityModManagerNet.UnityModManager.ModEntry;

namespace AdofaiLANOnline
{
    public static class Plugin
    {
        internal static ModEntry Entry;

        public static bool Setup(ModEntry entry)
        {
            Entry = entry;
            entry.OnToggle = (e, v) => true;
            ModSettings.Initialize();
            entry.OnGUI = ModSettings.Draw;

            var harmony = new Harmony("adofai.lan.online");
            try
            {
                LobbyPortal.Install(harmony);
            }
            catch (Exception e)
            {
                Log("关卡入口补丁安装失败: " + e);
            }

            var go = new GameObject("AdofaiLANOnline");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<LanRuntime>();
            go.AddComponent<LobbyUI>();
            if (UiTour.Enabled) go.AddComponent<UiTour>();
            Log("AdofaiLANOnline 已加载：通过原版选关方块进入联机大厅");
            return true;
        }

        internal static void Log(string s)
        {
            try { Entry?.Logger.Log(s); } catch { }
        }
    }
}
