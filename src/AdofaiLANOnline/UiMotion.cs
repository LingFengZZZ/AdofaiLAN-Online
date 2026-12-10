using UnityEngine;

namespace AdofaiLANOnline
{
    /// <summary>统一 Mod 自有界面动画的非线性缓动，风格贴近游戏原版转场。</summary>
    internal static class UiMotion
    {
        internal static float Ease(float progress)
        {
            float t = Mathf.Clamp01(progress);
            if (t < 0.5f) return 16f * t * t * t * t * t;
            float inverse = -2f * t + 2f;
            return 1f - inverse * inverse * inverse * inverse * inverse / 2f;
        }
    }
}
