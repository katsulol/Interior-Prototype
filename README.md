# 🛋️ Architectural 3D Interior & Floor Plan Designer

> A sleek, GPU-rendered interactive 3D architectural interior design tool and precision floor plan tracing system built in Unity 6 (URP).

![Unity 6](https://img.shields.io/badge/Unity-6000.5.6f1-black?style=for-the-badge&logo=unity)
![Render Pipeline](https://img.shields.io/badge/Render%20Pipeline-Universal%20RP-blue?style=for-the-badge)
![Platform](https://img.shields.io/badge/Platform-Windows%20Standalone-green?style=for-the-badge)
![License](https://img.shields.io/badge/License-MIT-purple?style=for-the-badge)

---

## ✨ Features & Functionality

### 📐 1. Precision 2D Floor Plan Tracing & Extrusion
- **Image Calibration**: Load any blueprint or architectural sketch (`.png` / `.jpg`), specify real-world distance, and calibrate scale automatically.
- **Assisted Wall Tracing**: Draw chains of walls with precision point-to-point snapping and angle alignment.
- **Architectural Extrusion**: Instantly extrude 2D wall lines into full 3D rooms with customizable ceiling heights (2.2m – 6.0m).
- **Responsive 3-Column Drawing Grid**: Quick access to drawing tools (`Wall`, `Door`, `Window`, `Balcony`, `Select`).

### 🌿 2. Custom Balcony Placement & Railing System
- **2-Point Diagonal Balcony Builder**: Click on any host wall to anchor Corner 1, then drag diagonally to define custom width and depth independently in real-time with red assisted guide lines.
- **Architectural Railings**: Automatic 3-sided railing generation with configurable styles (**Vertical Bars**, **Horizontal Bars**, **Glass Panels**). The host house attachment side remains open for realistic access.
- **Custom Openings**: Place realistic doorways and window cutouts along any host wall at exact sill and elevation coordinates.

### 🛋️ 3. Interactive Furniture & Decor Catalog
- **Interactive Turntable Catalog**: Categorized 3D furniture drawer with rotating live 3D preview models.
- **Extensive Catalog Variants**:
  - **Sofas & Loungers**: 3-Seater Sofas, L-Sectional Sofas, Loveseats, Daybed Loungers.
  - **Beds**: Double Beds, Single Beds, Bunk Beds with realistic ladders.
  - **Chairs & Stools**: Ergonomic Office Chairs, Armchairs, Bar Stools, Dining Chairs.
  - **Tables & Desks**: Dining Tables, Coffee Tables, Round Bistro Tables, Modern Office Desks.
  - **Carpets & Rugs**: Area Carpets, Round Rugs, Runner Rugs.
  - **Wall Art & Decor**: Paintings, Mirrors, Wall Clocks, Slat Wall Panels.
  - **Lighting Fixtures**: Point-light emitting Ceiling Lights, Standard Floor Lamps, Arc Boom Floor Lamps.

### 🎯 4. Physics-Based Placement & Surface Classification
- **Collision & Fit Validation**: Rotated 3D bounding box collision checks prevent clipping into walls or other furniture.
- **Placement Surface Hierarchy**: Automatic height snapping onto floors, balconies, carpets, and wall-mounting faces.
- **Visual Placement Feedback**: Real-time bounding box feedback (**Green** for valid, **Red** with collision reason when blocked).
- **Smooth Snapping & Freehand**: Configurable position snapping (`0.05m`, `0.1m`, `0.25m`, `0.5m`) and rotation snapping (`5°`, `15°`, `45°`, `90°`), with instant Shift-key freehand override.

### 🎥 5. Fluid Camera Navigation
- **Smooth Damped Orbit**: Orbit, pan, and zoom around the room with zero jerkiness.
- **Keyboard Navigation**:
  - `W`, `A`, `S`, `D` / Arrow keys: Smooth viewport panning.
  - `Q` / `E`: Viewport yaw rotation.
  - `F`: Focus camera instantly on selected furniture item.
  - **Hold `Space`**: Quick-toggle to top-down orthographic blueprint view. Releasing returns smoothly to 3D perspective.

### 💾 6. State Management, Undo/Redo & Autosave
- **Action-Boundary History**: True 50-step undo/redo stack tracking furniture moves, additions, rotations, wall painting, and structural generation.
- **Non-Destructive Generative Undo**: Generating or editing rooms establishes an isolated architecture baseline.
- **60-Second Autosave**: Background project autosave preventing data loss.
- **Project Export & Import**: Full JSON serialization of architecture, furniture, materials, and wall finishes.

---

## 🎮 Controls & Shortcuts

| Action | Control |
|---|---|
| **Pan Camera** | `W` / `A` / `S` / `D` or `Middle Mouse Drag` |
| **Rotate Camera View** | `Q` / `E` or `Right Mouse Drag` |
| **Zoom Viewport** | `Mouse Scroll Wheel` |
| **Top-Down Quick Peek** | **Hold `Space`** |
| **Focus on Selected Object** | `F` |
| **Rotate Moving Object** | `R` (steps through configured snap angle) |
| **Micro-Placement Freehand** | **Hold `Shift`** while moving object |
| **Delete Selected Object** | `Delete` |
| **Cancel Placement / Tool** | `Escape` or `Right-Click` |
| **Undo / Redo** | `Ctrl + Z` / `Ctrl + Y` (or Top Bar buttons) |

---

## 🛠️ Project Structure

```text
├── Assets/
│   ├── Scripts/
│   │   ├── InteriorPrototype.cs          # Core 3D engine, camera, placement, geometry builder
│   │   ├── InteriorPrototype.Project.cs  # Undo/redo stack, JSON project persistence, autosave
│   │   ├── FloorPlanEditor.cs            # 2D vector tracing, blueprint calibration, balconies
│   │   └── EditorUIManager.cs            # Modern uGUI interface, 3D turntable catalog drawer
│   └── Scenes/                           # Main prototyping scene
├── Packages/                             # Package manifest (Universal RP, UI, Mathematics)
├── ProjectSettings/                      # Project, Input, and Graphics settings
├── scripts.md                            # Comprehensive aggregated source code export
└── log.md                                # Detailed multi-milestone changelog and architecture record
```

---

## 🚀 Getting Started

### Prerequisites
- **Unity 6 (6000.5.6f1)** or later with Universal Render Pipeline (URP).
- Windows 10/11.

### Installation & Run
1. Clone the repository:
   ```bash
   git clone https://github.com/katsulol/Interior-Prototype.git
   ```
2. Open **Unity Hub** and click **Add project from disk**.
3. Select the `InteriorPrototype` directory.
4. Open the project in Unity 6 and press **Play** in the editor.

---

## 📜 Documentation
- [`log.md`](log.md) — Comprehensive development log spanning Phases 1 through 4 (17 milestones).
- [`scripts.md`](scripts.md) — Full exported source code across all architecture modules.
