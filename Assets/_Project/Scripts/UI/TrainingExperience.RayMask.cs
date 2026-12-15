using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Los menus de pagina completa (pausa, finalizar, resultados, tutorial) salen a 1,6 m delante del alumno. Con el paciente cerca,
    /// su cuerpo quedaba entre la mano y el menu y el rayo se detenia en el cuerpo: el boton no se podia pulsar (Reanudar, Confirmar).
    /// Mientras hay un menu de pagina el rayo de la interfaz solo mira la capa UI; en la partida vuelve a su mascara original.
    /// </summary>
    public sealed partial class TrainingExperience
    {
        readonly Dictionary<CurveInteractionCaster, LayerMask> rayMasks = new Dictionary<CurveInteractionCaster, LayerMask>();
        bool rayMaskMenu;
        float rayMaskCheckAt;

        void UpdateInterfaceRayMask()
        {
            if (IsDesktop || Time.unscaledTime < rayMaskCheckAt) return;
            rayMaskCheckAt = Time.unscaledTime + .5f;
            bool menu = Page != ExperiencePage.Training;
            foreach (var interactor in FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None))
            {
                if (!interactor.enableUIInteraction || !(interactor.farInteractionCaster is CurveInteractionCaster caster)) continue;
                if (!rayMasks.ContainsKey(caster)) rayMasks[caster] = caster.raycastMask;
                caster.raycastMask = menu ? (LayerMask)(1 << 5) : rayMasks[caster];
            }
            rayMaskMenu = menu;
        }
    }
}
