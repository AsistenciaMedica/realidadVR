using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    /// <summary>
    /// Training-mannequin style feedback for chest compressions, in the world beside the patient (VR and desktop):
    /// current rate, "Más rápido / Bien / Más despacio", compressions of the series (n/30) and travel depth, plus the
    /// metronome. It only reads values the CPR controller already computes; it never submits clinical actions.
    /// </summary>
    public sealed class CPRRhythmFeedback : MonoBehaviour
    {
        const float PanelWidth = .36f, PanelHeight = .25f, DepthScale = .07f, BarWidth = .30f;
        CPRInteractionController cpr;
        MedicalProcedureRig rig;
        Transform panel;
        TextMesh rate, rateUnit, status, count, countUnit, depth;
        Transform depthFill, accent;
        MaterialPropertyBlock fillColor, accentColor;
        Renderer fillRenderer, accentRenderer;
        float shownRate;
        Renderer[] renderers;

        static readonly Color Good = new Color(.16f, .82f, .52f), Warn = new Color(1f, .70f, .20f), Idle = new Color(.55f, .62f, .68f), Ink = new Color(.93f, .96f, .98f);

        public void Initialize(CPRInteractionController controller, MedicalProcedureRig owner)
        {
            cpr = controller; rig = owner;
            panel = new GameObject("CPR rhythm feedback").transform;
            panel.SetParent(transform, false); panel.localScale = Vector3.one * 1.25f;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material Mat(Color c) { var m = new Material(shader); m.SetColor("_BaseColor", c); m.color = c; return m; }
            var dark = Mat(new Color(.035f, .055f, .075f)); var track = Mat(new Color(.13f, .17f, .21f));
            var bright = Mat(Color.white); var band = Mat(new Color(.16f, .82f, .52f));
            Quad("Panel", new Vector3(0, 0, 0), new Vector2(PanelWidth, PanelHeight), dark);
            Quad("Rate accent", new Vector3(0, PanelHeight / 2 - .005f, -.001f), new Vector2(PanelWidth, .01f), bright);
            accent = panel.Find("Rate accent"); accentRenderer = accent.GetComponent<Renderer>();
            Quad("Depth track", new Vector3(0, -.088f, -.001f), new Vector2(BarWidth, .016f), track);
            var fill = Quad("Depth fill", new Vector3(-BarWidth / 2, -.088f, -.002f), new Vector2(.001f, .016f), bright);
            depthFill = panel.Find("Depth fill"); fillRenderer = depthFill.GetComponent<Renderer>();
            // Target travel (5 to 6 cm) marked under the bar.
            float lo = (float)rig.Settings.minimumDepth, hi = (float)rig.Settings.maximumDepth;
            float x0 = -BarWidth / 2 + lo / DepthScale * BarWidth, x1 = -BarWidth / 2 + hi / DepthScale * BarWidth;
            Quad("Depth target", new Vector3((x0 + x1) / 2, -.102f, -.001f), new Vector2(x1 - x0, .004f), band);
            fillColor = new MaterialPropertyBlock(); accentColor = new MaterialPropertyBlock();
            rate = Label("Rate", new Vector3(-.095f, .035f, -.004f), .0072f, 100, TextAnchor.MiddleCenter);
            rateUnit = Label("Rate unit", new Vector3(-.095f, -.026f, -.004f), .0026f, 100, TextAnchor.MiddleCenter);
            status = Label("Status", new Vector3(.088f, .058f, -.004f), .0034f, 100, TextAnchor.MiddleCenter);
            count = Label("Count", new Vector3(.088f, .0f, -.004f), .0052f, 100, TextAnchor.MiddleCenter);
            countUnit = Label("Count unit", new Vector3(.088f, -.036f, -.004f), .0021f, 100, TextAnchor.MiddleCenter);
            depth = Label("Depth", new Vector3(0, -.058f, -.004f), .0026f, 100, TextAnchor.MiddleCenter);
            rateUnit.text = "comp/min"; countUnit.text = "";
            renderers = panel.GetComponentsInChildren<Renderer>(true);
            panel.gameObject.SetActive(false);
        }
        GameObject Quad(string name, Vector3 position, Vector2 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = name;
            var collider = go.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
            go.transform.SetParent(panel, false); go.transform.localPosition = position; go.transform.localScale = new Vector3(size.x, size.y, 1);
            var renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            return go;
        }
        TextMesh Label(string name, Vector3 position, float size, int fontSize, TextAnchor anchor)
        {
            var text = rig.Display(panel.gameObject, name, position, size);
            text.fontSize = fontSize; text.anchor = anchor; text.alignment = TextAlignment.Center; text.color = Ink;
            return text;
        }
        static string Cm(float metres) => (metres * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');

        void Update()
        {
            if (cpr == null || rig == null || rig.Audio == null) return;
            rig.Audio.SetMetronome(cpr.CompressionActive, CPRInteractionController.MetronomeRate);
        }

        void LateUpdate()
        {
            if (cpr == null || panel == null) return;
            bool show = rig.TrainingMode && rig.Manager != null && rig.Manager.IsRunning && cpr.FeedbackVisible;
            if (panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
            if (!show) return;
            // The panel is a world instrument, not a hand prop: other presenters that hide the hands' renderers must not hide it.
            foreach (var r in renderers) if (r != null && !r.enabled) r.enabled = true;
            PlacePanel();
            bool paused = cpr.DeviceRequiresNoContact;
            float live = paused ? 0 : cpr.LiveRate;
            shownRate = live > 0 ? Mathf.Lerp(shownRate <= 0 ? live : shownRate, live, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 8)) : 0;
            float min = (float)rig.Settings.minimumRate, max = (float)rig.Settings.maximumRate;
            Color tone; string word;
            if (paused) { tone = Idle; word = "Pausa"; }
            else if (shownRate <= 0) { tone = Idle; word = "Sigue el clic"; }
            else if (shownRate < min) { tone = Warn; word = "Más rápido"; }
            else if (shownRate > max) { tone = Warn; word = "Más despacio"; }
            else { tone = Good; word = "Bien"; }
            rate.text = shownRate > 0 ? Mathf.RoundToInt(shownRate).ToString() : "--";
            rate.color = shownRate > 0 ? tone : Idle;
            status.text = word; status.color = tone; status.characterSize = word.Length > 10 ? .0027f : .0036f;
            count.text = cpr.CycleCount + "/" + CPRInteractionController.CompressionsPerCycle;
            count.color = cpr.CycleCount > 0 ? Ink : Idle;
            Paint(accentRenderer, accentColor, tone);
            bool measured = cpr.DepthIsMeasured;
            depthFill.gameObject.SetActive(measured);
            depth.gameObject.SetActive(measured);
            panel.Find("Depth track").gameObject.SetActive(measured);
            panel.Find("Depth target").gameObject.SetActive(measured);
            if (measured)
            {
                float live01 = cpr.ShownDepth > .001f ? cpr.ShownDepth : cpr.LastPeakDepth;
                float width = Mathf.Max(.001f, Mathf.Clamp01(live01 / DepthScale) * BarWidth);
                depthFill.localScale = new Vector3(width, .016f, 1);
                depthFill.localPosition = new Vector3(-BarWidth / 2 + width / 2, -.088f, -.002f);
                bool inRange = live01 >= (float)rig.Settings.minimumDepth && live01 <= (float)rig.Settings.maximumDepth;
                Paint(fillRenderer, fillColor, live01 <= .001f ? Idle : inRange ? Good : Warn);
                depth.text = live01 > .001f ? "Profundidad " + Cm(live01) + " cm" : "Profundidad";
            }
        }
        static void Paint(Renderer renderer, MaterialPropertyBlock block, Color color)
        {
            renderer.GetPropertyBlock(block); block.SetColor("_BaseColor", color); block.SetColor("_Color", color); renderer.SetPropertyBlock(block);
        }
        // Beyond the patient's head and above the chest line: seen from the side of the chest at a glance, never over the torso.
        void PlacePanel()
        {
            var chest = cpr.ChestRestPosition;
            var up = cpr.ChestAnchor.up;
            var head = Vector3.ProjectOnPlane(rig.Visuals.ChinAnchor.position - chest, up);
            head = head.sqrMagnitude > .0001f ? head.normalized : cpr.ChestAnchor.forward;
            var camera = Camera.main;
            var position = chest + head * .58f + Vector3.up * .36f;
            if (camera != null && Vector3.Distance(camera.transform.position, position) < .55f) position = chest - head * .62f + Vector3.up * .36f;
            panel.position = position;
            if (camera != null)
            {
                var toCamera = camera.transform.position - position;
                var flat = Vector3.ProjectOnPlane(toCamera, Vector3.up);
                if (flat.sqrMagnitude > .0001f) panel.rotation = Quaternion.LookRotation(-toCamera.normalized, Vector3.up);
            }
        }
        void OnDisable() { if (rig != null && rig.Audio != null) rig.Audio.SetMetronome(false); }
    }
}
