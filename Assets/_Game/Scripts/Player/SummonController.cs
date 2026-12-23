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
        public float spawnJitterRadius = 0.28f;

        private LineRenderer _cursorRing;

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
            if (run == null || run.State != GameRunState.Playing || run.IsUpgradeDraftOpen)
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

            HandleCardHotkeys(worldPos);

            bool inZone = grid.IsValidSummonPosition(worldPos);
            bool hasEnergy = run.CanAffordSelectedCard();
            bool onCooldown = run.IsSummonOnCooldown;

            UpdateCursorRing(worldPos, inZone, hasEnergy, onCooldown, run.SummonCooldownRatio);

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (!onCooldown)
                    TrySummonAt(worldPos, inZone, hasEnergy, immediateFeedbackOnFail: true);
            }
            else if (mouse.leftButton.isPressed && !onCooldown)
            {
                TrySummonAt(worldPos, inZone, hasEnergy, immediateFeedbackOnFail: false);
            }
        }

        private void TrySummonAt(Vector2 worldPos, bool inZone, bool hasEnergy, bool immediateFeedbackOnFail)
        {
            var run = GameRunManager.Instance;
            var grid = BattleGridManager.Instance;
            if (run == null || run.IsSummonOnCooldown) return;
            if (!inZone)
            {
                if (immediateFeedbackOnFail)
                {
                    VfxPoolManager.Instance?.SpawnFloatingText(worldPos, "Summon on Outer Ring!", GamePalette.BloodCrimson, 0.85f);
                    grid.FlashSummonBoundaryRing();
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

            run.TrySummonSkeletonAt(spawnPos);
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

        private void UpdateCursorRing(Vector2 worldPos, bool inZone, bool hasEnergy, bool onCooldown, float cooldownRatio)
        {
            if (_cursorRing == null) return;
            _cursorRing.enabled = true;
            _cursorRing.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);

            float scale = (onCooldown && inZone && hasEnergy)
                ? Mathf.Lerp(0.62f, 1.0f, 1f - cooldownRatio)
                : 1f + Mathf.Sin(Time.unscaledTime * 7f) * 0.07f;
            _cursorRing.transform.localScale = Vector3.one * scale;

            Color c;
            if (!inZone)
                c = GamePalette.WithAlpha(GamePalette.BloodCrimson, 0.55f);
            else if (!hasEnergy)
                c = GamePalette.WithAlpha(GamePalette.TextMuted, 0.50f);
            else if (onCooldown)
                c = GamePalette.WithAlpha(GamePalette.AmberGold, 0.50f);
            else
            {
                Color accent = GameRunManager.Instance != null
                    ? GameRunManager.Instance.GetCardInfo(GameRunManager.Instance.SelectedCardIndex).AccentColor
                    : GamePalette.NecroCyan;
                c = GamePalette.WithAlpha(accent, 0.90f);
            }

            _cursorRing.startColor = c;
            _cursorRing.endColor = c;
        }

        private void HandleCardHotkeys(Vector2 cursorWorldPos)
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame)
                TrySelectCardHotkey(0, cursorWorldPos);
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame)
                TrySelectCardHotkey(1, cursorWorldPos);
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame)
                TrySelectCardHotkey(2, cursorWorldPos);
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame)
                TrySelectCardHotkey(3, cursorWorldPos);
            else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame)
                TrySelectCardHotkey(4, cursorWorldPos);
        }

        private void TrySelectCardHotkey(int idx, Vector2 cursorWorldPos)
        {
            var run = GameRunManager.Instance;
            if (run == null) return;

            ProceduralSfx.Instance?.PlayUiClick();
            if (!run.SelectSkeletonCard(idx))
            {
                VfxPoolManager.Instance?.SpawnFloatingText(cursorWorldPos, "Unlock in Skill Tree!", GamePalette.AmberGold, 0.85f);
            }
        }
    }
}
