using System.Linq;
using EmergencyVR.Dialogue;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using UnityEngine;
using UnityEngine.UI;

namespace EmergencyVR.UI
{
    public sealed partial class TrainingExperience
    {
        Canvas vrSubtitleCanvas;
        Text vrSubtitle;
        Image vrSubtitleBackground;
        bool suppressVrSubtitles;

        /// <summary>Muñeca izquierda (visor): solo cuatro botones grandes. Las preguntas y gestos van en burbujas junto al paciente.</summary>
        void DrawVrWrist()
        {
            Box(content, "Wrist panel", 0, 0, 420, 300, Background, true, true);
            WristButton("Pause training", "Pausa", 12, 12, () => Navigate(ExperiencePage.Pause), 0);
            WristButton("Finish training", "Finalizar", 216, 12, () => Navigate(ExperiencePage.Finish), 1);
            WristButton("Toggle guide", "Guía", 12, 156, () => guide?.GetComponent<GuideWorldCard>()?.Toggle(), 2);
            WristButton("Repeat instruction", "Repetir", 216, 156, () => guide?.GetComponent<GuideNarrator>()?.Repeat(), 3);
        }

        void WristButton(string name, string title, float x, float y, System.Action action, int icon)
        {
            var button = Button(content, name, title, x, y, 192, 132, action);
            var label = button.GetComponentInChildren<Text>(); label.rectTransform.anchoredPosition = new Vector2(10, -34); label.rectTransform.sizeDelta = new Vector2(172, 90); label.fontSize = 32;
            label.alignment = TextAnchor.LowerCenter;
            var tint = icon == 1 ? new Color(1f, .62f, .55f) : Accent;
            if (icon == 0) { Box(button.transform, "Icon bar", 70, 22, 18, 52, tint, true); Box(button.transform, "Icon bar", 104, 22, 18, 52, tint, true); }
            else
            {
                var glyph = Box(button.transform, "Icon glyph", 66, 18, 60, 60, tint, false);
                glyph.sprite = WristIcon(icon == 1 ? 0 : icon == 2 ? 1 : 2); glyph.type = Image.Type.Simple;
            }
        }

        readonly Sprite[] wristIcons = new Sprite[3];
        Texture2D[] wristIconTextures = new Texture2D[3];

        /// <summary>Iconos de la muñeca dibujados con formulas: bandera (finalizar), ojo (guia) y flecha circular (repetir).</summary>
        Sprite WristIcon(int kind)
        {
            if (wristIcons[kind] != null) return wristIcons[kind];
            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "VITAL VR wrist icon", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < 3; sy++) for (int sx = 0; sx < 3; sx++)
                    if (WristIconInside(kind, (x + (sx + .5f) / 3f - size * .5f) / (size * .46f), (y + (sy + .5f) / 3f - size * .5f) / (size * .46f))) hits++;
                pixels[y * size + x] = new Color(1, 1, 1, hits / 9f);
            }
            texture.SetPixels(pixels); texture.Apply();
            wristIconTextures[kind] = texture;
            return wristIcons[kind] = Sprite.Create(texture, new UnityEngine.Rect(0, 0, size, size), new Vector2(.5f, .5f), 100);
        }

        /// <summary>x e y normalizados (-1..1, y hacia arriba).</summary>
        static bool WristIconInside(int kind, float x, float y)
        {
            if (kind == 0) // bandera: asta y paño
                return (x > -.62f && x < -.46f && y > -.9f && y < .9f) || (x >= -.46f && x < .82f && y > .08f && y < .9f && y < .9f - Mathf.Max(0, x - .3f) * .9f);
            if (kind == 1) // ojo: contorno almendrado, iris y pupila
            {
                float outer = .62f * (1 - x * x / 1.0f), inner = .44f * (1 - x * x / .62f);
                bool lens = Mathf.Abs(x) < 1f && Mathf.Abs(y) < outer;
                bool hole = Mathf.Abs(x) < .78f && Mathf.Abs(y) < inner;
                return (lens && !hole) || x * x + y * y < .30f * .30f;
            }
            // repetir: arco de unos 300 grados con punta de flecha en sentido horario
            float r = Mathf.Sqrt(x * x + y * y), angle = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
            if (angle < 0) angle += 360;
            if (Mathf.Abs(r - .62f) < .13f && (angle < 20f || angle > 75f)) return true;
            float a = 75f * Mathf.Deg2Rad;
            var center = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * .62f; var tangent = new Vector2(Mathf.Sin(a), -Mathf.Cos(a)); var radial = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            var p = new Vector2(x, y) - center;
            float along = Vector2.Dot(p, tangent), across = Mathf.Abs(Vector2.Dot(p, radial));
            return along > -.02f && along < .42f && across < .30f * (1 - along / .42f) + .0f;
        }

        void DrawVrTraining()
        {
            if (!IsDesktop) { DrawVrWrist(); return; }
            Box(content, "Side consultation panel", 0, 0, 600, 900, Background, true, true);
            Label(content, "Session status", Review.Selected.medical?.patientIdentity?.displayName ?? "Entrenamiento", 26, 22, 548, 43, 34, Ink, true);
            var clock = Label(content, "Session clock", "", 26, 73, 548, 34, 26, Accent);
            Bind(clock, () => "Tiempo " + TimeLabel(Review.Manager.ElapsedSeconds) + " · panel de consulta");
            if (UsesObservedData)
            {
                VrSessionTab("Open actions", "Valorar", 26, 142, () => { ReleaseAssistance(); actionDrawer = !actionDrawer; dialogueDrawer = callDrawer = observedDrawer = false; redraw = true; });
                VrSessionTab("Open dialogue", "Hablar", 175, 128, () => { ReleaseAssistance(); dialogueDrawer = !dialogueDrawer; actionDrawer = callDrawer = observedDrawer = false; redraw = true; });
                VrSessionTab("Open help conversation", "Teléfono", 310, 151, () => { ReleaseAssistance(); callDrawer = !callDrawer; actionDrawer = dialogueDrawer = observedDrawer = false; redraw = true; });
                VrSessionTab("Toggle observations", "Ficha", 468, 106, () => { observedDrawer = !observedDrawer; actionDrawer = dialogueDrawer = callDrawer = false; redraw = true; });
                if (actionDrawer) DrawVrV2Actions();
                else if (dialogueDrawer) DrawVrIntentDialogue();
                else if (callDrawer) DrawVrPhone();
                else if (observedDrawer) DrawVrObservedHistory();
                else
                {
                    var title = Label(content, "Guide title", "", 26, 222, 548, 102, 34, Ink, true);
                    var detail = Label(content, "Consultation guidance", "", 26, 348, 548, 244, 29, Soft);
                    Bind(title, () => Review.Procedures.TrainingMode && guide?.Current != null ? GuideHeading(guide.Current) : "Observa y acompaña");
                    Bind(detail, () => Review.Procedures.TrainingMode && guide?.Current != null ? guide.Current.Detail :
                        "Las preguntas, valoraciones y llamadas están en las pestañas de arriba.");
                    if (Review.Procedures.TrainingMode)
                        Button(content, "Clinical guidance", "Pedir orientación", 26, 620, 548, 67, AskForGuidance);
                }
                if (guidanceDrawer) DrawVrGuidance();
                if (CaseBody != null)
                {
                    var prevent = Button(content, "Prevent rise attempt", "Pedir que espere con apoyo", 26, 714, 548, 59, () => CaseBody.PreventRiseAttempt(), true);
                    live.Add(() => prevent.gameObject.SetActive(CaseBody.CanPreventRise));
                    prevent.gameObject.SetActive(CaseBody.CanPreventRise);
                }
            }
            else
            {
                Button(content, "Open actions", "Acciones", 26, 119, 265, 61, () => { actionDrawer = !actionDrawer; patientDrawer = false; redraw = true; });
                Button(content, "Open patient", "Conversar", 307, 119, 267, 61, () => { patientDrawer = !patientDrawer; actionDrawer = false; redraw = true; });
                if (actionDrawer) DrawVrActions();
                else if (patientDrawer) DrawVrPatient();
                else
                {
                    var instructions = Label(content, "Consultation guidance", "", 26, 222, 548, 438, 30, Soft);
                    Bind(instructions, () => Review.Procedures.TrainingMode && guide?.Current != null
                        ? GuideHeading(guide.Current) + "\n\n" + guide.Current.Detail
                        : Review.Procedures.Choking.IsChokingCase
                        ? (showHints ? InteractionControlsHint() + "\n\n" : "") + (Review.Procedures.Choking.CanAct
                            ? Review.Procedures.Choking.Instructions : "Comprueba respuesta y respiración; registra tus decisiones en Acciones.")
                        : "Observa al paciente y utiliza el equipo.\n\nLas constantes se consultan en la pantalla de cada aparato después de medir.\n\nEste panel queda a tu lado para mantener la vista libre.");
                    var acquired = Label(content, "Acquired reading notice", "", 26, 683, 548, 80, 25, Accent);
                    Bind(acquired, () => readings.Count == 0 ? "Aún no has medido constantes." : "Lecturas disponibles en los instrumentos.");
                }
            }
            Button(content, "Pause training", "Pausa", 26, 810, 265, 65, () => Navigate(ExperiencePage.Pause));
            Button(content, "Finish training", "Finalizar", 307, 810, 267, 65, () => Navigate(ExperiencePage.Finish));
        }

        void VrSessionTab(string name, string title, float x, float width, System.Action action)
        {
            var button = Button(content, name, title, x, 119, width, 61, action);
            var label = button.GetComponentInChildren<Text>().rectTransform;
            label.anchoredPosition = new Vector2(10, 0);
            label.sizeDelta = new Vector2(width - 20, 61);
        }

        void DrawVrObservedHistory()
        {
            Label(content, "Observed heading", "INFORMACIÓN OBTENIDA", 26, 211, 548, 46, 28, Ink, true);
            var body = ScrollArea(26, 282, 548, 489, 489);
            var observations = Label(body, "Observed patient data", "", 0, 0, 494, 489, 28, Soft);
            Bind(observations, () =>
            {
                string text = ClinicalObservationText.Format(Review.Manager.MedicalSession.Observations);
                observations.text = text;
                float height = Mathf.Max(489, observations.preferredHeight + 20);
                observations.rectTransform.sizeDelta = new Vector2(494, height);
                ((RectTransform)body).sizeDelta = new Vector2(530, height);
                return text;
            });
        }

        void DrawVrGuidance()
        {
            Box(content, "Guidance panel", 20, 193, 560, 596, Background, true, true);
            Label(content, "Guidance title", "ORIENTACIÓN SOLICITADA", 36, 217, 524, 75, 29, Accent, true);
            var body = ScrollArea(36, 302, 524, 366, 366);
            var label = Label(body, "Guidance text", guidanceText, 0, 0, 470, 1000, 29, Soft);
            float height = Mathf.Max(366, label.preferredHeight + 16);
            label.rectTransform.sizeDelta = new Vector2(470, height); ((RectTransform)body).sizeDelta = new Vector2(506, height);
            Button(content, "Close guidance", "Continuar la práctica", 36, 700, 524, 64, () => { guidanceDrawer = false; redraw = true; });
        }

        void UpdateVrSubtitles()
        {
            bool visible = !suppressVrSubtitles && !IsDesktop && Page == ExperiencePage.Training && Review.Manager.IsRunning;
            if (!visible) { if (vrSubtitleCanvas != null) vrSubtitleCanvas.gameObject.SetActive(false); return; }
            if (vrSubtitleCanvas == null)
            {
                var root = new GameObject("Patient subtitles", typeof(RectTransform), typeof(Canvas)); root.layer = 5; root.transform.SetParent(transform, false);
                vrSubtitleCanvas = root.GetComponent<Canvas>(); vrSubtitleCanvas.renderMode = RenderMode.WorldSpace; vrSubtitleCanvas.worldCamera = viewer;
                var rect = (RectTransform)root.transform; rect.pivot = new Vector2(.5f, 1f); rect.sizeDelta = new Vector2(580, 111); rect.localScale = Vector3.one * .001f;
                vrSubtitleBackground = Box(root.transform, "Subtitle background", 0, 0, 580, 111, new Color(Background.r, Background.g, Background.b, .9f));
                vrSubtitle = Label(root.transform, "Patient subtitle", "", 14, 8, 552, 95, 24, Ink);
                vrSubtitle.verticalOverflow = VerticalWrapMode.Truncate;
                UiOverlay.Apply(root);
            }
            string text = DisplayClinicalText(Review.Manager.Feedback);
            // What the learner just observed with their hands (responds? breathes?) is read here, in the one subtitle strip.
            string observed = Review.Procedures != null && Review.Procedures.HandsOn != null ? Review.Procedures.HandsOn.ActiveObservation : null;
            if (Phone != null && Phone.InCall) text = Phone.Subtitle;
            else if (!string.IsNullOrEmpty(observed)) text = observed;
            else if (UsesObservedData && Review.Manager.Dialogue?.LastResponse != null)
                text = Review.Manager.Dialogue.LastResponse.subtitle ?? Review.Manager.Dialogue.LastResponse.text;
            else if (PatientConversation?.Lines.Length > 0) text = PatientConversation.Lines.Last().ToString();
            // El aviso inicial del motor no le dice nada al alumno: no se muestra. El resto de mensajes sale junto a la tarjeta.
            if (text == EmergencyVR.Medical.MedicalScenarioRuntime.InitialFeedback) text = "";
            text = (text ?? "").Replace('\n', ' ').Replace('\r', ' ');
            if (text.Length == 0) { vrSubtitleCanvas.gameObject.SetActive(false); return; }
            if (text.Length > 120) text = text.Substring(0, 117).TrimEnd() + "…";
            vrSubtitle.text = text;
            // Franja de dialogo fija en la vista, debajo de la barra de la guia: el subtitulo ocupa la parte alta y las burbujas van debajo.
            float boxHeight = Mathf.Clamp(vrSubtitle.preferredHeight + 18, 42, 111);
            ((RectTransform)vrSubtitleCanvas.transform).sizeDelta = new Vector2(580, boxHeight);
            vrSubtitleBackground.rectTransform.sizeDelta = new Vector2(580, boxHeight);
            vrSubtitle.rectTransform.sizeDelta = new Vector2(552, boxHeight - 14);
            vrSubtitleCanvas.transform.SetPositionAndRotation(StripTop, StripRotation);
            vrSubtitleCanvas.gameObject.SetActive(true);
        }

        void DrawVrTutorial()
        {
            var step = tutorial?.Step ?? XRIntroStep.Controls;
            Box(content, "Tutorial card", 36, 40, 928, 330, Background, true, true);
            Label(content, "Tutorial title", "TUS MANDOS · 1 MINUTO", 68, 58, 864, 52, 36, Ink, true);
            var remaining = Label(content, "Tutorial clock", "", 68, 112, 864, 40, 27, Accent);
            Bind(remaining, () => "Paso " + Mathf.Min(3, (int)(tutorial?.Step ?? XRIntroStep.Controls) + 1) + " de 3 · quedan " + Mathf.CeilToInt(tutorial?.RemainingSeconds ?? 0) + " s");
            Label(content, "Tutorial instruction", TutorialInstruction(step), 68, 158, 864, 200, 29, Ink);
            if (step == XRIntroStep.Controls)
                Button(content, "Tutorial target", "Entendido: aprieta aquí con el gatillo", 36, 392, 928, 84, () => tutorial?.ConfirmPointing(), true);
            Button(content, "Skip tutorial", "Saltar tutorial", 36, 738, 928, 83, () => tutorial?.Skip());
            Label(content, "Tutorial synthetic voice", "Puedes saltarlo cuando quieras · voz sintética", 36, 835, 928, 38, 25, Soft);
        }

        static string TutorialInstruction(XRIntroStep step) =>
            step == XRIntroStep.Controls ? "Gatillo: tocar y usar. Grip: agarrar. La barra de abajo te dice qué hacer; con Y la ocultas. Gira la muñeca izquierda para ver tus acciones." :
            step == XRIntroStep.Touch ? "Pon la mano sobre la esfera verde, delante de ti, y aprieta el gatillo." :
            "Mira hacia abajo. Pon las dos manos sobre la almohadilla, agarra con los dos grips y empuja hacia abajo.";
    }
}
