using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace BreakMyBones
{
    /// <summary>
    /// Handles Necromancer summoning on the outer safe perimeter:
    /// - Single click OR hold-and-drag brush spawning while energy lasts.
    /// - World-space spectral cursor indicator showing valid vs invalid summon zones.
    /// </summary>
    public class SummonController : MonoBehaviour
    {
        public static SummonController Instance { get; private set; }

        [Header("Brush Summon Settings")]
        public float baseSpawnInterval = 0.09f;
        public float spawnJitterRadius = 0.28f;

        private LineRenderer _cursorRing;
        private float _spawnCooldownTimer;

        private void Awake()
        {
            Instance = this;
            BuildCursorRing();
        }

        public void SetCursorVisible(bool visible)
        {
            if (_cursorRing != null)
                _cursorRing.enabled = visible;
        }

        private void Update()
        {
            var run = GameRunManager.Instance;
            if (run == null || run.State != GameRunState.Playing)
            {
                SetCursorVisible(false);
                return;
            }

            var camCtrl = TacticalCameraController.Instance;
            var grid = BattleGridManager.Instance;
            var mouse = Mouse.current;
            if (camCtrl == null || grid == null || mouse == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (overUi)
            {
                SetCursorVisible(false);
                return;
            }

            Vector2 mp = mouse.position.ReadValue();
            Vector3 world3 = camCtrl.Cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 10f));
            Vector2 worldPos = new Vector2(world3.x, world3.y);

            bool inZone = grid.IsValidSummonPosition(worldPos);
            bool hasEnergy = run.CanAffordSummon();

            UpdateCursorRing(worldPos, inZone, hasEnergy);

            if (_spawnCooldownTimer > 0f)
                _spawnCooldownTimer -= Time.deltaTime;

            if (mouse.leftButton.wasPressedThisFrame)
            {
                TrySummonAt(worldPos, inZone, hasEnergy, immediateFeedbackOnFail: true);
            }
            else if (mouse.leftButton.isPressed && _spawnCooldownTimer <= 0f)
            {
                TrySummonAt(worldPos, inZone, hasEnergy, immediateFeedbackOnFail: false);
            }
        }

        private void TrySummonAt(Vector2 worldPos, bool inZone, bool hasEnergy, bool immediateFeedbackOnFail)
        {
            var run = GameRunManager.Instance;
            var grid = BattleGridManager.Instance;
            if (!inZone)
            {
                if (immediateFeedbackOnFail)
                {
                    VfxPoolManager.Instance?.SpawnFloatingText(worldPos, "Summon on Outer Ring!", GamePalette.BloodCrimson, 0.85f);
                }
                return;
            }

            if (!hasEnergy)
            {
                if (immediateFeedbackOnFail)
                {
                    VfxPoolManager.Instance?.SpawnFloatingText(worldPos, "Out of Energy!", GamePalette.AmberGold, 0.85f);
                }
                return;
            }

            Vector2 jitter = Random.insideUnitCircle * spawnJitterRadius;
            Vector2 spawnPos = worldPos + jitter;
            if (!grid.IsValidSummonPosition(spawnPos))
                spawnPos = worldPos;

            if (run.TrySummonSkeletonAt(spawnPos))
            {
                float speedBonus = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.SummonRateMultiplier : 1f;
                _spawnCooldownTimer = baseSpawnInterval / Mathf.Max(0.5f, speedBonus);
            }
        }

        private void BuildCursorRing()
        {
            var go = new GameObject("SummonCursorRing");
            go.transform.SetParent(transform, false);
            _cursorRing = go.AddComponent<LineRenderer>();
            _cursorRing.useWorldSpace = false;
            _cursorRing.loop = true;
            _cursorRing.startWidth = 0.06f;
            _cursorRing.endWidth = 0.06f;
            _cursorRing.material = new Material(Shader.Find("Sprites/Default"));
            _cursorRing.sortingLayerName = "VFX";
            _cursorRing.sortingOrder = 30;

            const int segments = 24;
            _cursorRing.positionCount = segments;
            for (int i = 0; i < segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                _cursorRing.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.45f, Mathf.Sin(a) * 0.45f, 0f));
            }
            _cursorRing.enabled = false;
        }

        private void UpdateCursorRing(Vector2 worldPos, bool inZone, bool hasEnergy)
        {
            if (_cursorRing == null) return;
            _cursorRing.enabled = true;
            _cursorRing.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);

            float pulse = 1f + Mathf.Sin(Time.unscaledTime * 7f) * 0.07f;
            _cursorRing.transform.localScale = Vector3.one * pulse;

            Color c;
            if (!inZone)
                c = GamePalette.WithAlpha(GamePalette.BloodCrimson, 0.55f);
            else if (!hasEnergy)
                c = GamePalette.WithAlpha(GamePalette.TextMuted, 0.50f);
            else
                c = GamePalette.WithAlpha(GamePalette.NecroCyan, 0.85f);

            _cursorRing.startColor = c;
            _cursorRing.endColor = c;
        }
    }
}
