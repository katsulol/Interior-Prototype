using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[RequireComponent(typeof(InteriorPrototype))]
public class FloorPlanEditor : MonoBehaviour
{
    [Serializable] public class Opening { public string id = Guid.NewGuid().ToString("N"); public float center, width = .9f, height = 2.1f, sill; }
    [Serializable] public class Wall { public string id = Guid.NewGuid().ToString("N"); public Vector2 a, b; public List<Opening> openings = new List<Opening>(); }
    [Serializable]
    public class FloorArea
    {
        public string id = Guid.NewGuid().ToString("N");
        public string type = "Interior"; // "Interior", "Balcony", "Terrace", "Patio"
        public Rect rect; // Center + size in plan coordinates (x, y, width, height)
        public float elevation = 0f;
        public float slabThickness = 0.2f;
        public Color finishColor = new Color(.56f, .44f, .32f);
    }
    [Serializable]
    public class RailingData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string style = "Vertical bars"; // "Vertical bars", "Horizontal bars", "Glass"
        public bool hasLeft = true;
        public bool hasFront = true;
        public bool hasRight = true;
        public float height = 1.05f;
    }
    [Serializable]
    public class BalconyData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string hostWallId;
        public float offsetAlongWall;
        public float width = 3.0f;
        public float depth = 1.8f;
        public float slabThickness = 0.2f;
        public float elevation = 0f;
        public int outwardSign = 1; // 1 or -1
        public RailingData railing = new RailingData();
        public string floorAreaId;
    }
    [Serializable]
    public class Plan
    {
        public int version = 2;
        public float width = 8, depth = 6, height = 2.8f, thickness = .15f;
        public List<Wall> walls = new List<Wall>();
        public List<FloorArea> floorAreas = new List<FloorArea>();
        public List<BalconyData> balconies = new List<BalconyData>();
    }
    public Plan plan = new Plan();
    InteriorPrototype app;
    Texture2D image;
    string imagePath = "", known = "1.0", wallHeight = "2.8", status = "Load an image, then calibrate its scale.";
    string mode = "Wall";
    float metresPerPixel = .01f;
    Vector2? first;
    int selected = -1;
    bool editing, calibrated;
    Rect canvas, imageRect;
    Vector2? calibrationEnd;
    Vector2 panelScroll;

    // Balcony interactive drawing
    int balconyStartWallIdx = -1;
    float balconyStartAlong = 0f;
    Vector2? balconyStartPt;

    // Modern uGUI References & Themes
    GameObject planCanvasObj;
    InputField imagePathInput;
    Text blueprintStatusText;
    InputField knownDistanceInput;
    Slider knownDistanceSlider;
    InputField wallHeightInput;
    Slider wallHeightSlider;
    Text scaleStatusText;
    Text dimensionsText;
    Text statusText;
    Text selectedWallText;
    GameObject selectedWallSection;
    Transform wallListContent;
    List<GameObject> wallListItems = new List<GameObject>();
    int lastWallCount = -1, lastSelected = -2;

    Button btnWallMode;
    Button btnSelectMode;
    Button btnDoorMode;
    Button btnWindowMode;
    Button btnBalconyMode;
    Button btnCalibrateMode;
    Button btnGenerate;

    static readonly Color BgTopBar = new Color(0.08f, 0.10f, 0.14f, 0.98f);
    static readonly Color BgSidebar = new Color(0.11f, 0.13f, 0.18f, 0.98f);
    static readonly Color BgPanel = new Color(0.14f, 0.17f, 0.23f, 0.98f);
    static readonly Color ButtonNormal = new Color(0.20f, 0.25f, 0.35f, 1f);
    static readonly Color ButtonActive = new Color(0.16f, 0.55f, 0.92f, 1f);
    static readonly Color ButtonSuccess = new Color(0.16f, 0.62f, 0.36f, 1f);
    static readonly Color ButtonDanger = new Color(0.85f, 0.24f, 0.24f, 1f);
    static readonly Color TextWhite = new Color(0.96f, 0.98f, 1f, 1f);
    static readonly Color TextMuted = new Color(0.70f, 0.76f, 0.84f, 1f);

    Font uiFont;

    string LayoutPath => Path.Combine(Application.persistentDataPath, "floor-layout.json");

    void Start()
    {
        app = GetComponent<InteriorPrototype>();
        EnsureFont();
        EnsureEventSystem();
    }

    void EnsureFont()
    {
        if (uiFont == null)
        {
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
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

    void OnDestroy()
    {
        if (image != null) Destroy(image);
        if (planCanvasObj != null) Destroy(planCanvasObj);
        if (app != null) app.planEditing = false;
        foreach (var g in wallListItems) if (g != null) Destroy(g);
        wallListItems.Clear();
    }

    public void OpenEditor()
    {
        editing = true;
        if (app != null) app.planEditing = true;
        first = null;
        calibrationEnd = null;
        selected = -1;
        lastWallCount = -1;
        if (app != null && app.useUGUI)
        {
            if (planCanvasObj == null) BuildPlanUI();
            if (planCanvasObj != null) planCanvasObj.SetActive(true);

            if (string.IsNullOrEmpty(imagePath))
            {
                string sample = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sample_floorplan.png"));
                if (File.Exists(sample)) imagePath = sample;
            }

            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
            if (wallHeightSlider != null && float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float wh)) wallHeightSlider.SetValueWithoutNotify(wh);
            if (knownDistanceInput != null) knownDistanceInput.text = known;
            if (knownDistanceSlider != null && float.TryParse(known, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float kd)) knownDistanceSlider.SetValueWithoutNotify(kd);
            if (imagePathInput != null) imagePathInput.text = imagePath;
        }
    }

    public void CloseEditor()
    {
        editing = false;
        if (app != null) app.planEditing = false;
        first = null;
        calibrationEnd = null;
        selected = -1;
        balconyStartWallIdx = -1;
        balconyStartAlong = 0f;
        balconyStartPt = null;
        if (planCanvasObj != null) planCanvasObj.SetActive(false);
    }

    void OnBrowseClicked()
    {
        string p = "";
#if UNITY_EDITOR
        p = UnityEditor.EditorUtility.OpenFilePanel("Select Floor Plan Image", "", "");
#else
        p = OpenFileDialogStandalone();
#endif
        if (!string.IsNullOrEmpty(p))
        {
            imagePath = p;
            if (imagePathInput != null) imagePathInput.text = p;
            LoadImage(p);
        }
    }

    string OpenFileDialogStandalone()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.OpenFileDialog; $f.Filter = 'Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|All files (*.*)|*.*'; $f.Title = 'Select Floor Plan Image'; if ($f.ShowDialog() -eq 'OK') { Write-Output $f.FileName }\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var proc = System.Diagnostics.Process.Start(psi))
            {
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit();
                return output;
            }
        }
        catch { return ""; }
    }

    void LoadSampleBlueprint()
    {
        string[] candidates = {
            Path.Combine(Application.dataPath, "..", "sample_floorplan.png"),
            Path.Combine(Directory.GetCurrentDirectory(), "sample_floorplan.png"),
            Path.Combine(Application.dataPath, "sample_floorplan.png"),
            Path.Combine(Application.persistentDataPath, "sample_floorplan.png"),
            "sample_floorplan.png"
        };
        foreach (var c in candidates)
        {
            try
            {
                string full = Path.GetFullPath(c);
                if (File.Exists(full))
                {
                    if (imagePathInput != null) imagePathInput.text = full;
                    LoadImage(full);
                    return;
                }
            }
            catch { }
        }
        status = "sample_floorplan.png not found in project root.";
        if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ sample_floorplan.png not found."; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
    }

    void LoadImage(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (imagePathInput != null && !string.IsNullOrWhiteSpace(imagePathInput.text))
                    path = imagePathInput.text;
            }
            path = (path ?? "").Trim().Trim('"').Trim('\'');
            if (string.IsNullOrEmpty(path))
            {
                status = "Enter or browse a blueprint file path.";
                if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ Enter or browse a file path."; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
                return;
            }

            if (!File.Exists(path))
            {
                string c1 = Path.Combine(Directory.GetCurrentDirectory(), path);
                string c2 = Path.Combine(Application.dataPath, "..", path);
                if (File.Exists(c1)) path = Path.GetFullPath(c1);
                else if (File.Exists(c2)) path = Path.GetFullPath(c2);
            }

            if (!File.Exists(path))
            {
                status = "Image file not found: " + path;
                if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ File not found: " + Path.GetFileName(path); blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
                return;
            }

            byte[] bytes = File.ReadAllBytes(path);
            var texture = new Texture2D(2, 2);
            if (!texture.LoadImage(bytes)) { Destroy(texture); throw new Exception("Unsupported image format. Choose PNG or JPG."); }
            if (image != null) Destroy(image);
            image = texture;
            imagePath = path;
            if (imagePathInput != null) imagePathInput.text = path;
            plan = new Plan();
            selected = -1;
            first = null;
            calibrationEnd = null;
            calibrated = false;
            mode = "Calibrate";
            lastWallCount = -1;
            status = "Blueprint loaded (" + texture.width + "×" + texture.height + "px). Pick 2 points to calibrate scale.";
            if (blueprintStatusText != null)
            {
                blueprintStatusText.text = "✓ Loaded: " + Path.GetFileName(path) + " (" + texture.width + "×" + texture.height + "px)";
                blueprintStatusText.color = new Color(0.2f, 0.95f, 0.4f);
            }
        }
        catch (Exception e)
        {
            status = "Image load failed: " + e.Message;
            if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ Load failed: " + e.Message; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
        }
    }

    Vector2 Pixel(Vector2 screen) => new Vector2((screen.x - imageRect.x) / imageRect.width * image.width, (screen.y - imageRect.y) / imageRect.height * image.height);
    Vector2 World(Vector2 pixel) => new Vector2((pixel.x - image.width / 2f) * metresPerPixel, (image.height / 2f - pixel.y) * metresPerPixel);
    Vector2 ScreenPoint(Vector2 world) => new Vector2(imageRect.center.x + world.x / metresPerPixel / image.width * imageRect.width, imageRect.center.y - world.y / metresPerPixel / image.height * imageRect.height);

    Vector2 Snap(Vector2 world)
    {
        foreach (var w in plan.walls)
        {
            if (Vector2.Distance(world, w.a) < .18f) return w.a;
            if (Vector2.Distance(world, w.b) < .18f) return w.b;
        }
        return new Vector2(Mathf.Round(world.x * 20) / 20, Mathf.Round(world.y * 20) / 20);
    }

    void Line(Vector2 a, Vector2 b, Color color, float thickness)
    {
        var matrix = GUI.matrix;
        var old = GUI.color;
        GUI.color = color;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
        GUI.DrawTexture(new Rect(a.x, a.y - thickness / 2, Vector2.Distance(a, b), thickness), Texture2D.whiteTexture);
        GUI.matrix = matrix;
        GUI.color = old;
    }

    void Dot(Vector2 p, Color color, float size = 8f)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(p.x - size / 2, p.y - size / 2, size, size), Texture2D.whiteTexture);
        GUI.color = old;
    }

    void Click(Vector2 point)
    {
        if (mode == "Calibrate")
        {
            if (!first.HasValue || calibrationEnd.HasValue) { first = Pixel(point); calibrationEnd = null; }
            else calibrationEnd = Pixel(point);
            return;
        }
        if (!calibrated) { status = "Calibrate the image first."; return; }
        Vector2 p = Snap(World(Pixel(point)));
        if (mode == "Wall")
        {
            if (!first.HasValue) { first = p; return; }
            if (Vector2.Distance(first.Value, p) < .1f) return;
            plan.walls.Add(new Wall { a = first.Value, b = p });
            selected = plan.walls.Count - 1;
            first = p;
            lastWallCount = -1;
            status = "Wall added. Continue clicking or press Escape to finish the chain.";
            return;
        }
        Vector2 raw = World(Pixel(point));
        if (mode == "Balcony")
        {
            if (balconyStartWallIdx < 0)
            {
                // First click must be near a wall to select host wall and start point
                float best = .4f;
                int wallIdx = -1;
                float along = 0;
                for (int i = 0; i < plan.walls.Count; i++)
                {
                    var w = plan.walls[i];
                    var d = w.b - w.a;
                    float t = Mathf.Clamp01(Vector2.Dot(raw - w.a, d) / d.sqrMagnitude);
                    float distance = Vector2.Distance(raw, w.a + t * d);
                    if (distance < best) { best = distance; wallIdx = i; along = t * d.magnitude; }
                }
                if (wallIdx < 0) { status = "Click on a host wall to start drawing balcony."; return; }

                balconyStartWallIdx = wallIdx;
                balconyStartAlong = along;
                var host = plan.walls[wallIdx];
                Vector2 dir = (host.b - host.a).normalized;
                balconyStartPt = host.a + dir * along;
                selected = wallIdx;
                status = string.Format("Balcony corner 1 anchored on Wall #{0}. Move mouse diagonally and click corner 2.", wallIdx + 1);
                return;
            }
            else
            {
                // Second click: mouse anywhere in 2D space defines diagonal corner
                var host = plan.walls[balconyStartWallIdx];
                Vector2 d = host.b - host.a;
                float wallLen = d.magnitude;
                Vector2 wallDir = d.normalized;
                Vector2 leftNormal = new Vector2(-wallDir.y, wallDir.x);

                // Projection along wall
                float along = Vector2.Dot(raw - host.a, wallDir);
                float curAlong = Mathf.Clamp(along, 0f, wallLen);
                float p1 = Mathf.Min(balconyStartAlong, curAlong);
                float p2 = Mathf.Max(balconyStartAlong, curAlong);
                float balcWidth = p2 - p1;

                if (balcWidth < 0.4f)
                {
                    status = "Balcony span along wall too short (minimum 0.4m). Click another point.";
                    return;
                }

                // Perpendicular projection for independent depth
                float perpDist = Vector2.Dot(raw - host.a, leftNormal);
                float balcDepth = Mathf.Abs(perpDist);
                if (balcDepth < 0.4f)
                {
                    status = "Balcony depth too shallow (minimum 0.4m). Move further out from wall.";
                    return;
                }

                int sign = (perpDist >= 0) ? 1 : -1;

                if (plan.balconies == null) plan.balconies = new List<BalconyData>();

                var balc = new BalconyData
                {
                    id = Guid.NewGuid().ToString("N"),
                    hostWallId = host.id,
                    offsetAlongWall = p1,
                    width = balcWidth,
                    depth = balcDepth,
                    elevation = 0f,
                    slabThickness = 0.2f,
                    outwardSign = sign,
                    railing = new RailingData { style = "Vertical bars", hasLeft = true, hasFront = true, hasRight = true, height = 1.05f }
                };
                plan.balconies.Add(balc);

                balconyStartWallIdx = -1;
                balconyStartAlong = 0f;
                balconyStartPt = null;
                lastWallCount = -1;
                status = string.Format("Balcony created ({0:F1}m span × {1:F1}m depth). You can now place doors/windows wherever desired.", balcWidth, balcDepth);
                return;
            }
        }

        float bestWall = .3f;
        selected = -1;
        float wallAlong = 0;
        for (int i = 0; i < plan.walls.Count; i++)
        {
            var w = plan.walls[i];
            var d = w.b - w.a;
            float t = Mathf.Clamp01(Vector2.Dot(raw - w.a, d) / d.sqrMagnitude);
            float distance = Vector2.Distance(raw, w.a + t * d);
            if (distance < bestWall) { bestWall = distance; selected = i; wallAlong = t * d.magnitude; }
        }
        if (selected < 0) { status = "Click closer to a wall."; return; }
        if (mode == "Door" || mode == "Window")
        {
            var w = plan.walls[selected];
            var o = new Opening { center = wallAlong, width = mode == "Door" ? .9f : 1.2f, height = mode == "Door" ? 2.1f : 1.2f, sill = mode == "Door" ? 0 : 1 };
            if (o.center - o.width / 2 < 0 || o.center + o.width / 2 > (w.b - w.a).magnitude || o.sill + o.height > plan.height) { status = "Opening does not fit this wall."; return; }
            foreach (var other in w.openings)
                if (Mathf.Abs(other.center - o.center) < (other.width + o.width) / 2 + .05f) { status = "Opening overlaps an existing opening."; return; }
            w.openings.Add(o);
            lastWallCount = -1;
            status = "Opening added. Orange = door; cyan = window.";
        }
    }

    void Calibrate()
    {
        if (!first.HasValue || !calibrationEnd.HasValue) { status = "Select two calibration points first."; return; }
        if (!float.TryParse(known, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float m) || !float.IsFinite(m) || m <= 0) { status = "Enter a positive distance in metres."; return; }
        float pixels = Vector2.Distance(first.Value, calibrationEnd.Value);
        if (pixels < 2) { status = "Calibration points are too close."; return; }
        if (plan.walls.Count > 0) { status = "Load the image again before recalibrating an existing layout."; return; }
        metresPerPixel = m / pixels;
        plan.width = image.width * metresPerPixel;
        plan.depth = image.height * metresPerPixel;
        calibrated = true;
        first = null;
        calibrationEnd = null;
        mode = "Wall";
        status = "Calibrated. Trace walls with clicks. Escape finishes a chain.";
    }

    void Validate()
    {
        if (plan == null || (plan.version != 1 && plan.version != 2) || plan.walls == null || plan.walls.Count == 0) throw new Exception("Trace at least one wall.");
        if (!float.IsFinite(plan.width) || !float.IsFinite(plan.depth) || !float.IsFinite(plan.height) || !float.IsFinite(plan.thickness) || plan.width <= 0 || plan.depth <= 0 || plan.width > 200 || plan.depth > 200 || plan.height < 2.2f || plan.height > 10 || plan.thickness < .05f || plan.thickness > 1) throw new Exception("Invalid dimensions: floor up to 200m, height 2.2–10m, thickness 0.05–1m.");
        InteriorPrototype.EnsureLayoutIds(plan);
        foreach (var w in plan.walls)
        {
            if (w == null || w.openings == null || !float.IsFinite(w.a.x) || !float.IsFinite(w.a.y) || !float.IsFinite(w.b.x) || !float.IsFinite(w.b.y)) throw new Exception("Invalid wall coordinates.");
            float length = Vector2.Distance(w.a, w.b);
            if (length < .05f || Mathf.Abs(w.a.x) > plan.width / 2 + .1f || Mathf.Abs(w.b.x) > plan.width / 2 + .1f || Mathf.Abs(w.a.y) > plan.depth / 2 + .1f || Mathf.Abs(w.b.y) > plan.depth / 2 + .1f) throw new Exception("Wall lies outside the floor or is too short.");
            float end = 0;
            w.openings.Sort((a, b) => a.center.CompareTo(b.center));
            foreach (var o in w.openings)
            {
                if (!float.IsFinite(o.center) || !float.IsFinite(o.width) || !float.IsFinite(o.height) || !float.IsFinite(o.sill) || o.width <= 0 || o.height <= 0 || o.sill < 0 || o.sill + o.height > plan.height || o.center - o.width / 2 < end || o.center + o.width / 2 > length) throw new Exception("Invalid or overlapping opening.");
                end = o.center + o.width / 2;
            }
        }
    }

    public void ValidateExternal(Plan candidate)
    {
        var previous = plan;
        try { plan = candidate; Validate(); } finally { plan = previous; }
    }

    public void AdoptLayout(Plan candidate)
    {
        if (candidate != null) plan = JsonUtility.FromJson<Plan>(JsonUtility.ToJson(candidate));
        else plan = new Plan();
        if (image != null) Destroy(image);
        image = null;
        calibrated = false;
        first = null;
        calibrationEnd = null;
        selected = -1;
        lastWallCount = -1;
        wallHeight = plan.height.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (wallHeightInput != null) wallHeightInput.text = wallHeight;
        if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(plan.height);
        status = "Project layout restored. Image is not embedded; generate without an image or load a new image to retrace.";
    }

    void Generate()
    {
        try
        {
            Validate();
            CloseEditor();
            app.GeneratePlan(plan);
        }
        catch (Exception e)
        {
            status = "Cannot generate: " + e.Message;
        }
    }

    void SaveLayout()
    {
        try
        {
            Validate();
            File.WriteAllText(LayoutPath, JsonUtility.ToJson(plan, true));
            status = "Layout saved. Path printed in Console.";
            Debug.Log(LayoutPath);
        }
        catch (Exception e)
        {
            status = "Save failed: " + e.Message;
        }
    }

    void LoadLayout()
    {
        var old = plan;
        try
        {
            plan = JsonUtility.FromJson<Plan>(File.ReadAllText(LayoutPath));
            Validate();
            if (image != null) Destroy(image);
            image = null;
            first = null;
            selected = -1;
            calibrated = false;
            lastWallCount = -1;
            wallHeight = plan.height.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
            if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(plan.height);
            status = "Layout loaded. Generate 3D to restore it. Source image is not embedded.";
        }
        catch (Exception e)
        {
            plan = old;
            status = "Load failed: " + e.Message;
        }
    }

    #region Modern uGUI Implementation with Sliding Bars & Accordion Containers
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

    Button CreateButton(string name, Transform parent, string label, Action onClick, Color normalColor, int fontSize = 13)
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
        var trt = t.rectTransform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.sizeDelta = Vector2.zero;
        return btn;
    }

    InputField CreateInputField(string name, Transform parent, string initialText, string placeholderText, Action<string> onEndEdit, int fontSize = 12)
    {
        var obj = CreatePanel(name, parent, new Color(0.18f, 0.22f, 0.30f, 1f));
        var ifield = obj.AddComponent<InputField>();

        var textObj = new GameObject("Text");
        textObj.transform.SetParent(obj.transform, false);
        var t = textObj.AddComponent<Text>();
        t.font = uiFont;
        t.fontSize = fontSize;
        t.color = TextWhite;
        t.alignment = TextAnchor.MiddleLeft;
        var trt = textObj.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.anchoredPosition = new Vector2(8, 0);
        trt.sizeDelta = new Vector2(-16, -4);

        var phObj = new GameObject("Placeholder");
        phObj.transform.SetParent(obj.transform, false);
        var ph = phObj.AddComponent<Text>();
        ph.font = uiFont;
        ph.fontSize = fontSize;
        ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(0.52f, 0.58f, 0.68f, 0.85f);
        ph.alignment = TextAnchor.MiddleLeft;
        ph.text = placeholderText;
        var phrt = phObj.GetComponent<RectTransform>();
        phrt.anchorMin = Vector2.zero; phrt.anchorMax = Vector2.one;
        phrt.anchoredPosition = new Vector2(8, 0);
        phrt.sizeDelta = new Vector2(-16, -4);

        ifield.textComponent = t;
        ifield.placeholder = ph;
        ifield.text = initialText;
        if (onEndEdit != null) ifield.onEndEdit.AddListener((val) => onEndEdit(val));
        ifield.onValueChanged.AddListener((val) => { imagePath = val; });
        ifield.onSubmit.AddListener((val) => { imagePath = val; LoadImage(val); });

        return ifield;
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

    Scrollbar CreateScrollbar(string name, Transform parent, float width = 12f)
    {
        var barObj = CreatePanel(name, parent, new Color(0.08f, 0.10f, 0.14f, 0.95f));
        var sb = barObj.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;

        var areaObj = CreatePanel("SlidingArea", barObj.transform, Color.clear);
        var art = areaObj.GetComponent<RectTransform>();
        art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one;
        art.sizeDelta = new Vector2(-4, -4);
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

    class CollapsibleCard
    {
        public GameObject root;
        public GameObject body;
        public Button headerBtn;
        public Text headerText;
        public LayoutElement layoutElement;
        public float bodyHeight;
        public bool isExpanded = true;
    }

    CollapsibleCard CreateCollapsibleCard(string name, Transform parent, string title, float contentHeight)
    {
        var card = new CollapsibleCard();
        card.bodyHeight = contentHeight;

        card.root = CreatePanel(name, parent, BgPanel);
        card.layoutElement = card.root.AddComponent<LayoutElement>();
        card.layoutElement.preferredHeight = 36f + contentHeight;
        card.layoutElement.minHeight = 32f;

        var vlg = card.root.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 2;
        vlg.padding = new RectOffset(4, 4, 4, 6);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var headerObj = CreatePanel("HeaderBtn", card.root.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leH = headerObj.AddComponent<LayoutElement>();
        leH.preferredHeight = 28f; leH.minHeight = 28f;

        card.headerBtn = headerObj.AddComponent<Button>();
        var colors = card.headerBtn.colors;
        colors.normalColor = new Color(0.10f, 0.12f, 0.17f, 0.98f);
        colors.highlightedColor = new Color(0.18f, 0.22f, 0.30f, 1f);
        colors.pressedColor = ButtonActive;
        card.headerBtn.colors = colors;

        card.headerText = CreateText("Title", headerObj.transform, "▼  " + title, 12, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var htrt = card.headerText.rectTransform;
        htrt.anchorMin = Vector2.zero; htrt.anchorMax = Vector2.one;
        htrt.anchoredPosition = new Vector2(8, 0); htrt.sizeDelta = new Vector2(-16, 0);

        card.body = new GameObject("Body");
        card.body.transform.SetParent(card.root.transform, false);
        var brt = card.body.AddComponent<RectTransform>();
        brt.anchorMin = new Vector2(0, 1);
        brt.anchorMax = new Vector2(1, 1);
        brt.pivot = new Vector2(0.5f, 1);
        brt.anchoredPosition = Vector2.zero;
        brt.sizeDelta = new Vector2(0, contentHeight);

        var leB = card.body.AddComponent<LayoutElement>();
        leB.preferredHeight = contentHeight;
        leB.minHeight = contentHeight;

        card.headerBtn.onClick.AddListener(() =>
        {
            card.isExpanded = !card.isExpanded;
            card.body.SetActive(card.isExpanded);
            card.headerText.text = (card.isExpanded ? "▼  " : "►  ") + title;
            card.layoutElement.preferredHeight = card.isExpanded ? (36f + card.bodyHeight) : 36f;
        });

        return card;
    }

    void BuildPlanUI()
    {
        if (planCanvasObj != null) return;
        EnsureFont();
        EnsureEventSystem();

        planCanvasObj = new GameObject("FloorPlanCanvas");
        planCanvasObj.transform.SetParent(transform, false);

        var canvasComp = planCanvasObj.AddComponent<Canvas>();
        canvasComp.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasComp.sortingOrder = 110;

        var scaler = planCanvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1.0f;

        planCanvasObj.AddComponent<GraphicRaycaster>();

        // Sidebar Panel
        var sidebar = CreatePanel("PlanSidebar", planCanvasObj.transform, BgSidebar);
        var srt = sidebar.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(0, 1);
        srt.pivot = new Vector2(0, 1);
        srt.anchoredPosition = Vector2.zero;
        srt.sizeDelta = new Vector2(340, 0);

        // Header
        var header = CreatePanel("PlanHeader", sidebar.transform, BgTopBar);
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 48);

        var headerTitle = CreateText("HeaderTitle", header.transform, "📐 FLOOR PLAN TRACING", 14, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var htrt = headerTitle.rectTransform;
        htrt.anchorMin = new Vector2(0, 0); htrt.anchorMax = new Vector2(1, 1);
        htrt.anchoredPosition = new Vector2(14, 0); htrt.sizeDelta = new Vector2(-60, 0);

        var closeBtn = CreateButton("CloseBtn", header.transform, "✕", () => CloseEditor(), new Color(0.35f, 0.20f, 0.25f, 1f), 14);
        var cbrt = closeBtn.GetComponent<RectTransform>();
        cbrt.anchorMin = new Vector2(1, 0.5f); cbrt.anchorMax = new Vector2(1, 0.5f);
        cbrt.pivot = new Vector2(1, 0.5f);
        cbrt.anchoredPosition = new Vector2(-10, 0);
        cbrt.sizeDelta = new Vector2(30, 30);

        // Scroll Area with Master Sliding Bar
        var scrollObj = CreatePanel("PlanScrollView", sidebar.transform, Color.clear);
        var scrt = scrollObj.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0); scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 1);
        scrt.anchoredPosition = new Vector2(0, -48);
        scrt.sizeDelta = new Vector2(0, -48);

        var scrollRect = scrollObj.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 35f;

        var sidebarScrollbar = CreateScrollbar("SidebarScrollbar", scrollObj.transform, 12f);
        var sbrt = sidebarScrollbar.GetComponent<RectTransform>();
        sbrt.anchorMin = new Vector2(1, 0); sbrt.anchorMax = new Vector2(1, 1);
        sbrt.pivot = new Vector2(1, 0.5f);
        sbrt.anchoredPosition = new Vector2(-4, 0);
        sbrt.sizeDelta = new Vector2(12, -8);

        var viewport = CreatePanel("Viewport", scrollObj.transform, Color.clear);
        var vprt = viewport.GetComponent<RectTransform>();
        vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one;
        vprt.anchoredPosition = new Vector2(-9, 0);
        vprt.sizeDelta = new Vector2(-22, 0);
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
        vlg.padding = new RectOffset(6, 6, 8, 20);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = content.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.verticalScrollbar = sidebarScrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        // 1. Blueprint Image Container
        var cardImg = CreateCollapsibleCard("CardImage", content.transform, "1. BLUEPRINT IMAGE", 100f);

        imagePathInput = CreateInputField("ImagePathInput", cardImg.body.transform, imagePath, "Path to .png or .jpg blueprint...", val => imagePath = val, 12);
        var iprt = imagePathInput.GetComponent<RectTransform>();
        iprt.anchorMin = new Vector2(0, 1); iprt.anchorMax = new Vector2(1, 1);
        iprt.pivot = new Vector2(0.5f, 1);
        iprt.anchoredPosition = new Vector2(0, -4);
        iprt.sizeDelta = new Vector2(-12, 28);

        var btnBrowse = CreateButton("BrowseBtn", cardImg.body.transform, "📂 Browse...", () => OnBrowseClicked(), ButtonNormal, 12);
        var bbrt = btnBrowse.GetComponent<RectTransform>();
        bbrt.anchorMin = new Vector2(0, 1); bbrt.anchorMax = new Vector2(0, 1);
        bbrt.pivot = new Vector2(0, 1);
        bbrt.anchoredPosition = new Vector2(6, -38);
        bbrt.sizeDelta = new Vector2(88, 30);

        var btnLoad = CreateButton("LoadBtn", cardImg.body.transform, "Load Image", () =>
        {
            string target = (imagePathInput != null && !string.IsNullOrWhiteSpace(imagePathInput.text)) ? imagePathInput.text : imagePath;
            LoadImage(target);
        }, ButtonNormal, 12);
        var blrt = btnLoad.GetComponent<RectTransform>();
        blrt.anchorMin = new Vector2(0, 1); blrt.anchorMax = new Vector2(0, 1);
        blrt.pivot = new Vector2(0, 1);
        blrt.anchoredPosition = new Vector2(98, -38);
        blrt.sizeDelta = new Vector2(110, 30);

        var btnSample = CreateButton("SampleBtn", cardImg.body.transform, "📄 Sample", () => LoadSampleBlueprint(), new Color(0.22f, 0.44f, 0.32f, 1f), 12);
        var bsrt = btnSample.GetComponent<RectTransform>();
        bsrt.anchorMin = new Vector2(1, 1); bsrt.anchorMax = new Vector2(1, 1);
        bsrt.pivot = new Vector2(1, 1);
        bsrt.anchoredPosition = new Vector2(-6, -38);
        bsrt.sizeDelta = new Vector2(92, 30);

        blueprintStatusText = CreateText("BlueprintStatus", cardImg.body.transform, "Ready. Browse, type path, or click Sample.", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var inrt = blueprintStatusText.rectTransform;
        inrt.anchorMin = new Vector2(0, 1); inrt.anchorMax = new Vector2(1, 1);
        inrt.pivot = new Vector2(0.5f, 1);
        inrt.anchoredPosition = new Vector2(6, -72);
        inrt.sizeDelta = new Vector2(-12, 24);

        // 2. Scale Calibration Container (with Distance Slider)
        var cardCalib = CreateCollapsibleCard("CardCalibration", content.transform, "2. SCALE CALIBRATION", 146f);

        scaleStatusText = CreateText("ScaleBadge", cardCalib.body.transform, "Status: Not Calibrated", 12, TextAnchor.UpperLeft, new Color(1f, 0.75f, 0.2f), FontStyle.Bold);
        var ssrt = scaleStatusText.rectTransform;
        ssrt.anchorMin = new Vector2(0, 1); ssrt.anchorMax = new Vector2(1, 1);
        ssrt.pivot = new Vector2(0, 1);
        ssrt.anchoredPosition = new Vector2(8, -4);
        ssrt.sizeDelta = new Vector2(-16, 18);

        var lblDist = CreateText("LblDist", cardCalib.body.transform, "Dist (m):", 12, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var ldrt = lblDist.rectTransform;
        ldrt.anchorMin = new Vector2(0, 1); ldrt.anchorMax = new Vector2(0, 1);
        ldrt.pivot = new Vector2(0, 1);
        ldrt.anchoredPosition = new Vector2(8, -26);
        ldrt.sizeDelta = new Vector2(65, 28);

        knownDistanceInput = CreateInputField("KnownInput", cardCalib.body.transform, known, "1.0", val =>
        {
            known = val;
            if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float kv))
                if (knownDistanceSlider != null) knownDistanceSlider.SetValueWithoutNotify(Mathf.Clamp(kv, 0.5f, 15f));
        }, 12);
        var kdrt = knownDistanceInput.GetComponent<RectTransform>();
        kdrt.anchorMin = new Vector2(0, 1); kdrt.anchorMax = new Vector2(0, 1);
        kdrt.pivot = new Vector2(0, 1);
        kdrt.anchoredPosition = new Vector2(76, -26);
        kdrt.sizeDelta = new Vector2(80, 28);

        var btnApplyScale = CreateButton("ApplyScaleBtn", cardCalib.body.transform, "Apply Scale", () => Calibrate(), ButtonNormal, 12);
        var asrt = btnApplyScale.GetComponent<RectTransform>();
        asrt.anchorMin = new Vector2(1, 1); asrt.anchorMax = new Vector2(1, 1);
        asrt.pivot = new Vector2(1, 1);
        asrt.anchoredPosition = new Vector2(-8, -26);
        asrt.sizeDelta = new Vector2(110, 28);

        // Distance Slider Bar
        knownDistanceSlider = CreateSlider("KnownSlider", cardCalib.body.transform, 0.5f, 15f, 1.0f, val =>
        {
            known = (Mathf.Round(val * 10f) / 10f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            if (knownDistanceInput != null) knownDistanceInput.text = known;
        });
        var kdsrt = knownDistanceSlider.GetComponent<RectTransform>();
        kdsrt.anchorMin = new Vector2(0, 1); kdsrt.anchorMax = new Vector2(1, 1);
        kdsrt.pivot = new Vector2(0.5f, 1);
        kdsrt.anchoredPosition = new Vector2(0, -58);
        kdsrt.sizeDelta = new Vector2(-16, 18);

        btnCalibrateMode = CreateButton("PickPointsBtn", cardCalib.body.transform, "🎯 Pick 2 Calibration Points", () =>
        {
            mode = "Calibrate";
            first = null;
            calibrationEnd = null;
            status = "Click both ends of a known distance, then apply scale.";
        }, ButtonNormal, 12);
        var cpmrt = btnCalibrateMode.GetComponent<RectTransform>();
        cpmrt.anchorMin = new Vector2(0, 1); cpmrt.anchorMax = new Vector2(1, 1);
        cpmrt.pivot = new Vector2(0.5f, 1);
        cpmrt.anchoredPosition = new Vector2(0, -82);
        cpmrt.sizeDelta = new Vector2(-16, 30);

        var calNote = CreateText("CalNote", cardCalib.body.transform, "Adjust distance above with slider bar or text.", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var cnrt = calNote.rectTransform;
        cnrt.anchorMin = new Vector2(0, 1); cnrt.anchorMax = new Vector2(1, 1);
        cnrt.pivot = new Vector2(0.5f, 1);
        cnrt.anchoredPosition = new Vector2(8, -118);
        cnrt.sizeDelta = new Vector2(-16, 22);

        // 3. Wall Specifications Container (with Height Slider)
        var cardSpecs = CreateCollapsibleCard("CardSpecs", content.transform, "3. WALL SPECIFICATIONS", 92f);

        var lblHeight = CreateText("LblHeight", cardSpecs.body.transform, "Height (m):", 12, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var lhrt = lblHeight.rectTransform;
        lhrt.anchorMin = new Vector2(0, 1); lhrt.anchorMax = new Vector2(0, 1);
        lhrt.pivot = new Vector2(0, 1);
        lhrt.anchoredPosition = new Vector2(8, -4);
        lhrt.sizeDelta = new Vector2(75, 28);

        wallHeightInput = CreateInputField("HeightInput", cardSpecs.body.transform, wallHeight, "2.8", val =>
        {
            wallHeight = val;
            if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && h >= 2.2f && h <= 10f)
            {
                plan.height = h;
                if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(Mathf.Clamp(h, 2.2f, 6.0f));
            }
        }, 12);
        var whrt = wallHeightInput.GetComponent<RectTransform>();
        whrt.anchorMin = new Vector2(0, 1); whrt.anchorMax = new Vector2(0, 1);
        whrt.pivot = new Vector2(0, 1);
        whrt.anchoredPosition = new Vector2(86, -4);
        whrt.sizeDelta = new Vector2(70, 28);

        var btnApplyHeight = CreateButton("ApplyHeightBtn", cardSpecs.body.transform, "Apply Height", () =>
        {
            if (float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && float.IsFinite(h) && h >= 2.2f && h <= 10f)
            {
                plan.height = h;
                status = "Wall height set to " + h.ToString("F1") + "m.";
                if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(Mathf.Clamp(h, 2.2f, 6.0f));
            }
            else status = "Height must be 2.2 to 10 metres.";
        }, ButtonNormal, 12);
        var ahrt = btnApplyHeight.GetComponent<RectTransform>();
        ahrt.anchorMin = new Vector2(1, 1); ahrt.anchorMax = new Vector2(1, 1);
        ahrt.pivot = new Vector2(1, 1);
        ahrt.anchoredPosition = new Vector2(-8, -4);
        ahrt.sizeDelta = new Vector2(110, 28);

        // Wall Height Slider Bar
        wallHeightSlider = CreateSlider("HeightSlider", cardSpecs.body.transform, 2.2f, 6.0f, 2.8f, val =>
        {
            float rounded = Mathf.Round(val * 10f) / 10f;
            plan.height = rounded;
            wallHeight = rounded.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
        });
        var whsrt = wallHeightSlider.GetComponent<RectTransform>();
        whsrt.anchorMin = new Vector2(0, 1); whsrt.anchorMax = new Vector2(1, 1);
        whsrt.pivot = new Vector2(0.5f, 1);
        whsrt.anchoredPosition = new Vector2(0, -36);
        whsrt.sizeDelta = new Vector2(-16, 18);

        var specNote = CreateText("SpecNote", cardSpecs.body.transform, "Slide bar to adjust 3D extruded wall height (2.2m – 6.0m).", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var sprt = specNote.rectTransform;
        sprt.anchorMin = new Vector2(0, 1); sprt.anchorMax = new Vector2(1, 1);
        sprt.pivot = new Vector2(0.5f, 1);
        sprt.anchoredPosition = new Vector2(8, -60);
        sprt.sizeDelta = new Vector2(-16, 26);

        // 4. Drawing Tools Container (Responsive GridLayoutGroup)
        var cardTools = CreateCollapsibleCard("CardTools", content.transform, "4. DRAWING TOOLS", 116f);

        // Grid container for tools
        var gridObj = CreatePanel("ToolsGrid", cardTools.body.transform, Color.clear);
        var grt = gridObj.GetComponent<RectTransform>();
        grt.anchorMin = new Vector2(0, 1); grt.anchorMax = new Vector2(1, 1);
        grt.pivot = new Vector2(0.5f, 1);
        grt.anchoredPosition = new Vector2(0, -4);
        grt.sizeDelta = new Vector2(-12, 68);

        var glg = gridObj.AddComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(98, 30);
        glg.spacing = new Vector2(6, 6);
        glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
        glg.startAxis = GridLayoutGroup.Axis.Horizontal;
        glg.childAlignment = TextAnchor.UpperLeft;
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 3;

        Action<string> setMode = (m) => { mode = m; first = null; calibrationEnd = null; balconyStartWallIdx = -1; balconyStartAlong = 0f; balconyStartPt = null; };
        btnWallMode = CreateButton("ToolWall", gridObj.transform, "🧱 Wall", () => setMode("Wall"), ButtonNormal, 11);
        btnSelectMode = CreateButton("ToolSelect", gridObj.transform, "👆 Sel", () => setMode("Select"), ButtonNormal, 11);
        btnDoorMode = CreateButton("ToolDoor", gridObj.transform, "🚪 Door", () => setMode("Door"), ButtonNormal, 11);
        btnWindowMode = CreateButton("ToolWindow", gridObj.transform, "🪟 Win", () => setMode("Window"), ButtonNormal, 11);
        btnBalconyMode = CreateButton("ToolBalcony", gridObj.transform, "🌿 Balc", () => setMode("Balcony"), ButtonNormal, 11);

        var toolsHint = CreateText("ToolsHint", cardTools.body.transform, "Door: 0.9×2.1m | Win: 1.2×1.2m | Balcony: Click wall, then click diagonal (Red)\nDraw custom width & depth balcony with assisted guide lines.", 11, TextAnchor.UpperLeft, TextMuted, FontStyle.Normal);
        var thrt = toolsHint.rectTransform;
        thrt.anchorMin = new Vector2(0, 1); thrt.anchorMax = new Vector2(1, 1);
        thrt.pivot = new Vector2(0, 1);
        thrt.anchoredPosition = new Vector2(8, -78);
        thrt.sizeDelta = new Vector2(-16, 36);

        // 5. Selection & Editing Container (with Scrollable Walls Sliding Bar)
        var cardEdit = CreateCollapsibleCard("CardEdit", content.transform, "5. SELECTION & EDITING", 192f);

        dimensionsText = CreateText("DimensionsText", cardEdit.body.transform, "Walls: 0 | Floor: 8.0 × 6.0m", 12, TextAnchor.UpperLeft, TextWhite, FontStyle.Bold);
        var dtrt = dimensionsText.rectTransform;
        dtrt.anchorMin = new Vector2(0, 1); dtrt.anchorMax = new Vector2(1, 1);
        dtrt.pivot = new Vector2(0, 1);
        dtrt.anchoredPosition = new Vector2(8, -4);
        dtrt.sizeDelta = new Vector2(-16, 18);

        selectedWallSection = CreatePanel("SelectedWallSection", cardEdit.body.transform, Color.clear);
        var swrt = selectedWallSection.GetComponent<RectTransform>();
        swrt.anchorMin = new Vector2(0, 1); swrt.anchorMax = new Vector2(1, 1);
        swrt.pivot = new Vector2(0.5f, 1);
        swrt.anchoredPosition = new Vector2(0, -24);
        swrt.sizeDelta = new Vector2(-16, 46);

        selectedWallText = CreateText("SelectedWallText", selectedWallSection.transform, "Selected Wall #1", 12, TextAnchor.UpperLeft, new Color(1f, 0.88f, 0.2f), FontStyle.Bold);
        var swtrt = selectedWallText.rectTransform;
        swtrt.anchorMin = new Vector2(0, 1); swtrt.anchorMax = new Vector2(1, 1);
        swtrt.pivot = new Vector2(0, 1);
        swtrt.anchoredPosition = new Vector2(0, 0);
        swtrt.sizeDelta = new Vector2(0, 16);

        var btnRemOpening = CreateButton("RemOpeningBtn", selectedWallSection.transform, "Remove Opening", () =>
        {
            if (selected >= 0 && selected < plan.walls.Count)
            {
                var list = plan.walls[selected].openings;
                if (list.Count > 0) { list.RemoveAt(list.Count - 1); status = "Removed last opening."; lastWallCount = -1; }
            }
        }, ButtonNormal, 11);
        var robrt = btnRemOpening.GetComponent<RectTransform>();
        robrt.anchorMin = new Vector2(0, 1); robrt.anchorMax = new Vector2(0, 1);
        robrt.pivot = new Vector2(0, 1);
        robrt.anchoredPosition = new Vector2(0, -18);
        robrt.sizeDelta = new Vector2(144, 26);

        var btnDelWall = CreateButton("DelWallBtn", selectedWallSection.transform, "🗑️ Delete Wall", () =>
        {
            if (selected >= 0 && selected < plan.walls.Count)
            {
                string wallId = plan.walls[selected].id;
                plan.walls.RemoveAt(selected);
                if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                selected = -1;
                first = null;
                status = "Deleted selected wall.";
                lastWallCount = -1;
            }
        }, ButtonDanger, 11);
        var dwrt = btnDelWall.GetComponent<RectTransform>();
        dwrt.anchorMin = new Vector2(1, 1); dwrt.anchorMax = new Vector2(1, 1);
        dwrt.pivot = new Vector2(1, 1);
        dwrt.anchoredPosition = new Vector2(0, -18);
        dwrt.sizeDelta = new Vector2(144, 26);

        // Scrollable Wall List with Inner Sliding Bar
        var wallScrollObj = CreatePanel("WallScrollView", cardEdit.body.transform, new Color(0.10f, 0.12f, 0.16f, 0.95f));
        var wsrt = wallScrollObj.GetComponent<RectTransform>();
        wsrt.anchorMin = new Vector2(0, 1); wsrt.anchorMax = new Vector2(1, 1);
        wsrt.pivot = new Vector2(0.5f, 1);
        wsrt.anchoredPosition = new Vector2(0, -74);
        wsrt.sizeDelta = new Vector2(-16, 82);

        var wallScrollRect = wallScrollObj.AddComponent<ScrollRect>();
        wallScrollRect.horizontal = false; wallScrollRect.vertical = true; wallScrollRect.scrollSensitivity = 20f;

        var wallScrollbar = CreateScrollbar("WallScrollbar", wallScrollObj.transform, 10f);
        var wsbrt = wallScrollbar.GetComponent<RectTransform>();
        wsbrt.anchorMin = new Vector2(1, 0); wsbrt.anchorMax = new Vector2(1, 1);
        wsbrt.pivot = new Vector2(1, 0.5f);
        wsbrt.anchoredPosition = new Vector2(-2, 0);
        wsbrt.sizeDelta = new Vector2(10, -4);

        var wallVp = CreatePanel("Viewport", wallScrollObj.transform, Color.clear);
        var wvr = wallVp.GetComponent<RectTransform>();
        wvr.anchorMin = Vector2.zero; wvr.anchorMax = Vector2.one;
        wvr.anchoredPosition = new Vector2(-6, 0);
        wvr.sizeDelta = new Vector2(-16, 0);
        wallVp.AddComponent<RectMask2D>();
        wallScrollRect.viewport = wvr;

        var wallListObj = CreatePanel("Content", wallVp.transform, Color.clear);
        wallListContent = wallListObj.transform;
        var wlcrt = wallListObj.GetComponent<RectTransform>();
        wlcrt.anchorMin = new Vector2(0, 1); wlcrt.anchorMax = new Vector2(1, 1);
        wlcrt.pivot = new Vector2(0.5f, 1);
        wlcrt.anchoredPosition = Vector2.zero;
        wlcrt.sizeDelta = new Vector2(0, 0);
        wallScrollRect.content = wlcrt;

        var wlvlg = wallListObj.AddComponent<VerticalLayoutGroup>();
        wlvlg.spacing = 3;
        wlvlg.padding = new RectOffset(2, 2, 2, 2);
        wlvlg.childControlWidth = true; wlvlg.childControlHeight = false;
        wlvlg.childForceExpandWidth = true; wlvlg.childForceExpandHeight = false;

        var wlcsf = wallListObj.AddComponent<ContentSizeFitter>();
        wlcsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        wallScrollRect.verticalScrollbar = wallScrollbar;
        wallScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        var btnRemLast = CreateButton("RemLastWallBtn", cardEdit.body.transform, "Undo / Remove Last Wall", () =>
        {
            if (plan.walls.Count > 0)
            {
                plan.walls.RemoveAt(plan.walls.Count - 1);
                selected = -1;
                first = null;
                status = "Removed last wall.";
                lastWallCount = -1;
            }
        }, ButtonNormal, 11);
        var rlrt = btnRemLast.GetComponent<RectTransform>();
        rlrt.anchorMin = new Vector2(0, 1); rlrt.anchorMax = new Vector2(1, 1);
        rlrt.pivot = new Vector2(0.5f, 1);
        rlrt.anchoredPosition = new Vector2(0, -162);
        rlrt.sizeDelta = new Vector2(-16, 26);

        // 6. Generation & Storage Container
        var cardGen = CreateCollapsibleCard("CardGen", content.transform, "6. GENERATION & STORAGE", 118f);

        var btnSaveJson = CreateButton("SaveJsonBtn", cardGen.body.transform, "💾 Save JSON", () => SaveLayout(), ButtonNormal, 12);
        var sjrt = btnSaveJson.GetComponent<RectTransform>();
        sjrt.anchorMin = new Vector2(0, 1); sjrt.anchorMax = new Vector2(0, 1);
        sjrt.pivot = new Vector2(0, 1);
        sjrt.anchoredPosition = new Vector2(8, -4);
        sjrt.sizeDelta = new Vector2(144, 28);

        var btnLoadJson = CreateButton("LoadJsonBtn", cardGen.body.transform, "📂 Load JSON", () => LoadLayout(), ButtonNormal, 12);
        var ljrt = btnLoadJson.GetComponent<RectTransform>();
        ljrt.anchorMin = new Vector2(1, 1); ljrt.anchorMax = new Vector2(1, 1);
        ljrt.pivot = new Vector2(1, 1);
        ljrt.anchoredPosition = new Vector2(-8, -4);
        ljrt.sizeDelta = new Vector2(144, 28);

        btnGenerate = CreateButton("GenerateBtn", cardGen.body.transform, "🚀 GENERATE 3D MODEL", () => Generate(), ButtonSuccess, 13);
        var gnrt = btnGenerate.GetComponent<RectTransform>();
        gnrt.anchorMin = new Vector2(0, 1); gnrt.anchorMax = new Vector2(1, 1);
        gnrt.pivot = new Vector2(0.5f, 1);
        gnrt.anchoredPosition = new Vector2(0, -38);
        gnrt.sizeDelta = new Vector2(-16, 38);

        var btnReturn = CreateButton("ReturnBtn", cardGen.body.transform, "↩️ Return to 3D Editor", () => CloseEditor(), ButtonNormal, 12);
        var rnrt = btnReturn.GetComponent<RectTransform>();
        rnrt.anchorMin = new Vector2(0, 1); rnrt.anchorMax = new Vector2(1, 1);
        rnrt.pivot = new Vector2(0.5f, 1);
        rnrt.anchoredPosition = new Vector2(0, -82);
        rnrt.sizeDelta = new Vector2(-16, 26);

        // 7. Status & Shortcuts Container (with Scrollable Text Sliding Bar)
        var cardStatus = CreateCollapsibleCard("CardStatus", content.transform, "STATUS & SHORTCUTS", 112f);

        var statusScrollObj = CreatePanel("StatusScrollView", cardStatus.body.transform, new Color(0.10f, 0.12f, 0.16f, 0.95f));
        var ssrrt = statusScrollObj.GetComponent<RectTransform>();
        ssrrt.anchorMin = new Vector2(0, 1); ssrrt.anchorMax = new Vector2(1, 1);
        ssrrt.pivot = new Vector2(0.5f, 1);
        ssrrt.anchoredPosition = new Vector2(0, -4);
        ssrrt.sizeDelta = new Vector2(-16, 102);

        var statusScrollRect = statusScrollObj.AddComponent<ScrollRect>();
        statusScrollRect.horizontal = false; statusScrollRect.vertical = true; statusScrollRect.scrollSensitivity = 20f;

        var statusScrollbar = CreateScrollbar("StatusScrollbar", statusScrollObj.transform, 10f);
        var stbrt = statusScrollbar.GetComponent<RectTransform>();
        stbrt.anchorMin = new Vector2(1, 0); stbrt.anchorMax = new Vector2(1, 1);
        stbrt.pivot = new Vector2(1, 0.5f);
        stbrt.anchoredPosition = new Vector2(-2, 0);
        stbrt.sizeDelta = new Vector2(10, -4);

        var statusVp = CreatePanel("Viewport", statusScrollObj.transform, Color.clear);
        var stvprt = statusVp.GetComponent<RectTransform>();
        stvprt.anchorMin = Vector2.zero; stvprt.anchorMax = Vector2.one;
        stvprt.anchoredPosition = new Vector2(-6, 0);
        stvprt.sizeDelta = new Vector2(-16, 0);
        statusVp.AddComponent<RectMask2D>();
        statusScrollRect.viewport = stvprt;

        var statusContent = CreatePanel("Content", statusVp.transform, Color.clear);
        var scnrt = statusContent.GetComponent<RectTransform>();
        scnrt.anchorMin = new Vector2(0, 1); scnrt.anchorMax = new Vector2(1, 1);
        scnrt.pivot = new Vector2(0.5f, 1);
        scnrt.anchoredPosition = Vector2.zero;
        scnrt.sizeDelta = new Vector2(0, 0);
        statusScrollRect.content = scnrt;

        var stvlg = statusContent.AddComponent<VerticalLayoutGroup>();
        stvlg.spacing = 4;
        stvlg.padding = new RectOffset(4, 4, 4, 4);
        stvlg.childControlWidth = true; stvlg.childControlHeight = true;
        stvlg.childForceExpandWidth = true; stvlg.childForceExpandHeight = false;

        var stcsf = statusContent.AddComponent<ContentSizeFitter>();
        stcsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        statusScrollRect.verticalScrollbar = statusScrollbar;
        statusScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        statusText = CreateText("StatusText", statusContent.transform, status, 12, TextAnchor.UpperLeft, new Color(0.35f, 0.85f, 1f), FontStyle.Bold);
        var stt_le = statusText.gameObject.AddComponent<LayoutElement>();
        stt_le.preferredHeight = 36f;

        var shortcutsText = CreateText("ShortcutsText", statusContent.transform, "• Left-click: place wall corners / openings\n• Near vertex (<0.18m): snap automatically\n• Escape: end wall chain | Right-click: cancel\n• Generate: builds 3D room into scene", 11, TextAnchor.UpperLeft, TextMuted, FontStyle.Normal);
        var sct_le = shortcutsText.gameObject.AddComponent<LayoutElement>();
        sct_le.preferredHeight = 58f;

        planCanvasObj.SetActive(false);
    }

    void RefreshWallList()
    {
        if (wallListContent == null) return;
        if (lastWallCount == plan.walls.Count && lastSelected == selected) return;
        lastWallCount = plan.walls.Count;
        lastSelected = selected;

        foreach (var g in wallListItems) if (g != null) Destroy(g);
        wallListItems.Clear();

        if (plan.walls.Count == 0)
        {
            var emptyTxt = CreateText("EmptyTxt", wallListContent, "No walls traced yet. Click on canvas to draw.", 11, TextAnchor.MiddleCenter, TextMuted, FontStyle.Italic);
            var le = emptyTxt.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            wallListItems.Add(emptyTxt.gameObject);
            return;
        }

        for (int i = 0; i < plan.walls.Count; i++)
        {
            int idx = i;
            var w = plan.walls[i];
            float len = Vector2.Distance(w.a, w.b);
            string label = string.Format("#{0}: {1:F1}m ({2} open)", idx + 1, len, w.openings.Count);
            Color btnCol = (idx == selected) ? ButtonActive : ButtonNormal;

            var row = CreatePanel("WallRow_" + idx, wallListContent, Color.clear);
            var rle = row.AddComponent<LayoutElement>();
            rle.preferredHeight = 22f; rle.minHeight = 22f;

            var btn = CreateButton("SelectBtn", row.transform, label, () =>
            {
                selected = idx;
                mode = "Select";
                status = "Selected wall #" + (idx + 1) + ".";
                lastSelected = -2;
            }, btnCol, 11);
            var brt = btn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0, 0); brt.anchorMax = new Vector2(1, 1);
            brt.anchoredPosition = new Vector2(0, 0); brt.sizeDelta = new Vector2(-28, 0);

            var delBtn = CreateButton("DelBtn", row.transform, "✕", () =>
            {
                if (idx >= 0 && idx < plan.walls.Count)
                {
                    string wallId = plan.walls[idx].id;
                    plan.walls.RemoveAt(idx);
                    if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                    selected = -1;
                    first = null;
                    status = "Deleted wall #" + (idx + 1) + ".";
                    lastWallCount = -1;
                }
            }, ButtonDanger, 11);
            var drt = delBtn.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(1, 0); drt.anchorMax = new Vector2(1, 1);
            drt.anchoredPosition = new Vector2(-2, 0); drt.sizeDelta = new Vector2(24, 0);

            wallListItems.Add(row);
        }
    }

    void UpdatePlanUI()
    {
        if (planCanvasObj == null || !planCanvasObj.activeSelf) return;

        Action<Button, bool> highlight = (b, act) =>
        {
            if (b != null)
            {
                var img = b.GetComponent<Image>();
                if (img != null) img.color = act ? ButtonActive : ButtonNormal;
            }
        };
        highlight(btnWallMode, mode == "Wall");
        highlight(btnSelectMode, mode == "Select");
        highlight(btnDoorMode, mode == "Door");
        highlight(btnWindowMode, mode == "Window");
        highlight(btnBalconyMode, mode == "Balcony");
        highlight(btnCalibrateMode, mode == "Calibrate");

        if (scaleStatusText != null)
        {
            if (calibrated)
            {
                scaleStatusText.text = "Calibrated: 1m = " + (1f / metresPerPixel).ToString("F0") + "px";
                scaleStatusText.color = new Color(0.2f, 0.92f, 0.4f);
            }
            else
            {
                scaleStatusText.text = "Status: Not Calibrated";
                scaleStatusText.color = new Color(1f, 0.75f, 0.2f);
            }
        }

        if (dimensionsText != null)
        {
            dimensionsText.text = "Walls: " + plan.walls.Count + " | Floor: " + plan.width.ToString("F1") + " × " + plan.depth.ToString("F1") + "m";
        }

        if (statusText != null)
        {
            statusText.text = status;
        }

        bool hasSel = selected >= 0 && selected < plan.walls.Count;
        if (selectedWallSection != null)
        {
            selectedWallSection.SetActive(hasSel);
            if (hasSel && selectedWallText != null)
            {
                var w = plan.walls[selected];
                selectedWallText.text = "Selected Wall #" + (selected + 1) + " (" + w.openings.Count + " openings)";
            }
        }

        RefreshWallList();
    }

    void Update()
    {
        if (!editing)
        {
            if (planCanvasObj != null && planCanvasObj.activeSelf) planCanvasObj.SetActive(false);
            return;
        }

        if (app != null && app.useUGUI)
        {
            if (planCanvasObj == null) BuildPlanUI();
            if (planCanvasObj != null && !planCanvasObj.activeSelf) planCanvasObj.SetActive(true);
            UpdatePlanUI();
        }
    }
    #endregion

    void OnGUI()
    {
        if (app == null) return;
        if (!editing)
        {
            if (!app.useUGUI && GUI.Button(new Rect(Screen.width - 180, 10, 170, 32), "Edit floor plan")) OpenEditor();
            return;
        }

        // Legacy IMGUI fallback
        if (!app.useUGUI)
        {
            GUI.Box(new Rect(0, 0, Screen.width, Screen.height), "");
            GUILayout.BeginArea(new Rect(10, 10, 290, Screen.height - 20), GUI.skin.box);
            panelScroll = GUILayout.BeginScrollView(panelScroll);
            GUILayout.Label("FLOOR PLAN / PART 2");
            GUILayout.Label("Local PNG/JPG file path");
            imagePath = GUILayout.TextField(imagePath);
            if (GUILayout.Button("Load image (clears tracing)")) LoadImage(imagePath);
#if UNITY_EDITOR
            if (GUILayout.Button("Browse image in Editor"))
            {
                string p = UnityEditor.EditorUtility.OpenFilePanel("Floor plan", "", "");
                if (!string.IsNullOrEmpty(p)) LoadImage(p);
            }
#endif
            GUILayout.Space(8);
            GUILayout.Label("Known distance in metres");
            known = GUILayout.TextField(known);
            if (GUILayout.Button("Pick 2 calibration points")) { mode = "Calibrate"; first = null; calibrationEnd = null; }
            if (GUILayout.Button("Apply scale")) Calibrate();
            GUILayout.Label("Wall height in metres");
            wallHeight = GUILayout.TextField(wallHeight);
            if (GUILayout.Button("Apply height"))
            {
                if (float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && float.IsFinite(h) && h >= 2.2f && h <= 10) plan.height = h;
                else status = "Height must be 2.2 to 10 metres.";
            }
            GUILayout.Label("Tool: " + mode);
            foreach (string tool in new[] { "Wall", "Select", "Door", "Window", "Balcony" })
                if (GUILayout.Button(tool)) { mode = tool; first = null; calibrationEnd = null; }
            GUILayout.Label("Door: 0.9m wide, 2.1m high\nWindow: 1.2m wide/high, 1m sill\nBalcony: 2.5m wide, 1.6m deep (auto door)");
            if (selected >= 0 && selected < plan.walls.Count)
            {
                GUILayout.Label("Selected wall " + (selected + 1));
                if (GUILayout.Button("Remove last opening")) { var list = plan.walls[selected].openings; if (list.Count > 0) list.RemoveAt(list.Count - 1); }
                if (GUILayout.Button("Delete selected wall"))
                {
                    string wallId = plan.walls[selected].id;
                    plan.walls.RemoveAt(selected);
                    if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                    selected = -1; first = null;
                }
            }
            if (GUILayout.Button("Remove last wall") && plan.walls.Count > 0)
            {
                string wallId = plan.walls[plan.walls.Count - 1].id;
                plan.walls.RemoveAt(plan.walls.Count - 1);
                if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                selected = -1; first = null;
            }
            GUILayout.Space(8);
            GUILayout.Label("Walls: " + plan.walls.Count + " | Floor: " + plan.width.ToString("F1") + " × " + plan.depth.ToString("F1") + "m");
            if (GUILayout.Button("Save layout JSON")) SaveLayout();
            if (GUILayout.Button("Load layout JSON")) LoadLayout();
            GUILayout.Label("Generating clears placed furniture. Save decoration first if needed.");
            if (GUILayout.Button("Generate 3D")) Generate();
            if (GUILayout.Button("Return without generating")) CloseEditor();
            GUILayout.Label(status);
            GUILayout.Label("Image edges define the rectangular floor. Crop excess margins before loading. Wall clicks chain together; Escape ends a chain.");
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // Viewport & 2D Vector Drawing
        float sidebarWidth = app.useUGUI ? 350f : 300f;
        canvas = new Rect(sidebarWidth + 10, 10, Mathf.Max(20, Screen.width - sidebarWidth - 20), Mathf.Max(20, Screen.height - 20));

        var oldColor = GUI.color;
        GUI.color = new Color(0.08f, 0.10f, 0.14f, 0.95f);
        GUI.DrawTexture(canvas, Texture2D.whiteTexture);
        GUI.color = oldColor;

        if (image == null)
        {
            var centerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };
            centerStyle.normal.textColor = new Color(0.65f, 0.72f, 0.82f);
            GUI.Label(canvas, "No Floor Plan Image Loaded\n\nUse the sidebar on the left to browse and load a PNG or JPG blueprint,\nor click '📄 Sample' to load the sample floor plan,\nor load an existing layout JSON.", centerStyle);
            return;
        }

        float scale = Mathf.Min(canvas.width / image.width, canvas.height / image.height);
        imageRect = new Rect(canvas.center.x - image.width * scale / 2, canvas.center.y - image.height * scale / 2, image.width * scale, image.height * scale);
        GUI.DrawTexture(imageRect, image, ScaleMode.StretchToFill);

        if (calibrated)
        {
            for (int i = 0; i < plan.walls.Count; i++)
            {
                var w = plan.walls[i];
                Color wallCol = (i == selected) ? new Color(1f, 0.88f, 0.2f) : new Color(0.25f, 0.85f, 0.35f);
                Line(ScreenPoint(w.a), ScreenPoint(w.b), wallCol, 4);

                Dot(ScreenPoint(w.a), wallCol, 7);
                Dot(ScreenPoint(w.b), wallCol, 7);

                foreach (var o in w.openings)
                {
                    var dir = (w.b - w.a).normalized;
                    Color openCol = (o.sill == 0) ? new Color(1f, 0.48f, 0.1f) : new Color(0.18f, 0.82f, 1f);
                    Line(ScreenPoint(w.a + dir * (o.center - o.width / 2)), ScreenPoint(w.a + dir * (o.center + o.width / 2)), openCol, 7);
                }
            }

            if (plan.balconies != null)
            {
                foreach (var b in plan.balconies)
                {
                    if (b == null || string.IsNullOrEmpty(b.hostWallId)) continue;
                    var host = plan.walls.Find(w => w.id == b.hostWallId);
                    if (host == null) continue;

                    Vector2 wallDir = (host.b - host.a).normalized;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * b.outwardSign;

                    Vector2 p0 = host.a + wallDir * b.offsetAlongWall;
                    Vector2 p1 = p0 + wallDir * b.width;
                    Vector2 p2 = p1 + wallNormal * b.depth;
                    Vector2 p3 = p0 + wallNormal * b.depth;

                    // Draw balcony slab outline in Red (user specified)
                    Color balcCol = new Color(0.95f, 0.22f, 0.22f, 0.95f);
                    Line(ScreenPoint(p0), ScreenPoint(p1), balcCol, 3);
                    Line(ScreenPoint(p1), ScreenPoint(p2), balcCol, 4);
                    Line(ScreenPoint(p2), ScreenPoint(p3), balcCol, 4);
                    Line(ScreenPoint(p3), ScreenPoint(p0), balcCol, 4);

                    // Corner dots
                    Dot(ScreenPoint(p0), balcCol, 6);
                    Dot(ScreenPoint(p1), balcCol, 6);
                    Dot(ScreenPoint(p2), balcCol, 7);
                    Dot(ScreenPoint(p3), balcCol, 7);
                }
            }
        }

        var e = Event.current;
        if (first.HasValue)
        {
            if (mode == "Calibrate")
            {
                Vector2 start = imageRect.position + first.Value * scale;
                Line(start, calibrationEnd.HasValue ? imageRect.position + calibrationEnd.Value * scale : e.mousePosition, new Color(1f, 0.2f, 0.8f), 3);
                Dot(start, new Color(1f, 0.2f, 0.8f), 8);
                if (calibrationEnd.HasValue) Dot(imageRect.position + calibrationEnd.Value * scale, new Color(1f, 0.2f, 0.8f), 8);
            }
            else if (mode == "Wall")
            {
                Line(ScreenPoint(first.Value), e.mousePosition, new Color(1f, 0.88f, 0.2f), 3);
                Dot(ScreenPoint(first.Value), new Color(1f, 0.88f, 0.2f), 8);
            }
        }

        // Active Balcony Drawing Preview with Assisted Guide Lines (Color Red)
        if (mode == "Balcony" && balconyStartWallIdx >= 0 && balconyStartWallIdx < plan.walls.Count && calibrated && imageRect.Contains(e.mousePosition))
        {
            var host = plan.walls[balconyStartWallIdx];
            Vector2 curWorld = World(Pixel(e.mousePosition));
            Vector2 d = host.b - host.a;
            float wallLen = d.magnitude;
            Vector2 wallDir = d.normalized;
            Vector2 leftNormal = new Vector2(-wallDir.y, wallDir.x);

            float along = Vector2.Dot(curWorld - host.a, wallDir);
            float curAlong = Mathf.Clamp(along, 0f, wallLen);

            float p1 = Mathf.Min(balconyStartAlong, curAlong);
            float p2 = Mathf.Max(balconyStartAlong, curAlong);
            float balcWidth = Mathf.Max(0.1f, p2 - p1);

            float perpDist = Vector2.Dot(curWorld - host.a, leftNormal);
            float balcDepth = Mathf.Max(0.2f, Mathf.Abs(perpDist));
            int sign = (perpDist >= 0) ? 1 : -1;
            Vector2 wallNormal = leftNormal * sign;

            Vector2 p0 = host.a + wallDir * p1;
            Vector2 pt1 = p0 + wallDir * balcWidth;
            Vector2 pt2 = pt1 + wallNormal * balcDepth;
            Vector2 pt3 = p0 + wallNormal * balcDepth;

            Color previewRed = new Color(1f, 0.25f, 0.25f, 0.9f);
            Color assistLine = new Color(1f, 0.55f, 0.55f, 0.7f);

            // Assisted guide lines
            Line(ScreenPoint(p0), ScreenPoint(pt1), previewRed, 4);
            Line(ScreenPoint(pt1), ScreenPoint(pt2), assistLine, 3);
            Line(ScreenPoint(pt2), ScreenPoint(pt3), previewRed, 4);
            Line(ScreenPoint(pt3), ScreenPoint(p0), assistLine, 3);

            Dot(ScreenPoint(p0), previewRed, 8);
            Dot(ScreenPoint(pt1), previewRed, 8);
            Dot(ScreenPoint(pt2), previewRed, 8);
            Dot(ScreenPoint(pt3), previewRed, 8);
        }

        // Snap hover visual indicator
        if (mode == "Wall" && calibrated && imageRect.Contains(e.mousePosition))
        {
            Vector2 mouseWorld = World(Pixel(e.mousePosition));
            Vector2 snapWorld = Snap(mouseWorld);
            if (Vector2.Distance(mouseWorld, snapWorld) < 0.18f)
            {
                Dot(ScreenPoint(snapWorld), new Color(0.2f, 1f, 0.5f), 10);
            }
        }

        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            first = null;
            calibrationEnd = null;
            selected = -1;
            balconyStartWallIdx = -1;
            balconyStartAlong = 0f;
            balconyStartPt = null;
            status = "Canceled current action.";
            e.Use();
        }
        if (e.type == EventType.MouseDown && e.button == 1)
        {
            if (first.HasValue || calibrationEnd.HasValue || balconyStartWallIdx >= 0)
            {
                first = null;
                calibrationEnd = null;
                balconyStartWallIdx = -1;
                balconyStartAlong = 0f;
                balconyStartPt = null;
                status = "Canceled current action.";
                e.Use();
            }
        }
        if (e.type == EventType.MouseDown && e.button == 0 && imageRect.Contains(e.mousePosition))
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            Click(e.mousePosition);
            e.Use();
        }
    }
}
