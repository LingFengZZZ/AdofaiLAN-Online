using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AdofaiLANOnline
{
    /// <summary>游戏内进度上报：每 200ms 把当前谱面进度发给房间。</summary>
    internal static class ProgressSync
    {
        private static readonly PropertyInfo Progress = AccessTools.Property(typeof(scrController), "percentComplete");
        private static readonly PropertyInfo Controller = AccessTools.Property(typeof(scrController), "instance");
        private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(scrController), "instance");
        private static float _next;

        internal static void Reset() => _next = 0f;

        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.2f;

            try
            {
                var controller = (Controller?.GetValue(null) ?? ControllerField?.GetValue(null)) as UnityEngine.Object;
                if (controller != null && Progress?.GetValue(controller) is float progress)
                    RoomService.Instance.SendProgress(Mathf.Clamp01(progress));
            }
            catch (Exception e) { Plugin.Log("进度上报失败: " + e.Message); }
        }
    }
}
