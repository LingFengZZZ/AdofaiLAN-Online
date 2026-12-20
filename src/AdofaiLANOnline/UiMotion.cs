using UnityEngine;

namespace AdofaiLANOnline
{
    /// <summary>大厅原有的对称五次缓入缓出。</summary>
    internal static class UiMotion
    {
        internal const float Duration = 0.22f;

        internal static float Ease(float progress)
        {
            float t = Mathf.Clamp01(progress);
            if (t < 0.5f) return 16f * t * t * t * t * t;
            float inverse = -2f * t + 2f;
            return 1f - inverse * inverse * inverse * inverse * inverse / 2f;
        }
    }
}
