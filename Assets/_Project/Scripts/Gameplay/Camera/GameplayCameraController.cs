using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.UI;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.CameraSystem
{
    /// <summary>
    /// Smooth, Inspector-configurable gameplay camera controller providing:
    /// - Zoom In / Zoom Out (mouse wheel, +/- keys, or HUD/API calls), with maximum zoom-out capped
    ///   at the initial active-map framing so outer void is never exposed.
    /// - Click-and-Drag panning (left-click drag with threshold + middle-click drag + arrow keys)
    ///   across both X and Z axes when zoomed in.
    /// - Dynamic strict No-Void Bounds clamping against viewport aspect ratio and map ground bounds
    ///   so panning or zooming never reveals empty void outside the map.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class GameplayCameraController : MonoBehaviour
    {
        public static GameplayCameraController Instance { get; private set; }
        public static bool IsDraggingCamera { get; private set; }

        [Header("Zoom Settings (Inspector-Configurable)")]
        [SerializeField] private bool enableZoom = true;
        [Min(15f)] [SerializeField] private float minFov = 22f;
        [Min(25f)] [SerializeField] private float maxFov = 60f;
        [Min(1f)] [SerializeField] private float zoomScrollSpeed = 10f;
        [Min(1f)] [SerializeField] private float zoomButtonStep = 5f;
        [Min(1f)] [SerializeField] private float zoomSmoothSpeed = 10f;

        [Header("Orthographic Zoom Fallback")]
        [Min(2f)] [SerializeField] private float minOrthoSize = 6f;
        [Min(5f)] [SerializeField] private float maxOrthoSize = 22f;

        [Header("Pan & Click-Drag Settings")]
        [SerializeField] private bool enableHorizontalPan = true;
        [SerializeField] private bool enableLeftClickDragPan = true;
        [Min(2f)] [SerializeField] private float dragStartThresholdPixels = 7f;
        [Min(1f)] [SerializeField] private float keyPanSpeed = 18f;
        [Min(0.01f)] [SerializeField] private float dragPanSensitivity = 0.045f;
        [Min(1f)] [SerializeField] private float panButtonStep = 4.5f;
        [Min(1f)] [SerializeField] private float panSmoothSpeed = 12f;
        [SerializeField] private bool autoBoundsFromArenaGrid = true;
        [SerializeField] private bool strictNoVoidClamp = true;
        [SerializeField] private float minPanX = -14f;
        [SerializeField] private float maxPanX = 14f;
        [SerializeField] private float minPanZ = -14f;
        [SerializeField] private float maxPanZ = 14f;

        private Camera targetCamera;
        private Vector3 initialPosition;
        private float initialFov;
        private float initialOrthoSize;
        private float targetPanX;
        private float targetPanZ;
        private float targetFov;
        private float targetOrthoSize;

        // Safe world ground bounds (from ENV_OuterGrassApron / ArenaGrid)
        private bool hasSafeWorldBounds;
        private float safeWorldMinX;
        private float safeWorldMaxX;
        private float safeWorldMinZ;
        private float safeWorldMaxZ;

        // Click-and-drag state
        private bool isPointerDownForDrag;
        private bool hasExceededDragThreshold;
        private bool isMiddleDragging;
        private Vector2 dragStartMousePos;
        private Vector2 lastDragMousePos;

        public Camera ControlledCamera => targetCamera;
        public float CurrentPanX => transform.position.x;
        public float CurrentPanZ => transform.position.z;
        public float TargetPanX => targetPanX;
        public float TargetPanZ => targetPanZ;
        public float MinPanX => minPanX;
        public float MaxPanX => maxPanX;
        public float MinPanZ => minPanZ;
        public float MaxPanZ => maxPanZ;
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
            IsDraggingCamera = false;
            targetCamera = GetComponent<Camera>();
            initialPosition = transform.position;
            initialFov = targetCamera != null ? targetCamera.fieldOfView : 48f;
            initialOrthoSize = targetCamera != null ? targetCamera.orthographicSize : 12f;

            // Cap maximum zoom-out at the initial framing so surrounding void is never exposed
            minFov = Mathf.Clamp(minFov, 15f, Mathf.Max(16f, initialFov - 8f));
            maxFov = initialFov;
            minOrthoSize = Mathf.Clamp(minOrthoSize, 2f, Mathf.Max(3f, initialOrthoSize - 3f));
            maxOrthoSize = initialOrthoSize;

            targetFov = initialFov;
            targetOrthoSize = initialOrthoSize;
            targetPanX = initialPosition.x;
            targetPanZ = initialPosition.z;

            ComputeSafeWorldBounds();
            UpdateDynamicPanBounds();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            IsDraggingCamera = false;
        }

        private void ComputeSafeWorldBounds()
        {
            hasSafeWorldBounds = false;
            if (!autoBoundsFromArenaGrid) return;

            // Measure the full visible coverage boundary (ENV_LevelBackgroundPlane or ENV_OuterGrassApron / ArenaGrid)
            // intersected with the initial active-map camera framing so neither max zoom-out nor panning ever exposes outer void.
            GameObject bgPlane = GameObject.Find("ENV_LevelBackgroundPlane");
            GameObject apron = GameObject.Find("ENV_OuterGrassApron");
            GameObject coverageObj = bgPlane != null ? bgPlane : apron;
            if (coverageObj != null && coverageObj.TryGetComponent<Renderer>(out Renderer covRend))
            {
                Bounds b = covRend.bounds;
                safeWorldMinX = b.min.x;
                safeWorldMaxX = b.max.x;
                safeWorldMinZ = b.min.z;
                safeWorldMaxZ = b.max.z;
                hasSafeWorldBounds = true;
            }
            else
            {
                ArenaGrid grid = FindAnyObjectByType<ArenaGrid>();
                if (grid != null)
                {
                    float w = grid.Width * grid.CellSize;
                    float h = grid.Height * grid.CellSize;
                    safeWorldMinX = grid.GridOrigin.x - 6f;
                    safeWorldMaxX = grid.GridOrigin.x + w + 6f;
                    safeWorldMinZ = grid.GridOrigin.z - 6f;
                    safeWorldMaxZ = grid.GridOrigin.z + h + 6f;
                    hasSafeWorldBounds = true;
                }
            }

            // Also ensure our safe bounds never exceed the initial camera's own visible ground footprint
            // (so at max zoom-out the camera stays neatly centered with zero void)
            if (targetCamera != null && TryMeasureViewportGroundFootprint(initialPosition, initialFov, initialOrthoSize,
                out float initMinX, out float initMaxX, out float initMinZ, out float initMaxZ))
            {
                if (hasSafeWorldBounds)
                {
                    safeWorldMinX = Mathf.Max(safeWorldMinX, initMinX);
                    safeWorldMaxX = Mathf.Min(safeWorldMaxX, initMaxX);
                    safeWorldMinZ = Mathf.Max(safeWorldMinZ, initMinZ);
                    safeWorldMaxZ = Mathf.Min(safeWorldMaxZ, initMaxZ);
                }
                else
                {
                    safeWorldMinX = initMinX;
                    safeWorldMaxX = initMaxX;
                    safeWorldMinZ = initMinZ;
                    safeWorldMaxZ = initMaxZ;
                    hasSafeWorldBounds = true;
                }
            }
        }

        private bool TryMeasureViewportGroundFootprint(
            Vector3 camPos,
            float fov,
            float orthoSize,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            minX = float.MaxValue;
            maxX = float.MinValue;
            minZ = float.MaxValue;
            maxZ = float.MinValue;

            if (targetCamera == null) return false;

            // Temporarily evaluate viewport corner rays at the requested camPos & zoom
            Vector3 savedPos = transform.position;
            float savedFov = targetCamera.fieldOfView;
            float savedOrtho = targetCamera.orthographicSize;

            transform.position = camPos;
            if (targetCamera.orthographic) targetCamera.orthographicSize = orthoSize;
            else targetCamera.fieldOfView = fov;

            Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
            Vector2[] corners =
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };

            int hits = 0;
            for (int i = 0; i < corners.Length; i++)
            {
                Ray ray = targetCamera.ViewportPointToRay(new Vector3(corners[i].x, corners[i].y, 0f));
                if (groundPlane.Raycast(ray, out float enter) && enter > 0f)
                {
                    Vector3 pt = ray.GetPoint(enter);
                    if (pt.x < minX) minX = pt.x;
                    if (pt.x > maxX) maxX = pt.x;
                    if (pt.z < minZ) minZ = pt.z;
                    if (pt.z > maxZ) maxZ = pt.z;
                    hits++;
                }
            }

            transform.position = savedPos;
            targetCamera.fieldOfView = savedFov;
            targetCamera.orthographicSize = savedOrtho;

            return hits == 4;
        }

        private void UpdateDynamicPanBounds()
        {
            if (!strictNoVoidClamp || !hasSafeWorldBounds || targetCamera == null)
            {
                minPanX = initialPosition.x - 10f;
                maxPanX = initialPosition.x + 10f;
                minPanZ = initialPosition.z - 8f;
                maxPanZ = initialPosition.z + 8f;
                return;
            }

            float curFov = targetCamera.fieldOfView;
            float curOrtho = targetCamera.orthographicSize;
            if (TryMeasureViewportGroundFootprint(initialPosition, curFov, curOrtho,
                out float fMinX, out float fMaxX, out float fMinZ, out float fMaxZ))
            {
                float leftMargin = fMinX - safeWorldMinX;
                float rightMargin = safeWorldMaxX - fMaxX;
                float bottomMargin = fMinZ - safeWorldMinZ;
                float topMargin = safeWorldMaxZ - fMaxZ;

                // Allowed shift so NO viewport corner crosses safeWorld bounds!
                float negX = Mathf.Max(0f, leftMargin);
                float posX = Mathf.Max(0f, rightMargin);
                float negZ = Mathf.Max(0f, bottomMargin);
                float posZ = Mathf.Max(0f, topMargin);

                minPanX = initialPosition.x - negX;
                maxPanX = initialPosition.x + posX;
                minPanZ = initialPosition.z - negZ;
                maxPanZ = initialPosition.z + posZ;
            }
            else
            {
                minPanX = maxPanX = initialPosition.x;
                minPanZ = maxPanZ = initialPosition.z;
            }

            targetPanX = Mathf.Clamp(targetPanX, minPanX, maxPanX);
            targetPanZ = Mathf.Clamp(targetPanZ, minPanZ, maxPanZ);
        }

        private void Update()
        {
            if (targetCamera == null) return;

            bool allowInput = Time.timeScale > 0.001f;
            float dt = Time.unscaledDeltaTime;

            if (allowInput)
            {
                if (enableZoom) HandleZoomInput();
                if (enableHorizontalPan) HandlePanInput(dt);
            }
            else
            {
                isPointerDownForDrag = false;
                hasExceededDragThreshold = false;
                isMiddleDragging = false;
                IsDraggingCamera = false;
            }

            // Apply smooth clamped zoom first so dynamic no-void pan bounds reflect current zoom
            if (targetCamera.orthographic)
            {
                targetOrthoSize = Mathf.Clamp(targetOrthoSize, minOrthoSize, maxOrthoSize);
                targetCamera.orthographicSize = Mathf.Lerp(targetCamera.orthographicSize, targetOrthoSize, 1f - Mathf.Exp(-zoomSmoothSpeed * dt));
            }
            else
            {
                targetFov = Mathf.Clamp(targetFov, minFov, maxFov);
                targetCamera.fieldOfView = Mathf.Lerp(targetCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-zoomSmoothSpeed * dt));
            }

            UpdateDynamicPanBounds();

            // Apply smooth strictly clamped X and Z pan
            Vector3 pos = transform.position;
            pos.x = Mathf.Lerp(pos.x, targetPanX, 1f - Mathf.Exp(-panSmoothSpeed * dt));
            pos.z = Mathf.Lerp(pos.z, targetPanZ, 1f - Mathf.Exp(-panSmoothSpeed * dt));
            pos.x = Mathf.Clamp(pos.x, minPanX, maxPanX);
            pos.z = Mathf.Clamp(pos.z, minPanZ, maxPanZ);
            transform.position = pos;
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
            UpdateDynamicPanBounds();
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
            UpdateDynamicPanBounds();
            if (immediate)
            {
                Vector3 p = transform.position;
                p.x = Mathf.Clamp(p.x, minPanX, maxPanX);
                p.z = Mathf.Clamp(p.z, minPanZ, maxPanZ);
                transform.position = p;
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
            UpdateDynamicPanBounds();
            targetPanX = Mathf.Clamp(desiredX, minPanX, maxPanX);
            if (immediate)
            {
                Vector3 p = transform.position;
                p.x = targetPanX;
                transform.position = p;
            }
        }

        public void SetPanXZ(float desiredX, float desiredZ, bool immediate = false)
        {
            UpdateDynamicPanBounds();
            targetPanX = Mathf.Clamp(desiredX, minPanX, maxPanX);
            targetPanZ = Mathf.Clamp(desiredZ, minPanZ, maxPanZ);
            if (immediate)
            {
                Vector3 p = transform.position;
                p.x = targetPanX;
                p.z = targetPanZ;
                transform.position = p;
            }
        }

        public void ResetCamera(bool immediate = false)
        {
            targetFov = Mathf.Clamp(initialFov, minFov, maxFov);
            targetOrthoSize = Mathf.Clamp(initialOrthoSize, minOrthoSize, maxOrthoSize);
            if (immediate && targetCamera != null)
            {
                if (targetCamera.orthographic) targetCamera.orthographicSize = targetOrthoSize;
                else targetCamera.fieldOfView = targetFov;
            }
            UpdateDynamicPanBounds();
            targetPanX = Mathf.Clamp(initialPosition.x, minPanX, maxPanX);
            targetPanZ = Mathf.Clamp(initialPosition.z, minPanZ, maxPanZ);
            if (immediate)
            {
                transform.position = new Vector3(targetPanX, initialPosition.y, targetPanZ);
            }
        }

        /// <summary>
        /// Checks whether all 4 viewport corners stay strictly within the safe map ground bounds (no outer void visible).
        /// </summary>
        public bool IsWithinNoVoidBounds(float tolerance = 0.25f)
        {
            if (!hasSafeWorldBounds || targetCamera == null) return true;
            if (!TryMeasureViewportGroundFootprint(transform.position, targetCamera.fieldOfView, targetCamera.orthographicSize,
                out float fMinX, out float fMaxX, out float fMinZ, out float fMaxZ))
                return false;

            return fMinX >= safeWorldMinX - tolerance
                && fMaxX <= safeWorldMaxX + tolerance
                && fMinZ >= safeWorldMinZ - tolerance
                && fMaxZ <= safeWorldMaxZ + tolerance;
        }

        private void HandleZoomInput()
        {
            float scrollY = 0f;
            bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse != null && !pointerOverUi)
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
            if (!pointerOverUi) scrollY = Input.mouseScrollDelta.y;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) ZoomIn();
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) ZoomOut();
#endif
            if (Mathf.Abs(scrollY) > 0.001f)
            {
                if (targetCamera.orthographic)
                {
                    targetOrthoSize = Mathf.Clamp(targetOrthoSize - scrollY * (zoomScrollSpeed * 0.22f), minOrthoSize, maxOrthoSize);
                }
                else
                {
                    targetFov = Mathf.Clamp(targetFov - scrollY * zoomScrollSpeed, minFov, maxFov);
                }
            }
        }

        private void HandlePanInput(float dt)
        {
            float moveX = 0f;
            float moveZ = 0f;
            bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) moveX -= 1f;
                if (kb.rightArrowKey.isPressed) moveX += 1f;
                if (kb.upArrowKey.isPressed) moveZ += 1f;
                if (kb.downArrowKey.isPressed) moveZ -= 1f;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 curMouse = mouse.position.ReadValue();
                HandleDragButtons(
                    curMouse,
                    mouse.leftButton.wasPressedThisFrame && !pointerOverUi,
                    mouse.leftButton.isPressed,
                    mouse.middleButton.wasPressedThisFrame && !pointerOverUi,
                    mouse.middleButton.isPressed);
            }
#else
            if (Input.GetKey(KeyCode.LeftArrow)) moveX -= 1f;
            if (Input.GetKey(KeyCode.RightArrow)) moveX += 1f;
            if (Input.GetKey(KeyCode.UpArrow)) moveZ += 1f;
            if (Input.GetKey(KeyCode.DownArrow)) moveZ -= 1f;

            HandleDragButtons(
                Input.mousePosition,
                Input.GetMouseButtonDown(0) && !pointerOverUi,
                Input.GetMouseButton(0),
                Input.GetMouseButtonDown(2) && !pointerOverUi,
                Input.GetMouseButton(2));
#endif

            if (Mathf.Abs(moveX) > 0.001f || Mathf.Abs(moveZ) > 0.001f)
            {
                targetPanX = Mathf.Clamp(targetPanX + moveX * keyPanSpeed * dt, minPanX, maxPanX);
                targetPanZ = Mathf.Clamp(targetPanZ + moveZ * keyPanSpeed * dt, minPanZ, maxPanZ);
            }
        }

        private void HandleDragButtons(Vector2 curMouse, bool leftDown, bool leftHeld, bool midDown, bool midHeld)
        {
            if (midDown)
            {
                isMiddleDragging = true;
                lastDragMousePos = curMouse;
            }
            else if (!midHeld)
            {
                isMiddleDragging = false;
            }

            if (enableLeftClickDragPan)
            {
                if (leftDown)
                {
                    isPointerDownForDrag = true;
                    hasExceededDragThreshold = false;
                    dragStartMousePos = curMouse;
                    lastDragMousePos = curMouse;
                }
                else if (!leftHeld)
                {
                    isPointerDownForDrag = false;
                    hasExceededDragThreshold = false;
                }
            }

            bool activeDrag = isMiddleDragging;
            if (isPointerDownForDrag && leftHeld)
            {
                if (!hasExceededDragThreshold && Vector2.Distance(curMouse, dragStartMousePos) >= dragStartThresholdPixels)
                {
                    hasExceededDragThreshold = true;
                }
                if (hasExceededDragThreshold)
                {
                    activeDrag = true;
                }
            }

            IsDraggingCamera = activeDrag;

            if (activeDrag)
            {
                Vector2 delta = curMouse - lastDragMousePos;
                float zoomFactor = targetCamera != null && !targetCamera.orthographic
                    ? Mathf.Clamp(targetCamera.fieldOfView / Mathf.Max(1f, initialFov), 0.35f, 1.0f)
                    : 1.0f;
                float sens = dragPanSensitivity * zoomFactor;
                targetPanX = Mathf.Clamp(targetPanX - delta.x * sens, minPanX, maxPanX);
                targetPanZ = Mathf.Clamp(targetPanZ - delta.y * sens, minPanZ, maxPanZ);
                lastDragMousePos = curMouse;
            }
        }
    }
}
