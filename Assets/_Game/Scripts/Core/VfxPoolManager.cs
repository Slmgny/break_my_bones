using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Pool;

namespace BreakMyBones
{
    /// <summary>
    /// Pooled particle bursts and world-space floating text using UnityEngine.Pool.ObjectPool (zero runtime Instantiate churn).
    /// </summary>
    public class VfxPoolManager : MonoBehaviour
    {
        public static VfxPoolManager Instance { get; private set; }

        private ParticleSystem _sharedSparkEmitter;
        private ObjectPool<TextMeshPro> _floatingTextPool;
        private Transform _poolRoot;

        private void Awake()
        {
            Instance = this;
            _poolRoot = new GameObject("PooledVFX").transform;
            _poolRoot.SetParent(transform, false);

            BuildSharedParticleSystem();

            _floatingTextPool = new ObjectPool<TextMeshPro>(
                CreateFloatingText,
                txt => txt.gameObject.SetActive(true),
                txt => txt.gameObject.SetActive(false),
                txt => { if (txt != null) Destroy(txt.gameObject); },
                false,
                24,
                96);
        }

        public void PlayImpactSparks(Vector2 pos, Color color, int count = 7)
        {
            if (_sharedSparkEmitter == null) return;
            var emitParams = new ParticleSystem.EmitParams
            {
                position = new Vector3(pos.x, pos.y + 0.35f, 0f),
                startColor = color,
                applyShapeToPosition = true
            };

            for (int i = 0; i < count; i++)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                float spd = Random.Range(1.4f, 3.8f);
                emitParams.velocity = new Vector3(Mathf.Cos(angle) * spd, Mathf.Sin(angle) * spd + 0.8f, 0f);
                emitParams.startSize = Random.Range(0.09f, 0.19f);
                emitParams.startLifetime = Random.Range(0.24f, 0.45f);
                _sharedSparkEmitter.Emit(emitParams, 1);
            }
        }

        public void PlaySummonBurst(Vector2 pos, bool isElite = false)
        {
            Color col = isElite ? GamePalette.SoulViolet : GamePalette.NecroCyan;
            PlayImpactSparks(pos - new Vector2(0f, 0.25f), col, isElite ? 14 : 9);
        }

        public void SpawnFloatingText(Vector2 worldPos, string content, Color color, float scale = 1f)
        {
            if (_floatingTextPool == null) return;
            var txt = _floatingTextPool.Get();
            txt.text = content;
            txt.color = color;
            txt.transform.position = new Vector3(worldPos.x + Random.Range(-0.18f, 0.18f), worldPos.y + 0.65f, 0f);
            txt.transform.localScale = Vector3.one * (0.6f * scale);
            StartCoroutine(AnimateFloatingText(txt, scale));
        }

        private IEnumerator AnimateFloatingText(TextMeshPro txt, float targetScale)
        {
            Vector3 startPos = txt.transform.position;
            Color baseCol = txt.color;
            const float duration = 0.65f;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float pop = t < 0.25f ? Mathf.Lerp(0.6f, 1.15f, Ease.OutBack(t / 0.25f)) : Mathf.Lerp(1.15f, 0.92f, (t - 0.25f) / 0.75f);
                txt.transform.localScale = Vector3.one * (pop * targetScale);
                txt.transform.position = startPos + new Vector3(0f, Ease.OutCubic(t) * 0.85f, 0f);

                float alpha = t < 0.6f ? 1f : 1f - ((t - 0.6f) / 0.4f);
                txt.color = new Color(baseCol.r, baseCol.g, baseCol.b, alpha);
                yield return null;
            }

            if (txt != null && txt.gameObject.activeSelf)
                _floatingTextPool.Release(txt);
        }

        private void BuildSharedParticleSystem()
        {
            var go = new GameObject("SharedPixelParticleEmitter");
            go.transform.SetParent(_poolRoot, false);
            _sharedSparkEmitter = go.AddComponent<ParticleSystem>();

            var main = _sharedSparkEmitter.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0.65f;
            main.maxParticles = 600;

            var emission = _sharedSparkEmitter.emission;
            emission.enabled = false;

            var shape = _sharedSparkEmitter.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.12f;

            var sizeOverLife = _sharedSparkEmitter.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.material = new Material(Shader.Find("Sprites/Default"));
            psr.sortingLayerName = "VFX";
            psr.sortingOrder = 25;
        }

        private TextMeshPro CreateFloatingText()
        {
            var go = new GameObject("FloatingText");
            go.transform.SetParent(_poolRoot, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.fontSize = 3.4f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.sortingLayerID = SortingLayer.NameToID("VFX");
            tmp.sortingOrder = 40;
            tmp.outlineWidth = 0.22f;
            tmp.outlineColor = new Color32(14, 18, 26, 240);
            return tmp;
        }
    }
}
