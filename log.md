# Interior Prototype - Changelog & Modification Log

This document tracks all modifications, architectural improvements, and feature additions starting from Phase 3 completion onwards.

---

## [Phase 4 — Milestone 1] Quality of Life (QoL): Controls, Feel & Engine Reliability

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)  

### Files Modified & Backed Up
- **Backup created:** `C:\Users\pulki\Interior 2\backup_phase3\`
- **Files modified:**
  - `Assets/Scripts/InteriorPrototype.cs`
  - `Assets/Scripts/InteriorPrototype.Project.cs`

### Implemented Features

1. **Smooth Camera System (`LateUpdateCamera`):**
   - Added separate target and current transforms: `targetFocus`, `currentFocus`, `targetYaw`, `currentYaw`, `targetPitch`, `currentPitch`, `targetDistance`, `currentDistance`.
   - Used `Vector3.SmoothDamp` (0.06s) and `Mathf.SmoothDampAngle` (0.08s) for smooth ease-in/ease-out without drift.
   - Zoom smoothing (`Mathf.SmoothDamp` 0.12s) bounded between 2m and 40m.
   - Dynamic pan scaling: `panScale = Mathf.Clamp(targetDistance * 0.012f, 0.03f, 0.35f)`, giving finer control when zoomed in on furniture and faster movement when zoomed out.
   - Added **F** key shortcut to focus camera smoothly on the currently selected furniture.

2. **Snapping Toolbar & Freehand Precision:**
   - Added position snapping options: `[Off, 0.05m, 0.1m, 0.25m, 0.5m]` (default: `0.1m`).
   - Added rotation snapping options: `[5°, 15°, 45°, 90°]` (default: `15°`).
   - Added **Shift** key support: Holding Shift temporarily sets position snapping to 0 for smooth freehand micro-adjustments.
   - Interactive GUI toolbar toggles directly in the control panel.

3. **Grab Offset Preservation (No "Jump-to-Center"):**
   - When moving an existing item (`BeginMoveExisting`), calculates `grabOffset = item.data.position - hitFloorPoint`.
   - While dragging, the object remains pinned under the cursor at the exact grab point rather than abruptly centering.
   - Catalog placements remain centered (`grabOffset = Vector3.zero`).

4. **3D Collision Detection & Real Placement Rules:**
   - Evaluates rotated 3D bounding boxes using `Physics.OverlapBox`.
   - Tests against:
     - Floor boundaries (`Fits`).
     - Wall colliders (rejects with reason: *"Intersects wall"*).
     - Other placed furniture (rejects with reason: *"Blocked by furniture"*).
   - Ignores the moving object's own colliders, floor colliders, and selection visuals.

5. **Visual Feedback & 3D Selection Bounding Box:**
   - Real-time placement preview color tinting:
     - **Green (`#3FF259`)** when valid.
     - **Red (`#F23F3F`)** when invalid.
   - On-screen reason feedback displays exact issue when placement is blocked.
   - Procedural cyan wireframe bounding box (`selectionBox`) rendered around selected objects with 12 edge pillars.

6. **Action-Boundary History & 60s Autosave:**
   - Replaced per-frame `CaptureProject()` serialization with explicit `CommitProjectState()` called only on action boundaries (placement confirmed, item moved, item rotated, item deleted, wall painted, layout generated).
   - Camera transforms (`targetFocus`, `targetYaw`, etc.) are preserved across undo/redo operations so restoring a state never resets or jerks the viewport.
   - Added dirty tracking (`isDirty`) with visual indicator `• (Unsaved)` on the panel header.
   - Automatic background autosave every 60 seconds to `interior-project-v3.autosave.json` whenever unsaved changes exist and the user is not actively placing an item.

---

## [Bugfix] Wall Painting Undo/Redo & Layout Stability

**Date:** 2026-10-15  
**Status:** Resolved & Verified  

### Cause of the Issue
1. During `RestoreProject`, if `state.layout != null`, it was calling `GeneratePlan(state.layout)`, which triggered `CommitProjectState()` inside the restore flow. This corrupted the `undoStates` and `redoStates` stacks.
2. In `ParseProject`, calling `ValidateExternal` during memory-snapshot undo/redo invoked strict floor-plan geometry checks that threw exceptions like *"Trace at least one wall"* or *"Wall lies outside the floor"*, immediately aborting the undo.
3. Every undo operation was completely destroying all walls, colliders, and GameObjects, even for a simple wall color change or furniture reposition.

### Solution
1. **Separated Internal Plan Generation:** `GeneratePlanInternal` builds architectural geometry without committing to history. `CommitProjectState()` is only called on user-initiated layout changes.
2. **Layout Stability Check (`LayoutMatches`):** Before restoring, compares `state.layout` with `activeLayout`. If the architectural walls/openings haven't changed (such as when painting a wall or moving furniture), the walls, colliders, and mesh are **never destroyed or recreated**. Only the surface colors (`wallFaces.sharedMaterial.color`) and furniture items are updated.
3. **Bypass Layout Validation on Memory Undo:** `ParseProject` now accepts `validateLayout: false` during `UndoProject()` and `RedoProject()`. Full validation is reserved exclusively for loading external files from disk.
4. **Color Change Guard:** Painting only commits history when `r.sharedMaterial.color != activeColor`, avoiding redundant snapshot entries on repeated clicks.

---

## [Phase 4 — Milestone 2] Modern uGUI Interface (Phase 4B)

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)  

### Files Added / Modified
- **New file created:** `Assets/Scripts/EditorUIManager.cs`
- **Files updated:** `Assets/Scripts/InteriorPrototype.cs`, `Assets/Scripts/InteriorPrototype.Project.cs`

### Implemented Features
1. **Modern Screen-Space Overlay Canvas (`EditorCanvas`):**
   - Configured with `CanvasScaler` targeting 1920 × 1080 reference resolution (0.5 match).
   - Integrates with `EventSystem` and `StandaloneInputModule` for full legacy input compatibility.
   - Built with dark blue-grey theme: Background `#1A1E29`, Panels `#242938`, Buttons `#333D52`, Accent `#2985E0`.

2. **TopBar (Height 48px):**
   - Application title with live amber `• (Unsaved)` dirty indicator.
   - Action buttons: `[ ↶ Undo ]`, `[ ↷ Redo ]`, `[ 💾 Save ]`, `[ 📂 Load ]`.
   - View controls: `[ 🌐 View ]` (Top-Down / Orbit toggle), `[ 🎯 Reset ]` (re-center), `[ 🏢 Walls ]` (show/hide).
   - Interactive Snapping Toolbar: Pos snap buttons `[Off, 0.05m, 0.1m, 0.25m, 0.5m]`, Rot snap `[5°, 15°, 45°, 90°]` with active button highlighting.

3. **ModeSidebar (Left Dock, Width 100px):**
   - 4 Category Mode Tabs with active highlighting:
     - **Build**
     - **Decorate**
     - **Lights**
     - **Materials**

4. **ModeContentPanel (Docked next to sidebar, Width 200px):**
   - **Build:** Launch floor-plan tracing (`📐 Edit Floor Plan`) and toggle wall visibility.
   - **Decorate:** Catalog buttons for `+ Sofa`, `+ Bed`, `+ Table`, `+ Chair`.
   - **Lights:** Catalog buttons for `+ Floor Lamp`, `+ Ceiling Light`.
   - **Materials:** 6 clickable color palette swatches, `🖌️ Paint Wall Faces` toggle button, and `📂 Import Old Deco`.

5. **Contextual InspectorPanel (Right Dock, Width 250px):**
   - Appears automatically only when an item is selected; collapses when idle.
   - Header with selected item name, real-time X/Z position, and rotation angle.
   - Action buttons: `[ ✥ Move ]`, `[ ↻ Rotate ]`, `[ 📑 Duplicate ]`, `[ 🎨 Apply Active Color ]`, `[ 🎯 Focus (F) ]`, `[ 🗑️ Delete ]`.
   - If light fixture selected: Live toggle `💡 Light Power`, interactive `Intensity` slider (0–10), and `Range` slider (1–15m).

6. **BottomHelpBar (Height 36px):**
   - Context-aware help strip displaying active shortcuts and tool statuses.

7. **Toast Notifications:**
   - Floating top-center banner with auto-fade for confirmations: *"Project saved"*, *"Undo complete"*, *"Wall painting active"*.

8. **Central UI Raycast Blocking:**
   - All panels have `raycastTarget = true`, so mouse hovering or clicking on UI elements automatically blocks scene selection and camera orbiting.

---

## [Bugfix & Polish] UI Blurriness/Scaling & Wall Vanishing on Undo

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)  

### Root Cause Analysis (From `error.png`)
1. **Wall Disappearance on Ctrl+Z:**
   - Unity's `JsonUtility` instantiates all non-null serializable classes upon deserialization. When the default sample room was saved, `activeLayout` was `null`, but deserialization turned it into an empty `Plan` object with `walls.Count == 0`.
   - `LayoutMatches` saw `a.layout != null` (empty plan) vs `activeLayout == null` and wrongly reported `layoutChanged = true`.
   - Because `state.layout` was not null, it called `GeneratePlanInternal` with the empty plan (0 walls), destroying the default sample room walls and leaving only the floor!
   - Redo subsequently failed because history state tracking was confused by the empty plan.
2. **Tiny & Blurry UI:**
   - `CanvasScaler` was set to `ScaleWithScreenSize(1920, 1080)`. In the docked Unity Game window (~900–1000px wide), the canvas scaled down to 50% physical size, making 13px fonts render at 6.5px and appear illegibly blurry.
3. **UI Overlaps:**
   - The legacy `FloorPlanEditor.cs` OnGUI button `"Edit floor plan"` was still rendering in the top-right corner over the TopBar snapping buttons.
   - Child elements in subpanels lacked explicit top anchors, causing headers and buttons to drift into the center.

### Solutions Applied
1. **HasCustomLayout Check:** Added `bool HasCustomLayout(Plan p) => p != null && p.walls != null && p.walls.Count > 0;`. If a plan has 0 walls, it is properly recognized as the default sample room. The sample room walls are **never destroyed on undo/redo**.
2. **Redo Stack Preservation:** `undoStates.RemoveAt()` now occurs before state restoration, and `redoStates.Add(current)` reliably pushes the state, making Ctrl+Z and Ctrl+Y cycles 100% reversible.
3. **Razor-Sharp UI (`ConstantPixelSize`):** Switched `CanvasScaler` to `ScaleMode.ConstantPixelSize` with `scaleFactor = 1.0f`. Fonts (14–16px bold) render at true screen pixels with crisp contrast, zero blurriness, and no scaling artifacts.
4. **Clean Top-Anchored Layouts:** Fixed pivots and anchors (`pivot = (0.5f, 1f)`, `anchorMin = (0.5f, 1f)`, `anchorMax = (0.5f, 1f)`) across all subpanels so content cascades neatly from the top.
5. **Hide Legacy OnGUI Button:** `FloorPlanEditor.cs` now hides its legacy top-right `"Edit floor plan"` button when `app.useUGUI` is active, completely eliminating the overlap.

---

## [Phase 4 — Milestone 3] Modern uGUI Floor Plan Tracing Editor (Phase 4B Completion)

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Files Modified
- `Assets/Scripts/FloorPlanEditor.cs`
- `Assets/Scripts/EditorUIManager.cs`

### Motivation & User Request
When navigating to `Build -> 📐 Edit Floor Plan`, the system previously displayed the legacy IMGUI panel (`GUILayout.BeginArea` with tiny fonts and low-res buttons). The user requested upgrading this interface to match the modern, sharp, high-contrast uGUI styling introduced in the 3D room editor.

### Implemented Features & Architecture

1. **Dedicated Floor Plan Canvas (`FloorPlanCanvas`):**
   - Configured with `CanvasScaler` in `ConstantPixelSize` mode (scale factor 1.0) and sorting order 110, ensuring razor-sharp typography and layout fidelity on all display resolutions.
   - Seamless visibility synchronization: Hides the main 3D `EditorCanvas` when tracing begins, and cleanly restores it when exiting or generating the 3D room.
   - Graphic Raycaster integrated to prevent canvas drawing clicks from passing through UI buttons or input fields.

2. **Modern Sidebar (Width 340px) with Dark Theme:**
   - **Header Bar:** Sleek top header (`📐 FLOOR PLAN TRACING`) with a quick exit close button (`✕`).
   - **Scrollable Body:** `ScrollRect` with `RectMask2D`, `VerticalLayoutGroup`, and `ContentSizeFitter` for smooth mouse-wheel scrolling on any screen height.
   - **Section 1 (Blueprint Image):** Input field for local image path, native OS file picker (`📂 Browse...` via `EditorUtility.OpenFilePanel`), and `Load Blueprint` button.
   - **Section 2 (Scale Calibration):** Real-time scale status badge (`Status: Not Calibrated` / `Calibrated: 1m = X px`), input field for known distance (m), `Apply Scale` button, and `🎯 Pick 2 Calibration Points` button with active state highlighting.
   - **Section 3 (Wall Specifications):** Wall height input field (default 2.8m) with `Apply Height` validation.
   - **Section 4 (Drawing Tools):** Modern toggle button grid for `[ 🧱 Wall ]`, `[ 👆 Select ]`, `[ 🚪 Door ]`, `[ 🪟 Window ]` with active blue accent highlighting and dimension helper subtext.
   - **Section 5 (Selection & Editing):** Live room summary (`Walls: X | Floor: W × D m`), selected wall inspector with opening count, `Remove Opening` button, `🗑️ Delete Wall` (danger red), and `Undo / Remove Last Wall`.
   - **Section 6 (Generation & Project):** `💾 Save JSON`, `📂 Load JSON`, prominent green `🚀 GENERATE 3D MODEL` action button, and `↩️ Return to 3D Editor`.
   - **Section 7 (Status & Shortcuts):** High-contrast cyan status readout and quick-reference cheat sheet for left-click tracing, auto-snap, Escape, and right-click cancel.

3. **Enhanced 2D Tracing Viewport:**
   - Offset tracing canvas cleanly to the right of the sidebar (`x: 360px .. Screen.width`).
   - Deep slate canvas background with centered placeholder graphics when no image is loaded.
   - **Vertex Snap Points:** Added crisp vertex dots on all wall endpoints (`Dot()`), giving visual clarity for snap targets.
   - **Live Snap Hover Indicator:** Hovering near any existing wall vertex within snap distance (`< 0.18m`) now highlights the snap point in bright green.
   - Opening color differentiation: Orange lines for doors (`sill == 0`), cyan lines for windows (`sill > 0`).
   - **Right-Click Cancel:** Right-clicking anywhere cancels the current active wall chain or calibration line.

4. **Backward Compatibility:**
   - Legacy IMGUI fallback is preserved if `app.useUGUI` is set to `false`.

---

## [Phase 4 — Milestone 4] Floor Plan Sliding Bars & Accordion Container Overhaul

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
The user reported: *"in floor plan tracing add a sliding bar in each of the container as most of the stuff is getting hidden"*.
When running in compact or docked Game views (e.g. 500px–700px height), the floor plan sidebar content exceeded the screen height. Because the scroll view lacked a visible scrollbar and containers were fixed, bottom sections (such as Drawing Tools, Wall Selection, and Generate 3D) were pushed off-screen and inaccessible.

### Implemented Solutions

1. **Master Sidebar Vertical Sliding Bar (`PlanScrollbar`):**
   - Added a dedicated, permanent `Scrollbar` component on the right edge of `PlanScrollView`.
   - Styled with a dark track (`#141720`) and blue-grey sliding handle (`#475E82` / `#2985E0` on drag).
   - Allows dragging the sliding bar or using mouse-wheel anywhere on the sidebar to slide smoothly through all controls.

2. **Collapsible Accordion Containers:**
   - Transformed all 7 cards into collapsible accordion containers with interactive headers:
     - `▼  1. BLUEPRINT IMAGE`
     - `▼  2. SCALE CALIBRATION`
     - `▼  3. WALL SPECIFICATIONS`
     - `▼  4. DRAWING TOOLS`
     - `▼  5. SELECTION & EDITING`
     - `▼  6. GENERATION & STORAGE`
     - `▼  7. STATUS & SHORTCUTS`
   - Clicking any header collapses the container to a 32px bar (`►`), shrinking overall sidebar height so all containers easily fit on even small screens without scrolling.

3. **Horizontal Value Sliding Bars (Sliders):**
   - **Scale Calibration Container:** Added an interactive horizontal sliding bar (slider) for Known Distance (0.5m – 15.0m), two-way synchronized with the input field.
   - **Wall Specifications Container:** Added an interactive horizontal sliding bar (slider) for Wall Height (2.2m – 6.0m), dynamically updating 3D wall height in real-time.

4. **Internal Sliding Bars for Scrollable Content:**
   - **Wall Selection & List Container:** Added a scrollable list view with its own **vertical sliding bar (Scrollbar)**. Displays all traced walls with length and opening count, plus direct `Select` and `✕` delete buttons.
   - **Status & Shortcuts Container:** Added a scrollable view with its own **vertical sliding bar (Scrollbar)** for status logs and keyboard shortcut reference.

---

## [Phase 4 — Milestone 5] Blueprint Image Browsing & Path Resolution Bugfix

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Root Cause Analysis
1. **OpenFilePanel Filter Mismatch:** `EditorUtility.OpenFilePanel` was called with `"png,jpg,jpeg"` as the extension filter. On Windows, Unity formats this into `*.png,jpg,jpeg`, which Windows file dialog rejects or uses literally, preventing image files from appearing or aborting the dialog.
2. **Raycast Blocking on Card Body:** In `CreateCollapsibleCard`, `card.body` was instantiated via `CreatePanel` which added a transparent `Image` with `raycastTarget = true`. Because `vlg.childControlHeight` was false on the card root, `card.body` had zero layout height and its transparent graphic blocked or swallowed mouse clicks over child buttons (`Browse...` and `Load Image`).
3. **Stale Path on Load Button Click:** The `Load Image` button was invoking `LoadImage(imagePath)` using the cached variable rather than reading `imagePathInput.text`. If the user pasted or typed a path without unfocusing/pressing Enter, `imagePath` was still empty, causing `File.ReadAllBytes("")` to throw an argument exception.
4. **Standalone Build Missing Dialog:** In non-editor builds, `#if UNITY_EDITOR` fell back to a plain text notice without any OS file dialog.

### Implemented Solutions
1. **Fixed File Filter:** Updated `EditorUtility.OpenFilePanel("Select Floor Plan Image", "", "")` with an empty extension string, allowing Windows to display all image files (`*.*`) reliably without filtering errors.
2. **Clean Raycasting & Layout:** Removed the transparent Image on `card.body` (using a clean `RectTransform`), and set `childControlHeight = true` on `card.root.vlg` so buttons receive clicks directly.
3. **Direct Input Reading & Enter Key Support:**
   - `Load Image` now directly inspects `imagePathInput.text`.
   - Added `ifield.onSubmit.AddListener` so pressing **Enter** in the input field immediately loads the blueprint.
   - Added `ifield.onValueChanged.AddListener` to synchronize `imagePath` on every keystroke.
4. **Smart Path Resolution:** `LoadImage` automatically trims surrounding quotes (`"` and `'`), checks relative paths against the project root (`Application.dataPath`), and displays clear, localized error/success feedback directly under the buttons (`blueprintStatusText`).
5. **1-Click Sample Blueprint Button (`📄 Sample`):** Added a dedicated button that automatically locates and loads `sample_floorplan.png` with a single click.
6. **Standalone Windows OpenFileDialog:** Added a lightweight PowerShell/Win32 fallback file dialog for standalone builds when running outside the Unity Editor.

---

## [Phase 4 — Milestone 6] Decorate Mode Inspector Scrollbar & Light Sub-Setting Boxes

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
The user reported: *"now back to the work. In the normal decorate mode I placed lights but the settings for lights werent scrollable so the range and stuff were not accessible, add a scrollbar and box box sizes for each sub setting like this."*

### Root Cause Analysis
1. **Unbounded Vertical Stacking:** `EditorUIManager.BuildInspectorPanel()` positioned all elements down to `y = -500px` using hardcoded negative Y offsets on a non-scrollable panel. On any screen resolution or window height below ~750px, the bottom light controls (intensity and range sliders) were completely clipped and unclickable.
2. **Missing Slider Graphics:** The original `CreateSlider` helper lacked `fillRect` and `handleRect` configurations, rendering sliders as plain static rectangles without draggable thumb handles or colored fill tracks.
3. **Flat, Cramped Layout:** Inspector elements lacked visual hierarchy and card container structures, making it hard to distinguish item transforms from light properties.

### Implemented Solutions
1. **Scrollable Inspector Panel (`ScrollRect` + Permanent `Scrollbar`):**
   - Transformed `InspectorPanel` into a scrollable container with `ScrollRect`, `RectMask2D`, `VerticalLayoutGroup`, and `ContentSizeFitter`.
   - Added a permanent vertical scrollbar (`InspScrollbar`, 10px width) with dark track (`#141720`) and blue-grey sliding handle (`#475E82` / `#2985E0` on drag).
   - Mouse wheel and drag scrolling fully supported across the entire inspector area.
2. **Three High-Contrast Card Containers:**
   - **`BoxInfo` (74px):** Displays item kind, 2D coordinates (X, Z), and rotation angle in degrees.
   - **`BoxActions` (188px):** Clean 2-column grid for Move, Rotate, Duplicate, Focus View (`F`), full-width Apply Color, and Delete Item.
   - **`BoxLights` (224px):** Dedicated container that automatically activates when a light item (Ceiling light / Floor lamp) is selected.
3. **Distinct Sub-Setting Boxes for Lights:**
   - **`SubBox_Power` (36px):** Dark sub-card with interactive power toggle and live status badge (`● ON` green `#59D874` / `○ OFF` muted gray).
   - **`SubBox_Intensity` (66px):** Dark sub-card with live intensity readout (`0.0` - `10.0`) and styled horizontal slider with fill bar and draggable handle.
   - **`SubBox_Range` (66px):** Dark sub-card with live range readout (`1.0m` - `15.0m`) and styled horizontal slider with fill bar and draggable handle.
4. **Header Bar with Quick Deselect:**
   - Added top header with title and close button (`✕`) wired to `app.Deselect()` to clear the selection instantly.

---

## [Phase 4 — Milestone 7] Phase 3.5 Backup, Carpets Stacking & Wall Decor Snapping

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
The user requested: *"start with step 1 but before u do it, make a backuip of this phase 3.5 and keep updating the log.md regularly"*.
Step 1 focused on solving the two foundational edge cases:
1. **Carpets / Floor Coverings:** Must allow other furniture (tables, chairs, sofas) to sit on top without placement collision errors, and avoid z-fighting with the floor.
2. **Wall Decor (Paintings, Mirrors, Wall Panels, Clocks):** Must snap to vertical wall faces, auto-align with wall normals, and slide along walls without triggering wall-penetration collision errors.

### Implemented Solutions

1. **Phase 3.5 Backup Created:**
   - Created full backup directory: `C:\Users\pulki\Interior 2\backup_phase3.5`.
   - Preserved state of `InteriorPrototype.cs`, `EditorUIManager.cs`, `FloorPlanEditor.cs`, and `InteriorPrototype.Project.cs`.

2. **Placement Plane Architecture (`InteriorPrototype.cs`):**
   - Added category classification helpers:
     - `IsWallMounted(kind)`: `"Painting"`, `"Mirror"`, `"Wall clock"`, `"Wall panel"`.
     - `IsFloorCovering(kind)`: `"Carpet"`, `"Round carpet"`, `"Runner rug"`.
   - Updated `Footprint()` with precise physical dimensions for all 7 new item types.

3. **Carpets & Pass-Through Stacking System:**
   - **Sub-Millimeter Elevation:** Carpets spawn at `y = 0.006f` with `0.012f` thickness, eliminating Z-fighting with the floor while resting visually beneath furniture legs.
   - **Collision Pass-Through in `ValidatePlacement()`:**
     - When placing furniture: Overlap checks explicitly ignore all `IsFloorCovering` items, allowing tables/chairs/sofas to be placed on carpets.
     - When placing a carpet: Furniture collisions are ignored, allowing carpets to slide underneath existing room arrangements.
     - Room boundaries (`Fits()`) and wall penetration checks remain strictly enforced.
   - **Procedural Carpet Varieties in `BuildCarpet()`:**
     - **Carpet:** Rectangular `(2.4m x 1.6m)` with decorative inner border inlay.
     - **Round Carpet:** Circular disc `(1.8m x 1.8m)` with contrasting accent rim and center star/rosette.
     - **Runner Rug:** Long hallway runner `(0.8m x 2.4m)` with end tassels/fringes.

4. **Wall Decor Snapping & Normal Alignment System:**
   - **Wall-Face Raycasting in `Update()`:** When placing or moving wall-mounted items, camera rays target wall colliders instead of the floor plane.
   - **Surface Normal Auto-Alignment:** Extracts the horizontal wall normal (`Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized`) and rotates the item with `Quaternion.LookRotation(normal, Vector3.up)`, ensuring decor always faces cleanly into the room.
   - **Surface Standoff & Height Clamping:** Position set to `hit.point + normal * 0.025f` (preventing clipping into wall geometry) with Y clamped between `0.4m` and `Height - 0.4m`.
   - **Wall Collision Exemption in `ValidatePlacement()`:** Wall decor is permitted to rest on walls, only failing validation if overlapping another wall-mounted piece.
   - **Procedural Wall Decor Varieties in `BuildWallDecor()`:**
     - **Painting:** Dark wooden frame with recessed art canvas that takes the active palette color.
     - **Mirror:** Brushed metallic frame with high-reflectivity silver-blue tinted glass (`MirrorGlass`).
     - **Wall Clock:** Wooden casing, white dial face, and black clock hands (`ClockHands`).
     - **Wall Panel:** Dark acoustic backing board with 6 vertical wood slats.
   - In `Apply()`, sub-components (`MirrorGlass`, `ClockHands`, `Fringe`) are preserved when items are recolored.

5. **Scrollable Item Catalog in Editor UI (`EditorUIManager.cs`):**
   - Converted `DecoSubPanel` into a scrollable `ScrollRect` with permanent vertical `Scrollbar`.
   - Structured into 3 clear categorized sections:
     - `🛋️  FURNITURE` (Sofa, Bed, Table, Chair)
     - `🧶  CARPETS & RUGS` (Carpet, Round Carpet, Runner Rug)
     - `🖼️  WALL DECOR` (Painting, Mirror, Wall Clock, Wall Panel)
   - Synchronized IMGUI fallback in `InteriorPrototype.OnGUI()`.



---

## [Phase 4 — Milestone 8] Version 4.0: Furniture Variety, White Soft Parts & Bottom 3D Spinning Turntable Tray

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
The user requested:
1. **Furniture Variety:** Expand catalog to 3–4 distinct variants per category (Sofas, Beds, Chairs, Tables, Lights, Carpets, Wall Decor) with realistic architectural detail.
2. **GUI Overhaul:** Replace vertical stacking in the left sidebar with clean top-level categories only (`🛋️ Sofas`, `🛏️ Beds`, `🪑 Chairs`, `🪵 Tables`, `💡 Lights`, `🧶 Carpets`, `🖼️ Wall Decor`).
3. **Bottom-Center Tray (Horizontal Drawer):** Clicking any category opens a bottom-center container populated by the variant children of that category.
4. **70:30 Card Styling with 3D Spinning Turntable:** Each card features 70% image area and 30% text. The image displays the 3D model spinning slowly in a loop (left to right) on a turntable, with the furniture name displayed below.
5. **White Soft Parts Default:** For all soft parts (bed pillows, mattresses, sofa cushions, chair pads), color them clean white (`#F4F6F8`) by default for immersive realism, while frames/bases inherit the selected palette color.
6. **Backup & Logging:** Create full backup of the preceding version (`backup_phase4`) and keep `log.md` updated.

### Implemented Solutions

1. **Phase 4 Backup Created:**
   - Backed up all Phase 3.5 code and scripts into `C:\Users\pulki\Interior 2\backup_phase4`.

2. **Full Suite of 25 Procedural Furniture Variants (`InteriorPrototype.cs`):**
   - **Sofas:**
     - `3-Seater Sofa`: 2.3m wide frame with 3 separate plump seat cushions, 3 back cushions, padded armrests, and 4 tapered legs.
     - `L-Sectional Sofa`: 2.6m × 1.8m modular sectional with continuous base, chaise lounge extension, corner and side cushions.
     - `Loveseat`: 1.5m compact 2-seater with twin plush cushions and rounded armrests.
     - `Daybed Lounger`: 2.0m × 0.85m low-profile platform with full-length mattress, bolster roll, and backrest ledge.
   - **Beds:**
     - `Double Bed`: 2.0m × 1.8m frame with headboard, thick mattress, dual sleep pillows, and folded accent blanket.
     - `Single Bed`: 2.0m × 1.1m twin frame with single plush pillow and mattress.
     - `Bunk Bed`: 2.0m × 1.1m × 1.8m 2-tier dual bunk bed with corner posts, safety guardrails, side ladder, and dual mattresses/pillows.
   - **Chairs:**
     - `Dining Chair`: Modern wooden chair with cushioned seat pad, 4 round legs, and curved slat backrest.
     - `Office Chair`: Swivel office chair with 5-star castor base, center pneumatic piston, contoured cushioned seat, tall lumbar backrest, and dual loop armrests.
     - `Lounge Armchair`: Deep club armchair with thick wrap-around wings, deep seat cushion, and angled wooden legs.
     - `Bar Stool`: 0.85m tall stool with 4 braced legs, circular foot ring, and padded round seat pad.
   - **Tables:**
     - `Dining Table`: 1.8m × 0.95m rectangular family table with beveled top slab and 4 sturdy corner legs.
     - `Coffee Table`: 1.2m × 0.65m low living room table with upper top and lower storage magazine shelf.
     - `Round Bistro Table`: 0.95m diameter circular tabletop with fluted pedestal stem and weighted base disc.
     - `Office Desk`: 1.5m × 0.8m executive desk with spacious work surface and side storage pedestal cabinet with 3 drawer handles.
   - **Lights:**
     - `Floor lamp`: 1.7m tripod floor lamp with 3 spread wooden legs and cylindrical fabric shade.
     - `Arc Floor Lamp`: 2.0m tall modern curved metal arc lamp extending over seating with suspended dome shade.
     - `Ceiling light`: Ceiling pendant lamp with ceiling mount plate, hanging cable, and flared pendant shade.
   - **Carpets & Floor Coverings:**
     - `Carpet`: 3.0m × 2.0m rectangular area rug with contrasting decorative border inlay.
     - `Round carpet`: 2.4m circular disc rug with geometric accent ring and center rosette.
     - `Runner rug`: 3.6m × 0.9m hallway runner rug with textured end tassels/fringes.
   - **Wall Decor:**
     - `Painting`: 1.2m × 0.8m landscape art canvas in beveled gallery frame.
     - `Mirror`: 0.9m × 1.3m vanity wall mirror with brushed frame and reflective glass pane.
     - `Wall clock`: Minimalist circular wall clock with raised bezel, white dial face, center hub, and 12/3/6/9 hour ticks with hands.
     - `Wall panel`: 1.4m × 1.8m modern acoustic wood slat feature wall panel with dark felt backing and 6 vertical wood slats.

3. **White Soft Parts Architecture (`SoftPart` Tagging):**
   - All cushions, pillows, mattresses, and padded seats are assigned `#F4F6F8` white material tagged `SoftPart`.
   - Updated `InteriorPrototype.Apply(Item it)` to preserve soft parts, mirror glass, clock hands, and rug fringes from getting overwritten by active palette tinting. Only structural frames and bodies take the palette color.

4. **Dedicated Offscreen 3D Turntable Preview Stage:**
   - Isolated stage spawned at `Vector3(800f, 800f, 800f)` away from the room.
   - Dual-light studio setup: Directional key light (`intensity = 1.3f`, warm white) + soft fill light (`intensity = 0.55f`, cool blue ambient).
   - `SpawnPreviewModel(kind, parent, tint)` instantiates normalized, collider-free versions of any variant for preview rendering.

5. **Horizontal Drawer UI (`EditorUIManager.cs`):**
   - Left sidebar cleaned: Displays only the 7 top-level category buttons (`🛋️ Sofas`, `🛏️ Beds`, `🪑 Chairs`, `🪵 Tables`, `💡 Lights`, `🧶 Carpets`, `🖼️ Wall Decor`).
   - Bottom-center tray (`BottomCatalogTray`): 740px × 210px container positioned at screen bottom, containing a dark header, variant count, tip guide, and close button (`✕`).
   - Dynamically populated with turntable cards for the selected category.
   - **70:30 Card Ratio:**
     - Top 70% (`TurntableArea`, ~115px height): `RawImage` fed by a dedicated `RenderTexture` (150×105, ARGB32) and mini-camera positioned on that variant's offscreen pedestal.
     - Bottom 30% (`ItemName` + `ItemDim`, ~50px height): Displays numbered title (e.g. `1. L-Sectional`) and physical dimensions (e.g. `2.6m × 1.8m`).
   - **Slow Spin & Hover Acceleration:**
     - In `Update()`, models spin left-to-right at a smooth `22°/sec` (`Space.World`).
     - On mouse hover (`PointerEnter`), spin smoothly accelerates to `75°/sec` for responsive tactile feedback.
   - **Quick Keys & Auto-Close:**
     - Pressing keys `1`, `2`, `3`, `4` instantly picks the respective variant.
     - Pressing `Escape` closes the tray.
     - Clicking any card immediately starts placement and closes the tray for an unobstructed room view.
   - **Memory Safe:** `CloseCatalogTray()` releases all `RenderTexture`s and destroys preview models and cameras, preventing memory leaks.

---

## [Phase 4 — Milestone 9] Compilation Error Fix (`GetActiveColor` -> `GetCurrentActiveColor`)

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

- **Issue:** `EditorUIManager.cs(1057)` called `app.GetActiveColor()`, which was not defined on `InteriorPrototype` (correct method name: `GetCurrentActiveColor()`).
- **Fix:** Updated method call to [`app.GetCurrentActiveColor()`](file:///C:/Users/pulki/Interior%202/InteriorPrototype/Assets/Scripts/EditorUIManager.cs#L1057).
- **Verification:** Full Unity 6000.5.6f1 batchmode compilation executed and passed with ExitCode 0 (`NO COMPILATION ERRORS DETECTED`).

---

## [Phase 4 — Milestone 10] Runtime NullReferenceException Fix in `CreateTurntableCard`

**Date:** 2026-10-15  
**Status:** Completed & Verified (0 Compiler Errors)

- **Issue:** `NullReferenceException` at `EditorUIManager.CreateTurntableCard(VariantEntry v, int index, float posX, float cardWidth)` line 1007.
  1. `previewArea` had an existing `Image` component from `CreatePanel`. Calling `previewArea.AddComponent<RawImage>()` attempted to attach two conflicting `Graphic` components to the same GameObject, causing uGUI to reject or fail silently.
  2. Potential null `baseMaterial` if `SpawnPreviewModel` was invoked prior to `InteriorPrototype.Start()`.
  3. Lack of fallback for `catalogCardsContainer`, `previewStageRoot`, and `app` reference.
- **Fix:**
  1. Created a dedicated child GameObject (`TurntableRawImg`) with its own `RectTransform` and `RawImage` under `previewArea`.
  2. Added `EnsureBaseMaterial()` helper in `InteriorPrototype.cs` so shaders and base materials are created on-demand if null.
  3. Added null-safe checks for `catalogCardsContainer`, `previewStageRoot`, `app`, and `r.sharedMaterial` in `Apply()`.
- **Verification:** Batchmode compilation verified with 0 errors (`ExitCode: 0, NO COMPILATION ERRORS DETECTED`).

---

## [Phase 4 — Milestone 11] Undo & Redo System Fix & Stack Safety Overhaul

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Root Cause Analysis
1. **Unknown Variant Exception in `ParseProject`:**
   - `ParseProject` had a legacy check restricting items to 6 primitive types (`Sofa`, `Bed`, `Table`, `Chair`, `Floor lamp`, `Ceiling light`).
   - Step 2 introduced 25 detailed variant kinds (e.g. `3-Seater Sofa`, `L-Sectional Sofa`, `Double Bed`, `Painting`, `Carpet`, `Dining Table`, etc.). Whenever any new variant was present, `ParseProject` threw an `Unknown furniture type` exception.
2. **Premature Stack Popping (Corrupting Undo/Redo History):**
   - In `UndoProject()` and `RedoProject()`, `undoStates.RemoveAt()` / `redoStates.RemoveAt()` was executed **before** `ParseProject` and `RestoreProject`.
   - When `ParseProject` threw, the state was already deleted from the stack without restoring the scene. Pressing `Ctrl+Z` multiple times popped and lost every recorded snapshot in succession, giving the impression that it "undoes everything at once" while failing to restore the room.
3. **Shallow Reference Mutation in `CaptureProject`:**
   - Item data was being pushed directly into snapshot states (`state.items.Add(it.data)`), causing subsequent user edits in the room to mutate earlier snapshots in memory.
4. **Keybinding Conflict:**
   - Standard convention `Ctrl+Shift+Z` was triggering `UndoProject()` rather than `RedoProject()`.

### Implemented Solutions
1. **Comprehensive Variant Recognition (`IsKnownKind`):**
   - Created `IsKnownKind(kind)` method in [`InteriorPrototype.Project.cs`](file:///C:/Users/pulki/Interior%202/InteriorPrototype/Assets/Scripts/InteriorPrototype.Project.cs) validating all 25 furniture, carpet, and wall decor variants.
   - Updated `ParseProject` validation to accept all registered kinds.
2. **Exception-Safe Stack Management:**
   - Refactored `UndoProject()` and `RedoProject()` so states are only popped after `ParseProject` and `RestoreProject` succeed without errors.
   - If restoration fails, the state remains intact on the stack and logs an explicit error.
3. **Deep State Snapshotting:**
   - Guaranteed full object cloning with `Copy(it.data)` during snapshot capture and `Spawn(Copy(d))` during restoration.
4. **Hotkeys & UI Toast Synchronization:**
   - Added `Ctrl+Shift+Z` handler for `RedoProject()`.
   - Connected `UndoProject()` and `RedoProject()` to `EditorUIManager.ShowToast()` to display real-time feedback (`Undo complete.`, `Redo complete.`, or `Nothing to undo/redo.`).
5. **Verification:**
   - Verified Unity 6000.5.6f1 batchmode compilation passed with 0 errors and 0 warnings.

---

## [Phase 4 — Milestone 12] Architectural Foundations: Geometric `LayoutMatches`, Explicit Surface Classification & Multi-Floor Elevation

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation
Preparing the core architecture for Balconies, multi-floor areas, and outdoor furniture by replacing brittle string-based checks and single ground-plane assumptions:
1. Strengthen `LayoutMatches()` with geometric tolerance and ID comparisons across walls, openings, floor areas, and balconies.
2. Replace name-based collision checks with explicit `SurfaceClassifier` components and `SurfaceCategory` enum (`Floor`, `Wall`, `Railing`, `Furniture`, `Preview`).
3. Decouple furniture placement from the rigid $Y=0$ plane to support surface elevation raycasting and multi-floor area boundaries.

### Implemented Solutions
1. **Robust Data Models (`FloorPlanEditor.cs`):**
   - Added `FloorArea`, `RailingData`, and `BalconyData` serializable models.
   - Upgraded `FloorPlanEditor.Plan` schema to version 2 with `floorAreas` and `balconies` collections.
2. **Deep Geometric `LayoutMatches` (`InteriorPrototype.Project.cs`):**
   - Matches walls by ID and checks endpoint positions within 0.005m tolerance.
   - Matches openings by ID and compares center, width, height, and sill within 0.005m.
   - Compares `floorAreas` by ID, rectangular bounds, elevation, and thickness.
   - Compares `balconies` by ID, host wall ID, offset along wall, width, depth, outward sign, and full railing configurations.
   - Extended `EnsureLayoutIds()` to guarantee UUID assignment across all architectural entities.
3. **Component-Based Surface Classification:**
   - Attached `SurfaceClassifier` component automatically in `Box()`, `Wall()`, `BuildRoom()`, `Spawn()`, and `SpawnPreviewModel()`.
   - Refactored `ValidatePlacement()` to inspect `SurfaceCategory`. Floors and turntable previews are ignored; walls and railings explicitly block furniture; carpets slide freely underneath.
4. **Multi-Floor Raycast Placement & Bounds:**
   - `PointerToFloorPlane(out rawPoint, out floorSurface)` raycasts against registered floor surfaces and extracts active surface elevation.
   - `Fits(it, p)` checks furniture footprint against all registered floor areas (`GetRegisteredFloorAreas()`), allowing valid placement on balconies and outdoor extensions.

---

## [Phase 4 — Milestone 13] Rectangular Balcony & Railings Subsystem (Build UI & Outdoor Furniture Support)

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Implemented Features
1. **Balcony 3D Mesh & Slab Generation (`InteriorPrototype.cs`):**
   - Generates rectangular balcony slab attached to exterior host wall with specified width, projection depth, and offset along wall.
   - Supports outward direction flipping (`outwardSign = +1 / -1`).
   - Automatically registers slab as a `FloorArea` with `SurfaceCategory.Floor`, enabling full furniture placement and collision testing on outdoor extensions.
2. **Modular Railing Subsystem (`BuildRailingEdge`):**
   - Attaches individual railings on exposed Left, Front, and Right edges, strictly omitting the house-facing attachment wall.
   - Supports 3 distinct visual architectural styles:
     - `Vertical bars`: Metal posts, handrail, and evenly spaced vertical pickets.
     - `Horizontal bars`: Multi-tier horizontal safety bars with end posts.
     - `Glass`: Modern tinted tempered glass panel with metallic framework.
   - Railing colliders receive `SurfaceCategory.Railing` which blocks furniture placement at edges.
3. **Modern uGUI Balcony Builder Dialog (`EditorUIManager.cs`):**
   - Accessible via **Build → 🌿 Balcony Builder**.
   - Real-time parameter controls:
     - Host wall selector (`Switch Wall` with live wall length readout).
     - Width slider (1.2m – 8.0m).
     - Projection Depth slider (0.8m – 4.0m).
     - Offset along wall slider (0.0m – 6.0m).
     - Outward direction flip toggle (`Flip Side ⇄`).
     - Railing style cycler (`Vertical bars`, `Horizontal bars`, `Glass`).
     - Independent edge toggles (`✓ Left`, `✓ Front`, `✓ Right`).
   - `✓ Attach Balcony` commits to project state with instant 3D regeneration.
   - `🗑️ Clear Balconies` removes all balconies and restores clean exterior walls.
4. **Full Undo/Redo & Project Persistence Integration:**
   - Balconies, floor areas, surface colors, and supported furniture are fully captured in snapshots and restorable via `Ctrl+Z` / `Ctrl+Y`.
5. **Verification & Script Archival:**
   - Unity 6000.5.6f1 batchmode compilation passed with 0 errors (`ExitCode: 0`).
   - `export_scripts.ps1` executed: updated `scripts.md` (246 KB).

---

## [Phase 4 — Milestone 14] Camera Navigation (WASD + Q/E) & Blueprint Balcony Tool Integration

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
User requested:
1. Keyboard camera navigation: WASD / Arrow keys for directional camera panning (forward, backward, left, right), and Q/E for smooth camera yaw rotation.
2. Streamlined Balcony Workflow: Remove the complex 3D modal dialog under Build mode. Instead, give the option to build a balcony directly at the time of tracing the floor plan, similar to how doors and windows are placed on walls.

### Implemented Solutions

1. **Camera Keyboard Navigation (`InteriorPrototype.cs`):**
   - Added WASD / Arrow key panning in `Update()`: translates camera `targetFocus` along camera forward and right planar vectors at 8 m/s (16 m/s with Shift).
   - Added Q and E keys for yaw rotation: smoothly rotates camera angle at 75 deg/s.
   - Updated shortcuts cheat sheets across UI help bars and IMGUI fallback.

2. **Removed 3D Balcony Builder Modal (`EditorUIManager.cs`):**
   - Cleanly stripped modal dialog, sliders, and buttons from the 3D Build tab.

3. **2D Blueprint Balcony Tracing Tool (`FloorPlanEditor.cs`):**
   - Added `[ 🌿 Balc ]` tool to the Drawing Tools container in the floor plan sidebar.
   - Clicking a wall in Balcony mode:
     - Automatically attaches a `BalconyData` instance (2.5m × 1.6m default, fitted to wall span).
     - Computes outward normal directed away from the floor plan center so the balcony projects outside the building.
     - Automatically places a doorway `Opening` (0.9m × 2.1m) on the host wall at the balcony entrance.
   - Tracing Canvas Visualization:
     - Balcony slabs and railing perimeters are rendered directly on the 2D canvas in green/teal (`Line()` and `Dot()`).
   - Wall Deletion Cascade:
     - Deleting a wall in the 2D editor automatically removes any balconies attached to that wall.

4. **Verification & Script Export:**
   - Unity 6000.5.6f1 batchmode compilation passed with 0 errors (`ExitCode: 0`).
   - Exported all latest scripts to `scripts.md`.

---

## [Phase 4 — Milestone 15] Manual Assisted Red Balcony Drawing, Mode Toolbar Cleanup & Generation Undo Fix

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
User requested:
1. **Manual Drawing for Balconies:** Replace fixed-size (2.5m x 1.6m) balcony placement with a manual 2-point drawing system along walls with assisted guide lines, rendered in **Red**. Allow creating multiple balconies without replacing previous ones.
2. **Remove Old "Lights" Button from Mode Sidebar:** Remove the redundant `Lights` button from the main mode toolbar (`Build`, `Decorate`, `Materials`). Furniture and fixtures (including floor lamps and ceiling lights) must only be placed through the designated `Decorate` catalog tray.
3. **Fix Floor Plan Generation Undo Bugs:**
   - Bug A: Immediately pressing undo after generating a floor plan reverted the whole structure to the default room box.
   - Bug B: Placing furniture on a generated floor plan and pressing undo reverted both the furniture and the generated structure back to the default box.

### Implemented Solutions

1. **Manual 2-Point Balcony Drawing in Red (`FloorPlanEditor.cs`):**
   - In `Balcony` tool mode, users click point 1 on an exterior wall to anchor the start edge, then move cursor along the wall to view real-time assisted guide lines in **Red (`#F23838`)** with dynamic depth calculation.
   - Second click completes the balcony span and automatically creates a new `BalconyData` in `plan.balconies` without replacing existing balconies. Multiple balconies on the same wall or different walls are now fully supported.
   - Automatically cuts a matching doorway opening into the host wall at the balcony entrance.
   - Rendered on the 2D tracing canvas with high-visibility red outlines and corner points.
   - Right-click or Escape cancels the active drawing segment cleanly.

2. **Mode Sidebar Cleanup (`EditorUIManager.cs`):**
   - Reduced `Mode` enum to `{ Build, Decorate, Materials }`.
   - Removed the obsolete `LightSubPanel` and old `Lights` mode button.
   - All lighting fixtures (Floor Lamp, Arc Lamp, Ceiling Light) are accessible exclusively via **Decorate → 💡 Lights** in the 3D turntable catalog drawer.

3. **Floor Plan Generation Undo Baseline Fix (`FloorPlanEditor.cs`, `InteriorPrototype.cs`, `InteriorPrototype.Project.cs`):**
   - Root cause: `Generate()` called `GeneratePlan(plan)` while `planEditing == true`, which caused `CommitProjectState()` to be silently ignored due to `if (planEditing) return;`. Consequently, `lastState` remained the pre-tracing default room box. When furniture was subsequently placed, the old default room was pushed onto `undoStates`.
   - Swapped execution order in `FloorPlanEditor.Generate()` so `CloseEditor()` exits editing mode (`planEditing = false`) before calling `GeneratePlan(plan)`.
   - Added `ResetProjectHistory()` in `InteriorPrototype.Project.cs`: clears `undoStates` and `redoStates` and snapshots the newly generated architecture as the clean undo baseline.
   - Result: Generated architecture remains solid and permanent. Placing furniture and pressing `Ctrl+Z` undoes only the placed furniture item without reverting the floor plan.

4. **Verification & Script Export:**
   - Unity 6000.5.6f1 batchmode compilation passed with 0 errors (`ExitCode: 0`).
   - Run `export_scripts.ps1` to update `scripts.md` (238 KB).

---

## [Phase 4 — Milestone 16] Independent Diagonal Balcony Drawing, Manual Openings, Tools Grid Layout & Railing Alignment Fix

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Requests
1. **Fully Independent Balcony Width & Depth (2-Point Diagonal Approach):**
   - Balcony projection depth previously auto-scaled with length along wall.
   - User requested fully independent width and depth using a 2-point diagonal approach.
2. **No Automatic Doors for Balconies:**
   - User requested balconies to not automatically generate doors in the host wall; user should place door or window openings manually where desired.
3. **Responsive `GridLayoutGroup` for Drawing Tools Container:**
   - CardTools container in `FloorPlanEditor` was overflowing due to absolute pixel positions. Replace with a responsive grid layout for neat wrapping and future tool expansion.
4. **Fix Balcony Railing Orientation & Overlap Bug:**
   - Railings were generated on 3 sides, but one railing overlapped the house wall while the parallel exterior edge was left open. Ensure the host wall attachment side has NO railing, and the 3 exterior exposed edges have railings properly oriented.

### Implemented Solutions
1. **Independent 2-Point Diagonal Balcony (`FloorPlanEditor.cs`):**
   - Click 1: Click near host wall anchors Corner 1 (`balconyStartAlong`).
   - Drag & Click 2: Free 2D position defines opposite diagonal Corner 2 (`curWorld`).
   - Computes wall span `balcWidth = Mathf.Max(0.4f, p2 - p1)` along wall direction.
   - Computes independent depth `balcDepth = Mathf.Max(0.4f, Mathf.Abs(perpDist))` along perpendicular outward normal.
   - Live 2D guide rectangle in Red updates dynamically in real-time during mouse hover.
2. **Manual Door / Window Openings:**
   - Removed automatic `w.openings.Add(...)` block when finalizing balcony.
   - Users can now use the `🚪 Door` or `🪟 Win` tool to place openings anywhere on the wall.
3. **`GridLayoutGroup` for Drawing Tools (`FloorPlanEditor.cs`):**
   - Replaced fixed absolute button offsets in `CardTools` with a 3-column `GridLayoutGroup` (`cellSize = (98, 30)`, `spacing = (6, 6)`).
   - Increased card body height to `116f` and moved `toolsHint` cleanly below the grid.
4. **Balcony Railing Alignment Bug Root Cause & Fix (`InteriorPrototype.cs`):**
   - Root cause: Balcony local coordinates were rotated with `-angle`, making local Z disagree with outward perpendicular vector when `outwardSign == -1`. Front railing at `+hd` ended up directly against the host wall, leaving the outer edge `-hd` open.
   - Fix: Constructed balcony root rotation using `Quaternion.LookRotation(worldForward, Vector3.up)` where `worldForward = (wallNormal.x, 0, wallNormal.y)`.
   - Host wall is guaranteed at local `Z = -hd` (no railing).
   - Far exterior edge is at local `Z = +hd` (front railing).
   - Left and right exposed railings span from `-hd` to `+hd` at `X = -hw` and `X = +hw`.

### Verification
- Fixed CS0103 compile error: added `Vector2 raw = World(Pixel(point));` scope declaration before `mode == "Balcony"` branch in `FloorPlanEditor.cs`.
- Unity Roslyn compile check on `Assembly-CSharp.dll`: 0 errors.
- Exported all scripts to `scripts.md` (240 KB).

---

## [Phase 4 — Milestone 17] Spacebar Hold-to-Toggle Top-Down View

**Date:** 2026-10-16  
**Status:** Completed & Verified (0 Compiler Errors)

### Motivation & User Request
- User requested: Holding **Space** should toggle top-down view (press and hold Space enters top-down view, releasing Space returns to perspective view).

### Implementation
- Added `spaceHoldTopDown` state tracking in [`InteriorPrototype.cs`](file:///C:/Users/pulki/Interior%202/InteriorPrototype/Assets/Scripts/InteriorPrototype.cs).
- In `Update()`:
  - `Input.GetKeyDown(KeyCode.Space)` toggles `topDown` on and sets `spaceHoldTopDown = true`.
  - `Input.GetKeyUp(KeyCode.Space)` restores previous view when `spaceHoldTopDown == true`.
  - Orthographic projection and 90° overhead camera rotation blend smoothly through `LateUpdateCamera()`.
- Verified compile: 0 errors on Roslyn/Unity.





---

## [Phase 1] Architectural Prep, Ceiling Shadow-Blocker & Real Sunlight Engine

**Date:** 2026-11-29  
**Branch:** `phase-1/sunlight-and-ceiling`  
**Status:** Completed & Verified in Unity 6000.5.6f1 Play Mode (0 Errors, 0 Warnings)

### Files Added / Modified
- **Created:**
  - `InteriorPrototype/Assets/Scripts/SolarMath.cs` — Pure static NOAA Spencer astronomical solar-position engine, photometric appearance curve, and 6 Indian city presets (`Pune`, `Mumbai`, `Delhi`, `Bengaluru`, `Hyderabad`, `Chennai`).
  - `InteriorPrototype/Assets/Scripts/SunlightController.cs` — Headless `MonoBehaviour` driving Directional Light shadows/color/intensity, ambient/sky-responsive camera background, timelapse animation, `OnSunUpdated` event, and non-colliding `NorthCompassMarker` 3D ground gizmo.
  - `InteriorPrototype/Assets/Editor/Phase1VerifyTools.cs` — `[MenuItem("Tools/Phase 1/Verify Sunlight Snapshots")]` and Play Mode verification & snapshot helpers.
- **Modified:**
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.Project.cs` — Upgraded `ProjectData` v3 → v4 with `SiteEnvironmentData` (Phases 1–4 reserved fields), `v4` save/autosave paths with `v3` load fallback, finite/clamped validation in `ParseProject`, and `CaptureProject`/`RestoreProject` hooks.
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.cs` — Added `SurfaceCategory.Ceiling`, `CeilingRenderMode { ShadowsOnly, Visible, Off }`, non-colliding ceiling slabs in `BuildRoom()` and `GeneratePlanInternal()` (`fa.type == "Interior"` only), `ShadowCastingMode.TwoSided` on wall cores, `cam.farClipPlane = 500`, and auto-attach `SunlightController`.
  - `InteriorPrototype/Assets/Scripts/EditorUIManager.cs` — Minimal temporary dev controls (`[`/`]`, `Shift+[`/`]`, `T`, `C` shortcuts guarded by `!planEditing` and input focus + collapsible bottom-right `OnGUI` strip behind `showSunDevHud`).
  - `InteriorPrototype/Assets/Editor/SetupPrototypeScene.cs` — Configured Directional Light soft shadows, bias, normalBias, nearPlane, and intensity.
  - `InteriorPrototype/Assets/Settings/PC_RPAsset.asset` — Set URP shadow distance to `80m` (Main Light shadows enabled, 2048 res, 4 cascades, soft shadows).

### Verification Summary (Live Unity 6000.5.6f1 Play Mode)
- Zero console errors and zero console warnings on compile and Play Mode.
- Ceiling `ShadowsOnly` blocks 12:30 PM overhead glare while remaining invisible from Orbit view; `Off` immediately floods the floor; raycasts pass through ceiling to floor/furniture.
- Astronomical sanity verified for Pune (`North = 0°`): 07:30 East (`+X`), 17:00 West (`-X`), Dec 21 midday South (`-Z`, 36.8° lower than Jun 21).
- Custom floor plan with interior + balcony + windows: ceiling slab generated over interior only; balcony remains open to sky.
- Save/Load v4 roundtrip, v3 backward compatibility, and Undo/Redo verified.

---

## [Phase 2] First-Person WASD Walkthrough, Artificial Lighting & Color Shade Controls

**Date:** 2026-11-29  
**Branch:** `phase-2/walkthrough-and-indoor-lighting`  
**Status:** Completed & Verified in Unity 6000.5.6f1 Play Mode (0 Errors, 0 Warnings)

### Files Added / Modified
- **Created:**
  - `InteriorPrototype/Assets/Scripts/WalkthroughController.cs` — Headless first-person `CharacterController` rig (`radius = 0.26m` / `0.52m` diameter, `height = 1.72m`, `stepOffset = 0.25m`, `eyeHeight = 1.60m` clamped `1.45m..1.85m`), unobstructed spiral spawning ignoring floor/carpet colliders while avoiding solid furniture, dual mouse-look (pointer-lock + right-drag + `Tab`/`Esc` cursor unlock), gravity + void-fall respawn, and live pass-through hotkeys (`[`/`]`, `T`, `L`, `V`/`Esc`).
  - `InteriorPrototype/Assets/Scripts/LightingAtmosphereController.cs` — Headless master artificial lighting controller (`MasterLightsOn`, `GlobalLightMultiplier`, `ColorTemperatureKelvin` `2200K..6500K`, `Warm2700K`/`Neutral4000K`/`Daylight6000K`/`EveningCozy` presets), emissive lamp `"Fixture"` shader feedback (`_EMISSION` enabled on ON, disabled + black on OFF), dusk/night interior bounce ambient safeguard (`sun.elevationDeg < 5°`), and 8 India-tuned tropical light-neutral/terracotta/pastel swatches + HSV shade/intensity adjuster (`AdjustColorShade`).
  - `InteriorPrototype/Assets/Editor/Phase2VerifyTools.cs` — `[MenuItem("Tools/Phase 2/Verify Walkthrough & Lighting")]` and Play Mode verification & snapshot helpers.
- **Modified:**
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.cs` — Added `CameraMode { Orbit, TopDown, Walkthrough }`, `CurrentCameraMode`, `IsWalkthroughActive`, `OnCameraModeChanged`, `EnterWalkthrough()`/`ExitWalkthrough()`/`ToggleWalkthrough()` with visual state save/restore (`wallsVisible`, `ceilingMode`, `topDown`, FOV `65°`/`60°`), guarded `Update()` and `LateUpdateCamera()`, exposed `GetAllItems()`, `GetFloorSurfaces()`, `GetWalkthroughController()`, `GetLightingController()`, `GetAdjustedActiveColor()`, switched palette to 8 tropical swatches, and hooked `RefreshAllLamps()` across spawn/apply/delete/restore.
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.Project.cs` — Extended `SiteEnvironmentData` (v4, backward-compatible with Phase 1 v4 & v3) with `indoorLightsMasterOn`, `indoorLightKelvin` (clamped `2200..6500`), and `walkthroughEyeHeight` (clamped `1.45..1.85`), wired into `CaptureProject()`/`RestoreProject()`.
  - `InteriorPrototype/Assets/Scripts/EditorUIManager.cs` — Added top-bar `Walkthrough (V)` toggle, auto-hide of edit panels + translucent top-center `WalkthroughHudBar` (`Exit`, `Lights ON/OFF`, Kelvin cycle) on `OnCameraModeChanged`, kept Phase 1 Sun Dev Strip accessible when cursor is unlocked, and added 8 tropical swatches + live shade preview + temporary `Shade (Light/Dark)` & `Intensity (Saturation)` sliders under Materials.

### Verification Summary (Live Unity 6000.5.6f1 Play Mode)
- Zero console errors and zero console warnings on compile and Play Mode.
- Capsule geometry verified (`radius = 0.26m`, `diameter = 0.52m <= 0.56m`, `stepOffset = 0.25m`); glided cleanly through default `1.0m` door, traced `0.9m` balcony door, and carpets while blocked by solid walls, sofa, and glass railing.
- Unobstructed spawn verified: `Double Bed` at `(0, 0, 0)` avoided cleanly on `EnterWalkthrough()`.
- Clean mode switching verified: editor chrome hides, walls force visible, ceiling switches to `Visible` (`FOV 65°`), Orbit camera never fights; `ExitWalkthrough()` restores exact prior Orbit/TopDown mode, walls, and `ShadowsOnly` ceiling (`FOV 60°`).
- Live sunlight + indoor lighting verified across `09:30 AM` (Lights OFF, non-emissive fixtures), `17:30 PM` golden hour + `Warm2700K` emissive lamps, and `21:00 PM` night `Warm2700K` vs `Neutral4000K` vs `Daylight6000K` + dusk ambient safeguard.
- Tropical palette, HSV shade adjuster, shaded wall painting + Undo/Redo, v4 JSON Save/Load roundtrip, and Phase 1 v4 backward compatibility verified.

---

## [Phase 3] 1–40 Floor Tower Stacker, Society Massing & Sunlight Obstruction Audit

**Date:** 2026-11-29  
**Branch:** `phase-3/tower-stacker-and-society`  
**Status:** Completed & Verified in Unity 6000.5.6f1 Play Mode (0 Errors, 0 Warnings)

### Files Added / Modified
- **Created:**
  - `InteriorPrototype/Assets/Scripts/TowerStacker.cs` — Headless 1–40 floor tower stacker using Relative Vertical Shifting (active unit stays pinned at `Y = 0`; stacked floors placed at `(f - activeFloorIndex) * floorStep`; `GroundElevationY = -activeFloorIndex * floorStep - 0.2f`). Combines exterior slab, wall shells, balcony slabs/railings, and window glass into GPU-instanced opaque + glass template meshes (`zero` furniture, `zero` `SurfaceClassifier`), adds roof parapet, ground lobby plinth, active-floor highlight ring, single Layer 2 `UpperFloorOverhang` collider, and mode-aware `ShadowCastingMode` (`ShadowsOnly` upper floors in Orbit/TopDown; `On` in Walkthrough & TowerOverview).
  - `InteriorPrototype/Assets/Scripts/SocietyLayoutController.cs` — Headless society environment controller managing `societyGroundRoot` (synced to `TowerStacker.GroundElevationY` + Phase 4 `GroundAnchor` hook), 600m × 600m ground plane, plot pad, park pads with low-poly procedural trees, neighboring `Tower`/`Clubhouse` massing blocks with Layer 2 obstruction colliders, and presets (`ClearPlot`, `HighRiseSociety`, `DenseUrban`).
  - `InteriorPrototype/Assets/Scripts/SunlightAuditUtility.cs` — Pure static daily sunlight obstruction auditor sweeping 06:00–18:30 via `SolarMath` against Layer 2 (`1 << 2`) colliders from active-floor window/balcony sample points, returning `SunlightAuditResult` (`totalDirectSunHours`, `unobstructedPossibleHours`, `primaryBlockerName`, `primaryBlockedRange`, `summaryText`).
  - `InteriorPrototype/Assets/Editor/Phase3VerifyTools.cs` — `[MenuItem("Tools/Phase 3/Verify 40-Floor Tower & Society")]` and headless Play Mode verification & snapshot helpers.
- **Modified:**
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.cs` — Extended `CameraMode` with `TowerOverview`, added `OnArchitectureRebuilt`, auto-attached `TowerStacker` & `SocietyLayoutController`, implemented `EnterTowerOverview()`/`ExitTowerOverview()`/`ToggleTowerOverview()`/`SetCameraMode()` with full-tower framing and selection/painting disablement, expanded `farClipPlane = 1000f` and zoom/pan bounds (`15..300m` in overview, `2..60m` in orbit), and added `ApplyUrpShadowProfile()` (`shadowDistance = 180f` in Orbit/Walkthrough, `350f` in TowerOverview).
  - `InteriorPrototype/Assets/Scripts/WalkthroughController.cs` — Tightened fall-guard threshold (`killFloorY`) from `-5f` to `-2.5f` relative to active floor `Y = 0`.
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.Project.cs` — Added `SiteEnvironmentData.societyPreset` and `ProjectData.societyBuildings` (v4, backward-compatible with Phase 1/2 v4 & v3), clamped `totalFloors` (`1..40`), `activeFloorIndex` (`0..totalFloors-1`), and `floorToFloorHeight` (`2.6..4.5m`), and wired `CaptureProject()`/`RestoreProject()` to `TowerStacker` & `SocietyLayoutController`.
  - `InteriorPrototype/Assets/Scripts/EditorUIManager.cs` — Added `O` (`TowerOverview`) and `PageUp`/`PageDown` (`ActiveFloorIndex`) shortcuts, stacked collapsible `Tower & Society` IMGUI dev strip with cached `SunlightAuditUtility` summary, and included its rect in `IsPointerOverSunDevHud()`.

### Verification Summary (Live Unity 6000.5.6f1 Play Mode)
- Zero console errors and zero console warnings on compile and Play Mode.
- **Verifier Fix (`TowerStacker.cs`):** Detached and deactivated excess `Floor_*` shells before deferred `Destroy` on same-frame floor-count shrink so no stale ghost shells remain under `TowerStackRoot`.
- **40-Floor Shell & Smoothness:** 40 floors (39 combined GPU-instanced shells, `shellVerts = 264` default / `552` traced balcony plan, `subMeshes = 2`), zero `SurfaceClassifier` on `TowerStackRoot`/`societyGroundRoot`, `0..39` active-floor scrub in `4ms`, active floor pinned at `Y = 0`, zero furniture duplication.
- **Upper-Floor `ShadowsOnly` & Raycast:** At Floor 10/40 Orbit, 30 upper floors + `RoofParapet` use `ShadowsOnly`, 9 lower floors use `On`, Highlight Ring OFF, downward raycast hits active `Floor` unobstructed.
- **Shadow Obstruction Delta (`HighRiseSociety`, Jun 21 09:00 AM, Pune):** Floor 3 (`0.5h` traced / `1.5h` default, blocked by `Tower B (East) 06:30–12:00`) strictly lower than Floor 32 (`7.0h` traced / `11.0h` default).
- **High-Floor Walkthrough (Floor 25/40, `HighRiseSociety`):** `GroundElevationY = -72.2m`, all 39 stacked floors + `RoofParapet` visible (`On`), fall-guard rescues at `y < -2.5f`, clean exit to Orbit.
- **TowerOverview Toggle:** Enter sets all floors + ceiling `On`, Highlight Ring `On`, URP `shadowDistance = 350f`; Exit restores Orbit at `Y = 0`, upper floors `ShadowsOnly`, URP `shadowDistance = 180f`.
- **Save/Load & Backward Compatibility:** v4 40-floor + `HighRiseSociety` roundtrip exact; legacy Phase 1/2 v4 JSON restores cleanly as 1-floor `ClearPlot`.


---

## [Phase 4] Map Pin to 250m Real-World Surrounding Context (Buildings, Parks & Shadow Obstruction)

**Date:** 2026-11-30  
**Branch:** `phase-4/real-world-surroundings`  
**Status:** Completed & Verified in Unity 6000.5.6f1 Play Mode (0 Errors, 0 Warnings)

### Files Added / Modified
- **Packages (`InteriorPrototype/Packages/manifest.json`):**
  - Added `com.unity.nuget.newtonsoft-json` (`3.2.1` -> `3.2.2` resolved) for Overpass/Nominatim JSON parsing, plus built-in `com.unity.modules.unitywebrequest` and `com.unity.modules.unitywebrequesttexture`.
- **Created:**
  - `InteriorPrototype/Assets/Scripts/GeoMath.cs` — Local tangent-plane `(lat, lon) ↔ (x, z)` meters (`East=+X`, `North=+Z`), Slippy Map tile math & exact local meter bounds (`TileBoundsToLocalRect`), Google Maps URL & coordinate parser (`TryParseLocationInput`), polygon area/centroid/point-in-polygon/rect-overlap (`PolygonOverlapsRect`), and timezone estimator (`EstimateTimezoneOffsetHours`, snapping India to `5.5h`).
  - `InteriorPrototype/Assets/Scripts/PolygonExtruder.cs` — Pure C# CCW polygon cleaner, 2D ear-clipping triangulator (`Triangulate`) for non-convex L/U-shaped footprints, extruded 3D prism mesh builder (`BuildExtrudedPrism`) with flat roof + split-normal side quads, flat area mesh builder (`BuildFlatAreaMesh`), and road ribbon builder (`BuildRoadRibbonMesh`).
  - `InteriorPrototype/Assets/Scripts/OsmDataClient.cs` — Consolidated async Overpass API client with failover mirrors, Nominatim place search, `Application.persistentDataPath/GeoCache/` disk cache, smart Indian building height estimator (`height` -> `building:levels` -> type/area heuristic), and offline sample loader (`PuneBaner`, `BengaluruWhitefield`).
  - `InteriorPrototype/Assets/Resources/GeoSamples/sample_pune_baner.json` & `sample_bengaluru_whitefield.json` — Bundled offline Overpass JSON datasets with realistic Indian towers, concave wings, multipolygon relations, parks, water bodies, roads, and origin-plot overlap test footprints.
  - `InteriorPrototype/Assets/Scripts/MapTileGroundBuilder.cs` — Downloads, PNG-caches, and stitches a 5×5 zoom-17/18 tile grid (`CleanMap` CartoDB Positron, `Satellite` Esri World Imagery, or offline `ClayOnly` disc) with radial horizon fade aligned under `GeoContextRoot`.
  - `InteriorPrototype/Assets/Scripts/GeoContextController.cs` — Headless orchestrator (`ISurroundingsProvider`, `OsmBuildingHandle`, `GeoContextSummary`) mounting `GeoContextRoot` under `SocietyLayoutController.GroundAnchor`, syncing `-NorthOffsetDegrees` rotation with `SunlightController`, enforcing origin-plot clipping (`+2.0m` clearance), extruding OSM buildings onto Layer 2 (`Ignore Raycast` / `SunlightAuditUtility.ObstructionLayerMask`), scattering deterministic low-poly trees in parks, and managing click-to-edit floor/hide overrides.
  - `InteriorPrototype/Assets/Editor/Phase4VerifyTools.cs` — `[MenuItem("Tools/Phase 4/Verify 250m Geo Surroundings")]` and live Play Mode verification & screenshot suite.
- **Modified:**
  - `InteriorPrototype/Assets/Scripts/SocietyLayoutController.cs` — Added `SocietyBuildingData.isPresetBuilding` and `SetManualPresetVisible(bool)` to hide preset towers when real-world Geo context is active while keeping `GroundAnchor` shared and preserving custom user-placed towers.
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.cs` — Auto-attached `MapTileGroundBuilder` & `GeoContextController`, added `GetGeoContextController()`, `OnSurroundingBuildingSelected`, Layer 2 click-to-select (`< 6px` drag) in `TowerOverview`, and `NotifyArchitectureRebuilt()` -> `ReapplyPlotClipping()`.
  - `InteriorPrototype/Assets/Scripts/InteriorPrototype.Project.cs` — Added `OsmBuildingOverride { osmId, floors, hidden }`, `SiteEnvironmentData.geoMapStyle`, `SiteEnvironmentData.geoLocationLabel`, and `ProjectData.osmOverrides` (v4, backward-compatible with Phases 1–3 v4 & v3).
  - `InteriorPrototype/Assets/Scripts/EditorUIManager.cs` — Added collapsible `Location & 250m Map` IMGUI dev panel (pointer-locked in `IsPointerOverSunDevHud`, search/URL/lat,lon load, Pune/Bengaluru offline samples, radius & ground style toggles, selected-building `-1F`/`+1F`/`+5F`/`Hide Building`, and Sunlight Audit refresh on `OnContextLoaded`/`OnOverridesChanged`).

### Verification Summary (Live Unity 6000.5.6f1 Play Mode)
- Zero compile errors, zero console errors, and zero console warnings.
- **Verifier Fix (`GeoContextController.cs`):** Deactivated and detached old children in `DestroyChildren` before deferred `Destroy`, eliminating stale same-frame `MeshCollider` / `OsmBuildingHandle` leakage on rapid location switch or North rotation.
- **All 8 Automated Phase 4 DoD Checks Passed:**
  - `GeoMath`: Raw coords, `@lat,lon`, `?q=lat,lon`, `!3d...!4d...` URL parsing; 250m round-trip `maxErr = 0.00000m` (`< 0.5m`); India TZ `5.5h`.
  - `PolygonExtruder`: Concave L-shape (`N=6`) -> `4` tris, `0` NaNs, upward roof normals.
  - `OfflineSample`: `PuneBaner` (`17` bldgs, `2` parks, `1` origin-plot clipped, sun calibrated to `18.56°N`, `SunlightAuditUtility` detects `Solitaire Towers East (26F)`); `BengaluruWhitefield` (`15` bldgs, `2` parks, `1` clipped, `12.97°N`).
  - `ClickToEdit`: OSM `#401017` raised `3F (9.3m)` -> `30F (93.0m)` live; `SunlightAuditUtility` dropped `2.0h` -> `1.0h`; `SetBuildingHidden(true/false)` verified.
  - `NorthAlignment`: `NorthOffset = 45°` -> `GeoContextRoot.localRotation = 315.0°` (`-45°`, `err = 0.000°`), active unit pinned at `Y = 0`.
  - `HighFloorWalkthroughGeo`: Floor `18/35` Walkthrough active, `GroundAnchor = -51.2m`, `GeoContextRoot worldY = -51.2m`, `17` OSM buildings & `2` parks below.
  - `SaveLoadCompat`: v4 JSON with Geo location + `osmOverrides` (`#401008 = 28F`) + `geoMapStyle` (`ClayOnly`) + sun calibration round-tripped; legacy Phase 1–3 v4 JSON loaded cleanly.
  - `DiskCache`: `Application.persistentDataPath/GeoCache/` path valid and writable.
