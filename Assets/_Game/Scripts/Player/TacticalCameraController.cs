using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace BreakMyBones
{
    /// <summary>
    /// Top-down tactical camera supporting smooth Zoom In/Out (full map <-> pixel close-up),
    /// right/middle-drag + WASD panning within map bounds, title-screen slow pan, and trauma screenshake.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class TacticalCameraController : MonoBehaviour
    {
        public static TacticalCameraController Instance { get; private set; }

        [Header("Zoom Settings")]
        public float minOrthoSize = 3.6f;
        public float maxOrthoSize = 15.0f;
        public float overviewOrthoSize = 14.5f;
        public float defaultGameplayOrthoSize = 10.5f;
        public float zoomStep = 1.35f;
        public float zoomSmoothTime = 0.11f;

        [Header("Pan Settings")]
        public float keyboardPanSpeed = 14f;
        public Rect worldBounds = new Rect(-19f, -14f, 38f, 28f);

        private Camera _cam;
        private Vector3 _rigPosition;
        private float _targetOrthoSize;
        private float _zoomVelocity;

        private bool _isDragging;
        private Vector3 _dragOriginWorld;

        private float _trauma;
        private bool _titleDriftMode;
        private float _titleDriftPhase;
        private bool _inputLocked;

        public Camera Cam => _cam;
        public float CurrentOrthoSize => _cam != null ? _cam.orthographicSize : defaultGameplayOrthoSize;

        private void Awake()
        {
            Instance = this;
            _cam = GetComponent<Camera>();
            _cam.orthographic = true;
            _rigPosition = new Vector3(0f, 0f, -10f);
            _targetOrthoSize = defaultGameplayOrthoSize;
            _cam.orthographicSize = _targetOrthoSize;
        }

        public void ConfigureBounds(Rect bounds, float fullViewOrthoSize)
        {
            worldBounds = bounds;
            maxOrthoSize = Mathf.Max(8f, fullViewOrthoSize);
            overviewOrthoSize = maxOrthoSize * 0.96f;
            defaultGameplayOrthoSize = Mathf.Clamp(maxOrthoSize * 0.74f, minOrthoSize, maxOrthoSize);
            _targetOrthoSize = Mathf.Clamp(_targetOrthoSize, minOrthoSize, maxOrthoSize);
            ClampRigPosition();
        }

        public void SetTitleDrift(bool active)
        {
            _titleDriftMode = active;
            if (active)
            {
                _targetOrthoSize = Mathf.Clamp(defaultGameplayOrthoSize * 0.85f, minOrthoSize, maxOrthoSize);
            }
        }

        public void SetInputLocked(bool locked)
        {
            _inputLocked = locked;
            if (locked) _isDragging = false;
        }

        public void FocusOverview()
        {
            _rigPosition = new Vector3(worldBounds.center.x, worldBounds.center.y, -10f);
            _targetOrthoSize = overviewOrthoSize;
        }

        public void ToggleOverviewZoom()
        {
            if (Mathf.Abs(_targetOrthoSize - overviewOrthoSize) < 0.6f)
            {
                _targetOrthoSize = Mathf.Clamp(defaultGameplayOrthoSize * 0.65f, minOrthoSize, maxOrthoSize);
            }
            else
            {
                _rigPosition = new Vector3(worldBounds.center.x, worldBounds.center.y, -10f);
                _targetOrthoSize = overviewOrthoSize;
            }
        }

        public void SetTargetZoom(float orthoSize)
        {
            _targetOrthoSize = Mathf.Clamp(orthoSize, minOrthoSize, maxOrthoSize);
        }

        public void AddTrauma(float amount)
        {
            _trauma = Mathf.Clamp01(_trauma + amount);
        }

        private void LateUpdate()
        {
            if (_cam == null) return;

            if (_titleDriftMode)
            {
                _titleDriftPhase += Time.unscaledDeltaTime * 0.28f;
                _rigPosition.x = worldBounds.center.x + Mathf.Sin(_titleDriftPhase) * 3.2f;
                _rigPosition.y = worldBounds.center.y + Mathf.Cos(_titleDriftPhase * 0.7f) * 2.0f;
                _rigPosition.z = -10f;
            }
            else if (!_inputLocked)
            {
                HandleZoomInput();
                HandlePanInput();
            }

            _cam.orthographicSize = Mathf.SmoothDamp(
                _cam.orthographicSize,
                _targetOrthoSize,
                ref _zoomVelocity,
                zoomSmoothTime,
                Mathf.Infinity,
                Time.unscaledDeltaTime);

            ClampRigPosition();

            Vector3 shakeOffset = Vector3.zero;
            if (_trauma > 0.001f)
            {
                float shake = _trauma * _trauma * 0.42f;
                float t = Time.unscaledTime * 38f;
                shakeOffset.x = (Mathf.PerlinNoise(t, 1.3f) * 2f - 1f) * shake;
                shakeOffset.y = (Mathf.PerlinNoise(4.7f, t) * 2f - 1f) * shake;
                _trauma = Mathf.Max(0f, _trauma - Time.unscaledDeltaTime * 2.1f);
            }

            transform.position = _rigPosition + shakeOffset;
        }

        private void HandleZoomInput()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (mouse != null && !overUi)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    float dir = Mathf.Sign(scroll);
                    Vector3 mouseScreen = mouse.position.ReadValue();
                    Vector3 worldBefore = _cam.ScreenToWorldPoint(new Vector3(mouseScreen.x, mouseScreen.y, 10f));

                    float prevTarget = _targetOrthoSize;
                    _targetOrthoSize = Mathf.Clamp(_targetOrthoSize - dir * zoomStep, minOrthoSize, maxOrthoSize);

                    // Subtle zoom-toward-cursor bias when zooming in
                    if (dir > 0f && prevTarget > minOrthoSize + 0.05f)
                    {
                        float ratio = 1f - (_targetOrthoSize / prevTarget);
                        _rigPosition.x += (worldBefore.x - _rigPosition.x) * ratio * 0.45f;
                        _rigPosition.y += (worldBefore.y - _rigPosition.y) * ratio * 0.45f;
                    }
                }
            }

            if (kb != null && kb.tabKey.wasPressedThisFrame)
            {
                ToggleOverviewZoom();
            }
        }

        private void HandlePanInput()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;

            if (mouse != null)
            {
                bool panPressed = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
                bool panJustDown = mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame;

                if (panJustDown && !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()))
                {
                    _isDragging = true;
                    Vector2 mp = mouse.position.ReadValue();
                    _dragOriginWorld = _cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 10f));
                }

                if (!panPressed)
                {
                    _isDragging = false;
                }

                if (_isDragging)
                {
                    Vector2 mp = mouse.position.ReadValue();
                    Vector3 currentWorld = _cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 10f));
                    Vector3 delta = _dragOriginWorld - currentWorld;
                    _rigPosition.x += delta.x;
                    _rigPosition.y += delta.y;
                }
            }

            if (kb != null && !_isDragging)
            {
                Vector2 move = Vector2.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;

                if (move.sqrMagnitude > 0.01f)
                {
                    move.Normalize();
                    float zoomFactor = Mathf.Lerp(0.55f, 1.35f, Mathf.InverseLerp(minOrthoSize, maxOrthoSize, _cam.orthographicSize));
                    _rigPosition.x += move.x * keyboardPanSpeed * zoomFactor * Time.unscaledDeltaTime;
                    _rigPosition.y += move.y * keyboardPanSpeed * zoomFactor * Time.unscaledDeltaTime;
                }
            }
        }

        private void ClampRigPosition()
        {
            float vertExtent = _cam.orthographicSize;
            float horzExtent = vertExtent * _cam.aspect;

            float minX = worldBounds.xMin + horzExtent;
            float maxX = worldBounds.xMax - horzExtent;
            float minY = worldBounds.yMin + vertExtent;
            float maxY = worldBounds.yMax - vertExtent;

            _rigPosition.x = minX > maxX ? worldBounds.center.x : Mathf.Clamp(_rigPosition.x, minX, maxX);
            _rigPosition.y = minY > maxY ? worldBounds.center.y : Mathf.Clamp(_rigPosition.y, minY, maxY);
            _rigPosition.z = -10f;
        }
    }
}
