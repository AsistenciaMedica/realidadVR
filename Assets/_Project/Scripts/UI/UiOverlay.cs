using UnityEngine;
using UnityEngine.UI;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Dibuja la interfaz fija en la vista (barra de la guia, subtitulos, burbujas) siempre encima del mundo: sin esto el cuerpo del
    /// paciente, cuando el alumno esta cerca, tapa parte del texto. Usa Resources/Visual/UIOverlay (UI sin prueba de profundidad).
    /// </summary>
    public static class UiOverlay
    {
        static Material material;

        public static void Apply(GameObject root)
        {
            if (material == null)
            {
                var shader = Resources.Load<Shader>("Visual/UIOverlay");
                if (shader == null) return; // sin el shader se queda el material normal
                material = new Material(shader) { name = "VITAL VR UI overlay" };
            }
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.material = material;
        }
    }
}
