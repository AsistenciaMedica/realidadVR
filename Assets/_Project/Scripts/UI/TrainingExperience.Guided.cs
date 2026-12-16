using System;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace EmergencyVR.UI
{
    public sealed partial class TrainingExperience
    {
        GuidedPracticeDirector guide;
        Outline guideOutline;
        bool assistKeyHeld;

        /// <summary>Desktop: hold F beside Daniel to lower him (or recover support); releasing pauses the movement.</summary>
        void UpdateAssistKey()
        {
            var body = CaseBody;
            bool held = IsDesktop && Page == ExperiencePage.Training && Keyboard.current != null && Keyboard.current.fKey.isPressed &&
                body != null && body.IsActive && !body.IsAttemptingRise;
            if (held == assistKeyHeld) return;
            assistKeyHeld = held;
            if (body == null) return;
            if (held && !body.IsAssisting && !body.BeginAssistance()) { nextRefresh = 0; return; }
            body.SetSupportHeld(held);
        }

        /// <summary>Large progress bar while an assisted transition is running.</summary>
        void DrawAssistProgress()
        {
            var panel = Box(content, "Assist progress panel", 470, 560, 500, 110, Background, true, false);
            var title = Label(content, "Assist progress title", "", 494, 574, 452, 30, 20, Ink, true);
            var track = Box(content, "Assist progress track", 494, 612, 452, 18, Raised, true, false);
            var fill = Box(content, "Assist progress fill", 494, 612, 452, 18, Accent, true, false);
            var hint = Label(content, "Assist progress hint", "", 494, 636, 452, 26, 16, Soft);
            live.Add(() =>
            {
                var body = CaseBody;
                bool visible = body != null && body.IsAssisting;
                foreach (var part in new Graphic[] { panel, title, track, fill, hint }) part.gameObject.SetActive(visible);
                if (!visible) return;
                float progress = Mathf.Clamp01(body.Progress);
                fill.rectTransform.sizeDelta = new Vector2(Mathf.Max(18, 452 * progress), 18);
                title.text = (body.IsStanding ? "Recuperando el apoyo" : body.IsReturning ? "Volviendo al banco" : "Ayudando a Daniel a tumbarse") +
                    " · " + Mathf.RoundToInt(progress * 100) + " %";
                hint.text = IsDesktop ? "Mantén pulsada F. Si la sueltas, el movimiento se detiene." : "Mantén pulsado el botón de asistencia.";
            });
        }

        void CreateGuide()
        {
            guide = gameObject.AddComponent<GuidedPracticeDirector>();
            guide.Initialize(Review, viewer, !IsDesktop);
        }

        /// <summary>Step card for guided practice; evaluation never draws it.</summary>
        void DrawGuideCard()
        {
            if (guide == null || !Review.Procedures.TrainingMode) return;
            var card = Box(content, "Guide card", 940, 191, 478, 190, Background, true, false);
            var stripe = Box(content, "Guide stripe", 940, 191, 8, 190, Accent, false);
            var step = Label(content, "Guide step", "", 966, 205, 430, 26, 17, Accent, true);
            var title = Label(content, "Guide title", "", 966, 233, 430, 38, 25, Ink, true);
            var detail = Label(content, "Guide detail", "", 966, 276, 430, 100, 18, Soft);
            live.Add(() =>
            {
                var current = guide.Current;
                bool visible = current != null && !observedDrawer && !guidanceDrawer;
                card.gameObject.SetActive(visible); stripe.gameObject.SetActive(visible);
                step.gameObject.SetActive(visible); title.gameObject.SetActive(visible); detail.gameObject.SetActive(visible);
                if (!visible) return;
                bool alert = current.Id == "prevent-rise";
                stripe.color = alert ? Amber : Accent;
                step.color = alert ? Amber : Accent;
                step.text = alert ? "ATENCIÓN · SEGURIDAD" : current.Id == "finish" ? "PRÁCTICA GUIADA" : $"PASO {guide.StepNumber} DE {guide.StepCount}";
                title.text = current.Title;
                detail.text = current.Detail;
            });
        }

        Button FindGuideButton(string name)
        {
            var found = Find(pageRoot.transform, name);
            if (found == null && bubbleRoot != null) found = Find(bubbleRoot, name);
            if (found == null || !found.gameObject.activeInHierarchy) return null;
            var button = found.GetComponent<Button>();
            return button != null && button.interactable ? button : null;
        }

        /// <summary>The control the current guide step points to: the action button, or the tab / page arrow that leads to it.</summary>
        public Button GuideControl()
        {
            var current = guide == null || Page != ExperiencePage.Training ? null : guide.Current;
            return current == null ? null : ControlPath(current.Controls);
        }

        /// <summary>Tiempo del caso (mm:ss) para la barra de la guia.</summary>
        public string HudClock()
        {
            int seconds = Mathf.Max(0, (int)Review.Manager.ElapsedSeconds);
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }

        /// <summary>Linea de estado de la barra: pista de la muñeca, ritmo y compresiones de la RCP y constantes medidas.</summary>
        public string HudStatus(string controlName)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (controlName == "Pause training" || controlName == "Finish training") parts.Add("Gira la muñeca izquierda: botón resaltado");
            else if (controlName != null) parts.Add("Elige la respuesta resaltada");
            var cpr = Review.Procedures == null ? null : Review.Procedures.CPR;
            if (cpr != null && cpr.RecentlyCompressing)
            {
                var metrics = cpr.Metrics;
                parts.Add("RCP: " + metrics.compressions + " compresiones" + (metrics.meanRatePerMinute > 1 ? " · " + metrics.meanRatePerMinute.ToString("0") + "/min" : ""));
            }
            else
            {
                string spo2 = MonitorValue("spo2"), bp = MonitorValue("bp");
                if (spo2 != "—" && spo2 != "Sin lectura") parts.Add("SpO2 " + spo2);
                if (bp != "—" && bp != "Sin lectura") parts.Add("Tensión " + bp);
                if (readings.TryGetValue(MedicalToolKind.Oximeter, out var oximeter) && oximeter.Patient.circulation != "pulseless")
                    parts.Add("Pulso " + oximeter.Patient.heartRate.ToString("0"));
            }
            return string.Join("  ·  ", parts);
        }
        /// <summary>The guided practice director (headset and PC); null before the case flow exists.</summary>
        public GuidedPracticeDirector Guide => guide;

        /// <summary>First reachable control of a path such as {"Action X", "Open actions"}: the button itself or the tab / arrow that leads to it.</summary>
        public Button ControlPath(string[] names)
        {
            if (names == null || pageRoot == null) return null;
            foreach (var name in names)
            {
                // With the actions drawer already open the tab must not be pointed at (it would close the drawer).
                if (name == "Open actions" && actionDrawer) continue;
                var button = FindGuideButton(name);
                if (button != null) return button;
                if (actionDrawer && name.StartsWith("Action "))
                {
                    int index = Array.IndexOf(Review.ActionIds, name.Substring("Action ".Length));
                    if (index < 0) continue;
                    var arrow = FindGuideButton(index / 5 > actionPage ? "Next actions" : "Previous actions");
                    if (arrow != null) return arrow;
                }
            }
            return null;
        }

        /// <summary>Text of the step in the headset side panel: number, title and instruction.</summary>
        string GuideHeading(GuidedPracticeDirector.Step step)
        {
            if (step.Id == "prevent-rise") return "ATENCIÓN\n" + step.Title;
            if (step.Id == "finish") return step.Title;
            return "Paso " + guide.StepNumber + " de " + guide.StepCount + "\n" + step.Title;
        }

        /// <summary>Pulses an outline on the one control the current step needs.</summary>
        void UpdateGuideHighlight()
        {
            var current = guide == null || Page != ExperiencePage.Training ? null : guide.Current;
            Button target = current == null ? null : GuideControl();
            if (guideOutline != null && (target == null || guideOutline.gameObject != target.gameObject))
            { Destroy(guideOutline); guideOutline = null; }
            if (target == null) return;
            if (guideOutline == null)
            {
                guideOutline = target.gameObject.AddComponent<Outline>();
                guideOutline.useGraphicAlpha = false;
            }
            float pulse = .5f + Mathf.Sin(Time.unscaledTime * 5) * .5f;
            guideOutline.effectColor = Color.Lerp(new Color(Accent.r, Accent.g, Accent.b, .35f), new Color(1, 1, 1, 1), pulse * .6f);
            guideOutline.effectDistance = Vector2.one * Mathf.Lerp(3, 6, pulse);
        }

        static Transform Find(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child;
                var nested = Find(child, name);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
