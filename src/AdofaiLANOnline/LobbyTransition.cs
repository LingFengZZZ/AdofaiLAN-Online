using System;
using System.Collections;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal static class LobbyTransition
    {
        internal const int LobbyOrder = 30000;
        private const string MenuScene = "scnLevelSelect";
        private const float Timeout = 8f;
        private static readonly Type UiType = AccessTools.TypeByName("scrUIController");
        private static readonly Type LoaderType = AccessTools.TypeByName("scrLoader");
        private static readonly Type DirectionType = AccessTools.TypeByName("WipeDirection");

        internal static IEnumerator Enter(LobbyUI lobby, Component menu)
        {
            var ui = GetInstance(UiType);
            var panel = GetPanel(ui);
            var wipeToBlack = DirectionType == null || ui == null ? null : AccessTools.Method(UiType, "WipeToBlack", new[] { DirectionType, typeof(Action), typeof(Action) });
            var wipeFromBlack = ui == null ? null : AccessTools.Method(UiType, "WipeFromBlack", new[] { typeof(bool) });
            var resetWipe = ui == null ? null : AccessTools.Method(UiType, "SetToTransparent", Type.EmptyTypes);
            if (panel == null || wipeToBlack == null || wipeFromBlack == null || resetWipe == null)
            {
                lobby.EndTransition();
                Plugin.Log("原版大厅转场接口未就绪");
                yield break;
            }

            var canvas = panel.GetComponentInParent<Canvas>(true).rootCanvas;
            int originalOrder = canvas.sortingOrder;
            bool covered = false;
            bool cancelled = false;
            bool opened = false;
            try
            {
                canvas.sortingOrder = LobbyOrder + 1;
                LobbyPortal.Responsive.SetValue(menu, false);
                var direction = Enum.Parse(DirectionType, "StartsFromRight");
                bool started = Invoke(() => wipeToBlack.Invoke(ui, new object[]
                {
                    direction, (Action)(() => covered = true), (Action)(() => cancelled = true)
                }));
                if (!started) yield break;

                // 等待原版 DOTween 回调结束，再从黑幕后揭开大厅。
                float deadline = Time.realtimeSinceStartup + Timeout;
                while (!covered && !cancelled && Time.realtimeSinceStartup < deadline) yield return null;
                if (!covered || menu == null) yield break;
                if (!Invoke(lobby.OpenBehindWipe)) yield break;
                if (!Invoke(() => wipeFromBlack.Invoke(ui, new object[] { true }))) yield break;

                deadline = Time.realtimeSinceStartup + Timeout;
                while (panel != null && panel.gameObject.activeInHierarchy && Time.realtimeSinceStartup < deadline)
                    yield return null;
                opened = panel != null && !panel.gameObject.activeInHierarchy;
                if (opened) Plugin.Log("原版黑屏转场完成，已进入联机大厅");
            }
            finally
            {
                if (canvas != null) canvas.sortingOrder = originalOrder;
                if (!opened)
                {
                    lobby.HideBehindWipe();
                    if (menu != null) LobbyPortal.Responsive.SetValue(menu, true);
                    if (ui != null && covered) Invoke(() => resetWipe.Invoke(ui, null));
                }
                lobby.EndTransition();
            }
        }

        internal static IEnumerator Return(LobbyUI lobby)
        {
            var loader = GetInstance(LoaderType);
            var panel = GetPanel(loader);
            var loadScene = DirectionType == null || loader == null ? null : AccessTools.Method(LoaderType, "LoadSceneWithTransition", new[] { DirectionType, typeof(string) });
            if (panel == null || loadScene == null)
            {
                lobby.EndTransition();
                Plugin.Log("原版选关加载器尚未就绪");
                yield break;
            }

            var canvas = panel.GetComponentInParent<Canvas>(true).rootCanvas;
            int originalOrder = canvas.sortingOrder;
            bool reloaded = false;
            void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.name != MenuScene) return;
                lobby.HideBehindWipe();
                reloaded = true;
                Plugin.Log("已通过原版加载器重载选关界面");
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            try
            {
                canvas.sortingOrder = LobbyOrder + 1;
                var direction = Enum.Parse(DirectionType, "StartsFromLeft");
                if (!Invoke(() => loadScene.Invoke(loader, new[] { direction, MenuScene }))) yield break;
                float deadline = Time.realtimeSinceStartup + Timeout;
                while (!reloaded && loader != null && Time.realtimeSinceStartup < deadline) yield return null;
                if (!reloaded) Plugin.Log("等待选关场景重载超时");
            }
            finally
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                if (canvas != null) canvas.sortingOrder = originalOrder;
                lobby.EndTransition();
            }
        }

        private static Component GetInstance(Type type)
        {
            return type == null ? null : AccessTools.Property(type, "instance")?.GetValue(null, null) as Component;
        }

        private static Image GetPanel(Component controller)
        {
            if (controller == null) return null;
            var panel = AccessTools.Field(controller.GetType(), "transitionPanel")?.GetValue(controller) as Image;
            return panel != null && panel.GetComponentInParent<Canvas>(true) != null ? panel : null;
        }

        private static bool Invoke(Action action)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log("原版联机转场失败：" + e.GetBaseException());
                return false;
            }
        }
    }
}
