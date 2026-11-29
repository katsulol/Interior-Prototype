using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[RequireComponent(typeof(InteriorPrototype))]
public class EditorUIManager : MonoBehaviour
{
    InteriorPrototype app;
    GameObject canvasObj;
    Canvas canvas;

    // Panels
    RectTransform topBar;
    RectTransform modeSidebar;
    RectTransform modeContent;
    RectTransform inspectorPanel;
    RectTransform bottomHelpBar;
    RectTransform toastBanner;

    // Top bar elements
    Text titleText;
    Text dirtyIndicator;

    // Sidebar & Modes
    enum Mode { Build, Decorate, Materials }
    Mode currentMode = Mode.Decorate;
    Button[] modeButtons = new Button[3];
    GameObject[] modeSubPanels = new GameObject[3];

    // Snapping buttons
    Button[] posSnapButtons;
    Button[] rotSnapButtons;

    // Bottom 3D Catalog Tray
    GameObject bottomCatalogTray;
    Text catalogCategoryTitle;
    Transform catalogCardsContainer;
    string activeCategory = null;
    Button[] categoryNavButtons;

    class TurntableCard
    {
        public GameObject cardObj;
        public GameObject previewModel;
        public GameObject pedestalRoot;
        public RenderTexture renderTexture;
        public Camera previewCam;
        public float baseSpinSpeed = 22f;
        public float currentSpinSpeed = 22f;
        public string variantKind;
    }
    readonly List<TurntableCard> activeCards = new List<TurntableCard>();
    GameObject previewStageRoot;

    struct VariantEntry
    {
        public string kind;
        public string displayName;
        public string sizeLabel;
        public VariantEntry(string k, string d, string s) { kind = k; displayName = d; sizeLabel = s; }
    }

    // Inspector elements
    Text inspectorTitle;
    Text inspectorPosText;
    Text inspectorRotText;
    GameObject lightControlsSection;
    Toggle lightToggle;
    Text lightStatusBadge;
    Slider intensitySlider;
    Text intensityLabel;
    Slider rangeSlider;
    Text rangeLabel;

    // Help & Toast
    Text helpText;
    Text toastText;
    float toastTimer;

    // Palette swatches & temporary Phase 2 shade controls
    Image[] paletteSwatches;
    Button paintWallButton;
    Image shadePreviewSwatch;
    Text shadePreviewLabel;
    Slider shadeLightnessSlider;
    Text shadeLightnessValue;
    Slider shadeSaturationSlider;
    Text shadeSaturationValue;

    // Minimal temporary Phase 2 Walkthrough HUD bar
    RectTransform walkthroughHudBar;
    Text walkthroughLightsBtnLabel;
    Text walkthroughKelvinBtnLabel;

    // High-contrast, sharp color theme
    static readonly Color BgTopBar = new Color(0.08f, 0.10f, 0.14f, 0.98f);
    static readonly Color BgSidebar = new Color(0.11f, 0.13f, 0.18f, 0.98f);
    static readonly Color BgPanel = new Color(0.14f, 0.17f, 0.23f, 0.98f);
    static readonly Color ButtonNormal = new Color(0.20f, 0.25f, 0.35f, 1f);
    static readonly Color ButtonActive = new Color(0.16f, 0.55f, 0.92f, 1f);
    static readonly Color ButtonDanger = new Color(0.85f, 0.24f, 0.24f, 1f);
    static readonly Color TextWhite = new Color(0.96f, 0.98f, 1f, 1f);
    static readonly Color TextMuted = new Color(0.70f, 0.76f, 0.84f, 1f);

    Font uiFont;

    // Minimal temporary Phase 1 Sunlight Dev HUD (no uGUI redesign)
    public bool showSunDevHud = true;
    bool sunHudCollapsed;
    bool sunSliderDragging;

    // Minimal temporary Phase 3 Tower & Society Dev HUD (no uGUI redesign)
    public bool showTowerDevHud = true;
    bool towerHudCollapsed;
    bool towerSliderDragging;
    string cachedSunlightSummary = "Sunlight audit pending...";
    string lastAuditKey = "";
    bool sunlightAuditDirty = true;

    // Minimal temporary Phase 4 Location & 250m Map Dev HUD (no uGUI redesign)
    public bool showGeoDevHud = true;
    bool geoHudCollapsed;
    string geoQueryInput = "";
    float geoSelectedRadius = 250f;
    OsmBuildingHandle selectedGeoBuilding;

    public Rect SunDevHudRect => IsSunDevHudVisible() ? GetSunDevHudRect() : Rect.zero;
    public Rect TowerDevHudRect => IsTowerDevHudVisible() ? GetTowerDevHudRect() : Rect.zero;
    public Rect GeoDevHudRect => IsGeoDevHudVisible() ? GetGeoDevHudRect() : Rect.zero;

    void Awake()
    {
        app = GetComponent<InteriorPrototype>();
        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    void Start()
    {
        EnsureEventSystem();
        BuildCanvasUI();
        if (app != null)
        {
            app.OnCameraModeChanged += OnCameraModeChanged;
            app.OnArchitectureRebuilt += MarkSunlightAuditDirty;
            app.OnSurroundingBuildingSelected += HandleSurroundingBuildingSelected;
            var ts = app.GetTowerStacker();
            if (ts != null) ts.OnTowerChanged += OnTowerOrSocietyChanged;
            var soc = app.GetSocietyController();
            if (soc != null) soc.OnSocietyChanged += MarkSunlightAuditDirty;
            var geo = app.GetGeoContextController();
            if (geo != null)
            {
                geo.OnContextLoaded += HandleGeoContextLoaded;
                geo.OnOverridesChanged += MarkSunlightAuditDirty;
            }
            OnCameraModeChanged(app.CurrentCameraMode);
        }
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
    }

    void BuildCanvasUI()
    {
        canvasObj = new GameObject("EditorCanvas");
        canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        // Use ConstantPixelSize so text remains 100% crisp and readable regardless of window size
        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1.0f;

        canvasObj.AddComponent<GraphicRaycaster>();

        BuildTopBar();
        BuildModeSidebar();
        BuildModeContentPanels();
        BuildInspectorPanel();
        BuildBottomCatalogTray();
        BuildBottomHelpBar();
        BuildToastBanner();
        BuildWalkthroughHudBar();

        SetMode(Mode.Decorate);
    }

    #region Helper Builders
    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var img = obj.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = true;
        return obj;
    }

    Text CreateText(string name, Transform parent, string text, int fontSize, TextAnchor anchor, Color color, FontStyle style = FontStyle.Normal)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var t = obj.AddComponent<Text>();
        t.font = uiFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.text = text;
        t.alignment = anchor;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    Button CreateButton(string name, Transform parent, string label, Action onClick, Color normalColor, int fontSize = 14)
    {
        var obj = CreatePanel(name, parent, normalColor);
        var btn = obj.AddComponent<Button>();
        var colors = btn.colors;
        colors.normalColor = normalColor;
        colors.highlightedColor = normalColor * 1.3f;
        colors.pressedColor = normalColor * 0.8f;
        btn.colors = colors;
        if (onClick != null) btn.onClick.AddListener(() => onClick());

        var t = CreateText("Label", obj.transform, label, fontSize, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var rt = t.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;
        return btn;
    }
    #endregion

    void BuildTopBar()
    {
        var top = CreatePanel("TopBar", canvasObj.transform, BgTopBar);
        topBar = top.GetComponent<RectTransform>();
        topBar.anchorMin = new Vector2(0, 1);
        topBar.anchorMax = new Vector2(1, 1);
        topBar.pivot = new Vector2(0.5f, 1);
        topBar.anchoredPosition = Vector2.zero;
        topBar.sizeDelta = new Vector2(0, 50);

        // Title & Dirty Dot
        titleText = CreateText("Title", top.transform, "INTERIOR PROTOTYPE", 16, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var trt = titleText.rectTransform;
        trt.anchorMin = new Vector2(0, 0); trt.anchorMax = new Vector2(0, 1);
        trt.pivot = new Vector2(0, 0.5f);
        trt.anchoredPosition = new Vector2(14, 0);
        trt.sizeDelta = new Vector2(195, 0);

        dirtyIndicator = CreateText("Dirty", top.transform, "• (Unsaved)", 14, TextAnchor.MiddleLeft, new Color(1f, 0.78f, 0.2f), FontStyle.Bold);
        var drt = dirtyIndicator.rectTransform;
        drt.anchorMin = new Vector2(0, 0); drt.anchorMax = new Vector2(0, 1);
        drt.pivot = new Vector2(0, 0.5f);
        drt.anchoredPosition = new Vector2(215, 0);
        drt.sizeDelta = new Vector2(100, 0);

        // Center Action Buttons
        float x = 320;
        Action<string, Action, float> addTopBtn = (lbl, act, w) =>
        {
            var b = CreateButton("Btn_" + lbl, top.transform, lbl, act, ButtonNormal, 13);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(x, 0);
            rt.sizeDelta = new Vector2(w, 36);
            x += w + 6;
        };

        addTopBtn("↶ Undo", () => app.UndoProject(), 72);
        addTopBtn("↷ Redo", () => app.RedoProject(), 72);
        addTopBtn("💾 Save", () => { app.SaveFullProject(); ShowToast("Project saved successfully!"); }, 74);
        addTopBtn("📂 Load", () => { app.LoadFullProject(); ShowToast("Project restored."); }, 74);
        x += 10;
        addTopBtn("🌐 View", () => app.SetTopDownView(!app.GetTopDownView()), 70);
        addTopBtn("🎯 Reset", () => app.ResetCameraView(), 70);
        addTopBtn("🏢 Walls", () => app.SetWallsVisible(!app.GetWallsVisible()), 72);
        var walkBtn = CreateButton("Btn_Walkthrough", top.transform, "Walkthrough (V)", () => app.ToggleWalkthrough(), ButtonActive, 12);
        var wbrt = walkBtn.GetComponent<RectTransform>();
        wbrt.anchorMin = new Vector2(0, 0.5f); wbrt.anchorMax = new Vector2(0, 0.5f);
        wbrt.pivot = new Vector2(0, 0.5f);
        wbrt.anchoredPosition = new Vector2(x, 0);
        wbrt.sizeDelta = new Vector2(114, 36);
        x += 120;

        // Snapping Toolbar on Right (anchored to top-right)
        var snapContainer = CreatePanel("SnappingBar", top.transform, Color.clear);
        var srt = snapContainer.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(1, 0); srt.anchorMax = new Vector2(1, 1);
        srt.pivot = new Vector2(1, 0.5f);
        srt.anchoredPosition = new Vector2(-12, 0);
        srt.sizeDelta = new Vector2(460, 0);

        var snapLabel = CreateText("SnapLabel", snapContainer.transform, "Snap:", 13, TextAnchor.MiddleRight, TextMuted, FontStyle.Bold);
        var slrt = snapLabel.rectTransform;
        slrt.anchorMin = new Vector2(0, 0.5f); slrt.anchorMax = new Vector2(0, 0.5f);
        slrt.pivot = new Vector2(0, 0.5f);
        slrt.anchoredPosition = new Vector2(0, 0); slrt.sizeDelta = new Vector2(45, 30);

        string[] pLabels = app.GetPositionSnapLabels();
        posSnapButtons = new Button[pLabels.Length];
        float sx = 50;
        for (int i = 0; i < pLabels.Length; i++)
        {
            int idx = i;
            var b = CreateButton("Pos_" + i, snapContainer.transform, pLabels[i], () => { app.SetPositionSnapIndex(idx); UpdateSnapButtonHighlights(); }, ButtonNormal, 12);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(sx, 0);
            rt.sizeDelta = new Vector2(46, 30);
            posSnapButtons[i] = b;
            sx += 50;
        }

        sx += 8;
        string[] rLabels = app.GetRotationSnapLabels();
        rotSnapButtons = new Button[rLabels.Length];
        for (int i = 0; i < rLabels.Length; i++)
        {
            int idx = i;
            var b = CreateButton("Rot_" + i, snapContainer.transform, rLabels[i], () => { app.SetRotationSnapIndex(idx); UpdateSnapButtonHighlights(); }, ButtonNormal, 12);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(sx, 0);
            rt.sizeDelta = new Vector2(36, 30);
            rotSnapButtons[i] = b;
            sx += 40;
        }

        UpdateSnapButtonHighlights();
    }

    void UpdateSnapButtonHighlights()
    {
        if (posSnapButtons != null)
        {
            for (int i = 0; i < posSnapButtons.Length; i++)
            {
                var img = posSnapButtons[i].GetComponent<Image>();
                img.color = (i == app.GetPositionSnapIndex()) ? ButtonActive : ButtonNormal;
            }
        }
        if (rotSnapButtons != null)
        {
            for (int i = 0; i < rotSnapButtons.Length; i++)
            {
                var img = rotSnapButtons[i].GetComponent<Image>();
                img.color = (i == app.GetRotationSnapIndex()) ? ButtonActive : ButtonNormal;
            }
        }
    }

    void BuildModeSidebar()
    {
        var side = CreatePanel("ModeSidebar", canvasObj.transform, BgSidebar);
        modeSidebar = side.GetComponent<RectTransform>();
        modeSidebar.anchorMin = new Vector2(0, 0);
        modeSidebar.anchorMax = new Vector2(0, 1);
        modeSidebar.pivot = new Vector2(0, 1);
        modeSidebar.anchoredPosition = new Vector2(0, -50);
        modeSidebar.sizeDelta = new Vector2(100, -86);

        string[] names = { "Build", "Decorate", "Materials" };
        Mode[] modes = { Mode.Build, Mode.Decorate, Mode.Materials };

        for (int i = 0; i < names.Length; i++)
        {
            Mode m = modes[i];
            var btn = CreateButton("Mode_" + names[i], side.transform, names[i], () => SetMode(m), ButtonNormal, 14);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1); rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2(0, -12 - i * 50);
            rt.sizeDelta = new Vector2(88, 42);
            modeButtons[i] = btn;
        }
    }

    void SetMode(Mode m)
    {
        currentMode = m;
        if (m != Mode.Decorate) CloseCatalogTray();
        for (int i = 0; i < modeButtons.Length; i++)
        {
            var img = modeButtons[i].GetComponent<Image>();
            img.color = (i == (int)m) ? ButtonActive : ButtonNormal;
            if (modeSubPanels[i] != null) modeSubPanels[i].SetActive(i == (int)m);
        }
    }

    void BuildModeContentPanels()
    {
        var panel = CreatePanel("ModeContentPanel", canvasObj.transform, BgPanel);
        modeContent = panel.GetComponent<RectTransform>();
        modeContent.anchorMin = new Vector2(0, 0);
        modeContent.anchorMax = new Vector2(0, 1);
        modeContent.pivot = new Vector2(0, 1);
        modeContent.anchoredPosition = new Vector2(100, -50);
        modeContent.sizeDelta = new Vector2(210, -86);

        // SubPanel Helper (anchored to top)
        Func<string, GameObject> createSub = (name) =>
        {
            var obj = CreatePanel(name, panel.transform, Color.clear);
            var rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            return obj;
        };

        // 1. Build SubPanel
        var buildObj = createSub("BuildSubPanel");
        modeSubPanels[0] = buildObj;

        var bh = CreateText("BuildHeader", buildObj.transform, "BUILD TOOLS", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        bh.rectTransform.anchorMin = new Vector2(0.5f, 1); bh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        bh.rectTransform.pivot = new Vector2(0.5f, 1);
        bh.rectTransform.anchoredPosition = new Vector2(0, -16);
        bh.rectTransform.sizeDelta = new Vector2(190, 24);

        var epBtn = CreateButton("EditPlanBtn", buildObj.transform, "📐 Edit Floor Plan", () => app.OpenFloorPlanTracing(), ButtonNormal, 14);
        var eprt = epBtn.GetComponent<RectTransform>();
        eprt.anchorMin = new Vector2(0.5f, 1); eprt.anchorMax = new Vector2(0.5f, 1);
        eprt.pivot = new Vector2(0.5f, 1);
        eprt.anchoredPosition = new Vector2(0, -54); eprt.sizeDelta = new Vector2(180, 42);

        var twBtn = CreateButton("ToggleWallsBtn", buildObj.transform, "🏢 Toggle Walls", () => app.SetWallsVisible(!app.GetWallsVisible()), ButtonNormal, 14);
        var twrt = twBtn.GetComponent<RectTransform>();
        twrt.anchorMin = new Vector2(0.5f, 1); twrt.anchorMax = new Vector2(0.5f, 1);
        twrt.pivot = new Vector2(0.5f, 1);
        twrt.anchoredPosition = new Vector2(0, -106); twrt.sizeDelta = new Vector2(180, 42);

        // 2. Decorate SubPanel (Categories Menu)
        var decoObj = createSub("DecoSubPanel");
        modeSubPanels[1] = decoObj;

        var dh = CreateText("DecoHeader", decoObj.transform, "CATEGORIES", 13, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        dh.rectTransform.anchorMin = new Vector2(0.5f, 1); dh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        dh.rectTransform.pivot = new Vector2(0.5f, 1);
        dh.rectTransform.anchoredPosition = new Vector2(0, -14);
        dh.rectTransform.sizeDelta = new Vector2(190, 22);

        string[] catKeys = { "Sofas", "Beds", "Chairs", "Tables", "Lights", "Carpets", "Wall Decor" };
        string[] catLabels = { "🛋️  Sofas", "🛏️  Beds", "🪑  Chairs", "🪵  Tables", "💡  Lights", "🧶  Carpets", "🖼️  Wall Decor" };
        categoryNavButtons = new Button[catKeys.Length];

        for (int i = 0; i < catKeys.Length; i++)
        {
            string key = catKeys[i];
            int idx = i;
            var btn = CreateButton("Cat_" + key.Replace(" ", ""), decoObj.transform, catLabels[i], () => ToggleCategoryTray(key), ButtonNormal, 13);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1); rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2(0, -44 - i * 46);
            rt.sizeDelta = new Vector2(182, 40);
            categoryNavButtons[i] = btn;
        }

        // 3. Materials SubPanel
        var matObj = createSub("MatSubPanel");
        modeSubPanels[2] = matObj;

        var mh = CreateText("MatHeader", matObj.transform, "COLOR PALETTE", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        mh.rectTransform.anchorMin = new Vector2(0.5f, 1); mh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        mh.rectTransform.pivot = new Vector2(0.5f, 1);
        mh.rectTransform.anchoredPosition = new Vector2(0, -16);
        mh.rectTransform.sizeDelta = new Vector2(190, 24);

        var swatches = LightingAtmosphereController.TropicalSwatches;
        var pal = app.GetPaletteColors();
        paletteSwatches = new Image[pal.Length];
        for (int i = 0; i < pal.Length; i++)
        {
            var c = pal[i];
            string swatchName = i < swatches.Length ? swatches[i].name : ("Color " + (i + 1));
            float px = -69 + (i % 4) * 46;
            float py = -50 - (i / 4) * 42;
            var b = CreateButton("Color_" + i, matObj.transform, "", () =>
            {
                app.SetCurrentActiveColor(c);
                UpdateShadePreviewUI();
                ShowToast("Selected: " + swatchName);
            }, c);
            var rtb = b.GetComponent<RectTransform>();
            rtb.anchorMin = new Vector2(0.5f, 1); rtb.anchorMax = new Vector2(0.5f, 1);
            rtb.pivot = new Vector2(0.5f, 1);
            rtb.anchoredPosition = new Vector2(px, py);
            rtb.sizeDelta = new Vector2(40, 36);
            paletteSwatches[i] = b.GetComponent<Image>();
        }

        // Live shade preview swatch + temporary Phase 2 HSV shade sliders
        var previewObj = CreatePanel("ShadePreviewSwatch", matObj.transform, app.GetAdjustedActiveColor());
        shadePreviewSwatch = previewObj.GetComponent<Image>();
        var pvrt = previewObj.GetComponent<RectTransform>();
        pvrt.anchorMin = new Vector2(0.5f, 1); pvrt.anchorMax = new Vector2(0.5f, 1);
        pvrt.pivot = new Vector2(0.5f, 1);
        pvrt.anchoredPosition = new Vector2(0, -140);
        pvrt.sizeDelta = new Vector2(180, 24);

        shadePreviewLabel = CreateText("ShadePreviewLabel", previewObj.transform, "PREVIEW", 11, TextAnchor.MiddleCenter, new Color(0.12f, 0.14f, 0.18f, 1f), FontStyle.Bold);
        var pvlrt = shadePreviewLabel.rectTransform;
        pvlrt.anchorMin = Vector2.zero; pvlrt.anchorMax = Vector2.one;
        pvlrt.sizeDelta = Vector2.zero;

        var shadeLbl = CreateText("ShadeLightnessLbl", matObj.transform, "Shade (Light/Dark)", 11, TextAnchor.MiddleLeft, TextMuted);
        shadeLbl.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeLbl.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeLbl.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeLbl.rectTransform.anchoredPosition = new Vector2(-24, -170);
        shadeLbl.rectTransform.sizeDelta = new Vector2(132, 16);

        shadeLightnessValue = CreateText("ShadeLightnessVal", matObj.transform, "+0.00", 11, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        shadeLightnessValue.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeLightnessValue.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeLightnessValue.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeLightnessValue.rectTransform.anchoredPosition = new Vector2(66, -170);
        shadeLightnessValue.rectTransform.sizeDelta = new Vector2(48, 16);

        shadeLightnessSlider = CreateSlider("ShadeLightnessSlider", matObj.transform, -0.25f, 0.25f, 0f, (val) =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.SetShadeAdjustments(val, lc.SaturationScale);
            UpdateShadePreviewUI();
        });
        var slsRt = shadeLightnessSlider.GetComponent<RectTransform>();
        slsRt.anchorMin = new Vector2(0.5f, 1); slsRt.anchorMax = new Vector2(0.5f, 1);
        slsRt.pivot = new Vector2(0.5f, 1);
        slsRt.anchoredPosition = new Vector2(0, -190);
        slsRt.sizeDelta = new Vector2(180, 18);

        var satLbl = CreateText("ShadeSatLbl", matObj.transform, "Intensity (Saturation)", 11, TextAnchor.MiddleLeft, TextMuted);
        satLbl.rectTransform.anchorMin = new Vector2(0.5f, 1); satLbl.rectTransform.anchorMax = new Vector2(0.5f, 1);
        satLbl.rectTransform.pivot = new Vector2(0.5f, 1);
        satLbl.rectTransform.anchoredPosition = new Vector2(-24, -214);
        satLbl.rectTransform.sizeDelta = new Vector2(132, 16);

        shadeSaturationValue = CreateText("ShadeSatVal", matObj.transform, "1.00x", 11, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        shadeSaturationValue.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeSaturationValue.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeSaturationValue.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeSaturationValue.rectTransform.anchoredPosition = new Vector2(66, -214);
        shadeSaturationValue.rectTransform.sizeDelta = new Vector2(48, 16);

        shadeSaturationSlider = CreateSlider("ShadeSaturationSlider", matObj.transform, 0.4f, 1.4f, 1.0f, (val) =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.SetShadeAdjustments(lc.LightnessOffset, val);
            UpdateShadePreviewUI();
        });
        var sssRt = shadeSaturationSlider.GetComponent<RectTransform>();
        sssRt.anchorMin = new Vector2(0.5f, 1); sssRt.anchorMax = new Vector2(0.5f, 1);
        sssRt.pivot = new Vector2(0.5f, 1);
        sssRt.anchoredPosition = new Vector2(0, -234);
        sssRt.sizeDelta = new Vector2(180, 18);

        var resetShadeBtn = CreateButton("ResetShadeBtn", matObj.transform, "Reset Shade", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.ResetShadeAdjustments();
            UpdateShadePreviewUI();
        }, ButtonNormal, 11);
        var rsbrt = resetShadeBtn.GetComponent<RectTransform>();
        rsbrt.anchorMin = new Vector2(0.5f, 1); rsbrt.anchorMax = new Vector2(0.5f, 1);
        rsbrt.pivot = new Vector2(0.5f, 1);
        rsbrt.anchoredPosition = new Vector2(0, -258);
        rsbrt.sizeDelta = new Vector2(180, 26);

        paintWallButton = CreateButton("PaintWallBtn", matObj.transform, "🖌️ Paint Wall Faces", () =>
        {
            app.SetPaintMode(!app.GetPaintMode());
            ShowToast(app.GetPaintMode() ? "Wall painting active: Click any wall face." : "Wall painting stopped.");
        }, ButtonNormal, 14);
        var pwrt = paintWallButton.GetComponent<RectTransform>();
        pwrt.anchorMin = new Vector2(0.5f, 1); pwrt.anchorMax = new Vector2(0.5f, 1);
        pwrt.pivot = new Vector2(0.5f, 1);
        pwrt.anchoredPosition = new Vector2(0, -296); pwrt.sizeDelta = new Vector2(180, 42);

        var impBtn = CreateButton("ImportOldDeco", matObj.transform, "📂 Import Old Deco", () => { app.SendMessage("Load"); ShowToast("Imported legacy decoration file."); }, ButtonNormal, 13);
        var imprt = impBtn.GetComponent<RectTransform>();
        imprt.anchorMin = new Vector2(0.5f, 1); imprt.anchorMax = new Vector2(0.5f, 1);
        imprt.pivot = new Vector2(0.5f, 1);
        imprt.anchoredPosition = new Vector2(0, -348); imprt.sizeDelta = new Vector2(180, 38);

        UpdateShadePreviewUI();
    }

    void BuildInspectorPanel()
    {
        var panel = CreatePanel("InspectorPanel", canvasObj.transform, BgPanel);
        inspectorPanel = panel.GetComponent<RectTransform>();
        inspectorPanel.anchorMin = new Vector2(1, 0);
        inspectorPanel.anchorMax = new Vector2(1, 1);
        inspectorPanel.pivot = new Vector2(1, 1);
        inspectorPanel.anchoredPosition = new Vector2(0, -50);
        inspectorPanel.sizeDelta = new Vector2(266, -86);

        // Header Bar
        var header = CreatePanel("InspHeader", panel.transform, BgTopBar);
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 38);

        var headerTitle = CreateText("InspHeadTitle", header.transform, "📋  INSPECTOR", 13, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var thrt = headerTitle.rectTransform;
        thrt.anchorMin = Vector2.zero; thrt.anchorMax = Vector2.one;
        thrt.anchoredPosition = new Vector2(12, 0);
        thrt.sizeDelta = new Vector2(-44, 0);

        var closeBtn = CreateButton("InspCloseBtn", header.transform, "✕", () => app.Deselect(), ButtonNormal, 13);
        var cbrt = closeBtn.GetComponent<RectTransform>();
        cbrt.anchorMin = new Vector2(1, 0.5f); cbrt.anchorMax = new Vector2(1, 0.5f);
        cbrt.pivot = new Vector2(1, 0.5f);
        cbrt.anchoredPosition = new Vector2(-6, 0);
        cbrt.sizeDelta = new Vector2(26, 26);

        // Scrollable Area
        var scrollObj = CreatePanel("InspScrollView", panel.transform, Color.clear);
        var scrt = scrollObj.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0); scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 1);
        scrt.anchoredPosition = new Vector2(0, -38);
        scrt.sizeDelta = new Vector2(0, -38);

        var scrollRect = scrollObj.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 30f;

        var inspScrollbar = CreateScrollbar("InspScrollbar", scrollObj.transform, 10f);
        var sbrt = inspScrollbar.GetComponent<RectTransform>();
        sbrt.anchorMin = new Vector2(1, 0); sbrt.anchorMax = new Vector2(1, 1);
        sbrt.pivot = new Vector2(1, 0.5f);
        sbrt.anchoredPosition = new Vector2(-3, 0);
        sbrt.sizeDelta = new Vector2(10, -6);

        scrollRect.verticalScrollbar = inspScrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        var viewport = CreatePanel("Viewport", scrollObj.transform, Color.clear);
        var vprt = viewport.GetComponent<RectTransform>();
        vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one;
        vprt.anchoredPosition = new Vector2(-7, 0);
        vprt.sizeDelta = new Vector2(-16, 0);
        viewport.AddComponent<RectMask2D>();
        scrollRect.viewport = vprt;

        var content = CreatePanel("Content", viewport.transform, Color.clear);
        var crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(0, 0);
        scrollRect.content = crt;

        var vlg = content.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8;
        vlg.padding = new RectOffset(4, 4, 6, 12);
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = content.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // --- BOX 1: ITEM INFO ---
        var boxInfo = CreatePanel("BoxInfo", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leInfo = boxInfo.AddComponent<LayoutElement>();
        leInfo.preferredHeight = 74f; leInfo.minHeight = 74f;

        inspectorTitle = CreateText("InspTitle", boxInfo.transform, "SELECTED ITEM", 13, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        inspectorTitle.rectTransform.anchorMin = new Vector2(0, 1); inspectorTitle.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorTitle.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorTitle.rectTransform.anchoredPosition = new Vector2(0, -6);
        inspectorTitle.rectTransform.sizeDelta = new Vector2(-16, 20);

        inspectorPosText = CreateText("InspPos", boxInfo.transform, "Pos: (0.00, 0.00)", 12, TextAnchor.MiddleLeft, TextMuted);
        inspectorPosText.rectTransform.anchorMin = new Vector2(0, 1); inspectorPosText.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorPosText.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorPosText.rectTransform.anchoredPosition = new Vector2(12, -28);
        inspectorPosText.rectTransform.sizeDelta = new Vector2(-24, 18);

        inspectorRotText = CreateText("InspRot", boxInfo.transform, "Rot: 0°", 12, TextAnchor.MiddleLeft, TextMuted);
        inspectorRotText.rectTransform.anchorMin = new Vector2(0, 1); inspectorRotText.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorRotText.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorRotText.rectTransform.anchoredPosition = new Vector2(12, -48);
        inspectorRotText.rectTransform.sizeDelta = new Vector2(-24, 18);

        // --- BOX 2: TRANSFORM & ACTIONS ---
        var boxActions = CreatePanel("BoxActions", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leAct = boxActions.AddComponent<LayoutElement>();
        leAct.preferredHeight = 188f; leAct.minHeight = 188f;

        var actHeader = CreateText("ActHeader", boxActions.transform, "TRANSFORM & ACTIONS", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Bold);
        var ahrt = actHeader.rectTransform;
        ahrt.anchorMin = new Vector2(0, 1); ahrt.anchorMax = new Vector2(1, 1);
        ahrt.pivot = new Vector2(0.5f, 1);
        ahrt.anchoredPosition = new Vector2(12, -6);
        ahrt.sizeDelta = new Vector2(-24, 16);

        // Row 1: Move & Rotate
        var moveBtn = CreateButton("Insp_Move", boxActions.transform, "✥ Move", () => app.StartMovingSelected(), ButtonNormal, 12);
        var mrt = moveBtn.GetComponent<RectTransform>();
        mrt.anchorMin = new Vector2(0.5f, 1); mrt.anchorMax = new Vector2(0.5f, 1);
        mrt.pivot = new Vector2(0.5f, 1);
        mrt.anchoredPosition = new Vector2(-58, -28);
        mrt.sizeDelta = new Vector2(110, 32);

        var rotBtn = CreateButton("Insp_Rot", boxActions.transform, "↻ Rotate", () => app.RotateSelected(), ButtonNormal, 12);
        var rort = rotBtn.GetComponent<RectTransform>();
        rort.anchorMin = new Vector2(0.5f, 1); rort.anchorMax = new Vector2(0.5f, 1);
        rort.pivot = new Vector2(0.5f, 1);
        rort.anchoredPosition = new Vector2(58, -28);
        rort.sizeDelta = new Vector2(110, 32);

        // Row 2: Duplicate & Focus
        var dupBtn = CreateButton("Insp_Dup", boxActions.transform, "📑 Duplicate", () => app.DuplicateSelected(), ButtonNormal, 12);
        var drt = dupBtn.GetComponent<RectTransform>();
        drt.anchorMin = new Vector2(0.5f, 1); drt.anchorMax = new Vector2(0.5f, 1);
        drt.pivot = new Vector2(0.5f, 1);
        drt.anchoredPosition = new Vector2(-58, -64);
        drt.sizeDelta = new Vector2(110, 32);

        var focusBtn = CreateButton("Insp_Focus", boxActions.transform, "🎯 Focus (F)", () => app.FocusOnSelected(), ButtonNormal, 12);
        var frt = focusBtn.GetComponent<RectTransform>();
        frt.anchorMin = new Vector2(0.5f, 1); frt.anchorMax = new Vector2(0.5f, 1);
        frt.pivot = new Vector2(0.5f, 1);
        frt.anchoredPosition = new Vector2(58, -64);
        frt.sizeDelta = new Vector2(110, 32);

        // Row 3: Apply Active Color
        var colorBtn = CreateButton("Insp_Color", boxActions.transform, "🎨 Apply Active Color", () => app.ApplyColorToSelected(), ButtonNormal, 12);
        var crtb = colorBtn.GetComponent<RectTransform>();
        crtb.anchorMin = new Vector2(0.5f, 1); crtb.anchorMax = new Vector2(0.5f, 1);
        crtb.pivot = new Vector2(0.5f, 1);
        crtb.anchoredPosition = new Vector2(0, -102);
        crtb.sizeDelta = new Vector2(226, 32);

        // Row 4: Delete Item
        var delBtn = CreateButton("Insp_Del", boxActions.transform, "🗑️ Delete Item", () => app.DeleteSelected(), ButtonDanger, 12);
        var delrt = delBtn.GetComponent<RectTransform>();
        delrt.anchorMin = new Vector2(0.5f, 1); delrt.anchorMax = new Vector2(0.5f, 1);
        delrt.pivot = new Vector2(0.5f, 1);
        delrt.anchoredPosition = new Vector2(0, -142);
        delrt.sizeDelta = new Vector2(226, 32);

        // --- BOX 3: LIGHT SETTINGS ---
        lightControlsSection = CreatePanel("BoxLights", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leLight = lightControlsSection.AddComponent<LayoutElement>();
        leLight.preferredHeight = 224f; leLight.minHeight = 224f;

        var lightHeader = CreateText("LightHeader", lightControlsSection.transform, "💡 LIGHT SETTINGS", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Bold);
        var lhrt = lightHeader.rectTransform;
        lhrt.anchorMin = new Vector2(0, 1); lhrt.anchorMax = new Vector2(1, 1);
        lhrt.pivot = new Vector2(0.5f, 1);
        lhrt.anchoredPosition = new Vector2(12, -6);
        lhrt.sizeDelta = new Vector2(-24, 16);

        // Sub-box 3A: Power Toggle Box
        var subBoxPower = CreatePanel("SubBox_Power", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var sprt = subBoxPower.GetComponent<RectTransform>();
        sprt.anchorMin = new Vector2(0.5f, 1); sprt.anchorMax = new Vector2(0.5f, 1);
        sprt.pivot = new Vector2(0.5f, 1);
        sprt.anchoredPosition = new Vector2(0, -28);
        sprt.sizeDelta = new Vector2(226, 36);

        lightToggle = subBoxPower.AddComponent<Toggle>();
        var togColors = lightToggle.colors;
        togColors.normalColor = new Color(0.07f, 0.09f, 0.13f, 0.95f);
        togColors.highlightedColor = new Color(0.14f, 0.18f, 0.25f, 1f);
        togColors.pressedColor = ButtonActive;
        lightToggle.colors = togColors;
        lightToggle.targetGraphic = subBoxPower.GetComponent<Image>();

        var pwrLabel = CreateText("PowerLabel", subBoxPower.transform, "💡 Light Power", 13, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var plrt = pwrLabel.rectTransform;
        plrt.anchorMin = new Vector2(0, 0.5f); plrt.anchorMax = new Vector2(0, 0.5f);
        plrt.pivot = new Vector2(0, 0.5f);
        plrt.anchoredPosition = new Vector2(10, 0);
        plrt.sizeDelta = new Vector2(120, 24);

        lightStatusBadge = CreateText("PowerBadge", subBoxPower.transform, "● ON", 12, TextAnchor.MiddleRight, new Color(0.35f, 0.85f, 0.45f), FontStyle.Bold);
        var pbrt = lightStatusBadge.rectTransform;
        pbrt.anchorMin = new Vector2(1, 0.5f); pbrt.anchorMax = new Vector2(1, 0.5f);
        pbrt.pivot = new Vector2(1, 0.5f);
        pbrt.anchoredPosition = new Vector2(-10, 0);
        pbrt.sizeDelta = new Vector2(70, 24);

        lightToggle.onValueChanged.AddListener((val) =>
        {
            app.ToggleLightOnSelected();
            var currentSel = app.GetSelectedItem();
            bool curOn = currentSel != null && currentSel.data.enabled;
            if (lightStatusBadge != null)
            {
                lightStatusBadge.text = curOn ? "● ON" : "○ OFF";
                lightStatusBadge.color = curOn ? new Color(0.35f, 0.85f, 0.45f) : TextMuted;
            }
        });

        // Sub-box 3B: Intensity Sub-box
        var subBoxInt = CreatePanel("SubBox_Intensity", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var sirt = subBoxInt.GetComponent<RectTransform>();
        sirt.anchorMin = new Vector2(0.5f, 1); sirt.anchorMax = new Vector2(0.5f, 1);
        sirt.pivot = new Vector2(0.5f, 1);
        sirt.anchoredPosition = new Vector2(0, -70);
        sirt.sizeDelta = new Vector2(226, 66);

        var intHeadLabel = CreateText("IntHead", subBoxInt.transform, "Intensity", 12, TextAnchor.MiddleLeft, TextMuted);
        var ihrt = intHeadLabel.rectTransform;
        ihrt.anchorMin = new Vector2(0, 1); ihrt.anchorMax = new Vector2(0, 1);
        ihrt.pivot = new Vector2(0, 1);
        ihrt.anchoredPosition = new Vector2(10, -6);
        ihrt.sizeDelta = new Vector2(90, 18);

        intensityLabel = CreateText("IntLabel", subBoxInt.transform, "2.0", 12, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        var ilrt = intensityLabel.rectTransform;
        ilrt.anchorMin = new Vector2(1, 1); ilrt.anchorMax = new Vector2(1, 1);
        ilrt.pivot = new Vector2(1, 1);
        ilrt.anchoredPosition = new Vector2(-10, -6);
        ilrt.sizeDelta = new Vector2(90, 18);

        intensitySlider = CreateSlider("IntSlider", subBoxInt.transform, 0f, 10f, 2f, (val) =>
        {
            app.SetLightIntensity(val);
            intensityLabel.text = string.Format("{0:F1}", val);
        });
        var isrt = intensitySlider.GetComponent<RectTransform>();
        isrt.anchorMin = new Vector2(0.5f, 1); isrt.anchorMax = new Vector2(0.5f, 1);
        isrt.pivot = new Vector2(0.5f, 1);
        isrt.anchoredPosition = new Vector2(0, -32);
        isrt.sizeDelta = new Vector2(206, 20);

        // Sub-box 3C: Range Sub-box
        var subBoxRng = CreatePanel("SubBox_Range", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var srrt = subBoxRng.GetComponent<RectTransform>();
        srrt.anchorMin = new Vector2(0.5f, 1); srrt.anchorMax = new Vector2(0.5f, 1);
        srrt.pivot = new Vector2(0.5f, 1);
        srrt.anchoredPosition = new Vector2(0, -144);
        srrt.sizeDelta = new Vector2(226, 66);

        var rngHeadLabel = CreateText("RngHead", subBoxRng.transform, "Range", 12, TextAnchor.MiddleLeft, TextMuted);
        var rhrt = rngHeadLabel.rectTransform;
        rhrt.anchorMin = new Vector2(0, 1); rhrt.anchorMax = new Vector2(0, 1);
        rhrt.pivot = new Vector2(0, 1);
        rhrt.anchoredPosition = new Vector2(10, -6);
        rhrt.sizeDelta = new Vector2(90, 18);

        rangeLabel = CreateText("RngLabel", subBoxRng.transform, "8.0m", 12, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        var rlrt = rangeLabel.rectTransform;
        rlrt.anchorMin = new Vector2(1, 1); rlrt.anchorMax = new Vector2(1, 1);
        rlrt.pivot = new Vector2(1, 1);
        rlrt.anchoredPosition = new Vector2(-10, -6);
        rlrt.sizeDelta = new Vector2(90, 18);

        rangeSlider = CreateSlider("RngSlider", subBoxRng.transform, 1f, 15f, 8f, (val) =>
        {
            app.SetLightRange(val);
            rangeLabel.text = string.Format("{0:F1}m", val);
        });
        var rsrt = rangeSlider.GetComponent<RectTransform>();
        rsrt.anchorMin = new Vector2(0.5f, 1); rsrt.anchorMax = new Vector2(0.5f, 1);
        rsrt.pivot = new Vector2(0.5f, 1);
        rsrt.anchoredPosition = new Vector2(0, -32);
        rsrt.sizeDelta = new Vector2(206, 20);
    }

    Slider CreateSlider(string name, Transform parent, float minVal, float maxVal, float initialVal, Action<float> onValueChanged)
    {
        var obj = CreatePanel(name, parent, new Color(0.16f, 0.20f, 0.28f, 1f));
        var slider = obj.AddComponent<Slider>();
        slider.minValue = minVal;
        slider.maxValue = maxVal;
        slider.value = initialVal;

        var fillArea = CreatePanel("FillArea", obj.transform, Color.clear);
        var fart = fillArea.GetComponent<RectTransform>();
        fart.anchorMin = new Vector2(0, 0.2f); fart.anchorMax = new Vector2(1, 0.8f);
        fart.anchoredPosition = Vector2.zero; fart.sizeDelta = new Vector2(-16, 0);

        var fill = CreatePanel("Fill", fillArea.transform, ButtonActive);
        var frt = fill.GetComponent<RectTransform>();
        frt.sizeDelta = Vector2.zero;
        slider.fillRect = frt;

        var handleArea = CreatePanel("HandleArea", obj.transform, Color.clear);
        var hart = handleArea.GetComponent<RectTransform>();
        hart.anchorMin = Vector2.zero; hart.anchorMax = Vector2.one;
        hart.sizeDelta = new Vector2(-16, 0);

        var handle = CreatePanel("Handle", handleArea.transform, TextWhite);
        var hrt = handle.GetComponent<RectTransform>();
        hrt.sizeDelta = new Vector2(14, 0);
        slider.handleRect = hrt;
        slider.targetGraphic = handle.GetComponent<Image>();

        if (onValueChanged != null) slider.onValueChanged.AddListener(val => onValueChanged(val));
        return slider;
    }

    Scrollbar CreateScrollbar(string name, Transform parent, float width = 10f)
    {
        var barObj = CreatePanel(name, parent, new Color(0.08f, 0.10f, 0.14f, 0.95f));
        var sb = barObj.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;

        var areaObj = CreatePanel("SlidingArea", barObj.transform, Color.clear);
        var art = areaObj.GetComponent<RectTransform>();
        art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one;
        art.sizeDelta = new Vector2(-2, -4);
        art.anchoredPosition = Vector2.zero;

        var handleObj = CreatePanel("Handle", areaObj.transform, new Color(0.28f, 0.38f, 0.52f, 1f));
        var hrt = handleObj.GetComponent<RectTransform>();
        hrt.sizeDelta = Vector2.zero;

        sb.handleRect = hrt;
        sb.targetGraphic = handleObj.GetComponent<Image>();

        var colors = sb.colors;
        colors.normalColor = new Color(0.28f, 0.38f, 0.52f, 1f);
        colors.highlightedColor = new Color(0.38f, 0.50f, 0.70f, 1f);
        colors.pressedColor = ButtonActive;
        sb.colors = colors;

        return sb;
    }

    #region Bottom 3D Catalog Tray & Turntable
    void BuildBottomCatalogTray()
    {
        var trayObj = CreatePanel("BottomCatalogTray", canvasObj.transform, new Color(0.09f, 0.11f, 0.16f, 0.98f));
        bottomCatalogTray = trayObj;
        var trt = trayObj.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0.5f, 0);
        trt.anchorMax = new Vector2(0.5f, 0);
        trt.pivot = new Vector2(0.5f, 0);
        trt.anchoredPosition = new Vector2(0, 42); // sit right above bottom help bar (36px)
        trt.sizeDelta = new Vector2(740, 210);

        // Header bar in tray
        var headerBar = CreatePanel("TrayHeader", trayObj.transform, new Color(0.13f, 0.16f, 0.22f, 1f));
        var hrt = headerBar.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 32);

        catalogCategoryTitle = CreateText("TrayTitle", headerBar.transform, "SELECT A VARIANT", 12, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var thrt = catalogCategoryTitle.rectTransform;
        thrt.anchorMin = new Vector2(0, 0); thrt.anchorMax = new Vector2(0.7f, 1);
        thrt.pivot = new Vector2(0, 0.5f);
        thrt.anchoredPosition = new Vector2(14, 0);
        thrt.sizeDelta = Vector2.zero;

        var tip = CreateText("TrayTip", headerBar.transform, "Keys 1-4: Quick-pick | Esc: Close", 11, TextAnchor.MiddleRight, TextMuted, FontStyle.Normal);
        var tiprt = tip.rectTransform;
        tiprt.anchorMin = new Vector2(0.5f, 0); tiprt.anchorMax = new Vector2(1, 1);
        tiprt.pivot = new Vector2(1, 0.5f);
        tiprt.anchoredPosition = new Vector2(-40, 0);
        tiprt.sizeDelta = Vector2.zero;

        var closeBtn = CreateButton("CloseTrayBtn", headerBar.transform, "✕", () => CloseCatalogTray(), ButtonDanger, 12);
        var crt = closeBtn.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(1, 0.5f); crt.anchorMax = new Vector2(1, 0.5f);
        crt.pivot = new Vector2(1, 0.5f);
        crt.anchoredPosition = new Vector2(-6, 0);
        crt.sizeDelta = new Vector2(26, 22);

        // Horizontal cards container
        var scrollContainer = CreatePanel("CardsContainer", trayObj.transform, Color.clear);
        catalogCardsContainer = scrollContainer.transform;
        var scrt = scrollContainer.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0);
        scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 0.5f);
        scrt.anchoredPosition = new Vector2(0, -14);
        scrt.sizeDelta = new Vector2(-20, -42);

        trayObj.SetActive(false);
    }

    void EnsurePreviewStage()
    {
        if (previewStageRoot != null) return;

        previewStageRoot = new GameObject("TurntablePreviewStage");
        previewStageRoot.transform.position = new Vector3(800f, 800f, 800f);

        // Dedicated directional key light for preview models
        var keyLightObj = new GameObject("PreviewKeyLight");
        keyLightObj.transform.SetParent(previewStageRoot.transform, false);
        keyLightObj.transform.localRotation = Quaternion.Euler(40f, -40f, 0f);
        var keyLight = keyLightObj.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.3f;
        keyLight.color = new Color(1f, 0.98f, 0.94f);

        // Soft ambient fill light
        var fillLightObj = new GameObject("PreviewFillLight");
        fillLightObj.transform.SetParent(previewStageRoot.transform, false);
        fillLightObj.transform.localRotation = Quaternion.Euler(20f, 140f, 0f);
        var fillLight = fillLightObj.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.55f;
        fillLight.color = new Color(0.85f, 0.90f, 1.0f);
    }

    public void ToggleCategoryTray(string category)
    {
        if (bottomCatalogTray.activeSelf && activeCategory == category)
        {
            CloseCatalogTray();
        }
        else
        {
            OpenCategoryTray(category);
        }
    }

    public void OpenCategoryTray(string category)
    {
        CloseCatalogTray();
        activeCategory = category;
        bottomCatalogTray.SetActive(true);
        catalogCategoryTitle.text = ("✦ " + category.ToUpper() + " — CHOOSE DESIGN VARIANT").ToUpper();
        EnsurePreviewStage();

        // Highlight active category nav button
        string[] catKeys = { "Sofas", "Beds", "Chairs", "Tables", "Lights", "Carpets", "Wall Decor" };
        for (int i = 0; i < catKeys.Length; i++)
        {
            if (categoryNavButtons != null && i < categoryNavButtons.Length && categoryNavButtons[i] != null)
            {
                var img = categoryNavButtons[i].GetComponent<Image>();
                img.color = (catKeys[i] == category) ? ButtonActive : ButtonNormal;
            }
        }

        var variants = GetVariantsForCategory(category);
        if (variants == null || variants.Count == 0) return;

        int count = variants.Count;
        float cardWidth = 160f;
        float spacing = 14f;
        float totalW = count * cardWidth + (count - 1) * spacing;
        float startX = -totalW * 0.5f + cardWidth * 0.5f;

        // Resize tray dynamically if 3 or 4 cards
        var trayRt = bottomCatalogTray.GetComponent<RectTransform>();
        trayRt.sizeDelta = new Vector2(Mathf.Max(720f, totalW + 40f), 210f);

        for (int i = 0; i < count; i++)
        {
            var v = variants[i];
            float posX = startX + i * (cardWidth + spacing);
            CreateTurntableCard(v, i, posX, cardWidth);
        }
    }

    public void CloseCatalogTray()
    {
        foreach (var c in activeCards)
        {
            if (c.cardObj != null) Destroy(c.cardObj);
            if (c.pedestalRoot != null) Destroy(c.pedestalRoot);
            if (c.renderTexture != null)
            {
                c.renderTexture.Release();
                Destroy(c.renderTexture);
            }
        }
        activeCards.Clear();

        if (bottomCatalogTray != null) bottomCatalogTray.SetActive(false);
        activeCategory = null;

        if (categoryNavButtons != null)
        {
            for (int i = 0; i < categoryNavButtons.Length; i++)
            {
                if (categoryNavButtons[i] != null)
                    categoryNavButtons[i].GetComponent<Image>().color = ButtonNormal;
            }
        }
    }

    void CreateTurntableCard(VariantEntry v, int index, float posX, float cardWidth)
    {
        if (catalogCardsContainer == null && bottomCatalogTray != null)
        {
            var existingContainer = bottomCatalogTray.transform.Find("CardsContainer");
            if (existingContainer != null) catalogCardsContainer = existingContainer;
        }
        Transform parentTransform = catalogCardsContainer != null ? catalogCardsContainer : (bottomCatalogTray != null ? bottomCatalogTray.transform : canvasObj.transform);

        // UI Card Frame (160 x 165)
        var cardObj = CreatePanel("Card_" + v.kind, parentTransform, new Color(0.16f, 0.19f, 0.27f, 1f));
        var crt = cardObj.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0.5f, 0.5f);
        crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = new Vector2(posX, 0);
        crt.sizeDelta = new Vector2(cardWidth, 165f);

        // Top 70% Area: 3D Turntable RenderTexture (height ~115px)
        var previewArea = CreatePanel("TurntableArea", cardObj.transform, new Color(0.09f, 0.11f, 0.15f, 1f));
        var prt = previewArea.GetComponent<RectTransform>();
        prt.anchorMin = new Vector2(0, 0.30f);
        prt.anchorMax = new Vector2(1, 1);
        prt.pivot = new Vector2(0.5f, 1);
        prt.anchoredPosition = new Vector2(0, -3);
        prt.sizeDelta = new Vector2(-6, -6);

        var rawImgObj = new GameObject("TurntableRawImg");
        rawImgObj.transform.SetParent(previewArea.transform, false);
        var rawRt = rawImgObj.AddComponent<RectTransform>();
        rawRt.anchorMin = Vector2.zero;
        rawRt.anchorMax = Vector2.one;
        rawRt.sizeDelta = Vector2.zero;
        rawRt.anchoredPosition = Vector2.zero;

        var rawImage = rawImgObj.AddComponent<RawImage>();
        var rt = new RenderTexture(150, 105, 16, RenderTextureFormat.ARGB32);
        rt.Create();
        rawImage.texture = rt;

        // Bottom 30% Area: Text Details & Button (height ~50px)
        var nameText = CreateText("ItemName", cardObj.transform, (index + 1) + ". " + v.displayName, 11, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var nrt = nameText.rectTransform;
        nrt.anchorMin = new Vector2(0, 0);
        nrt.anchorMax = new Vector2(1, 0.30f);
        nrt.pivot = new Vector2(0.5f, 0.5f);
        nrt.anchoredPosition = new Vector2(0, 7);
        nrt.sizeDelta = new Vector2(-6, 20);

        var dimText = CreateText("ItemDim", cardObj.transform, v.sizeLabel, 10, TextAnchor.MiddleCenter, TextMuted, FontStyle.Normal);
        var drt = dimText.rectTransform;
        drt.anchorMin = new Vector2(0, 0);
        drt.anchorMax = new Vector2(1, 0.30f);
        drt.pivot = new Vector2(0.5f, 0);
        drt.anchoredPosition = new Vector2(0, 3);
        drt.sizeDelta = new Vector2(-6, 14);

        // Click on whole card picks this item
        var btn = cardObj.AddComponent<Button>();
        btn.targetGraphic = cardObj.GetComponent<Image>();
        var cb = btn.colors;
        cb.normalColor = new Color(0.16f, 0.19f, 0.27f, 1f);
        cb.highlightedColor = new Color(0.24f, 0.30f, 0.42f, 1f);
        cb.pressedColor = ButtonActive;
        btn.colors = cb;

        string pickedKind = v.kind;
        btn.onClick.AddListener(() => PickVariant(pickedKind));

        // Offscreen 3D Pedestal & Camera
        EnsurePreviewStage();
        var pedestalRoot = new GameObject("Pedestal_" + v.kind);
        pedestalRoot.transform.SetParent(previewStageRoot.transform, false);
        pedestalRoot.transform.localPosition = new Vector3(index * 6f, 0f, 0f);

        // Mini turntable camera
        var camObj = new GameObject("Cam_" + v.kind);
        camObj.transform.SetParent(pedestalRoot.transform, false);
        camObj.transform.localPosition = new Vector3(0f, 0.95f, -2.1f);
        camObj.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
        var cam = camObj.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.09f, 0.11f, 0.15f, 1f);
        cam.targetTexture = rt;
        cam.fieldOfView = 34f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 20f;

        // Preview Model instance spawned via InteriorPrototype
        if (app == null) app = GetComponent<InteriorPrototype>();
        var model = app != null ? app.SpawnPreviewModel(v.kind, pedestalRoot.transform, app.GetCurrentActiveColor()) : null;

        var card = new TurntableCard
        {
            cardObj = cardObj,
            previewModel = model,
            pedestalRoot = pedestalRoot,
            renderTexture = rt,
            previewCam = cam,
            baseSpinSpeed = 22f,
            currentSpinSpeed = 22f,
            variantKind = v.kind
        };

        // Hover effect: speed up rotation on hover
        var trigger = cardObj.AddComponent<EventTrigger>();
        var enterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enterEntry.callback.AddListener((_) => { card.currentSpinSpeed = 75f; });
        trigger.triggers.Add(enterEntry);

        var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exitEntry.callback.AddListener((_) => { card.currentSpinSpeed = card.baseSpinSpeed; });
        trigger.triggers.Add(exitEntry);

        activeCards.Add(card);
    }

    void PickVariant(string kind)
    {
        CloseCatalogTray();
        app.StartPlacingItem(kind);
    }

    List<VariantEntry> GetVariantsForCategory(string category)
    {
        var list = new List<VariantEntry>();
        switch (category)
        {
            case "Sofas":
                list.Add(new VariantEntry("3-Seater Sofa", "3-Seater Sofa", "2.3m × 0.9m"));
                list.Add(new VariantEntry("L-Sectional Sofa", "L-Sectional", "2.6m × 1.8m"));
                list.Add(new VariantEntry("Loveseat", "Loveseat", "1.5m × 0.9m"));
                list.Add(new VariantEntry("Daybed Lounger", "Daybed Lounger", "2.0m × 0.85m"));
                break;
            case "Beds":
                list.Add(new VariantEntry("Double Bed", "Double Bed", "2.0m × 1.8m"));
                list.Add(new VariantEntry("Single Bed", "Single Bed", "2.0m × 1.1m"));
                list.Add(new VariantEntry("Bunk Bed", "Bunk Bed (2-Tier)", "2.0m × 1.1m × 1.8m"));
                break;
            case "Chairs":
                list.Add(new VariantEntry("Dining Chair", "Dining Chair", "0.55m × 0.55m"));
                list.Add(new VariantEntry("Office Chair", "Office Swivel", "0.65m × 0.65m"));
                list.Add(new VariantEntry("Lounge Armchair", "Lounge Armchair", "0.9m × 0.85m"));
                list.Add(new VariantEntry("Bar Stool", "Bar Stool", "0.45m × 0.45m × 0.85m"));
                break;
            case "Tables":
                list.Add(new VariantEntry("Dining Table", "Dining Table", "1.8m × 0.95m"));
                list.Add(new VariantEntry("Coffee Table", "Coffee Table", "1.2m × 0.65m"));
                list.Add(new VariantEntry("Round Bistro Table", "Round Bistro", "Ø 0.95m"));
                list.Add(new VariantEntry("Office Desk", "Workstation Desk", "1.5m × 0.8m"));
                break;
            case "Lights":
                list.Add(new VariantEntry("Floor lamp", "Tripod Floor Lamp", "Ø 0.55m × 1.7m"));
                list.Add(new VariantEntry("Arc Floor Lamp", "Curved Arc Lamp", "1.3m × 2.0m"));
                list.Add(new VariantEntry("Ceiling light", "Ceiling Pendant", "Ø 0.5m"));
                break;
            case "Carpets":
                list.Add(new VariantEntry("Carpet", "Area Rug (Rect)", "3.0m × 2.0m"));
                list.Add(new VariantEntry("Round carpet", "Round Rug", "Ø 2.4m"));
                list.Add(new VariantEntry("Runner rug", "Hallway Runner", "3.6m × 0.9m"));
                break;
            case "Wall Decor":
                list.Add(new VariantEntry("Painting", "Framed Canvas Art", "1.2m × 0.8m"));
                list.Add(new VariantEntry("Mirror", "Modern Wall Mirror", "0.9m × 1.3m"));
                list.Add(new VariantEntry("Wall clock", "Minimal Wall Clock", "Ø 0.55m"));
                list.Add(new VariantEntry("Wall panel", "Acoustic Slats", "1.4m × 1.8m"));
                break;
        }
        return list;
    }

    void OnDestroy()
    {
        if (app != null)
        {
            app.OnCameraModeChanged -= OnCameraModeChanged;
            app.OnArchitectureRebuilt -= MarkSunlightAuditDirty;
            app.OnSurroundingBuildingSelected -= HandleSurroundingBuildingSelected;
            var ts = app.GetTowerStacker();
            if (ts != null) ts.OnTowerChanged -= OnTowerOrSocietyChanged;
            var soc = app.GetSocietyController();
            if (soc != null) soc.OnSocietyChanged -= MarkSunlightAuditDirty;
            var geo = app.GetGeoContextController();
            if (geo != null)
            {
                geo.OnContextLoaded -= HandleGeoContextLoaded;
                geo.OnOverridesChanged -= MarkSunlightAuditDirty;
            }
        }
        CloseCatalogTray();
        if (previewStageRoot != null) Destroy(previewStageRoot);
    }

    void HandleSurroundingBuildingSelected(OsmBuildingHandle handle)
    {
        selectedGeoBuilding = handle;
    }

    void HandleGeoContextLoaded(GeoContextSummary summary)
    {
        if (summary == null) selectedGeoBuilding = null;
        sunlightAuditDirty = true;
    }

    void OnTowerOrSocietyChanged(int totalFloors, int activeFloorIndex)
    {
        sunlightAuditDirty = true;
    }

    void MarkSunlightAuditDirty()
    {
        sunlightAuditDirty = true;
    }
    #endregion

    void UpdateShadePreviewUI()
    {
        if (app == null) return;
        Color adjusted = app.GetAdjustedActiveColor();
        if (shadePreviewSwatch != null) shadePreviewSwatch.color = adjusted;
        if (shadePreviewLabel != null)
        {
            float lum = 0.299f * adjusted.r + 0.587f * adjusted.g + 0.114f * adjusted.b;
            shadePreviewLabel.color = lum > 0.55f ? new Color(0.10f, 0.12f, 0.16f, 1f) : TextWhite;
            shadePreviewLabel.text = "#" + ColorUtility.ToHtmlStringRGB(adjusted);
        }
        var lc = app.GetLightingController();
        if (lc != null)
        {
            if (shadeLightnessSlider != null) shadeLightnessSlider.SetValueWithoutNotify(lc.LightnessOffset);
            if (shadeLightnessValue != null) shadeLightnessValue.text = string.Format("{0:+0.00;-0.00;+0.00}", lc.LightnessOffset);
            if (shadeSaturationSlider != null) shadeSaturationSlider.SetValueWithoutNotify(lc.SaturationScale);
            if (shadeSaturationValue != null) shadeSaturationValue.text = string.Format("{0:0.00}x", lc.SaturationScale);
        }
    }

    void BuildWalkthroughHudBar()
    {
        var bar = CreatePanel("WalkthroughHudBar", canvasObj.transform, new Color(0.06f, 0.08f, 0.12f, 0.78f));
        walkthroughHudBar = bar.GetComponent<RectTransform>();
        walkthroughHudBar.anchorMin = new Vector2(0.5f, 1);
        walkthroughHudBar.anchorMax = new Vector2(0.5f, 1);
        walkthroughHudBar.pivot = new Vector2(0.5f, 1);
        walkthroughHudBar.anchoredPosition = new Vector2(0, -10);
        walkthroughHudBar.sizeDelta = new Vector2(960, 40);

        var hint = CreateText("WalkthroughHint", bar.transform,
            "WALKTHROUGH | WASD: Walk | Click/Right-Drag: Look | Tab: Free Cursor | [/]: Sun | L: Lights | V / Esc: Exit",
            11, TextAnchor.MiddleLeft, TextWhite, FontStyle.Normal);
        var hrt = hint.rectTransform;
        hrt.anchorMin = new Vector2(0, 0); hrt.anchorMax = new Vector2(1, 1);
        hrt.offsetMin = new Vector2(12, 0);
        hrt.offsetMax = new Vector2(-268, 0);

        var lightsBtn = CreateButton("WalkthroughLightsBtn", bar.transform, "Lights: ON", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                lc.ToggleMasterLights();
                app.CommitProjectState();
            }
        }, ButtonNormal, 11);
        var lrt = lightsBtn.GetComponent<RectTransform>();
        lrt.anchorMin = new Vector2(1, 0.5f); lrt.anchorMax = new Vector2(1, 0.5f);
        lrt.pivot = new Vector2(1, 0.5f);
        lrt.anchoredPosition = new Vector2(-176, 0);
        lrt.sizeDelta = new Vector2(86, 28);
        walkthroughLightsBtnLabel = lightsBtn.GetComponentInChildren<Text>();

        var kelvinBtn = CreateButton("WalkthroughKelvinBtn", bar.transform, "2700K", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                lc.CycleKelvinPreset();
                app.CommitProjectState();
            }
        }, ButtonNormal, 11);
        var krt = kelvinBtn.GetComponent<RectTransform>();
        krt.anchorMin = new Vector2(1, 0.5f); krt.anchorMax = new Vector2(1, 0.5f);
        krt.pivot = new Vector2(1, 0.5f);
        krt.anchoredPosition = new Vector2(-78, 0);
        krt.sizeDelta = new Vector2(92, 28);
        walkthroughKelvinBtnLabel = kelvinBtn.GetComponentInChildren<Text>();

        var exitBtn = CreateButton("WalkthroughExitBtn", bar.transform, "Exit", () => app.ExitWalkthrough(), ButtonDanger, 11);
        var ert = exitBtn.GetComponent<RectTransform>();
        ert.anchorMin = new Vector2(1, 0.5f); ert.anchorMax = new Vector2(1, 0.5f);
        ert.pivot = new Vector2(1, 0.5f);
        ert.anchoredPosition = new Vector2(-10, 0);
        ert.sizeDelta = new Vector2(62, 28);

        walkthroughHudBar.gameObject.SetActive(false);
    }

    void OnCameraModeChanged(InteriorPrototype.CameraMode mode)
    {
        bool wt = mode == InteriorPrototype.CameraMode.Walkthrough;
        bool overview = mode == InteriorPrototype.CameraMode.TowerOverview;
        if (wt || overview) CloseCatalogTray();
        if (topBar != null) topBar.gameObject.SetActive(!wt);
        if (modeSidebar != null) modeSidebar.gameObject.SetActive(!wt);
        if (modeContent != null) modeContent.gameObject.SetActive(!wt);
        if (bottomHelpBar != null) bottomHelpBar.gameObject.SetActive(!wt);
        if (inspectorPanel != null && (wt || overview)) inspectorPanel.gameObject.SetActive(false);
        if (walkthroughHudBar != null) walkthroughHudBar.gameObject.SetActive(wt);
    }

    void BuildBottomHelpBar()
    {
        var bar = CreatePanel("BottomHelpBar", canvasObj.transform, BgTopBar);
        bottomHelpBar = bar.GetComponent<RectTransform>();
        bottomHelpBar.anchorMin = new Vector2(0, 0);
        bottomHelpBar.anchorMax = new Vector2(1, 0);
        bottomHelpBar.pivot = new Vector2(0.5f, 0);
        bottomHelpBar.sizeDelta = new Vector2(0, 36);

        helpText = CreateText("HelpText", bar.transform, "", 13, TextAnchor.MiddleCenter, TextMuted, FontStyle.Normal);
        var hrt = helpText.rectTransform;
        hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one;
        hrt.sizeDelta = Vector2.zero;
    }

    void BuildToastBanner()
    {
        var toast = CreatePanel("ToastBanner", canvasObj.transform, new Color(0.12f, 0.52f, 0.95f, 0.98f));
        toastBanner = toast.GetComponent<RectTransform>();
        toastBanner.anchorMin = new Vector2(0.5f, 1);
        toastBanner.anchorMax = new Vector2(0.5f, 1);
        toastBanner.pivot = new Vector2(0.5f, 1);
        toastBanner.anchoredPosition = new Vector2(0, -60);
        toastBanner.sizeDelta = new Vector2(340, 38);

        toastText = CreateText("ToastText", toast.transform, "", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var trt = toastText.rectTransform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.sizeDelta = Vector2.zero;

        toastBanner.gameObject.SetActive(false);
    }

    public void ShowToast(string message)
    {
        if (toastBanner != null && toastText != null)
        {
            toastText.text = message;
            toastBanner.gameObject.SetActive(true);
            toastTimer = 2.5f;
        }
    }

    void Update()
    {
        HandleSunlightDevHotkeys();

        if (canvasObj == null) return;

        canvasObj.SetActive(app.useUGUI && !app.planEditing);
        if (!app.useUGUI || app.planEditing) return;

        // Toast timer
        if (toastTimer > 0)
        {
            toastTimer -= Time.deltaTime;
            if (toastTimer <= 0) toastBanner.gameObject.SetActive(false);
        }

        // Dirty indicator
        if (dirtyIndicator != null)
        {
            dirtyIndicator.gameObject.SetActive(app.isDirty);
        }

        // Walkthrough HUD quick button labels
        if (app.IsWalkthroughActive)
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                if (walkthroughLightsBtnLabel != null)
                    walkthroughLightsBtnLabel.text = lc.MasterLightsOn ? "Lights: ON" : "Lights: OFF";
                if (walkthroughKelvinBtnLabel != null)
                    walkthroughKelvinBtnLabel.text = string.Format("{0:F0}K", lc.ColorTemperatureKelvin);
            }
            if (inspectorPanel != null && inspectorPanel.gameObject.activeSelf)
                inspectorPanel.gameObject.SetActive(false);
            return;
        }

        // Paint button active state
        if (paintWallButton != null)
        {
            paintWallButton.GetComponent<Image>().color = app.GetPaintMode() ? ButtonActive : ButtonNormal;
        }

        // 3D Turntable Spin Animation & Hotkeys
        if (bottomCatalogTray != null && bottomCatalogTray.activeSelf)
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < activeCards.Count; i++)
            {
                var card = activeCards[i];
                if (card.previewModel != null)
                {
                    card.previewModel.transform.Rotate(0f, card.currentSpinSpeed * dt, 0f, Space.World);
                }
            }

            // Hotkeys: Esc closes tray; 1, 2, 3, 4 picks variant quickly
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CloseCatalogTray();
            }
            else if (Input.GetKeyDown(KeyCode.Alpha1) && activeCards.Count > 0)
            {
                PickVariant(activeCards[0].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2) && activeCards.Count > 1)
            {
                PickVariant(activeCards[1].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3) && activeCards.Count > 2)
            {
                PickVariant(activeCards[2].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha4) && activeCards.Count > 3)
            {
                PickVariant(activeCards[3].variantKind);
            }
        }

        // Inspector panel visibility
        var sel = app.GetSelectedItem();
        if (sel != null && !app.IsPlacingOrMoving())
        {
            inspectorPanel.gameObject.SetActive(true);
            inspectorTitle.text = sel.data.kind.ToUpper();
            inspectorPosText.text = string.Format("Pos: ({0:F2}, {1:F2})", sel.data.position.x, sel.data.position.z);
            inspectorRotText.text = string.Format("Rot: {0:F0}°", sel.data.rotation);

            bool isLight = sel.light != null;
            if (lightControlsSection != null)
            {
                lightControlsSection.SetActive(isLight);
                if (isLight)
                {
                    lightToggle.SetIsOnWithoutNotify(sel.data.enabled);
                    if (lightStatusBadge != null)
                    {
                        lightStatusBadge.text = sel.data.enabled ? "● ON" : "○ OFF";
                        lightStatusBadge.color = sel.data.enabled ? new Color(0.35f, 0.85f, 0.45f) : TextMuted;
                    }
                    intensitySlider.SetValueWithoutNotify(sel.data.intensity);
                    intensityLabel.text = string.Format("{0:F1}", sel.data.intensity);
                    rangeSlider.SetValueWithoutNotify(sel.data.range);
                    rangeLabel.text = string.Format("{0:F1}m", sel.data.range);
                }
            }
        }
        else
        {
            inspectorPanel.gameObject.SetActive(false);
        }

        // Bottom Help Bar content
        if (helpText != null)
        {
            if (app.IsPlacingOrMoving())
            {
                helpText.text = app.GetStatusMessage();
            }
            else if (app.GetPaintMode())
            {
                helpText.text = "🖌️ Wall Painting Active: Click any wall face to recolor | Esc: Stop painting";
            }
            else if (sel != null)
            {
                helpText.text = "Selected " + sel.data.kind + " | F: Focus | R: Rotate | Delete: Remove | Esc: Deselect";
            }
            else
            {
                helpText.text = "WASD / Arrows: Pan | Q/E: Rotate view | Right-Drag: Orbit | Middle-Drag: Pan | Scroll: Zoom | Shift: Freehand";
            }
        }
    }

    bool IsInputFieldFocused()
    {
        if (GUIUtility.keyboardControl != 0) return true;
        var es = EventSystem.current;
        if (es != null && es.currentSelectedGameObject != null)
        {
            if (es.currentSelectedGameObject.GetComponent<InputField>() != null) return true;
        }
        return false;
    }

    void HandleSunlightDevHotkeys()
    {
        if (app == null || app.planEditing || app.IsWalkthroughActive || IsInputFieldFocused()) return;

        var sun = app.GetComponent<SunlightController>();
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (Input.GetKeyDown(KeyCode.LeftBracket) && sun != null)
        {
            if (shift) sun.SetNorthOffset(sun.NorthOffsetDegrees - 15f);
            else sun.StepTimeMinutes(-30f);
            app.CommitProjectState();
        }
        else if (Input.GetKeyDown(KeyCode.RightBracket) && sun != null)
        {
            if (shift) sun.SetNorthOffset(sun.NorthOffsetDegrees + 15f);
            else sun.StepTimeMinutes(30f);
            app.CommitProjectState();
        }
        else if (Input.GetKeyDown(KeyCode.T) && sun != null)
        {
            sun.ToggleAnimation(!sun.IsAnimating);
            ShowToast(sun.IsAnimating ? "Sun timelapse: Playing" : "Sun timelapse: Paused");
        }
        else if (Input.GetKeyDown(KeyCode.C))
        {
            var mode = app.CycleCeilingRenderMode();
            ShowToast("Ceiling: " + mode);
        }
        else if (Input.GetKeyDown(KeyCode.O))
        {
            app.ToggleTowerOverview();
            ShowToast(app.IsTowerOverviewActive ? "Tower Overview" : "Orbit View");
        }
        else if (Input.GetKeyDown(KeyCode.PageUp))
        {
            var ts = app.GetTowerStacker();
            if (ts != null && ts.ActiveFloorIndex < ts.TotalFloors - 1)
            {
                ts.SetActiveFloor(ts.ActiveFloorIndex + 1);
                app.CommitProjectState();
                ShowToast(string.Format("Floor {0} / {1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
            }
        }
        else if (Input.GetKeyDown(KeyCode.PageDown))
        {
            var ts = app.GetTowerStacker();
            if (ts != null && ts.ActiveFloorIndex > 0)
            {
                ts.SetActiveFloor(ts.ActiveFloorIndex - 1);
                app.CommitProjectState();
                ShowToast(string.Format("Floor {0} / {1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
            }
        }
    }

    static string FormatDayOfYear(int dayOfYear)
    {
        int clamped = Mathf.Clamp(dayOfYear, 1, 365);
        var dt = new DateTime(2025, 1, 1).AddDays(clamped - 1);
        return dt.ToString("MMM dd");
    }

    static string FormatHours(float hours)
    {
        float h = Mathf.Repeat(hours, 24f);
        int hh = Mathf.FloorToInt(h);
        int mm = Mathf.FloorToInt((h - hh) * 60f);
        return string.Format("{0:00}:{1:00}", hh, mm);
    }

    bool IsSunDevHudVisible()
    {
        if (!showSunDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetComponent<SunlightController>() != null;
    }

    Rect GetSunDevHudRect()
    {
        if (sunHudCollapsed)
            return new Rect(Screen.width - 92f, Screen.height - 72f, 80f, 24f);
        const float w = 470f;
        const float h = 92f;
        return new Rect(Screen.width - w - 12f, Screen.height - h - 44f, w, h);
    }

    bool IsTowerDevHudVisible()
    {
        if (!showTowerDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetTowerStacker() != null;
    }

    Rect GetTowerDevHudRect()
    {
        float bottomY = IsSunDevHudVisible() ? (GetSunDevHudRect().y - 8f) : (Screen.height - 44f);
        if (towerHudCollapsed)
            return new Rect(Screen.width - 116f, bottomY - 24f, 104f, 24f);
        const float w = 470f;
        const float h = 122f;
        return new Rect(Screen.width - w - 12f, bottomY - h, w, h);
    }

    bool IsGeoDevHudVisible()
    {
        if (!showGeoDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetGeoContextController() != null;
    }

    Rect GetGeoDevHudRect()
    {
        float bottomY = IsTowerDevHudVisible()
            ? (GetTowerDevHudRect().y - 8f)
            : (IsSunDevHudVisible() ? (GetSunDevHudRect().y - 8f) : (Screen.height - 44f));
        if (geoHudCollapsed)
            return new Rect(Screen.width - 116f, bottomY - 24f, 104f, 24f);
        const float w = 470f;
        bool hasSelection = selectedGeoBuilding != null && selectedGeoBuilding.gameObject.activeSelf;
        float h = hasSelection ? 176f : 138f;
        return new Rect(Screen.width - w - 12f, bottomY - h, w, h);
    }

    public bool IsPointerOverSunDevHud(Vector2 inputMousePosition)
    {
        bool sunVis = IsSunDevHudVisible();
        bool towerVis = IsTowerDevHudVisible();
        bool geoVis = IsGeoDevHudVisible();
        if (!sunVis && !towerVis && !geoVis) return false;
        if (GUIUtility.hotControl != 0) return true;
        Vector2 guiPos = new Vector2(inputMousePosition.x, Screen.height - inputMousePosition.y);
        if (sunVis && GetSunDevHudRect().Contains(guiPos)) return true;
        if (towerVis && GetTowerDevHudRect().Contains(guiPos)) return true;
        if (geoVis && GetGeoDevHudRect().Contains(guiPos)) return true;
        return false;
    }

    void RefreshCachedSunlightAuditIfNeeded(SunlightController sun, TowerStacker ts, SocietyLayoutController soc)
    {
        if (sun == null || ts == null) return;
        string preset = soc != null ? soc.ActivePreset : "ClearPlot";
        string key = string.Format("{0}|{1}|{2:F2}|{3}|{4}|{5}|{6:F1}",
            ts.TotalFloors, ts.ActiveFloorIndex, ts.FloorToFloorHeight,
            preset, sun.DayOfYear, sun.CityPreset, sun.NorthOffsetDegrees);
        if (!sunlightAuditDirty && key == lastAuditKey) return;

        lastAuditKey = key;
        sunlightAuditDirty = false;
        var audit = SunlightAuditUtility.EvaluateActiveFloorSunlight(
            sun,
            app.GetActivePlan(),
            app.GetRoomWidth(),
            app.GetRoomDepth(),
            ts.ActiveFloorIndex,
            ts.TotalFloors);
        cachedSunlightSummary = audit != null && !string.IsNullOrEmpty(audit.summaryText)
            ? audit.summaryText
            : "Sunlight audit unavailable";
    }

    void OnGUI()
    {
        bool sunVis = IsSunDevHudVisible();
        bool towerVis = IsTowerDevHudVisible();
        bool geoVis = IsGeoDevHudVisible();
        if (!sunVis && !towerVis && !geoVis) return;

        var sun = app.GetComponent<SunlightController>();
        if (sunVis && sun != null)
        {
            DrawSunDevHud(sun);
        }
        if (towerVis)
        {
            DrawTowerSocietyDevHud(sun);
        }
        if (geoVis)
        {
            DrawGeoDevHud();
        }
    }

    void DrawSunDevHud(SunlightController sun)
    {
        Rect area = GetSunDevHudRect();

        if (sunHudCollapsed)
        {
            if (GUI.Button(area, "+ Sun"))
            {
                sunHudCollapsed = false;
            }
            return;
        }

        GUILayout.BeginArea(area, GUI.skin.box);

        var cur = sun.CurrentSun;
        GUILayout.BeginHorizontal();
        GUILayout.Label(string.Format("{0} | {1} | {2} | Elev: {3:F0}° Az: {4:F0}° | N: {5:F0}° | Ceil: {6}",
            sun.CityPreset, FormatDayOfYear(sun.DayOfYear), FormatHours(sun.TimeOfDayHours),
            cur.elevationDeg, cur.azimuthDeg, sun.NorthOffsetDegrees, app.GetCeilingRenderMode()));
        if (GUILayout.Button("-", GUILayout.Width(22f))) sunHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Time", GUILayout.Width(34f));
        float newTime = GUILayout.HorizontalSlider(sun.TimeOfDayHours, 5.0f, 19.5f);
        if (Mathf.Abs(newTime - sun.TimeOfDayHours) > 0.005f)
        {
            sun.SetTimeOfDay(newTime);
            sunSliderDragging = true;
        }
        if (sunSliderDragging && Event.current.type == EventType.MouseUp)
        {
            sunSliderDragging = false;
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Summer")) { sun.SetSeasonPreset("Summer"); app.CommitProjectState(); }
        if (GUILayout.Button("Equinox")) { sun.SetSeasonPreset("Equinox"); app.CommitProjectState(); }
        if (GUILayout.Button("Winter")) { sun.SetSeasonPreset("Winter"); app.CommitProjectState(); }
        if (GUILayout.Button("City")) { sun.CycleCityPreset(); app.CommitProjectState(); }
        if (GUILayout.Button("N-15°")) { sun.SetNorthOffset(sun.NorthOffsetDegrees - 15f); app.CommitProjectState(); }
        if (GUILayout.Button("N+15°")) { sun.SetNorthOffset(sun.NorthOffsetDegrees + 15f); app.CommitProjectState(); }
        if (GUILayout.Button(sun.IsAnimating ? "Pause" : "Play")) { sun.ToggleAnimation(!sun.IsAnimating); }
        if (GUILayout.Button("Ceil")) { app.CycleCeilingRenderMode(); }
        GUILayout.EndHorizontal();

        GUILayout.EndArea();
    }

    void DrawTowerSocietyDevHud(SunlightController sun)
    {
        var ts = app.GetTowerStacker();
        if (ts == null) return;
        var soc = app.GetSocietyController();

        Rect area = GetTowerDevHudRect();
        if (towerHudCollapsed)
        {
            if (GUI.Button(area, "+ Tower"))
            {
                towerHudCollapsed = false;
            }
            return;
        }

        RefreshCachedSunlightAuditIfNeeded(sun, ts, soc);

        GUILayout.BeginArea(area, GUI.skin.box);

        GUILayout.BeginHorizontal();
        GUILayout.Label(string.Format("Tower & Society | Floor {0}/{1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
        if (GUILayout.Button("1", GUILayout.Width(28f))) { ts.SetTotalFloors(1); app.CommitProjectState(); }
        if (GUILayout.Button("10", GUILayout.Width(30f))) { ts.SetTotalFloors(10); app.CommitProjectState(); }
        if (GUILayout.Button("25", GUILayout.Width(30f))) { ts.SetTotalFloors(25); app.CommitProjectState(); }
        if (GUILayout.Button("40", GUILayout.Width(30f))) { ts.SetTotalFloors(40); app.CommitProjectState(); }
        if (GUILayout.Button("-", GUILayout.Width(22f))) towerHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Floors", GUILayout.Width(42f));
        int newTotal = Mathf.RoundToInt(GUILayout.HorizontalSlider(ts.TotalFloors, TowerStacker.MinFloors, TowerStacker.MaxFloors, GUILayout.Width(135f)));
        if (newTotal != ts.TotalFloors)
        {
            ts.SetTotalFloors(newTotal);
            towerSliderDragging = true;
        }
        GUILayout.Label("Active", GUILayout.Width(42f));
        int curFloor1 = ts.ActiveFloorIndex + 1;
        int newFloor1 = Mathf.RoundToInt(GUILayout.HorizontalSlider(curFloor1, 1, Mathf.Max(1, ts.TotalFloors)));
        if (newFloor1 != curFloor1)
        {
            ts.SetActiveFloor(newFloor1 - 1);
            towerSliderDragging = true;
        }
        if (towerSliderDragging && Event.current.type == EventType.MouseUp)
        {
            towerSliderDragging = false;
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        string presetLabel = soc != null ? soc.ActivePreset : "ClearPlot";
        if (GUILayout.Button("Society: " + presetLabel) && soc != null)
        {
            soc.CycleSocietyPreset();
            app.CommitProjectState();
        }
        if (GUILayout.Button(app.IsTowerOverviewActive ? "Exit Tower View (O)" : "Tower View (O)", GUILayout.Width(145f)))
        {
            app.ToggleTowerOverview();
        }
        GUILayout.EndHorizontal();

        GUILayout.Label(cachedSunlightSummary);

        GUILayout.EndArea();
    }

    void DrawGeoDevHud()
    {
        var geo = app.GetGeoContextController();
        if (geo == null) return;

        Rect area = GetGeoDevHudRect();
        if (geoHudCollapsed)
        {
            if (GUI.Button(area, "+ 250m Map"))
            {
                geoHudCollapsed = false;
            }
            return;
        }

        GUILayout.BeginArea(area, GUI.skin.box);

        GUILayout.BeginHorizontal();
        GUILayout.Label(geo.IsGeoActive
            ? string.Format("Location & {0:F0}m Map | {1}", geo.CurrentRadiusMeters, geo.CurrentLabel)
            : "Location & 250m Map");
        if (GUILayout.Button("-", GUILayout.Width(22f))) geoHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        geoQueryInput = GUILayout.TextField(geoQueryInput ?? "");
        if (GUILayout.Button("Load", GUILayout.Width(52f)))
        {
            geo.LoadLocationFromInput(geoQueryInput, geoSelectedRadius);
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Pune Sample"))
        {
            geo.LoadOfflineSample("PuneBaner");
            app.CommitProjectState();
        }
        if (GUILayout.Button("Bengaluru Sample"))
        {
            geo.LoadOfflineSample("BengaluruWhitefield");
            app.CommitProjectState();
        }
        if (GUILayout.Button("Clear", GUILayout.Width(54f)))
        {
            geo.ClearGeoContext();
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        DrawRadiusPresetButton(geo, 100f);
        DrawRadiusPresetButton(geo, 200f);
        DrawRadiusPresetButton(geo, 250f);
        DrawRadiusPresetButton(geo, 300f);
        GUILayout.Space(6f);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleCleanMap);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleSatellite);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleClayOnly);
        GUILayout.EndHorizontal();

        GUILayout.Label(geo.LastStatus);

        if (selectedGeoBuilding != null && selectedGeoBuilding.gameObject.activeSelf)
        {
            GUILayout.BeginHorizontal();
            string tag = selectedGeoBuilding.isOverridden
                ? " [Edited]"
                : (selectedGeoBuilding.isHeightEstimated ? " [Est]" : "");
            GUILayout.Label(selectedGeoBuilding.displayName + tag);
            if (GUILayout.Button("-1F", GUILayout.Width(34f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors - 1);
                app.CommitProjectState();
            }
            if (GUILayout.Button("+1F", GUILayout.Width(34f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors + 1);
                app.CommitProjectState();
            }
            if (GUILayout.Button("+5F", GUILayout.Width(36f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors + 5);
                app.CommitProjectState();
            }
            if (GUILayout.Button("Hide Building", GUILayout.Width(90f)))
            {
                geo.SetBuildingHidden(selectedGeoBuilding.osmId, true);
                selectedGeoBuilding = null;
                app.CommitProjectState();
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.EndArea();
    }

    void DrawRadiusPresetButton(GeoContextController geo, float radius)
    {
        string text = Mathf.Approximately(geoSelectedRadius, radius)
            ? $"[{radius:F0}m]"
            : $"{radius:F0}m";
        if (GUILayout.Button(text, GUILayout.Width(48f)))
        {
            geoSelectedRadius = radius;
            if (geo.IsGeoActive && !GeoContextController.IsOfflineSampleName(geo.CurrentLabel))
            {
                geo.LoadLocation(geo.CurrentLat, geo.CurrentLon, geoSelectedRadius, geo.CurrentLabel, false);
                app.CommitProjectState();
            }
        }
    }

    void DrawMapStyleButton(GeoContextController geo, string style)
    {
        bool active = string.Equals(geo.CurrentMapStyle, style, StringComparison.OrdinalIgnoreCase);
        string text = active ? $"[{style}]" : style;
        if (GUILayout.Button(text))
        {
            geo.SetMapGroundStyle(style);
            app.CommitProjectState();
        }
    }
}
