using EmergencyVR.Desktop;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Barra HUD de la guia en el visor: fija en la parte baja de la vista (unos 17 grados bajo la linea de los ojos,
    /// a 1,3 m, unos 35 grados de ancho). Sigue a la cabeza con un amortiguado perezoso y muy suave: se percibe fija,
    /// sin saltos ni deslizamientos. Muestra el paso ("Paso n de N", titulo e instruccion), el tiempo del caso, las
    /// constantes medidas y, durante la RCP, el ritmo y las compresiones. La tecla Y del mando izquierdo la oculta o
    /// la muestra. No recibe rayos del mando. (El nombre de la clase se conserva: antes era una tarjeta flotante.)
    /// </summary>
    public sealed class GuideWorldCard : MonoBehaviour
    {
        const float Width = 900, Height = 250, Distance = 1.3f, Rise = 21f, Scale = .0009f;
        static bool hintShown;
        GuidedPracticeDirector director;
        TrainingExperience experience;
        Canvas canvas;
        CanvasGroup bar, chip;
        Text step, title, detail, clock, extra, hint;
        Image stripe;
        Vector3 position;
        float yaw, pitch, yawVelocity, pitchVelocity, shownAt = -1, hiddenAt = -100;
        bool placed, leftY;

        public bool Hidden { get; private set; }
        public bool Placed => placed;
        public bool Visible => canvas != null && canvas.gameObject.activeSelf && !Hidden && bar.alpha > .5f;
        public Vector3 Position => position;
        public string StepText => step == null ? "" : step.text;
        public string TitleText => title == null ? "" : title.text;
        public string DetailText => detail == null ? "" : detail.text;
        public string ExtraText => extra == null ? "" : extra.text;
        public string ClockText => clock == null ? "" : clock.text;

        public void Initialize(GuidedPracticeDirector owner)
        {
            director = owner;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var root = new GameObject("Guide HUD bar", typeof(RectTransform), typeof(Canvas));
            root.layer = 5; root.transform.SetParent(transform, false);
            canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = director.Viewer;
            canvas.sortingOrder = 40;
            var rect = (RectTransform)root.transform; rect.sizeDelta = new Vector2(Width, Height); rect.localScale = Vector3.one * Scale;
            var group = new GameObject("Bar", typeof(RectTransform), typeof(CanvasGroup)); group.layer = 5; group.transform.SetParent(root.transform, false);
            var groupRect = (RectTransform)group.transform; groupRect.anchorMin = Vector2.zero; groupRect.anchorMax = Vector2.one; groupRect.offsetMin = groupRect.offsetMax = Vector2.zero;
            bar = group.GetComponent<CanvasGroup>(); bar.interactable = false; bar.blocksRaycasts = false;
            Box(group.transform, "Bar background", 0, 0, Width, Height, new Color(.03f, .07f, .1f, .9f));
            stripe = Box(group.transform, "Bar stripe", 0, 0, 12, Height, new Color(.36f, .93f, .86f, 1));
            step = Label(group.transform, "Bar step", font, 30, 30, 12, 560, 40, TextAnchor.UpperLeft, new Color(.36f, .93f, .86f), FontStyle.Bold);
            clock = Label(group.transform, "Bar clock", font, 30, 640, 12, 240, 40, TextAnchor.UpperRight, new Color(.84f, .93f, .95f), FontStyle.Bold);
            title = Label(group.transform, "Bar title", font, 42, 30, 50, 850, 56, TextAnchor.UpperLeft, Color.white, FontStyle.Bold);
            title.resizeTextForBestFit = true; title.resizeTextMinSize = 30; title.resizeTextMaxSize = 42;
            detail = Label(group.transform, "Bar detail", font, 31, 30, 108, 850, 96, TextAnchor.UpperLeft, new Color(.88f, .95f, .97f), FontStyle.Normal);
            detail.resizeTextForBestFit = true; detail.resizeTextMinSize = 24; detail.resizeTextMaxSize = 31;
            extra = Label(group.transform, "Bar extra", font, 25, 30, 208, 700, 34, TextAnchor.UpperLeft, new Color(1f, .82f, .4f), FontStyle.Bold);
            hint = Label(group.transform, "Bar hint", font, 22, 700, 212, 180, 30, TextAnchor.UpperRight, new Color(.6f, .72f, .76f), FontStyle.Normal);
            var chipGroup = new GameObject("Chip", typeof(RectTransform), typeof(CanvasGroup)); chipGroup.layer = 5; chipGroup.transform.SetParent(root.transform, false);
            var chipRect = (RectTransform)chipGroup.transform; chipRect.anchorMin = chipRect.anchorMax = new Vector2(.5f, 0); chipRect.pivot = new Vector2(.5f, 0);
            chipRect.anchoredPosition = new Vector2(0, 20); chipRect.sizeDelta = new Vector2(380, 56);
            chip = chipGroup.GetComponent<CanvasGroup>(); chip.interactable = false; chip.blocksRaycasts = false; chip.alpha = 0;
            Box(chipGroup.transform, "Chip background", 0, 0, 380, 56, new Color(.03f, .07f, .1f, .82f));
            var chipText = Label(chipGroup.transform, "Chip text", font, 26, 10, 10, 360, 40, TextAnchor.MiddleCenter, new Color(.84f, .93f, .95f), FontStyle.Bold);
            chipText.text = "Y: mostrar la guía";
            UiOverlay.Apply(root);
            root.SetActive(false);
        }

        static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.layer = 5; go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(w, h);
            var image = go.GetComponent<Image>(); image.color = color; image.raycastTarget = false;
            return image;
        }

        static Text Label(Transform parent, string name, Font font, int fontSize, float x, float y, float w, float h, TextAnchor anchor, Color color, FontStyle style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.layer = 5; go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(w, h);
            var text = go.GetComponent<Text>(); text.font = font; text.fontSize = fontSize; text.fontStyle = style; text.color = color;
            text.alignment = anchor; text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>Muestra u oculta la barra (tecla Y del mando izquierdo).</summary>
        public void Toggle()
        {
            Hidden = !Hidden; hintShown = true;
            if (Hidden) hiddenAt = Time.unscaledTime;
        }

        /// <summary>Donde estan los avisos de estado: justo debajo de la barra, nunca encima del paciente.</summary>
        public Vector3 StatusPosition => canvas == null ? position : position - canvas.transform.up * .21f;

        void Update()
        {
            // Y del mando izquierdo: el mismo boton que antes recolocaba el panel.
            bool pressed = false;
            if (QuestLookSimulation.TryGetSecondaryButton(XRNode.LeftHand, out var simulated)) pressed = simulated;
            else pressed = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand).TryGetFeatureValue(CommonUsages.secondaryButton, out var real) && real;
            if (pressed && !leftY && director != null && director.Current != null) Toggle();
            leftY = pressed;
        }

        void LateUpdate()
        {
            var current = director == null ? null : director.Current;
            var viewer = director == null ? null : director.Viewer;
            if (experience == null) experience = FindFirstObjectByType<TrainingExperience>();
            bool show = current != null && viewer != null && experience != null && experience.Page == ExperiencePage.Training;
            if (!show) { if (canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false); placed = false; shownAt = -1; return; }
            if (shownAt < 0) shownAt = Time.unscaledTime;

            bool alert = current.Id == "prevent-rise";
            stripe.color = alert ? new Color(1f, .74f, .22f) : new Color(.36f, .93f, .86f);
            step.color = stripe.color;
            step.text = alert ? "ATENCIÓN · SEGURIDAD" : current.Id == "finish" ? "PRÁCTICA GUIADA" : "PASO " + director.StepNumber + " DE " + director.StepCount;
            title.text = current.Title ?? "";
            detail.text = current.Detail ?? "";
            clock.text = experience.HudClock();
            var control = experience.GuideControl();
            string status = experience.HudStatus(control == null ? null : control.name);
            extra.text = status;
            hint.text = !hintShown && Time.unscaledTime - shownAt < 30 ? "Y: ocultar" : "";

            // Seguimiento perezoso de la cabeza: solo el giro y la inclinacion, con amortiguado largo (sin saltos).
            var eye = viewer.transform.position;
            var forward = viewer.transform.forward;
            float headYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            float headPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y, -1, 1)) * Mathf.Rad2Deg, -20f, 60f);
            if (!placed) { yaw = headYaw; pitch = headPitch; yawVelocity = pitchVelocity = 0; }
            float dt = Time.unscaledDeltaTime;
            yaw = Mathf.SmoothDampAngle(yaw, headYaw, ref yawVelocity, .55f, 120f, dt);
            pitch = Mathf.SmoothDampAngle(pitch, headPitch, ref pitchVelocity, .7f, 80f, dt);
            // Arriba de la vista (como el objetivo en un juego): abajo va la conversacion y en el centro el paciente; asi no se tapan.
            var direction = Quaternion.Euler(Mathf.Max(pitch - Rise, -45f), yaw, 0) * Vector3.forward;
            position = eye + direction * Distance;
            placed = true;
            if (!canvas.gameObject.activeSelf) canvas.gameObject.SetActive(true);
            var cardTransform = canvas.transform;
            cardTransform.position = position;
            var flat = position - eye;
            cardTransform.rotation = Quaternion.LookRotation(flat, Vector3.up);

            float target = Hidden ? 0 : 1;
            bar.alpha = Mathf.MoveTowards(bar.alpha, target, dt * 5f);
            chip.alpha = Mathf.MoveTowards(chip.alpha, Hidden && Time.unscaledTime - hiddenAt < 6f ? 1 : 0, dt * 4f);
        }
    }
}
