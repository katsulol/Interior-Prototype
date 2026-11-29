using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Headless first-person walkthrough controller (zero uGUI).
/// Owns a doorway-safe CharacterController rig (radius 0.26m / diameter 0.52m),
/// unobstructed spawn search, WASD + gravity movement, dual mouse-look
/// (pointer-lock + right-drag), and pass-through sunlight/lighting hotkeys.
/// </summary>
public class WalkthroughController : MonoBehaviour
{
    public const float DefaultRadius = 0.26f;
    public const float DefaultHeight = 1.72f;
    public const float DefaultStepOffset = 0.25f;
    public const float DefaultSlopeLimit = 45f;
    public const float DefaultSkinWidth = 0.03f;
    public const float DefaultEyeHeight = 1.60f;
    public const float MinEyeHeight = 1.45f;
    public const float MaxEyeHeight = 1.85f;

    [Header("Character Dimensions (Doorway-Safe)")]
    [SerializeField] private float ccRadius = DefaultRadius;
    [SerializeField] private float ccHeight = DefaultHeight;
    [SerializeField] private float ccStepOffset = DefaultStepOffset;
    [SerializeField] private float ccSlopeLimit = DefaultSlopeLimit;
    [SerializeField] private float ccSkinWidth = DefaultSkinWidth;
    [SerializeField, Range(MinEyeHeight, MaxEyeHeight)] private float eyeHeight = DefaultEyeHeight;

    [Header("Movement & Look")]
    [SerializeField] private float walkSpeed = 2.2f;
    [SerializeField] private float sprintSpeed = 3.8f;
    [SerializeField] private float slowSpeed = 1.0f;
    [SerializeField] private float gravity = -9.81f;
    [SerializeField] private float mouseSensitivity = 2.2f;
    [SerializeField] private float minPitch = -75f;
    [SerializeField] private float maxPitch = 75f;
    [SerializeField] private float killFloorY = -2.5f;

    private InteriorPrototype app;
    private SunlightController sun;
    private LightingAtmosphereController lighting;
    private EditorUIManager uiManager;

    private GameObject playerObj;
    private CharacterController cc;
    private Camera activeCam;

    private float yaw;
    private float pitch;
    private float verticalVelocity;
    private Vector3 lastSafePosition;
    private bool rightDragging;
    private int activatedFrame = -1;

    private readonly Collider[] overlapBuffer = new Collider[32];

    public bool IsActive { get; private set; }
    public bool IsCursorLocked => Cursor.lockState == CursorLockMode.Locked;
    public CharacterController Character => cc;
    public float EyeHeight => eyeHeight;
    public float Yaw => yaw;
    public float Pitch => pitch;

    private void Awake()
    {
        CacheSiblingControllers();
        EnsurePlayerRig();
    }

    private void CacheSiblingControllers()
    {
        if (app == null) app = GetComponent<InteriorPrototype>();
        if (sun == null) sun = GetComponent<SunlightController>();
        if (lighting == null) lighting = GetComponent<LightingAtmosphereController>();
        if (uiManager == null) uiManager = GetComponent<EditorUIManager>();
    }

    private void EnsurePlayerRig()
    {
        if (playerObj != null && cc != null) return;

        if (playerObj == null)
        {
            playerObj = new GameObject("WalkthroughPlayer");
            playerObj.transform.SetParent(transform, false);
        }

        cc = playerObj.GetComponent<CharacterController>();
        if (cc == null) cc = playerObj.AddComponent<CharacterController>();

        cc.radius = ccRadius;
        cc.height = ccHeight;
        cc.center = new Vector3(0f, ccHeight * 0.5f, 0f);
        cc.stepOffset = ccStepOffset;
        cc.slopeLimit = ccSlopeLimit;
        cc.skinWidth = ccSkinWidth;
        cc.minMoveDistance = 0f;

        if (!IsActive)
        {
            playerObj.SetActive(false);
        }
    }

    public void SetEyeHeight(float meters)
    {
        if (!float.IsFinite(meters)) return;
        eyeHeight = Mathf.Clamp(meters, MinEyeHeight, MaxEyeHeight);
        if (IsActive) SyncCameraTransform();
    }

    public void Activate(Camera cam, Vector3 spawnPosition, float initialYaw = 0f)
    {
        CacheSiblingControllers();
        EnsurePlayerRig();

        activeCam = cam != null ? cam : Camera.main;
        IsActive = true;
        activatedFrame = Time.frameCount;
        rightDragging = false;

        UnlockCursor();
        playerObj.SetActive(true);
        TeleportTo(spawnPosition, initialYaw, 0f);
    }

    public void Deactivate()
    {
        UnlockCursor();
        IsActive = false;
        rightDragging = false;
        verticalVelocity = 0f;
        activeCam = null;

        if (playerObj != null)
        {
            playerObj.SetActive(false);
        }
    }

    public void TeleportTo(Vector3 position, float yawDeg, float pitchDeg = 0f)
    {
        EnsurePlayerRig();
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
            position = Vector3.up * 0.02f;

        bool wasEnabled = cc.enabled;
        cc.enabled = false;
        playerObj.transform.position = position;
        cc.enabled = wasEnabled || IsActive;

        yaw = float.IsFinite(yawDeg) ? Mathf.Repeat(yawDeg, 360f) : 0f;
        pitch = float.IsFinite(pitchDeg) ? Mathf.Clamp(pitchDeg, minPitch, maxPitch) : 0f;
        verticalVelocity = 0f;
        lastSafePosition = position;

        SyncCameraTransform();
    }

    public CollisionFlags MoveStep(Vector3 worldHorizontalDelta)
    {
        EnsurePlayerRig();
        if (!playerObj.activeSelf || !cc.enabled) return CollisionFlags.None;

        Vector3 motion = new Vector3(
            float.IsFinite(worldHorizontalDelta.x) ? worldHorizontalDelta.x : 0f,
            -0.05f,
            float.IsFinite(worldHorizontalDelta.z) ? worldHorizontalDelta.z : 0f);

        CollisionFlags flags = cc.Move(motion);
        if (cc.isGrounded && playerObj.transform.position.y > -2f)
        {
            lastSafePosition = playerObj.transform.position;
        }
        SyncCameraTransform();
        return flags;
    }

    public Vector3 FindBestWalkthroughSpawn(
        IReadOnlyList<InteriorPrototype.SurfaceClassifier> floors,
        out float initialYaw)
    {
        CacheSiblingControllers();
        EnsurePlayerRig();
        Physics.SyncTransforms();

        InteriorPrototype.SurfaceClassifier bestInterior = null;
        float bestInteriorArea = -1f;
        InteriorPrototype.SurfaceClassifier bestAny = null;
        float bestAnyArea = -1f;

        if (floors != null)
        {
            for (int i = 0; i < floors.Count; i++)
            {
                var sc = floors[i];
                if (sc == null || !sc.gameObject.activeInHierarchy) continue;
                if (sc.category != InteriorPrototype.SurfaceCategory.Floor) continue;
                if (BelongsToFurnitureItem(sc.transform, out _)) continue;

                Rect r = ResolveFloorRect(sc);
                float area = r.width * r.height;
                if (area > bestAnyArea)
                {
                    bestAnyArea = area;
                    bestAny = sc;
                }

                if (!IsExteriorFloor(sc) && area > bestInteriorArea)
                {
                    bestInteriorArea = area;
                    bestInterior = sc;
                }
            }
        }

        InteriorPrototype.SurfaceClassifier chosen = bestInterior ?? bestAny;
        Rect floorRect = chosen != null ? ResolveFloorRect(chosen) : new Rect(-4f, -3f, 8f, 6f);
        float floorElev = chosen != null ? chosen.elevation : 0f;

        float spawnY = floorElev + 0.02f;
        Vector3 centerCandidate = (floorRect.width > 0.01f && floorRect.height > 0.01f)
            ? new Vector3(floorRect.center.x, spawnY, floorRect.center.y)
            : new Vector3(0f, spawnY, 0f);

        Vector3 chosenPos = centerCandidate;
        if (!IsSpawnPointClear(centerCandidate))
        {
            float margin = ccRadius + 0.10f;
            float maxRadius = Mathf.Max(4.0f, Mathf.Max(floorRect.width, floorRect.height) * 0.65f);
            bool found = false;

            for (float r = 0.4f; r <= maxRadius && !found; r += 0.4f)
            {
                for (int i = 0; i < 8; i++)
                {
                    float rad = i * 45f * Mathf.Deg2Rad;
                    float cx = centerCandidate.x + Mathf.Cos(rad) * r;
                    float cz = centerCandidate.z + Mathf.Sin(rad) * r;

                    if (cx < floorRect.xMin + margin || cx > floorRect.xMax - margin ||
                        cz < floorRect.yMin + margin || cz > floorRect.yMax - margin)
                    {
                        continue;
                    }

                    Vector3 candidate = new Vector3(cx, spawnY, cz);
                    if (IsSpawnPointClear(candidate))
                    {
                        chosenPos = candidate;
                        found = true;
                        break;
                    }
                }
            }
        }

        initialYaw = ComputeInitialYaw(chosenPos, centerCandidate);
        return chosenPos;
    }

    private Rect ResolveFloorRect(InteriorPrototype.SurfaceClassifier sc)
    {
        if (sc.bounds.width > 0.05f && sc.bounds.height > 0.05f) return sc.bounds;
        var col = sc.GetComponent<Collider>();
        if (col != null)
        {
            Bounds b = col.bounds;
            return new Rect(b.min.x, b.min.z, b.size.x, b.size.z);
        }
        return new Rect(-4f, -3f, 8f, 6f);
    }

    private static bool IsExteriorFloor(InteriorPrototype.SurfaceClassifier sc)
    {
        if (sc == null) return false;
        if (ContainsExteriorKeyword(sc.gameObject.name)) return true;
        if (ContainsExteriorKeyword(sc.surfaceId)) return true;
        if (sc.transform.parent != null && ContainsExteriorKeyword(sc.transform.parent.name)) return true;
        return false;
    }

    private static bool ContainsExteriorKeyword(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.IndexOf("balcony", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("terrace", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("patio", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("balc_area", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("exterior", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private bool IsSpawnPointClear(Vector3 feetPos)
    {
        float checkRadius = ccRadius * 0.95f;
        Vector3 p0 = feetPos + Vector3.up * (checkRadius + 0.05f);
        Vector3 p1 = feetPos + Vector3.up * (ccHeight - checkRadius);

        int count = Physics.OverlapCapsuleNonAlloc(
            p0, p1, checkRadius, overlapBuffer,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        if (count < overlapBuffer.Length)
        {
            for (int i = 0; i < count; i++)
            {
                if (!IsIgnoredSpawnCollider(overlapBuffer[i])) return false;
            }
            return true;
        }

        Collider[] allHits = Physics.OverlapCapsule(
            p0, p1, checkRadius,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < allHits.Length; i++)
        {
            if (!IsIgnoredSpawnCollider(allHits[i])) return false;
        }
        return true;
    }

    private bool BelongsToFurnitureItem(Transform t, out bool isFloorCovering)
    {
        isFloorCovering = false;
        if (t == null) return false;

        if (app != null)
        {
            var items = app.GetAllItems();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.root == null) continue;
                    if (t == it.root.transform || t.IsChildOf(it.root.transform))
                    {
                        isFloorCovering = it.data != null && InteriorPrototype.IsFloorCovering(it.data.kind);
                        return true;
                    }
                }
            }
        }

        Transform cur = t;
        while (cur != null && cur != transform)
        {
            var sc = cur.GetComponent<InteriorPrototype.SurfaceClassifier>();
            if (sc != null && sc.category == InteriorPrototype.SurfaceCategory.Furniture)
            {
                isFloorCovering = InteriorPrototype.IsFloorCovering(cur.name);
                return true;
            }
            if (InteriorPrototype.IsFloorCovering(cur.name))
            {
                isFloorCovering = true;
                return true;
            }
            cur = cur.parent;
        }

        return false;
    }

    private bool IsIgnoredSpawnCollider(Collider col)
    {
        if (col == null || !col.enabled) return true;
        if (playerObj != null && (col.gameObject == playerObj || col.transform.IsChildOf(playerObj.transform)))
            return true;

        // Check placed furniture items FIRST: InteriorPrototype.Box() defaults child
        // furniture sub-meshes to SurfaceCategory.Floor, so we must never ignore them
        // unless the item is a floor covering (Carpet / Round carpet / Runner rug).
        if (BelongsToFurnitureItem(col.transform, out bool isFloorCovering))
        {
            return isFloorCovering;
        }

        var classifier = col.GetComponent<InteriorPrototype.SurfaceClassifier>()
            ?? col.GetComponentInParent<InteriorPrototype.SurfaceClassifier>();

        if (classifier != null)
        {
            if (classifier.category == InteriorPrototype.SurfaceCategory.Floor
                || classifier.category == InteriorPrototype.SurfaceCategory.Ceiling
                || classifier.category == InteriorPrototype.SurfaceCategory.Preview)
            {
                return true;
            }
        }

        string colName = col.gameObject.name;
        if (colName == "Floor"
            || colName.StartsWith("Floor_", StringComparison.OrdinalIgnoreCase)
            || colName == "BalconySlab")
        {
            return true;
        }

        return false;
    }

    private float ComputeInitialYaw(Vector3 spawnPos, Vector3 roomCenter)
    {
        if (TryFindPrimaryWindowPosition(out Vector3 winPos))
        {
            Vector3 toWin = winPos - spawnPos;
            toWin.y = 0f;
            if (toWin.sqrMagnitude > 0.04f)
            {
                return Mathf.Repeat(Mathf.Atan2(toWin.x, toWin.z) * Mathf.Rad2Deg, 360f);
            }
        }

        Vector3 toCenter = roomCenter - spawnPos;
        toCenter.y = 0f;
        if (toCenter.sqrMagnitude > 0.04f)
        {
            return Mathf.Repeat(Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg, 360f);
        }

        return 0f;
    }

    private bool TryFindPrimaryWindowPosition(out Vector3 winPos)
    {
        winPos = Vector3.zero;
        float bestWidth = -1f;

        if (app != null)
        {
            var layout = app.GetActiveLayout();
            if (layout != null && layout.walls != null)
            {
                for (int i = 0; i < layout.walls.Count; i++)
                {
                    var wall = layout.walls[i];
                    if (wall == null || wall.openings == null) continue;
                    Vector2 delta = wall.b - wall.a;
                    float len = delta.magnitude;
                    if (len < 0.05f) continue;
                    Vector2 dir = delta / len;

                    for (int j = 0; j < wall.openings.Count; j++)
                    {
                        var o = wall.openings[j];
                        if (o == null) continue;
                        if (o.sill > 0.2f && o.width > bestWidth)
                        {
                            bestWidth = o.width;
                            Vector2 p = wall.a + dir * o.center;
                            winPos = new Vector3(p.x, o.sill + o.height * 0.5f, p.y);
                        }
                    }
                }
            }
        }

        if (bestWidth > 0f) return true;

        Transform defaultWindow = transform.Find("Window lower frame");
        if (defaultWindow != null)
        {
            winPos = defaultWindow.position;
            return true;
        }

        return false;
    }

    private void Update()
    {
        if (!IsActive || cc == null || playerObj == null || !playerObj.activeSelf) return;

        bool typing = IsTypingInUI();
        bool pointerOverUI = IsPointerOverUI();

        // Exit & cursor lock/unlock handling
        if (IsCursorLocked)
        {
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Escape))
            {
                UnlockCursor();
            }
        }
        else
        {
            if (!typing && Input.GetKeyDown(KeyCode.Escape))
            {
                app?.ExitWalkthrough();
                return;
            }

            if (!pointerOverUI && Input.GetMouseButtonDown(0))
            {
                LockCursor();
            }
        }

        if (!typing && Time.frameCount > activatedFrame && Input.GetKeyDown(KeyCode.V))
        {
            app?.ExitWalkthrough();
            return;
        }

        // Pass-through hotkeys (sunlight & artificial lights)
        if (!typing)
        {
            HandlePassThroughHotkeys();
        }

        // Dual mouse-look (pointer lock OR right-drag while unlocked)
        HandleMouseLook(pointerOverUI);

        // WASD / Arrow movement + gravity
        HandleMovement(typing);
    }

    private void LateUpdate()
    {
        if (!IsActive) return;
        SyncCameraTransform();
    }

    private void HandlePassThroughHotkeys()
    {
        CacheSiblingControllers();

        if (sun != null)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket))
            {
                sun.StepTimeMinutes(-30f);
            }
            else if (Input.GetKeyDown(KeyCode.RightBracket))
            {
                sun.StepTimeMinutes(30f);
            }

            if (Input.GetKeyDown(KeyCode.T))
            {
                sun.ToggleAnimation(!sun.IsAnimating);
            }
        }

        if (lighting != null && Input.GetKeyDown(KeyCode.L))
        {
            lighting.ToggleMasterLights();
        }
    }

    private void HandleMouseLook(bool pointerOverUI)
    {
        if (IsCursorLocked)
        {
            rightDragging = false;
            ApplyMouseDelta();
            return;
        }

        if (Input.GetMouseButtonDown(1) && !pointerOverUI)
        {
            rightDragging = true;
        }
        if (!Input.GetMouseButton(1))
        {
            rightDragging = false;
        }

        if (rightDragging)
        {
            ApplyMouseDelta();
        }
    }

    private void ApplyMouseDelta()
    {
        float mx = Input.GetAxis("Mouse X") * mouseSensitivity;
        float my = Input.GetAxis("Mouse Y") * mouseSensitivity;
        if (!float.IsFinite(mx)) mx = 0f;
        if (!float.IsFinite(my)) my = 0f;

        yaw = Mathf.Repeat(yaw + mx, 360f);
        pitch = Mathf.Clamp(pitch - my, minPitch, maxPitch);
    }

    private void HandleMovement(bool typing)
    {
        Vector3 horizontalMove = Vector3.zero;

        if (!typing)
        {
            float h = 0f;
            float v = 0f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) h += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) h -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) v += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) v -= 1f;

            Vector3 inputDir = new Vector3(h, 0f, v);
            if (inputDir.sqrMagnitude > 1f) inputDir.Normalize();

            float speed = walkSpeed;
            if (Input.GetKey(KeyCode.LeftShift)) speed = sprintSpeed;
            else if (Input.GetKey(KeyCode.LeftControl)) speed = slowSpeed;

            Vector3 worldDir = Quaternion.Euler(0f, yaw, 0f) * inputDir;
            horizontalMove = worldDir * speed;
        }

        if (cc.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -1.5f;
        }
        verticalVelocity = Mathf.Max(verticalVelocity + gravity * Time.deltaTime, -20f);

        Vector3 motion = (horizontalMove + Vector3.up * verticalVelocity) * Time.deltaTime;
        cc.Move(motion);

        if (cc.isGrounded && playerObj.transform.position.y > -2f)
        {
            lastSafePosition = playerObj.transform.position;
        }

        if (playerObj.transform.position.y < killFloorY)
        {
            TeleportTo(lastSafePosition, yaw, pitch);
        }
    }

    private void SyncCameraTransform()
    {
        if (!IsActive || activeCam == null || playerObj == null) return;
        activeCam.transform.position = playerObj.transform.position + Vector3.up * eyeHeight;
        activeCam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private bool IsPointerOverUI()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return true;
        if (GUIUtility.hotControl != 0)
            return true;
        if (uiManager == null) uiManager = GetComponent<EditorUIManager>();
        if (uiManager != null && uiManager.IsPointerOverSunDevHud(Input.mousePosition))
            return true;
        return false;
    }

    private static bool IsTypingInUI()
    {
        if (EventSystem.current == null) return false;
        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == null) return false;
        return selected.GetComponent("InputField") != null
            || selected.GetComponent("TMP_InputField") != null;
    }

    private void OnDisable()
    {
        if (IsActive || IsCursorLocked) UnlockCursor();
    }

    private void OnDestroy()
    {
        if (IsActive || IsCursorLocked) UnlockCursor();
        if (playerObj != null) Destroy(playerObj);
    }
}
