using UnityEngine;
using UnityEngine.UI;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Diagrama 3D de los dos mandos del visor con una etiqueta en cada control: gatillo = tocar y usar,
    /// grip = agarrar, stick = moverte, B / Y = recolocar el panel. Es una ilustracion esquematica: no depende
    /// del modelo de mando que dibuje el sistema.
    /// </summary>
    public sealed class ControllerDiagram : MonoBehaviour
    {
        readonly System.Collections.Generic.List<Transform> labels = new System.Collections.Generic.List<Transform>();
        readonly System.Collections.Generic.List<Material> materials = new System.Collections.Generic.List<Material>();
        Camera viewer;
        Font font;
        Transform spin;

        public int LabelCount => labels.Count;

        public static ControllerDiagram Create(Transform parent, Camera view, Vector3 position, Vector3 forward)
        {
            var go = new GameObject("VITAL controller diagram");
            go.transform.SetParent(parent, true);
            go.transform.position = position;
            go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            var diagram = go.AddComponent<ControllerDiagram>();
            diagram.Build(view);
            return diagram;
        }

        Material Paint(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var material = new Material(shader);
            material.SetColor("_BaseColor", color); material.SetFloat("_Smoothness", .35f);
            materials.Add(material);
            return material;
        }

        GameObject Part(Transform parent, PrimitiveType type, Vector3 localPosition, Vector3 scale, Material material, Quaternion? rotation = null)
        {
            var part = GameObject.CreatePrimitive(type);
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition; part.transform.localScale = scale;
            if (rotation.HasValue) part.transform.localRotation = rotation.Value;
            part.GetComponent<Renderer>().sharedMaterial = material;
            return part;
        }

        void Build(Camera view)
        {
            viewer = view;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var body = Paint(new Color(.1f, .12f, .15f));
            var accent = Paint(new Color(.36f, .93f, .86f));
            var warm = Paint(new Color(1f, .74f, .22f));
            var white = Paint(new Color(.92f, .95f, .96f));
            spin = new GameObject("Controllers").transform; spin.SetParent(transform, false);
            BuildController(.46f, true, body, accent, warm, white);
            BuildController(-.46f, false, body, accent, warm, white);
            var title = Text("Controllers title", "TUS MANDOS", new Vector3(0, .36f, 0), new Color(.36f, .93f, .86f), 60, TextAnchor.MiddleCenter);
            labels.Add(title);
        }

        // Una vista tres cuartos del mando: cabeza con el stick y los botones, mango con el grip y gatillo delante.
        void BuildController(float x, bool leftHand, Material body, Material accent, Material warm, Material white)
        {
            var root = new GameObject(leftHand ? "Left controller" : "Right controller").transform;
            root.SetParent(spin, false); root.localPosition = new Vector3(x, 0, 0);
            root.localRotation = Quaternion.Euler(-28, 0, 0);
            const float s = 1.6f;
            Part(root, PrimitiveType.Capsule, new Vector3(0, -.06f, 0) * s, new Vector3(.062f, .12f, .062f) * s, body);                    // mango
            Part(root, PrimitiveType.Capsule, new Vector3(0, .055f, .0f) * s, new Vector3(.07f, .08f, .07f) * s, body,
                Quaternion.Euler(90, 0, 0));                                                                                                // cabeza
            var stick = Part(root, PrimitiveType.Sphere, new Vector3(0, .092f, -.012f) * s, Vector3.one * .03f * s, white);                // stick
            var buttonA = Part(root, PrimitiveType.Sphere, new Vector3(leftHand ? .028f : -.028f, .09f, .03f) * s, Vector3.one * .018f * s, warm);
            var buttonB = Part(root, PrimitiveType.Sphere, new Vector3(leftHand ? .012f : -.012f, .09f, .052f) * s, Vector3.one * .018f * s, warm);
            var trigger = Part(root, PrimitiveType.Capsule, new Vector3(0, .018f, .052f) * s, new Vector3(.024f, .035f, .02f) * s, accent,
                Quaternion.Euler(-20, 0, 0));                                                                                                 // gatillo
            var grip = Part(root, PrimitiveType.Capsule, new Vector3(leftHand ? .036f : -.036f, -.04f, 0) * s, new Vector3(.016f, .05f, .03f) * s, accent); // grip

            float sign = leftHand ? 1 : -1;
            Callout(root, trigger.transform.position, "Gatillo:\ntocar y usar", sign, .31f, .08f, accent.color);
            Callout(root, grip.transform.position, "Grip:\nagarrar", sign, .31f, -.15f, accent.color);
            Callout(root, stick.transform.position, leftHand ? "Stick:\nmoverte" : "Stick:\ngirar", sign, .31f, .46f, white.color);
            Callout(root, (buttonA.transform.position + buttonB.transform.position) * .5f, leftHand ? "Y:\nocultar barra" : "B:\npausa", sign, .31f, .1f, warm.color, true);
        }

        void Callout(Transform root, Vector3 target, string text, float sign, float outward, float height, Color color, bool upper = false)
        {
            var anchor = transform.TransformPoint(new Vector3(root.localPosition.x + sign * outward, height, -.02f));
            if (upper) anchor += transform.up * .15f;
            var label = Text("Label " + text.Split(':')[0], text, anchor, color, 46, sign > 0 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            labels.Add(label);
            var line = new GameObject("Leader", typeof(LineRenderer)).GetComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.useWorldSpace = true; line.positionCount = 2; line.startWidth = line.endWidth = .004f;
            var lineMaterial = Paint(color); lineMaterial.EnableKeyword("_EMISSION");
            line.sharedMaterial = lineMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var start = anchor - sign * transform.right * .02f;
            line.SetPosition(0, start); line.SetPosition(1, target);
        }

        Transform Text(string name, string text, Vector3 worldPosition, Color color, int fontSize, TextAnchor anchor)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Canvas)); root.layer = 5; root.transform.SetParent(transform, false);
            var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = viewer; canvas.sortingOrder = 30;
            var rect = (RectTransform)root.transform; rect.sizeDelta = new Vector2(520, 150); rect.localScale = Vector3.one * .00075f;
            rect.pivot = new Vector2(anchor == TextAnchor.MiddleRight ? 1 : anchor == TextAnchor.MiddleCenter ? .5f : 0, .5f);
            root.transform.position = worldPosition;
            var back = new GameObject("Back", typeof(RectTransform), typeof(Image)); back.layer = 5; back.transform.SetParent(root.transform, false);
            var backRect = (RectTransform)back.transform; backRect.anchorMin = Vector2.zero; backRect.anchorMax = Vector2.one; backRect.offsetMin = backRect.offsetMax = Vector2.zero;
            var image = back.GetComponent<Image>(); image.color = new Color(.03f, .07f, .1f, .82f); image.raycastTarget = false;
            var label = new GameObject("Text", typeof(RectTransform), typeof(Text)); label.layer = 5; label.transform.SetParent(root.transform, false);
            var labelRect = (RectTransform)label.transform; labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(14, 6); labelRect.offsetMax = new Vector2(-14, -6);
            var t = label.GetComponent<Text>(); t.font = font; t.fontSize = fontSize; t.fontStyle = FontStyle.Bold; t.color = color; t.text = text;
            t.alignment = anchor == TextAnchor.MiddleCenter ? TextAnchor.MiddleCenter : TextAnchor.MiddleCenter; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            if (name.StartsWith("Controllers")) { rect.sizeDelta = new Vector2(520, 100); }
            else rect.sizeDelta = new Vector2(430, text.Contains("panel") ? 190 : 140);
            return root.transform;
        }

        void LateUpdate()
        {
            if (viewer == null) return;
            foreach (var label in labels)
            {
                if (label == null) continue;
                var away = label.position - viewer.transform.position;
                if (away.sqrMagnitude > 1e-4f) label.rotation = Quaternion.LookRotation(away, Vector3.up);
            }
            if (spin != null) spin.localRotation = Quaternion.Euler(0, Mathf.Sin(Time.unscaledTime * .8f) * 9f, 0);
        }

        void OnDestroy()
        {
            foreach (var material in materials) if (material != null) Destroy(material);
        }
    }
}
