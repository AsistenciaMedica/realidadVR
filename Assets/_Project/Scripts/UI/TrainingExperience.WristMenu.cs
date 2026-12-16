using EmergencyVR.Desktop;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Menu de acciones en la muñeca izquierda (visor). Durante la partida el panel de acciones ya no flota ni se
    /// desliza por el mundo: aparece sobre el dorso de la mano izquierda cuando el alumno gira la muñeca hacia la
    /// cara, como al mirar el reloj, y desaparece al bajarla. Sus botones (Hablar, Llamar al 112, Información
    /// obtenida, Acciones, Pausa y Finalizar) se pulsan con el dedo o con el rayo de la mano derecha. Si el mando
    /// izquierdo no esta localizado, el panel se queda quieto al lado del alumno y visible.
    /// La guia va en la barra fija de GuideWorldCard (Y la oculta).
    /// </summary>
    public sealed partial class TrainingExperience
    {
        const float WristPanelWidth = .21f, WristLookAngle = 55f, WristMaxDistance = .65f;
        CanvasGroup wristGroup;
        XROrigin wristOrigin;
        float wristAlpha = 1, wristLookupAt, wristLastLook = -10;
        bool wristFollowing;
        Vector3 wristPosition;
        Quaternion wristRotation = Quaternion.identity;

        /// <summary>True while the Quest training panel is attached to the left wrist.</summary>
        public bool WristPanelActive => wristFollowing;
        /// <summary>True while the wrist panel is actually visible to the learner.</summary>
        public bool WristPanelShown => wristFollowing && wristAlpha > .6f;
        /// <summary>True when the panel is worn on the wrist (every headset session).</summary>
        public bool UsesWristPanel => !IsDesktop;

        /// <summary>Is the left wrist turned towards the face (back of the hand / controller top towards the eyes)?</summary>
        public static bool WristRaised(Vector3 head, Vector3 headForward, Vector3 hand, Quaternion handRotation)
        {
            var toHand = hand - head;
            if (toHand.magnitude > WristMaxDistance || Vector3.Angle(headForward, toHand) > WristLookAngle) return false;
            // A deliberate "look at the watch": the hand raised in front of the chest with the back of the controller towards
            // the eyes. Hands resting low or reaching for the patient must not pop the panel open (it flickered at rest).
            if (head.y - hand.y > .45f) return false;
            return Vector3.Dot(handRotation * Vector3.up, (head - hand).normalized) > .7f;
        }

        void UpdateWristMenu()
        {
            if (IsDesktop || surface == null || viewer == null) return;
            if (wristGroup == null)
            {
                wristGroup = surface.GetComponent<CanvasGroup>();
                if (wristGroup == null) wristGroup = surface.gameObject.AddComponent<CanvasGroup>();
            }
            Vector3 hand = default; Quaternion handRotation = Quaternion.identity;
            bool wanted = UsesSidePanel && TryLeftHand(out hand, out handRotation);
            if (!wanted)
            {
                if (wristFollowing) { wristFollowing = false; Recenter(); }
                SetWristVisibility(1);
                return;
            }

            var head = viewer.transform.position;
            // Entering training: show the panel for a few seconds so the learner learns where it is.
            if (!wristFollowing) wristLastLook = Time.unscaledTime + 1.2f;
            // Hands on the patient (CPR on the sternum, choking manoeuvre) turn the wrist towards the eyes without meaning to
            // open the menu: it would pop up upside down over the chest.
            var procedures = Review != null ? Review.Procedures : null;
            bool handsBusy = procedures != null && (procedures.CPR != null && (procedures.CPR.Touching || procedures.CPR.RecentlyCompressing) ||
                procedures.Choking != null && procedures.Choking.HasContact);
            if (handsBusy) wristLastLook = -10f;
            else if (WristRaised(head, viewer.transform.forward, hand, handRotation)) wristLastLook = Time.unscaledTime;
            // A short grace period keeps it up while the other hand reaches for a button.
            bool show = Time.unscaledTime - wristLastLook < .9f;
            wristAlpha = Mathf.MoveTowards(wristAlpha, show ? 1 : 0, Time.unscaledDeltaTime * 6f);
            SetWristVisibility(wristAlpha);

            // The panel floats above the back of the left hand and faces the eyes. Small smoothing only against tracking jitter.
            surface.sizeDelta = VrPageSize;
            surface.localScale = Vector3.one * (WristPanelWidth / surface.sizeDelta.x);
            float height = surface.sizeDelta.y * surface.localScale.y;
            var target = hand + Vector3.up * (height * .5f + .07f) + (head - hand).normalized * .03f;
            float follow = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
            wristPosition = wristFollowing ? Vector3.Lerp(wristPosition, target, follow) : target;
            var away = wristPosition - head;
            var facing = away.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(away.normalized, Vector3.up) : wristRotation;
            wristRotation = wristFollowing ? Quaternion.Slerp(wristRotation, facing, follow) : facing;
            wristFollowing = true;
            surface.position = wristPosition;
            surface.rotation = wristRotation;
        }

        void SetWristVisibility(float alpha)
        {
            if (wristGroup == null) return;
            wristGroup.alpha = alpha;
            bool usable = alpha > .6f;
            wristGroup.interactable = usable;
            wristGroup.blocksRaycasts = usable;
        }

        bool TryLeftHand(out Vector3 position, out Quaternion rotation)
        {
            if (QuestLookSimulation.TryGetControllerPose(XRNode.LeftHand, out position, out rotation, out var simulatedTracked))
                return simulatedTracked;
            position = default; rotation = Quaternion.identity;
            if (Time.unscaledTime >= wristLookupAt && wristOrigin == null)
            {
                wristOrigin = FindFirstObjectByType<XROrigin>();
                wristLookupAt = Time.unscaledTime + 1;
            }
            if (wristOrigin == null) return false;
            var device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (!device.isValid || !device.TryGetFeatureValue(CommonUsages.devicePosition, out var local) ||
                !device.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) || !tracked) return false;
            device.TryGetFeatureValue(CommonUsages.deviceRotation, out var localRotation);
            var frame = wristOrigin.CameraFloorOffsetObject != null ? wristOrigin.CameraFloorOffsetObject.transform : wristOrigin.transform;
            position = frame.TransformPoint(local);
            rotation = frame.rotation * localRotation;
            return true;
        }
    }
}
