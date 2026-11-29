using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Headless 1-40 floor tower stacker using Relative Vertical Shifting:
/// the active floor always remains pinned at Y = 0 while other floors shift by
/// (f - ActiveFloorIndex) * FloorToFloorHeight and the ground anchor sits at GroundElevationY.
/// </summary>
public class TowerStacker : MonoBehaviour
{
    public const int MinFloors = 1;
    public const int MaxFloors = 40;
    public const float MinFloorHeight = 2.6f;
    public const float MaxFloorHeight = 4.5f;
    public const int IgnoreRaycastLayer = 2;

    static readonly Color ShellColor = new Color(0.910f, 0.890f, 0.851f, 1f);       // #E8E3D9
    static readonly Color PlinthColor = new Color(0.812f, 0.784f, 0.729f, 1f);      // #CFC8BA
    static readonly Color GlassColor = new Color(0.58f, 0.70f, 0.80f, 0.32f);
    static readonly Color HighlightColor = new Color(0.831f, 0.478f, 0.290f, 1f);   // #D47A4A

    public event Action<int, int> OnTowerChanged;

    [SerializeField, Range(MinFloors, MaxFloors)] int totalFloors = 1;
    [SerializeField] int activeFloorIndex = 0;
    [SerializeField, Range(MinFloorHeight, MaxFloorHeight)] float floorToFloorHeight = 3.0f;

    public int TotalFloors => totalFloors;
    public int ActiveFloorIndex => activeFloorIndex;
    public float FloorToFloorHeight => floorToFloorHeight;
    public float GroundElevationY => -activeFloorIndex * floorToFloorHeight - 0.2f;

    public int ShellVertexCount =>
        (opaqueShellMesh != null ? opaqueShellMesh.vertexCount : 0) +
        (glassShellMesh != null ? glassShellMesh.vertexCount : 0);

    public int ShellSubMeshCount =>
        (opaqueShellMesh != null ? opaqueShellMesh.subMeshCount : 0) +
        (glassShellMesh != null ? glassShellMesh.subMeshCount : 0);

    public int StackedFloorCount => floorSlots.Count;
    public Transform TowerRoot => towerStackRoot != null ? towerStackRoot.transform : null;

    class FloorSlot
    {
        public GameObject root;
        public MeshFilter opaqueFilter;
        public MeshRenderer opaqueRenderer;
        public GameObject glassObj;
        public MeshFilter glassFilter;
        public MeshRenderer glassRenderer;
        public int floorIndex;
    }

    GameObject towerStackRoot;
    readonly List<FloorSlot> floorSlots = new List<FloorSlot>();

    GameObject overhangObj;
    BoxCollider overhangCollider;
    GameObject roofParapetObj;
    MeshFilter roofParapetFilter;
    MeshRenderer roofParapetRenderer;
    GameObject plinthObj;
    MeshFilter plinthFilter;
    MeshRenderer plinthRenderer;
    GameObject highlightRingObj;
    MeshFilter highlightRingFilter;
    MeshRenderer highlightRingRenderer;

    Mesh opaqueShellMesh;
    Mesh glassShellMesh;
    Mesh roofParapetMesh;
    Mesh plinthMesh;
    Mesh highlightRingMesh;

    Material opaqueShellMaterial;
    Material plinthMaterial;
    Material glassMaterial;
    Material highlightRingMaterial;

    Vector2 footprintCenter = Vector2.zero;
    Vector2 footprintSize = new Vector2(8f, 6f);
    float shellWallHeight = 2.8f;
    InteriorPrototype.CameraMode currentCameraMode = InteriorPrototype.CameraMode.Orbit;

    public void SetTotalFloors(int floors)
    {
        int clamped = Mathf.Clamp(floors, MinFloors, MaxFloors);
        int clampedActive = Mathf.Clamp(activeFloorIndex, 0, clamped - 1);
        if (clamped == totalFloors && clampedActive == activeFloorIndex && towerStackRoot != null)
            return;

        totalFloors = clamped;
        activeFloorIndex = clampedActive;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetActiveFloor(int floorIndex)
    {
        int clamped = Mathf.Clamp(floorIndex, 0, Mathf.Max(0, totalFloors - 1));
        if (clamped == activeFloorIndex && towerStackRoot != null)
            return;

        activeFloorIndex = clamped;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetFloorToFloorHeight(float meters)
    {
        float clamped = Mathf.Clamp(meters, MinFloorHeight, MaxFloorHeight);
        if (Mathf.Approximately(clamped, floorToFloorHeight) && towerStackRoot != null)
            return;

        floorToFloorHeight = clamped;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetTowerConfig(int totalFloors, int activeFloorIndex, float floorToFloorHeight)
    {
        this.totalFloors = Mathf.Clamp(totalFloors, MinFloors, MaxFloors);
        this.activeFloorIndex = Mathf.Clamp(activeFloorIndex, 0, this.totalFloors - 1);
        this.floorToFloorHeight = Mathf.Clamp(floorToFloorHeight, MinFloorHeight, MaxFloorHeight);
        RefreshStack();
        OnTowerChanged?.Invoke(this.totalFloors, this.activeFloorIndex);
    }

    public void RebuildFromActivePlan(FloorPlanEditor.Plan plan, float fallbackW, float fallbackD, float fallbackH)
    {
        EnsureMaterials();

        var opaqueCombines = new List<CombineInstance>();
        var glassCombines = new List<CombineInstance>();

        GameObject tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh unitCubeMesh = tempCube.GetComponent<MeshFilter>().sharedMesh;

        bool hasBounds = false;
        Vector2 minXZ = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 maxXZ = new Vector2(float.MinValue, float.MinValue);

        void ExpandBounds(Vector3 center, Vector3 size, Quaternion rot)
        {
            Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
            Vector3 hz = rot * new Vector3(0f, 0f, size.z * 0.5f);
            float ex = Mathf.Abs(hx.x) + Mathf.Abs(hz.x);
            float ez = Mathf.Abs(hx.z) + Mathf.Abs(hz.z);
            minXZ.x = Mathf.Min(minXZ.x, center.x - ex);
            maxXZ.x = Mathf.Max(maxXZ.x, center.x + ex);
            minXZ.y = Mathf.Min(minXZ.y, center.z - ez);
            maxXZ.y = Mathf.Max(maxXZ.y, center.z + ez);
            hasBounds = true;
        }

        void AddBox(List<CombineInstance> target, Vector3 pos, Vector3 size, Quaternion rot, bool includeInBounds = true)
        {
            if (size.x < 0.001f || size.y < 0.001f || size.z < 0.001f) return;
            target.Add(new CombineInstance
            {
                mesh = unitCubeMesh,
                transform = Matrix4x4.TRS(pos, rot, size)
            });
            if (includeInBounds) ExpandBounds(pos, size, rot);
        }

        float w = fallbackW > 0.1f ? fallbackW : 8f;
        float d = fallbackD > 0.1f ? fallbackD : 6f;
        float h = fallbackH > 0.1f ? fallbackH : 2.8f;

        bool usePlan = plan != null &&
            ((plan.walls != null && plan.walls.Count > 0) ||
             (plan.floorAreas != null && plan.floorAreas.Count > 0));

        if (!usePlan)
        {
            shellWallHeight = h;
            BuildDefaultRoomShell(w, d, h, AddBox, opaqueCombines, glassCombines);
        }
        else
        {
            float planW = plan.width > 0.1f ? plan.width : w;
            float planD = plan.depth > 0.1f ? plan.depth : d;
            float wallH = plan.height > 0.1f ? plan.height : h;
            float wallT = plan.thickness > 0.01f ? plan.thickness : 0.15f;
            shellWallHeight = wallH;

            var balconyFloorAreaIds = new HashSet<string>();
            if (plan.balconies != null)
            {
                for (int i = 0; i < plan.balconies.Count; i++)
                {
                    var b = plan.balconies[i];
                    if (b != null && !string.IsNullOrEmpty(b.floorAreaId))
                        balconyFloorAreaIds.Add(b.floorAreaId);
                }
            }

            // 1. Floor slabs (skip balcony FloorAreas that will be built with exact balcony orientation)
            if (plan.floorAreas != null && plan.floorAreas.Count > 0)
            {
                for (int i = 0; i < plan.floorAreas.Count; i++)
                {
                    var fa = plan.floorAreas[i];
                    if (fa == null) continue;
                    if (!string.IsNullOrEmpty(fa.id) && balconyFloorAreaIds.Contains(fa.id)) continue;
                    float slabT = fa.slabThickness > 0.01f ? fa.slabThickness : 0.2f;
                    Vector3 slabPos = new Vector3(fa.rect.center.x, fa.elevation - slabT * 0.5f, fa.rect.center.y);
                    Vector3 slabSize = new Vector3(fa.rect.width, slabT, fa.rect.height);
                    AddBox(opaqueCombines, slabPos, slabSize, Quaternion.identity);
                }
            }
            else
            {
                AddBox(opaqueCombines, new Vector3(0f, -0.1f, 0f), new Vector3(planW, 0.2f, planD), Quaternion.identity);
            }

            // 2. Solid wall shells with carved door/window openings + subtle glass panes
            if (plan.walls != null)
            {
                for (int i = 0; i < plan.walls.Count; i++)
                {
                    var wall = plan.walls[i];
                    if (wall == null) continue;
                    Vector2 delta = wall.b - wall.a;
                    float length = delta.magnitude;
                    if (length < 0.05f) continue;

                    Vector2 dir = delta / length;
                    Quaternion wallRot = Quaternion.Euler(0f, -Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, 0f);

                    var openings = wall.openings != null
                        ? new List<FloorPlanEditor.Opening>(wall.openings)
                        : new List<FloorPlanEditor.Opening>();
                    openings.Sort((a, b) => a.center.CompareTo(b.center));

                    void AddWallSegment(float start, float end, float bottom, float top)
                    {
                        float segLen = end - start;
                        float segH = top - bottom;
                        if (segLen < 0.005f || segH < 0.005f) return;
                        Vector2 mid = wall.a + dir * ((start + end) * 0.5f);
                        AddBox(opaqueCombines, new Vector3(mid.x, (bottom + top) * 0.5f, mid.y), new Vector3(segLen, segH, wallT), wallRot);
                    }

                    float cursor = 0f;
                    for (int oi = 0; oi < openings.Count; oi++)
                    {
                        var o = openings[oi];
                        if (o == null) continue;
                        float left = Mathf.Clamp(o.center - o.width * 0.5f, cursor, length);
                        float right = Mathf.Clamp(o.center + o.width * 0.5f, left, length);
                        float sill = Mathf.Clamp(o.sill, 0f, wallH);
                        float top = Mathf.Clamp(o.sill + o.height, sill, wallH);

                        AddWallSegment(cursor, left, 0f, wallH);
                        AddWallSegment(left, right, 0f, sill);
                        AddWallSegment(left, right, top, wallH);

                        // Subtle window/balcony glass pane inside opening
                        float openW = right - left;
                        float openH = top - sill;
                        if (openW > 0.05f && openH > 0.05f)
                        {
                            Vector2 mid = wall.a + dir * ((left + right) * 0.5f);
                            AddBox(glassCombines, new Vector3(mid.x, (sill + top) * 0.5f, mid.y), new Vector3(openW, openH, 0.025f), wallRot, includeInBounds: false);
                        }

                        cursor = right;
                    }
                    AddWallSegment(cursor, length, 0f, wallH);
                }
            }

            // 3. Balconies & simplified railing massing (handrail + parapet slab)
            if (plan.balconies != null && plan.walls != null)
            {
                for (int i = 0; i < plan.balconies.Count; i++)
                {
                    var b = plan.balconies[i];
                    if (b == null || string.IsNullOrEmpty(b.hostWallId)) continue;
                    var host = plan.walls.Find(wl => wl != null && wl.id == b.hostWallId);
                    if (host == null) continue;

                    Vector2 hostDelta = host.b - host.a;
                    if (hostDelta.sqrMagnitude < 0.0001f) continue;

                    Vector2 wallDir = hostDelta.normalized;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * (b.outwardSign >= 0 ? 1f : -1f);
                    Vector2 attachPt = host.a + wallDir * b.offsetAlongWall;
                    Vector2 balconyCenter = attachPt + wallDir * (b.width * 0.5f) + wallNormal * (b.depth * 0.5f);

                    Vector3 worldForward = new Vector3(wallNormal.x, 0f, wallNormal.y);
                    Quaternion balcRot = Quaternion.LookRotation(worldForward, Vector3.up);
                    Vector3 balcOrigin = new Vector3(balconyCenter.x, b.elevation, balconyCenter.y);

                    float slabT = b.slabThickness > 0.01f ? b.slabThickness : 0.2f;
                    AddBox(opaqueCombines,
                        balcOrigin + balcRot * new Vector3(0f, -slabT * 0.5f, 0f),
                        new Vector3(b.width, slabT, b.depth),
                        balcRot);

                    if (b.railing != null)
                    {
                        float rh = b.railing.height > 0.1f ? b.railing.height : 1.05f;
                        float hw = b.width * 0.5f;
                        float hd = b.depth * 0.5f;
                        bool isGlass = string.Equals(b.railing.style, "Glass", StringComparison.OrdinalIgnoreCase);

                        void AddSimplifiedRailingEdge(Vector3 localCenter, float edgeLen, bool alongLocalX)
                        {
                            if (edgeLen < 0.05f) return;
                            float railH = 0.05f;
                            float railThick = 0.06f;
                            float parapetH = Mathf.Max(0.05f, rh - railH);
                            float parapetThick = isGlass ? 0.025f : 0.06f;

                            Vector3 railSize = alongLocalX ? new Vector3(edgeLen, railH, railThick) : new Vector3(railThick, railH, edgeLen);
                            Vector3 railPos = balcOrigin + balcRot * (localCenter + new Vector3(0f, rh - railH * 0.5f, 0f));
                            AddBox(opaqueCombines, railPos, railSize, balcRot, includeInBounds: false);

                            Vector3 parapetSize = alongLocalX ? new Vector3(edgeLen, parapetH, parapetThick) : new Vector3(parapetThick, parapetH, edgeLen);
                            Vector3 parapetPos = balcOrigin + balcRot * (localCenter + new Vector3(0f, parapetH * 0.5f, 0f));
                            AddBox(isGlass ? glassCombines : opaqueCombines, parapetPos, parapetSize, balcRot, includeInBounds: false);
                        }

                        if (b.railing.hasLeft) AddSimplifiedRailingEdge(new Vector3(-hw, 0f, 0f), b.depth, alongLocalX: false);
                        if (b.railing.hasFront) AddSimplifiedRailingEdge(new Vector3(0f, 0f, hd), b.width, alongLocalX: true);
                        if (b.railing.hasRight) AddSimplifiedRailingEdge(new Vector3(hw, 0f, 0f), b.depth, alongLocalX: false);
                    }
                }
            }
        }

        if (hasBounds)
        {
            footprintCenter = (minXZ + maxXZ) * 0.5f;
            footprintSize = new Vector2(Mathf.Max(1f, maxXZ.x - minXZ.x), Mathf.Max(1f, maxXZ.y - minXZ.y));
        }
        else
        {
            footprintCenter = Vector2.zero;
            footprintSize = new Vector2(w, d);
        }

        ReplaceMesh(ref opaqueShellMesh, CombineBoxes("TowerFloorShell_Opaque", opaqueCombines));
        ReplaceMesh(ref glassShellMesh, glassCombines.Count > 0 ? CombineBoxes("TowerFloorShell_Glass", glassCombines) : null);
        ReplaceMesh(ref roofParapetMesh, BuildRoofParapetMesh(unitCubeMesh, footprintCenter, footprintSize));
        ReplaceMesh(ref plinthMesh, BuildPlinthMesh(unitCubeMesh, footprintCenter, footprintSize));
        ReplaceMesh(ref highlightRingMesh, BuildHighlightRingMesh(unitCubeMesh, footprintCenter, footprintSize));

        DestroyImmediate(tempCube);

        RefreshStack();
    }

    public void ApplyVisibilityForMode(InteriorPrototype.CameraMode mode)
    {
        currentCameraMode = mode;

        bool isInteriorEditMode =
            mode == InteriorPrototype.CameraMode.Orbit ||
            mode == InteriorPrototype.CameraMode.TopDown;
        bool isOverview = mode == InteriorPrototype.CameraMode.TowerOverview;

        for (int i = 0; i < floorSlots.Count; i++)
        {
            var slot = floorSlots[i];
            if (slot == null || slot.opaqueRenderer == null) continue;

            bool isAboveActive = slot.floorIndex > activeFloorIndex;
            if (isInteriorEditMode && isAboveActive)
            {
                slot.opaqueRenderer.enabled = true;
                slot.opaqueRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                if (slot.glassRenderer != null) slot.glassRenderer.enabled = false;
            }
            else
            {
                slot.opaqueRenderer.enabled = true;
                slot.opaqueRenderer.shadowCastingMode = ShadowCastingMode.On;
                if (slot.glassRenderer != null)
                {
                    slot.glassRenderer.enabled = glassShellMesh != null;
                    slot.glassRenderer.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
        }

        if (plinthRenderer != null)
        {
            plinthRenderer.enabled = true;
            plinthRenderer.shadowCastingMode = ShadowCastingMode.On;
        }

        if (roofParapetRenderer != null)
        {
            if (isInteriorEditMode)
            {
                roofParapetRenderer.enabled = totalFloors > 1 || activeFloorIndex < totalFloors - 1;
                roofParapetRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            else
            {
                roofParapetRenderer.enabled = true;
                roofParapetRenderer.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        if (highlightRingRenderer != null)
        {
            highlightRingRenderer.enabled = isOverview;
            highlightRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    void BuildDefaultRoomShell(
        float w,
        float d,
        float h,
        Action<List<CombineInstance>, Vector3, Vector3, Quaternion, bool> addBox,
        List<CombineInstance> opaque,
        List<CombineInstance> glass)
    {
        const float t = 0.15f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;

        // Floor slab
        addBox(opaque, new Vector3(0f, -0.1f, 0f), new Vector3(w, 0.2f, d), Quaternion.identity, true);

        // Left & right walls
        addBox(opaque, new Vector3(-hw, h * 0.5f, 0f), new Vector3(t, h, d), Quaternion.identity, true);
        addBox(opaque, new Vector3(hw, h * 0.5f, 0f), new Vector3(t, h, d), Quaternion.identity, true);

        // Back wall (-Z) with centered 1.0m x 2.1m door opening
        float doorW = Mathf.Min(1.0f, w * 0.5f);
        float doorH = Mathf.Min(2.1f, h);
        float backSideW = (w - doorW) * 0.5f;
        if (backSideW > 0.01f)
        {
            addBox(opaque, new Vector3(-hw + backSideW * 0.5f, h * 0.5f, -hd), new Vector3(backSideW, h, t), Quaternion.identity, true);
            addBox(opaque, new Vector3(hw - backSideW * 0.5f, h * 0.5f, -hd), new Vector3(backSideW, h, t), Quaternion.identity, true);
        }
        if (h - doorH > 0.01f)
        {
            addBox(opaque, new Vector3(0f, (doorH + h) * 0.5f, -hd), new Vector3(doorW, h - doorH, t), Quaternion.identity, true);
        }

        // Front wall (+Z) with centered 2.0m x 1.2m window (sill 1.0m)
        float winW = Mathf.Min(2.0f, w * 0.6f);
        float sillH = Mathf.Min(1.0f, h * 0.4f);
        float winTop = Mathf.Min(sillH + 1.2f, h);
        float frontSideW = (w - winW) * 0.5f;
        if (frontSideW > 0.01f)
        {
            addBox(opaque, new Vector3(-hw + frontSideW * 0.5f, h * 0.5f, hd), new Vector3(frontSideW, h, t), Quaternion.identity, true);
            addBox(opaque, new Vector3(hw - frontSideW * 0.5f, h * 0.5f, hd), new Vector3(frontSideW, h, t), Quaternion.identity, true);
        }
        if (sillH > 0.01f)
        {
            addBox(opaque, new Vector3(0f, sillH * 0.5f, hd), new Vector3(winW, sillH, t), Quaternion.identity, true);
        }
        if (h - winTop > 0.01f)
        {
            addBox(opaque, new Vector3(0f, (winTop + h) * 0.5f, hd), new Vector3(winW, h - winTop, t), Quaternion.identity, true);
        }
        if (winTop - sillH > 0.05f)
        {
            addBox(glass, new Vector3(0f, (sillH + winTop) * 0.5f, hd), new Vector3(winW, winTop - sillH, 0.025f), Quaternion.identity, false);
        }
    }

    void RefreshStack()
    {
        EnsureMaterials();
        if (opaqueShellMesh == null)
        {
            RebuildFromActivePlan(null, footprintSize.x, footprintSize.y, shellWallHeight);
            return;
        }

        EnsureRootAndAccessories();

        int neededSlots = Mathf.Max(0, totalFloors - 1);

        while (floorSlots.Count < neededSlots)
        {
            floorSlots.Add(CreateFloorSlot());
        }
        while (floorSlots.Count > neededSlots)
        {
            int last = floorSlots.Count - 1;
            var slot = floorSlots[last];
            floorSlots.RemoveAt(last);
            if (slot != null && slot.root != null)
            {
                slot.root.SetActive(false);
                slot.root.transform.SetParent(null, false);
                SafeDestroy(slot.root);
            }
        }

        int slotIdx = 0;
        for (int f = 0; f < totalFloors; f++)
        {
            if (f == activeFloorIndex) continue;

            var slot = floorSlots[slotIdx++];
            slot.floorIndex = f;
            slot.root.name = "Floor_" + (f + 1);
            slot.root.transform.localPosition = new Vector3(0f, (f - activeFloorIndex) * floorToFloorHeight, 0f);
            slot.root.transform.localRotation = Quaternion.identity;

            if (slot.opaqueFilter != null) slot.opaqueFilter.sharedMesh = opaqueShellMesh;
            if (slot.opaqueRenderer != null) slot.opaqueRenderer.sharedMaterial = opaqueShellMaterial;

            if (glassShellMesh != null)
            {
                if (slot.glassObj == null)
                {
                    slot.glassObj = new GameObject("Glass");
                    slot.glassObj.transform.SetParent(slot.root.transform, false);
                    slot.glassFilter = slot.glassObj.AddComponent<MeshFilter>();
                    slot.glassRenderer = slot.glassObj.AddComponent<MeshRenderer>();
                    slot.glassRenderer.sharedMaterial = glassMaterial;
                    slot.glassRenderer.shadowCastingMode = ShadowCastingMode.Off;
                    slot.glassRenderer.receiveShadows = false;
                }
                slot.glassFilter.sharedMesh = glassShellMesh;
                slot.glassRenderer.sharedMaterial = glassMaterial;
            }
            else if (slot.glassObj != null)
            {
                slot.glassRenderer.enabled = false;
            }
        }

        // Single lightweight BoxCollider on Layer 2 (Ignore Raycast) ONLY for upper overhang above active floor
        bool hasUpperFloor = activeFloorIndex < totalFloors - 1;
        if (overhangObj != null)
        {
            overhangObj.SetActive(hasUpperFloor);
            if (hasUpperFloor && overhangCollider != null)
            {
                overhangObj.layer = IgnoreRaycastLayer;
                overhangObj.transform.localPosition = Vector3.zero;
                overhangCollider.center = new Vector3(footprintCenter.x, floorToFloorHeight - 0.1f, footprintCenter.y);
                overhangCollider.size = new Vector3(footprintSize.x, 0.2f, footprintSize.y);
            }
        }

        // Roof Parapet above top floor (TotalFloors - 1)
        if (roofParapetObj != null)
        {
            float topFloorBaseY = (totalFloors - 1 - activeFloorIndex) * floorToFloorHeight;
            roofParapetObj.transform.localPosition = new Vector3(0f, topFloorBaseY + shellWallHeight, 0f);
            if (roofParapetFilter != null) roofParapetFilter.sharedMesh = roofParapetMesh;
            if (roofParapetRenderer != null) roofParapetRenderer.sharedMaterial = opaqueShellMaterial;
        }

        // Ground Lobby Plinth below floor 0 touching GroundElevationY
        if (plinthObj != null)
        {
            plinthObj.transform.localPosition = new Vector3(0f, GroundElevationY, 0f);
            if (plinthFilter != null) plinthFilter.sharedMesh = plinthMesh;
            if (plinthRenderer != null) plinthRenderer.sharedMaterial = plinthMaterial;
        }

        // Active Floor Highlight Ring hugging Y = 0
        if (highlightRingObj != null)
        {
            highlightRingObj.transform.localPosition = Vector3.zero;
            if (highlightRingFilter != null) highlightRingFilter.sharedMesh = highlightRingMesh;
            if (highlightRingRenderer != null) highlightRingRenderer.sharedMaterial = highlightRingMaterial;
        }

        ApplyVisibilityForMode(currentCameraMode);
    }

    FloorSlot CreateFloorSlot()
    {
        var root = new GameObject("Floor_Slot");
        root.transform.SetParent(towerStackRoot.transform, false);
        var mf = root.AddComponent<MeshFilter>();
        mf.sharedMesh = opaqueShellMesh;
        var mr = root.AddComponent<MeshRenderer>();
        mr.sharedMaterial = opaqueShellMaterial;
        mr.receiveShadows = true;

        return new FloorSlot
        {
            root = root,
            opaqueFilter = mf,
            opaqueRenderer = mr,
            floorIndex = -1
        };
    }

    void EnsureRootAndAccessories()
    {
        if (towerStackRoot == null)
        {
            towerStackRoot = new GameObject("TowerStackRoot");
            towerStackRoot.transform.SetParent(transform, false);
            towerStackRoot.transform.localPosition = Vector3.zero;
            towerStackRoot.transform.localRotation = Quaternion.identity;
        }

        if (overhangObj == null)
        {
            overhangObj = new GameObject("UpperFloorOverhang");
            overhangObj.layer = IgnoreRaycastLayer;
            overhangObj.transform.SetParent(towerStackRoot.transform, false);
            overhangCollider = overhangObj.AddComponent<BoxCollider>();
        }

        if (roofParapetObj == null)
        {
            roofParapetObj = new GameObject("RoofParapet");
            roofParapetObj.transform.SetParent(towerStackRoot.transform, false);
            roofParapetFilter = roofParapetObj.AddComponent<MeshFilter>();
            roofParapetRenderer = roofParapetObj.AddComponent<MeshRenderer>();
            roofParapetRenderer.sharedMaterial = opaqueShellMaterial;
            roofParapetRenderer.receiveShadows = true;
        }

        if (plinthObj == null)
        {
            plinthObj = new GameObject("GroundLobbyPlinth");
            plinthObj.transform.SetParent(towerStackRoot.transform, false);
            plinthFilter = plinthObj.AddComponent<MeshFilter>();
            plinthRenderer = plinthObj.AddComponent<MeshRenderer>();
            plinthRenderer.sharedMaterial = plinthMaterial;
            plinthRenderer.receiveShadows = true;
        }

        if (highlightRingObj == null)
        {
            highlightRingObj = new GameObject("ActiveFloorHighlightRing");
            highlightRingObj.transform.SetParent(towerStackRoot.transform, false);
            highlightRingFilter = highlightRingObj.AddComponent<MeshFilter>();
            highlightRingRenderer = highlightRingObj.AddComponent<MeshRenderer>();
            highlightRingRenderer.sharedMaterial = highlightRingMaterial;
            highlightRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            highlightRingRenderer.receiveShadows = false;
            highlightRingRenderer.enabled = false;
        }
    }

    void EnsureMaterials()
    {
        if (opaqueShellMaterial == null)
        {
            Shader lit = FindLitShader();
            opaqueShellMaterial = new Material(lit) { name = "TowerShell_Opaque", enableInstancing = true };
            SetColor(opaqueShellMaterial, ShellColor);
            if (opaqueShellMaterial.HasProperty("_Smoothness")) opaqueShellMaterial.SetFloat("_Smoothness", 0.15f);
            if (opaqueShellMaterial.HasProperty("_Metallic")) opaqueShellMaterial.SetFloat("_Metallic", 0f);
        }

        if (plinthMaterial == null)
        {
            Shader lit = FindLitShader();
            plinthMaterial = new Material(lit) { name = "TowerPlinth_Opaque", enableInstancing = true };
            SetColor(plinthMaterial, PlinthColor);
            if (plinthMaterial.HasProperty("_Smoothness")) plinthMaterial.SetFloat("_Smoothness", 0.12f);
            if (plinthMaterial.HasProperty("_Metallic")) plinthMaterial.SetFloat("_Metallic", 0f);
        }

        if (glassMaterial == null)
        {
            Shader lit = FindLitShader();
            glassMaterial = new Material(lit) { name = "TowerShell_Glass", enableInstancing = true };
            SetColor(glassMaterial, GlassColor);
            if (glassMaterial.HasProperty("_Surface")) glassMaterial.SetFloat("_Surface", 1f);
            if (glassMaterial.HasProperty("_Blend")) glassMaterial.SetFloat("_Blend", 0f);
            if (glassMaterial.HasProperty("_SrcBlend")) glassMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (glassMaterial.HasProperty("_DstBlend")) glassMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (glassMaterial.HasProperty("_ZWrite")) glassMaterial.SetFloat("_ZWrite", 0f);
            if (glassMaterial.HasProperty("_Smoothness")) glassMaterial.SetFloat("_Smoothness", 0.85f);
            glassMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glassMaterial.renderQueue = (int)RenderQueue.Transparent;
        }

        if (highlightRingMaterial == null)
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null) unlit = Shader.Find("Unlit/Color");
            if (unlit == null) unlit = FindLitShader();
            highlightRingMaterial = new Material(unlit) { name = "TowerActiveFloor_Highlight", enableInstancing = true };
            SetColor(highlightRingMaterial, HighlightColor);
        }
    }

    static Shader FindLitShader()
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        if (s == null) s = Shader.Find("Diffuse");
        return s;
    }

    static void SetColor(Material mat, Color color)
    {
        if (mat == null) return;
        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
    }

    static Mesh CombineBoxes(string meshName, List<CombineInstance> combines)
    {
        var mesh = new Mesh { name = meshName };
        if (combines == null || combines.Count == 0) return mesh;

        int estimatedVerts = combines.Count * 24;
        if (estimatedVerts > 65000) mesh.indexFormat = IndexFormat.UInt32;

        mesh.CombineMeshes(combines.ToArray(), true, true);
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildRoofParapetMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        const float slabH = 0.2f;
        const float parapetH = 1.0f;
        const float parapetT = 0.2f;

        float w = size.x + 0.16f;
        float d = size.y + 0.16f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;
        float parapetY = slabH + parapetH * 0.5f;

        var combines = new List<CombineInstance>(5)
        {
            // Roof cap slab
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, slabH * 0.5f, center.y), Quaternion.identity, new Vector3(w, slabH, d))
            },
            // North (+Z) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, parapetY, center.y + hd - parapetT * 0.5f), Quaternion.identity, new Vector3(w, parapetH, parapetT))
            },
            // South (-Z) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, parapetY, center.y - hd + parapetT * 0.5f), Quaternion.identity, new Vector3(w, parapetH, parapetT))
            },
            // East (+X) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x + hw - parapetT * 0.5f, parapetY, center.y), Quaternion.identity, new Vector3(parapetT, parapetH, Mathf.Max(0.1f, d - parapetT * 2f)))
            },
            // West (-X) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x - hw + parapetT * 0.5f, parapetY, center.y), Quaternion.identity, new Vector3(parapetT, parapetH, Mathf.Max(0.1f, d - parapetT * 2f)))
            }
        };

        return CombineBoxes("TowerRoofParapet", combines);
    }

    static Mesh BuildPlinthMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        // 0.6m podium base below floor 0 touching GroundElevationY (top sits 0.04m above ground plane to avoid Z-fighting)
        const float plinthH = 0.6f;
        const float margin = 0.8f;
        var combines = new List<CombineInstance>(1)
        {
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(
                    new Vector3(center.x, 0.04f - plinthH * 0.5f, center.y),
                    Quaternion.identity,
                    new Vector3(size.x + margin, plinthH, size.y + margin))
            }
        };
        return CombineBoxes("TowerGroundPlinth", combines);
    }

    static Mesh BuildHighlightRingMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        const float ringH = 0.14f;
        const float ringT = 0.09f;
        const float offset = 0.10f;

        float w = size.x + offset * 2f;
        float d = size.y + offset * 2f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;

        var combines = new List<CombineInstance>(4)
        {
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, 0f, center.y + hd), Quaternion.identity, new Vector3(w + ringT, ringH, ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, 0f, center.y - hd), Quaternion.identity, new Vector3(w + ringT, ringH, ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x + hw, 0f, center.y), Quaternion.identity, new Vector3(ringT, ringH, d + ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x - hw, 0f, center.y), Quaternion.identity, new Vector3(ringT, ringH, d + ringT))
            }
        };

        return CombineBoxes("TowerActiveFloorHighlight", combines);
    }

    static void ReplaceMesh(ref Mesh target, Mesh next)
    {
        if (target != null) SafeDestroy(target);
        target = next;
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    void OnDestroy()
    {
        if (towerStackRoot != null) SafeDestroy(towerStackRoot);
        floorSlots.Clear();

        ReplaceMesh(ref opaqueShellMesh, null);
        ReplaceMesh(ref glassShellMesh, null);
        ReplaceMesh(ref roofParapetMesh, null);
        ReplaceMesh(ref plinthMesh, null);
        ReplaceMesh(ref highlightRingMesh, null);

        if (opaqueShellMaterial != null) SafeDestroy(opaqueShellMaterial);
        if (plinthMaterial != null) SafeDestroy(plinthMaterial);
        if (glassMaterial != null) SafeDestroy(glassMaterial);
        if (highlightRingMaterial != null) SafeDestroy(highlightRingMaterial);
    }
}
