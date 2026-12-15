using System;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using EmergencyVR.Medical.Interaction;

namespace EmergencyVR.UI
{
    public enum XRIntroStep { Controls, Touch, Push, Complete }

    /// <summary>
    /// Tutorial de entrada de un minuto para el visor. Primero ensena los mandos (diagrama 3D con una etiqueta en cada
    /// control) y despues practica dos gestos reales que se usan en las pruebas: tocar un objetivo y apretar el gatillo,
    /// y agarrar con los dos grips y empujar hacia abajo. Cada paso se da por hecho solo con la lectura real de los mandos.
    /// Se puede saltar en cualquier momento y nunca da por practicado lo que el alumno no hizo.
    /// </summary>
    public sealed class XRIntroTutorial : MonoBehaviour
    {
        public const float DurationSeconds = 60;
        public const float TouchRadius = .12f, PushRadius = .22f, PushDepth = .045f;
        public XRIntroStep Step { get; private set; }
        public float RemainingSeconds => Mathf.Max(0, DurationSeconds - (Time.unscaledTime - started));
        /// <summary>El alumno vio los mandos y confirmo con el gatillo sobre el boton.</summary>
        public bool Pointed { get; private set; }
        public bool Touched { get; private set; }
        public bool Pushed { get; private set; }
        /// <summary>Se pulso B o Y durante el tutorial (recolocar el panel).</summary>
        public bool Recentered { get; private set; }
        public bool Skipped { get; private set; }
        public bool TimedOut { get; private set; }
        public Transform TouchTarget { get; private set; }
        public Transform PushTarget { get; private set; }
        public ControllerDiagram Diagram { get; private set; }
        public event Action Changed;
        public event Action Finished;
        XROrigin origin;
        GameObject props;
        Material touchMaterial, padMaterial;
        float started, pushStartY;
        bool ready, pushing;

        public void Initialize(XROrigin rig, Camera view)
        {
            if (rig == null || view == null) throw new ArgumentNullException(nameof(rig));
            origin = rig;
            started = Time.unscaledTime;
            var forward = Vector3.ProjectOnPlane(view.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f) forward = Vector3.forward;
            var right = Vector3.Cross(Vector3.up, forward);
            var eye = view.transform.position;
            props = new GameObject("VITAL control tutorial objects"); props.transform.SetParent(transform, false);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            touchMaterial = new Material(shader); touchMaterial.SetColor("_BaseColor", new Color(.1f, .75f, .65f));
            padMaterial = new Material(shader); padMaterial.SetColor("_BaseColor", new Color(.08f, .16f, .2f));
            TouchTarget = Primitive("Tutorial touch target", PrimitiveType.Sphere, eye + forward * .62f + right * .16f - Vector3.up * .36f, Vector3.one * .11f, touchMaterial);
            PushTarget = Primitive("Tutorial push pad", PrimitiveType.Cylinder, eye + forward * .55f - Vector3.up * .55f, new Vector3(.34f, .03f, .34f), padMaterial);
            TouchTarget.gameObject.SetActive(false); PushTarget.gameObject.SetActive(false);
            Diagram = ControllerDiagram.Create(props.transform, view, eye + forward * 1.2f - Vector3.up * .08f, -forward);
            ready = true; Changed?.Invoke();
        }

        Transform Primitive(string name, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(type); go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(props.transform, true); go.transform.position = position; go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go.transform;
        }

        /// <summary>El boton del paso de los mandos: se acciona con el gatillo.</summary>
        public void ConfirmPointing()
        {
            if (!ready || Step != XRIntroStep.Controls) return;
            Pointed = true; Advance(XRIntroStep.Touch);
        }

        /// <summary>B o Y: el panel se recoloca delante del alumno. Solo se anota; no avanza ningun paso.</summary>
        public void ConfirmRecenter()
        {
            if (!ready) return;
            Recentered = true;
        }

        public void Skip() => Finish(true, false);

        void Advance(XRIntroStep next)
        {
            Step = next; pushing = false;
            MedicalHaptics.Pulse(.35f, .09f, "TutorialStep");
            if (Diagram != null) Diagram.gameObject.SetActive(next == XRIntroStep.Controls);
            TouchTarget.gameObject.SetActive(next == XRIntroStep.Touch);
            PushTarget.gameObject.SetActive(next == XRIntroStep.Push);
            Changed?.Invoke();
            if (next == XRIntroStep.Complete) Finish(false, false);
        }

        void Update()
        {
            if (!ready) return;
            if (RemainingSeconds <= 0) { Finish(false, true); return; }
            float pulse = .5f + .5f * Mathf.Sin(Time.unscaledTime * 5f);
            if (Step == XRIntroStep.Touch)
            {
                TouchTarget.localScale = Vector3.one * (.11f + .02f * pulse);
                touchMaterial.SetColor("_BaseColor", Color.Lerp(new Color(.1f, .6f, .55f), new Color(.5f, 1f, .9f), pulse));
                foreach (var node in new[] { XRNode.LeftHand, XRNode.RightHand })
                {
                    if (!GuideInput.TryHand(origin, node, out var hand)) continue;
                    GuideInput.TriggerGrip(node, out var trigger, out _);
                    if (trigger > .6f && Vector3.Distance(hand, TouchTarget.position) < TouchRadius)
                    { Touched = true; Advance(XRIntroStep.Push); return; }
                }
            }
            else if (Step == XRIntroStep.Push)
            {
                padMaterial.SetColor("_BaseColor", Color.Lerp(new Color(.08f, .16f, .2f), new Color(.1f, .6f, .55f), pulse * .6f));
                UpdatePush();
            }
        }

        void UpdatePush()
        {
            bool both = GuideInput.TryHand(origin, XRNode.LeftHand, out var left) & GuideInput.TryHand(origin, XRNode.RightHand, out var right);
            GuideInput.TriggerGrip(XRNode.LeftHand, out _, out var leftGrip);
            GuideInput.TriggerGrip(XRNode.RightHand, out _, out var rightGrip);
            var centre = PushTarget.position;
            var middle = (left + right) * .5f;
            var flat = middle - centre; float dy = flat.y; flat.y = 0;
            bool placed = both && leftGrip > .5f && rightGrip > .5f && flat.magnitude < PushRadius && dy > -.06f && dy < .3f;
            if (!placed) { pushing = false; return; }
            if (!pushing) { pushing = true; pushStartY = middle.y; return; }
            pushStartY = Mathf.Max(pushStartY, middle.y);
            if (pushStartY - middle.y >= PushDepth) { Pushed = true; Advance(XRIntroStep.Complete); }
        }

        void Finish(bool skipped, bool timeout)
        {
            if (!ready) return;
            Skipped = skipped; TimedOut = timeout; Step = XRIntroStep.Complete; ready = false;
            // Skip or timeout never invent completion of gestures the learner did not demonstrate.
            if (props != null) props.SetActive(false);
            Changed?.Invoke(); Finished?.Invoke();
        }

        void OnDestroy()
        {
            if (props != null) Destroy(props);
            if (touchMaterial != null) Destroy(touchMaterial);
            if (padMaterial != null) Destroy(padMaterial);
        }
    }
}
