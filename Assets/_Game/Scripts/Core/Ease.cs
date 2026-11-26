using System;
using System.Collections;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Lightweight zero-dependency easing & coroutine tween helper.
    /// Defaults to unscaled time so UI and milestone moments animate smoothly even while paused.
    /// </summary>
    public static class Ease
    {
        public static float OutCubic(float t)
        {
            float f = 1f - Mathf.Clamp01(t);
            return 1f - f * f * f;
        }

        public static float OutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float tm1 = t - 1f;
            return 1f + c3 * tm1 * tm1 * tm1 + c1 * tm1 * tm1;
        }

        public static float InOutSine(float t)
        {
            return -(Mathf.Cos(Mathf.PI * Mathf.Clamp01(t)) - 1f) * 0.5f;
        }

        public static IEnumerator Tween(float duration, Action<float> apply, Func<float, float> curve = null, bool unscaled = true, Action onComplete = null)
        {
            if (duration <= 0.0001f)
            {
                apply?.Invoke(1f);
                onComplete?.Invoke();
                yield break;
            }

            curve ??= OutCubic;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float dt = unscaled ? Time.unscaledDeltaTime : Time.deltaTime;
                elapsed += dt;
                float normalized = Mathf.Clamp01(elapsed / duration);
                apply?.Invoke(curve(normalized));
                yield return null;
            }

            apply?.Invoke(1f);
            onComplete?.Invoke();
        }
    }
}
