using System.Collections.Generic;
using UnityEngine;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Comprobacion de comodidad del visor: cada lienzo de interfaz visible debe quedar a 0,7 m o mas del ojo y ocupar
    /// menos de 40 grados en horizontal. La usan el piloto automatico y las pruebas de PlayMode. El panel de la muñeca
    /// queda fuera porque va pegado a la mano (se ve solo al girarla, como un reloj).
    /// </summary>
    public sealed partial class TrainingExperience
    {
        public const float UiMinDistance = .7f, UiMaxHorizontalDegrees = 40f;

        /// <summary>Devuelve una descripcion por cada lienzo visible que no cumple; la lista vacia es correcto.</summary>
        public List<string> UiComfortProblems()
        {
            var problems = new List<string>();
            if (IsDesktop || viewer == null) return problems;
            var eye = viewer.transform.position;
            var seen = new HashSet<Canvas>();
            void Scan(Component owner)
            {
                if (owner == null) return;
                foreach (var c in owner.GetComponentsInChildren<Canvas>(false))
                {
                    if (c.renderMode != RenderMode.WorldSpace || !seen.Add(c) || c.isRootCanvas == false) continue;
                    if (c == canvas && (WristPanelActive || Page != ExperiencePage.Training)) continue; // menus de pagina completa (1,3 m a 1,6 m) quedan fuera
                    if (!c.gameObject.activeInHierarchy || !HasVisibleGraphics(c)) continue;
                    var rect = (RectTransform)c.transform;
                    var corners = new Vector3[4]; rect.GetWorldCorners(corners);
                    var center = (corners[0] + corners[2]) * .5f;
                    // Solo cuenta lo que el alumno puede ver: un lienzo detras de la cabeza o fuera del campo de vision no molesta.
                    if (Vector3.Angle(viewer.transform.forward, center - eye) > 75f) continue;
                    float distance = Vector3.Distance(eye, center);
                    float width = Vector3.Distance(corners[0], corners[3]);
                    float degrees = 2f * Mathf.Atan(width * .5f / Mathf.Max(.01f, distance)) * Mathf.Rad2Deg;
                    float nearest = float.MaxValue;
                    foreach (var corner in corners) nearest = Mathf.Min(nearest, Vector3.Distance(eye, corner));
                    if (distance < UiMinDistance || nearest < UiMinDistance * .6f)
                        problems.Add(c.name + " esta a " + distance.ToString("0.00") + " m del ojo (minimo " + UiMinDistance + ")");
                    if (degrees > UiMaxHorizontalDegrees)
                        problems.Add(c.name + " ocupa " + degrees.ToString("0") + " grados en horizontal (maximo " + UiMaxHorizontalDegrees + ")");
                }
            }
            Scan(this); Scan(guide); if (tutorial != null) Scan(tutorial.Diagram);
            return problems;
        }

        static bool HasVisibleGraphics(Canvas c)
        {
            var groups = c.GetComponentsInChildren<CanvasGroup>(false);
            foreach (var g in groups) if (g.alpha <= .05f && g.gameObject == c.gameObject) return false;
            var graphics = c.GetComponentsInChildren<UnityEngine.UI.Graphic>(false);
            foreach (var graphic in graphics)
            {
                if (!graphic.enabled || graphic.canvasRenderer.cull || graphic.color.a <= .05f) continue;
                float alpha = 1; for (var t = graphic.transform; t != null && t != c.transform.parent; t = t.parent)
                { var g = t.GetComponent<CanvasGroup>(); if (g != null) alpha *= g.alpha; }
                if (alpha > .05f) return true;
            }
            return false;
        }
    }
}
