using UnityEngine;
using UnityEngine.SceneManagement;
using Crystalforge.Gameplay.Map;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.CameraSystem
{
    /// <summary>
    /// Smooth, Inspector-configurable gameplay camera controller providing:
    /// - Zoom In / Zoom Out (mouse wheel, +/- keys, or HUD/API calls), clamped safely to [minFov, maxFov]
    ///   (or [minOrthoSize, maxOrthoSize] for orthographic cameras).
    /// - Left / Right horizontal pan (Left/Right Arrow keys, middle-mouse drag, or HUD/API calls),
    ///   clamped cleanly within ArenaGrid horizontal bounds.
    /// - Fully compatible with isometric TowerPlacementController raycasts and pause states.
    /// - Auto-attaches to Camera.main on gameplay scenes with an ArenaGrid so all 9 maps support it cleanly.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class GameplayCameraController : MonoBehaviour
    {
        public static GameplayCameraController Instance { get; private set; }

        [Header("Zoom Settings (Inspector-Configurable)")]
        [SerializeField] private bool enableZoom = true;
        [Min(15f)] [SerializeField] private float minFov = 32f;
        [Min(25f)] [SerializeField] private float maxFov = 68f;
        [Min(1f)] [SerializeField] private float zoomScrollSpeed = 10f;
        [Min(1f)] [SerializeField] private float zoomButtonStep = 5f;
        [Min(1f)] [SerializeField] private float zoomSmoothSpeed = 10f;

        [Header("Orthographic Zoom Fallback")]
        [Min(2f)] [SerializeField] private float minOrthoSize = 6f;
        [Min(5f)] [SerializeField] private float maxOrthoSize = 22f;

        [Header("Horizontal Pan Settings (Left / Right)")]
        [SerializeField] private bool enableHorizontalPan = true;
        [Min(1f)] [SerializeField] private float keyPanSpeed = 16f;
        [Min(0.01f)] [SerializeField] private float dragPanSensitivity = 0.045f;
        [Min(1f)] [SerializeField] private float panButtonStep = 4.5f;
        [Min(1f)] [SerializeField] private float panSmoothSpeed = 10f;
        [SerializeField] private bool autoBoundsFromArenaGrid = true;
        [SerializeField] private float minPanX = -14f;
        [SerializeField] private float maxPanX = 14f;

        private Camera targetCamera;
        private Vector3 initialPosition;
        private float initialFov;
        private float initialOrthoSize;
        private float targetPanX;
        private float targetFov;
        private float targetOrthoSize;
        private bool isMiddleDragging;
        private Vector2 lastDragMousePos;

        public Camera ControlledCamera => targetCamera;
        public float CurrentPanX => transform.position.x;
        public float TargetPanX => targetPanX;
        public float MinPanX => minPanX;
        public float MaxPanX => maxPanX;
        public float CurrentZoomValue => targetCamera != null && targetCamera.orthographic ? targetCamera.orthographicSize : (targetCamera != null ? targetCamera.fieldOfView : targetFov);
        public float TargetZoomValue => targetCamera != null && targetCamera.orthographic ? targetOrthoSize : targetFov;
        public float MinZoomValue => targetCamera != null && targetCamera.orthographic ? minOrthoSize : minFov;
        public float MaxZoomValue => targetCamera != null && targetCamera.orthographic ? maxOrthoSize : maxFov;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RegisterSceneAutoAttach()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            TryAttachToActiveGameplayScene();
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryAttachToActiveGameplayScene();
        }

        private static void TryAttachToActiveGameplayScene()
        {
            ArenaGrid grid = FindAnyObjectByType<ArenaGrid>();
            if (grid == null) return;

            Camera mainCam = Camera.main;
            if (mainCam == null) return;

            if (mainCam.GetComponent<GameplayCameraController>() == null)
            {
                mainCam.gameObject.AddComponent<GameplayCameraController>();
            }
        }

        private void Awake()
        {
            Instance = this;
            targetCamera = GetComponent<Camera>();
            initialPosition = transform.position;
            initialFov = targetCamera != null ? targetCamera.fieldOfView : 48f;
            initialOrthoSize = targetCamera != null ? targetCamera.orthographicSize : 12f;

            minFov = Mathf.Clamp(minFov, 15f, initialFov);
            maxFov = Mathf.Max(maxFov, initialFov + 10f);
            targetFov = Mathf.Clamp(initialFov, minFov, maxFov);
            targetOrthoSize = Mathf.Clamp(initialOrthoSize, minOrthoSize, maxOrthoSize);
            targetPanX = initialPosition.x;

            ComputeAutoBoundsIfEnabled();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void ComputeAutoBoundsIfEnabled()
        {
            if (!autoBoundsFromArenaGrid) return;
            ArenaGrid grid = FindAnyObjectByType<ArenaGrid>();
            if (grid == null) return;

            float halfSpan = Mathf.Max(6f, (grid.Width * grid.CellSize) * 0.35f);
            minPanX = initialPosition.x - halfSpan;
            maxPanX = initialPosition.x + halfSpan;
            targetPanX = Mathf.Clamp(targetPanX, minPanX, maxPanX);
        }

        private void Update()
        {
            if (targetCamera == null) return;

            // Use unscaledDeltaTime so smooth camera settle works cleanly even at 1.5x/2x speed,
            // while ignoring input when paused (Time.timeScale == 0).
            bool allowInput = Time.timeScale > 0.001f;
            float dt = Time.unscaledDeltaTime;

            if (allowInput)
            {
                if (enableZoom) HandleZoomInput();
                if (enableHorizontalPan) HandlePanInput(dt);
            }

            // Apply smooth clamped pan X
            Vector3 pos = transform.position;
            pos.x = Mathf.Lerp(pos.x, targetPanX, 1f - Mathf.Exp(-panSmoothSpeed * dt));
            pos.x = Mathf.Clamp(pos.x, minPanX, maxPanX);
            transform.position = pos;

            // Apply smooth clamped zoom
            if (targetCamera.orthographic)
            {
                targetCamera.orthographicSize = Mathf.Lerp(targetCamera.orthographicSize, targetOrthoSize, 1f - Mathf.Exp(-zoomSmoothSpeed * dt));
            }
            else
            {
                targetCamera.fieldOfView = Mathf.Lerp(targetCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-zoomSmoothSpeed * dt));
            }
        }

        public void ZoomIn(float stepOverride = -1f, bool immediate = false)
        {
            float step = stepOverride > 0f ? stepOverride : zoomButtonStep;
            if (targetCamera != null && targetCamera.orthographic)
            {
                targetOrthoSize = Mathf.Clamp(targetOrthoSize - step * 0.35f, minOrthoSize, maxOrthoSize);
                if (immediate) targetCamera.orthographicSize = targetOrthoSize;
            }
            else
            {
                targetFov = Mathf.Clamp(targetFov - step, minFov, maxFov);
                if (immediate && targetCamera != null) targetCamera.fieldOfView = targetFov;
            }
        }

        public void ZoomOut(float stepOverride = -1f, bool immediate = false)
        {
            float step = stepOverride > 0f ? stepOverride : zoomButtonStep;
            if (targetCamera != null && targetCamera.orthographic)
            {
                targetOrthoSize = Mathf.Clamp(targetOrthoSize + step * 0.35f, minOrthoSize, maxOrthoSize);
                if (immediate) targetCamera.orthographicSize = targetOrthoSize;
            }
            else
            {
                targetFov = Mathf.Clamp(targetFov + step, minFov, maxFov);
                if (immediate && targetCamera != null) targetCamera.fieldOfView = targetFov;
            }
        }

        public void PanLeft(float stepOverride = -1f, bool immediate = false)
        {
            float step = stepOverride > 0f ? stepOverride : panButtonStep;
            SetPanX(targetPanX - step, immediate);
        }

        public void PanRight(float stepOverride = -1f, bool immediate = false)
        {
            float step = stepOverride > 0f ? stepOverride : panButtonStep;
            SetPanX(targetPanX + step, immediate);
        }

        public void SetPanX(float desiredX, bool immediate = false)
        {
            targetPanX = Mathf.Clamp(desiredX, minPanX, maxPanX);
            if (immediate)
            {
                Vector3 p = transform.position;
                p.x = targetPanX;
                transform.position = p;
            }
        }

        public void ResetCamera(bool immediate = false)
        {
            targetPanX = Mathf.Clamp(initialPosition.x, minPanX, maxPanX);
            targetFov = Mathf.Clamp(initialFov, minFov, maxFov);
            targetOrthoSize = Mathf.Clamp(initialOrthoSize, minOrthoSize, maxOrthoSize);
            if (immediate)
            {
                transform.position = new Vector3(targetPanX, initialPosition.y, initialPosition.z);
                if (targetCamera != null)
                {
                    if (targetCamera.orthographic) targetCamera.orthographicSize = targetOrthoSize;
                    else targetCamera.fieldOfView = targetFov;
                }
            }
        }

        private void HandleZoomInput()
        {
            float scrollY = 0f;
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                scrollY = mouse.scroll.ReadValue().y / 120f;
            }
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) ZoomIn();
                if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) ZoomOut();
            }
#else
            scrollY = Input.mouseScrollDelta.y;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) ZoomIn();
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) ZoomOut();
#endif
            if (Mathf.Abs(scrollY) > 0.001f)
            {
                if (scrollY > 0f) ZoomIn(scrollY * zoomScrollSpeed);
                else ZoomOut((-scrollY) * zoomScrollSpeed);
            }
        }

        private void HandlePanInput(float dt)
        {
            float horizontalAxis = 0f;
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) horizontalAxis -= 1f;
                if (kb.rightArrowKey.isPressed) horizontalAxis += 1f;
            }
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.middleButton.wasPressedThisFrame)
                {
                    isMiddleDragging = true;
                    lastDragMousePos = mouse.position.ReadValue();
                }
                else if (mouse.middleButton.wasReleasedThisFrame)
                {
                    isMiddleDragging = false;
                }
                else if (isMiddleDragging && mouse.middleButton.isPressed)
                {
                    Vector2 cur = mouse.position.ReadValue();
                    float dx = cur.x - lastDragMousePos.x;
                    lastDragMousePos = cur;
                    targetPanX = Mathf.Clamp(targetPanX - dx * dragPanSensitivity, minPanX, maxPanX);
                }
            }
#else
            if (Input.GetKey(KeyCode.LeftArrow)) horizontalAxis -= 1f;
            if (Input.GetKey(KeyCode.RightArrow)) horizontalAxis += 1f;
            if (Input.GetMouseButtonDown(2))
            {
                isMiddleDragging = true;
                lastDragMousePos = Input.mousePosition;
            }
            else if (Input.GetMouseButtonUp(2))
            {
                isMiddleDragging = false;
            }
            else if (isMiddleDragging && Input.GetMouseButton(2))
            {
                Vector2 cur = Input.mousePosition;
                float dx = cur.x - lastDragMousePos.x;
                lastDragMousePos = cur;
                targetPanX = Mathf.Clamp(targetPanX - dx * dragPanSensitivity, minPanX, maxPanX);
            }
#endif
            if (Mathf.Abs(horizontalAxis) > 0.001f)
            {
                targetPanX = Mathf.Clamp(targetPanX + horizontalAxis * keyPanSpeed * dt, minPanX, maxPanX);
            }
        }
    }
}
