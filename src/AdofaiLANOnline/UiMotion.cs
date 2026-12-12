using UnityEngine;

namespace AdofaiLANOnline
{
    /// <summary>统一 Mod 自有界面动画的 easeOutCubic 缓动。</summary>
    internal static class UiMotion
    {
        internal const float Duration = 0.20f;

        internal static float Ease(float progress)
        {
            float t = 1f - Mathf.Clamp01(progress);
            return 1f - t * t * t;
        }
    }
}
