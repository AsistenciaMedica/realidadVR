using System.Collections;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace EmergencyVR.Medical.Interaction
{
    public enum MedicalToolKind { AED, RightPad, LeftPad, BloodPressure, Oximeter, Glucose, Phone, AutoInjector, Bandage, Stethoscope }

    public sealed class MedicalPhysicalTool : MonoBehaviour
    {
        MedicalProcedureRig rig;
        Rigidbody body;
        XRGrabInteractable grab;
        Transform originalParent;
        Vector3 originalPosition;
        Quaternion originalRotation;
        bool attached, prepared, reading, resetting;
        XRNode? feedbackHand;
        public MedicalToolKind Kind { get; private set; }
        public TextMesh Display;
        /// <summary>True when the instrument uses the modelled kit: it then rests anatomically on the patient.</summary>
        public bool Modelled;
        /// <summary>Local rotation of the "Screen" child (the oximeter's upper jaw) when the clip is open.</summary>
        public Quaternion ClipOpen = Quaternion.Euler(0, 0, 15);
        /// <summary>Clip rotation while it grips the finger.</summary>
        public Quaternion ClipOnFinger = Quaternion.identity;
        GameObject wrappedCuff; LineRenderer cuffTube; Transform foldedCuff; bool restsOnSurface;
        Vector3 restPosition; Quaternion restRotation; float cuffScale = 1;
        static readonly RaycastHit[] surfaceHits = new RaycastHit[12];
        public bool IsAttached => attached;
        public bool CanBeGrabbed => !resetting && !IsStowed && !IsCarried && rig!=null && rig.AllowsEquipment(Kind) && (!attached || !IsPad);
        /// <summary>AED pads kept inside the closed AED: invisible and out of reach until it is opened.</summary>
        public bool IsStowed { get; private set; }
        /// <summary>Carried by a character (the witness bringing the AED): not grabbable meanwhile.</summary>
        public bool IsCarried { get; private set; }
        /// <summary>Height of the surface the AED was last set down on; NaN while stored, held or carried.</summary>
        public float RestSurfaceY { get; private set; } = float.NaN;
        /// <summary>Distance from the AED origin to its sole (modelled and primitive shells are both 12 cm tall).</summary>
        public const float AEDSoleOffset = .06f;
        public bool IsPad => Kind == MedicalToolKind.RightPad || Kind == MedicalToolKind.LeftPad;
        /// <summary>Clip opened, strip loaded, cuff ready or pad liner removed.</summary>
        public bool IsPrepared => prepared;
        /// <summary>Held by a VR hand or by the Windows controller.</summary>
        public bool IsHeld => (grab != null && grab.isSelected) || heldOnDesktop;
        bool heldOnDesktop;
        /// <summary>Where this instrument attaches on the patient; null for the AED body and the phone.</summary>
        public Transform PlacementTarget
        {
            get
            {
                if (rig == null || rig.Visuals == null) return null;
                switch (Kind)
                {
                    case MedicalToolKind.RightPad: return rig.Visuals.AedRightPadAnchor;
                    case MedicalToolKind.LeftPad: return rig.Visuals.AedLeftPadAnchor;
                    case MedicalToolKind.BloodPressure: return rig.Visuals.UpperArmAnchor;
                    case MedicalToolKind.AutoInjector: return rig.Visuals.ThighAnchor;
                    case MedicalToolKind.Bandage: return rig.Visuals.WoundAnchor;
                    case MedicalToolKind.Oximeter: case MedicalToolKind.Glucose: return rig.Visuals.FingerAnchor;
                    case MedicalToolKind.Stethoscope: return rig.Visuals.ChestAnchor;
                    default: return null;
                }
            }
        }
        /// <summary>Release distance within which the instrument attaches to <see cref="PlacementTarget"/>.</summary>
        public float PlacementRadius => Kind == MedicalToolKind.Stethoscope ? .15f : IsPad && rig != null && rig.Settings != null ? (float)rig.Settings.padSnapDistance : .18f;

        public void Initialize(MedicalProcedureRig rig, MedicalToolKind kind)
        {
            this.rig = rig; Kind = kind;
            body = GetComponent<Rigidbody>(); grab = GetComponent<XRGrabInteractable>();
            originalParent = transform.parent; originalPosition = transform.localPosition; originalRotation = transform.localRotation;
            grab.selectEntered.AddListener(args =>
            {
                feedbackHand = args.interactorObject.handedness == InteractorHandedness.Left ? XRNode.LeftHand :
                    args.interactorObject.handedness == InteractorHandedness.Right ? XRNode.RightHand : (XRNode?)null;
                OnGrabbed();
            });
            grab.selectExited.AddListener(_ => OnReleased());
            grab.activated.AddListener(_ => Use());
            body.isKinematic = true; body.useGravity = false;
        }

        public void OnGrabbed()
        {
            if (!CanBeGrabbed) return;
            // Measurements can be removed and acquired again; attached AED pads remain connected for the attempt.
            StopAllCoroutines(); reading = false; heldOnDesktop = true;
            if (attached)
            {
                attached = false; prepared = false;
                transform.SetParent(originalParent, true);
                ReleaseCuff();
                if (Display != null) Display.text = "--";
            }
            body.isKinematic = true; body.useGravity = false;
            // Picking up a measuring instrument already prepares it (clip open, strip loaded, cuff ready): in VR
            // there is no obvious extra "use" step, and a professional does it while reaching for the patient.
            if (Kind == MedicalToolKind.BloodPressure || Kind == MedicalToolKind.Oximeter || Kind == MedicalToolKind.Glucose)
            {
                prepared = true;
                var screen = transform.Find("Screen");
                if (screen != null && Kind == MedicalToolKind.Oximeter) screen.localRotation = ClipOpen;
                if (Display != null && Kind == MedicalToolKind.Glucose) Display.text = "TIRA\nPREPARADA";
                rig.Hint = "Lleva el instrumento a la zona marcada en el paciente y suéltalo allí.";
            }
            FeedbackPulse(.1f, .03f, "Grab");
            if (Kind == MedicalToolKind.AED) rig.AED.Grabbed();
        }

        public void Use()
        {
            if (resetting || rig.Manager == null || !rig.Manager.AcceptsInput || rig.Manager.MedicalSession == null || !rig.AllowsEquipment(Kind)) return;
            if (Kind == MedicalToolKind.AED) { rig.AED.Use(); return; }
            if (IsPad)
            {
                if (attached) return;
                prepared = rig.AED.Peel(Kind == MedicalToolKind.RightPad);
                var backing = transform.Find("Peel backing");
                if (backing != null && prepared) backing.gameObject.SetActive(false);
                return;
            }
            if (Kind == MedicalToolKind.Phone)
            {
                if(rig.Manager.MedicalSession.Capabilities.usesObservedPatientData)
                {
                    var help=rig.Review.GetComponent<EmergencyVR.Dialogue.ClinicalHelpController>();
                    if(help!=null&&help.RequestCall(false))
                    {
                        if(Display!=null) Display.text="112\nSIMULACIÓN";
                        rig.Hint="Llamada simulada. Comunica la ubicación y lo observado desde el panel de ayuda.";
                    }
                    return;
                }
                if (rig.SubmitNext("CallEmergencyServices"))
                {
                    if (Display != null) Display.text = "AYUDA\nSOLICITADA";
                    rig.Audio.Pulse(.08f, 600);
                    rig.Hint = rig.Arrest?.AfterEmergencyCall() ?? "Llamada simulada confirmada. Testigo disponible para dar información.";
                }
                return;
            }
            if (attached || reading) return;
            if (Kind == MedicalToolKind.Glucose)
            {
                prepared = true; if (Display != null) Display.text = "TIRA\nPREPARADA";
                rig.Hint = "Acercar tira de entrenamiento al dedo; soltar para completar adquisición.";
                return;
            }
            if (Kind == MedicalToolKind.Oximeter)
            {
                prepared = true;
                var screen = transform.Find("Screen");
                if (screen != null) screen.localRotation = ClipOpen;
                rig.Hint = "Clip abierto: colocar en el dedo.";
                return;
            }
            prepared = true; rig.Hint = "Instrumento preparado: acercar a la zona y soltar.";
        }

        public bool OnReleased()
        {
            heldOnDesktop = false;
            if (resetting) return false;
            FeedbackPulse(.07f, .02f, "Release");
            if(!rig.AllowsEquipment(Kind)) { Drop();return false; }
            if (attached) return true;
            // The AED is set down on whatever is below it (floor beside the patient, a bench, a table): never thrown or left floating.
            if (Kind == MedicalToolKind.AED) { if (!RestBelow()) Drop(); return false; }
            if (IsPad)
            {
                if (rig.AED.Place(this, Kind == MedicalToolKind.RightPad)) return true;
                if (!prepared) rig.Hint = "Retira primero el plástico del parche (Q, gatillo o clic sobre el parche).";
                else if (PlacementTarget != null && Vector3.Distance(transform.position, PlacementTarget.position) > PlacementRadius)
                    rig.Hint = "Suelta el parche dentro del recuadro marcado sobre el pecho.";
                Drop(); return false;
            }
            // The stethoscope is listened to while held on the chest; releasing it puts it back in the bag.
            if (Kind == MedicalToolKind.Stethoscope) { ResetTool(); return false; }
            if (rig.Manager == null || !rig.Manager.AcceptsInput || rig.Manager.MedicalSession == null ||
                Kind == MedicalToolKind.Phone || Kind == MedicalToolKind.AED)
            { Drop(); return false; }
            var target = Kind == MedicalToolKind.BloodPressure ? rig.Visuals.UpperArmAnchor :
                Kind == MedicalToolKind.AutoInjector ? rig.Visuals.ThighAnchor :
                Kind == MedicalToolKind.Bandage ? rig.Visuals.WoundAnchor : rig.Visuals.FingerAnchor;
            if (!prepared || target == null || Vector3.Distance(transform.position, target.position) > PlacementRadius)
            {
                rig.Hint = !prepared ? "Prepara primero el instrumento (Q, gatillo o clic sobre él) y después llévalo al paciente." :
                    "Suelta el instrumento dentro del círculo marcado en el paciente.";
                Drop(); return false;
            }
            AttachTo(target);
            if (!reading) StartCoroutine(Read());
            return true;
        }

        void Drop()
        {
            RestSurfaceY = float.NaN;
            transform.SetParent(originalParent, true);
            body.isKinematic = false; body.useGravity = true;
            // XR restores its pre-grab Rigidbody settings after selectExited; apply the resting physics afterward.
            StartCoroutine(FinishDrop());
        }
        IEnumerator FinishDrop()
        {
            yield return new WaitForEndOfFrame();
            if (body != null && !resetting && !attached && grab != null && !grab.isSelected)
            { body.isKinematic = false; body.useGravity = true; }
        }

        public void AttachTo(Transform target)
        {
            if (target == null) return;
            attached = true; body.isKinematic = true; body.useGravity = false;
            if (IsPad) grab.enabled = false;
            var screen = transform.Find("Screen");
            if (screen != null && Kind == MedicalToolKind.Oximeter) screen.localRotation = ClipOnFinger;
            StartCoroutine(Snap(target));
        }
        IEnumerator Snap(Transform target)
        {
            var start = transform.position; var rotation = transform.rotation; float t = 0;
            if (Modelled && Kind == MedicalToolKind.BloodPressure) WrapCuff(target);
            while (t < 1 && target != null && attached)
            {
                t += Time.deltaTime * 5;
                RestPose(target, out var position, out var orientation);
                transform.SetPositionAndRotation(Vector3.Lerp(start, position, Mathf.SmoothStep(0, 1, t)),
                    Quaternion.Slerp(rotation, orientation, Mathf.SmoothStep(0, 1, t)));
                yield return null;
            }
            if (target != null && attached)
            {
                RestPose(target, out var position, out var orientation);
                // A monitor standing on the floor or the bench stays there; everything else follows the body.
                if (!restsOnSurface) transform.SetParent(target, true);
                transform.SetPositionAndRotation(position, orientation);
            }
        }
        IEnumerator Read()
        {
            var attempt = rig.Manager.MedicalSession;
            reading = true; if (Display != null) Display.text = "...";
            float delay = (float)rig.Settings.readingDelaySeconds;
            if (Modelled && Display != null && (Kind == MedicalToolKind.BloodPressure || Kind == MedicalToolKind.Oximeter || Kind == MedicalToolKind.Glucose))
            {
                // The device visibly works: the cuff inflates and deflates, the oximeter searches for a pulse and
                // the glucose meter counts down. The value shown at the end is still the simulated patient's.
                float peak = attempt == null ? 170 : Mathf.Clamp((float)attempt.Patient.systolic + 35, 120, 220);
                for (float time = 0; time < delay && attached; time += Time.deltaTime)
                {
                    float k = time / delay;
                    if (Kind == MedicalToolKind.BloodPressure)
                    {
                        float pressure = k < .45f ? Mathf.Lerp(0, peak, k / .45f) : Mathf.Lerp(peak, peak * .35f, (k - .45f) / .55f);
                        Display.text = pressure.ToString("0");
                        if (wrappedCuff != null)
                        {
                            float swell = 1 + .09f * Mathf.Clamp01(pressure / peak);
                            wrappedCuff.transform.localScale = new Vector3(cuffScale * swell, cuffScale * swell, wrappedCuff.transform.localScale.z);
                        }
                    }
                    else if (Kind == MedicalToolKind.Oximeter) Display.text = new string('-', 1 + (int)(time * 4) % 3);
                    else Display.text = Mathf.CeilToInt(delay - time).ToString();
                    yield return null;
                }
                if (wrappedCuff != null) wrappedCuff.transform.localScale = new Vector3(cuffScale, cuffScale, wrappedCuff.transform.localScale.z);
            }
            else yield return new WaitForSeconds(delay);
            while (rig.Manager.IsPaused && attached && rig.Manager.MedicalSession == attempt) yield return null;
            // A pending acquisition must never submit to a different attempt or continue after its result is frozen.
            if (!attached || !rig.Manager.IsRunning || attempt == null || rig.Manager.MedicalSession != attempt)
            { reading = false; yield break; }
            string action = Kind == MedicalToolKind.BloodPressure ? "CheckBloodPressure" :
                Kind == MedicalToolKind.Oximeter ? "CheckSpO2" :
                Kind == MedicalToolKind.Glucose ? "CheckGlucose" :
                Kind == MedicalToolKind.Bandage ? "ApplyBandage" : "UseEpinephrineAutoInjector";
            // Clinical v2 cases (Daniel) have no scored measurement actions: the professional exam kit still reads the
            // simulated patient and shows the value, without changing the evaluation.
            bool examOnly = rig.Manager.MedicalSession.Capabilities.usesObservedPatientData;
            bool accepted = examOnly || rig.SubmitNext(action);
            var p = attempt.Patient;
            bool pulseless = p.circulation == "pulseless" || p.heartRate <= 0;
            if (Display != null)
            {
                // A real device always shows what it measures; whether the measurement counts in the evaluation
                // is reported in the hint, never on the device's screen. Modelled devices read like the real ones.
                if (Modelled)
                    Display.text =
                        Kind == MedicalToolKind.BloodPressure ? (pulseless ? "Err" : $"{p.systolic:0}/{p.diastolic:0}\nPUL {p.heartRate:0}") :
                        Kind == MedicalToolKind.Oximeter ? (pulseless ? "--- %\nSIN SEÑAL" : $"{p.spo2:0}%\nPUL {p.heartRate:0}") :
                        Kind == MedicalToolKind.Glucose ? $"{p.glucose:0.0}\nmmol/L" : "OK";
                else
                    Display.text = !accepted ? "REVISAR" :
                        Kind == MedicalToolKind.BloodPressure ? (pulseless ? "SIN LECTURA" : $"{p.systolic:0}/{p.diastolic:0}") :
                        Kind == MedicalToolKind.Oximeter ? (pulseless ? "SIN LECTURA" : $"SpO2 {p.spo2:0}%") :
                        Kind == MedicalToolKind.Glucose ? $"{p.glucose:0.0}\nmmol/L" : "OK";
            }
            if (!accepted && Modelled && Display != null)
                rig.HandsOn?.Announce(transform.position, Kind == MedicalToolKind.BloodPressure ? (pulseless ? "El tensiómetro no detecta pulso." : "Tensión arterial: " + p.systolic.ToString("0") + "/" + p.diastolic.ToString("0") + " mmHg") :
                    Kind == MedicalToolKind.Oximeter ? (pulseless ? "El pulsioxímetro no encuentra señal." : "SpO2 " + p.spo2.ToString("0") + "%") :
                    "Glucemia: " + Display.text.Replace("\n", " "));
            if (accepted && Display != null)
                rig.HandsOn?.Announce(transform.position, Kind == MedicalToolKind.BloodPressure ? (pulseless ? "El tensiómetro no detecta pulso." : "Tensión arterial: " + p.systolic.ToString("0") + "/" + p.diastolic.ToString("0") + " mmHg  ·  pulso " + p.heartRate.ToString("0") + " lpm") :
                    Kind == MedicalToolKind.Oximeter ? (pulseless ? "El pulsioxímetro no encuentra señal." : "SpO2 " + p.spo2.ToString("0") + "%  ·  pulso " + p.heartRate.ToString("0") + " lpm") :
                    Kind == MedicalToolKind.Glucose ? "Glucemia: " + Display.text.Replace("\n", " ") : Display.text);
            if (accepted)
            {
                rig.RecordMeasurement(Kind, p);
                rig.Measurements++; rig.Audio.Pulse(.04f, 800); FeedbackPulse(.12f, .03f, "Measurement");
                rig.Hint = "Adquisición registrada. El instrumento puede retirarse y recolocarse para una nueva medición prevista.";
            }
            else rig.Hint = "Adquisición no registrada: revisar la secuencia del caso y repetir cuando corresponda.";
            reading = false;
        }

        public void ResetTool()
        {
            resetting = true;
            StopAllCoroutines();
            if (grab != null && grab.isSelected && grab.interactionManager != null)
                for (int i = grab.interactorsSelecting.Count - 1; i >= 0; i--)
                    grab.interactionManager.SelectExit(grab.interactorsSelecting[i], grab);
            transform.SetParent(originalParent, false);
            transform.localPosition = originalPosition; transform.localRotation = originalRotation;
            attached = false; prepared = false; reading = false; heldOnDesktop = false; IsCarried = false; RestSurfaceY = float.NaN;
            ReleaseCuff();
            if (grab != null) grab.enabled = !IsStowed;
            if (body != null)
            {
                body.isKinematic = false;
                body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
                body.isKinematic = true; body.useGravity = false;
            }
            var backing = transform.Find("Peel backing"); if (backing != null) backing.gameObject.SetActive(true);
            var screen = transform.Find("Screen"); if (screen != null) screen.localRotation = Quaternion.identity;
            if (Display != null) Display.text = Kind == MedicalToolKind.Phone ? "SOS" : "--";
            resetting = false;
            feedbackHand = null;
        }

        // ---------------------------------------------------------------- anatomical placement

        static Transform ChildBone(Transform bone, string contains)
        {
            if (bone == null) return null;
            foreach (Transform child in bone) if (child.name.Contains(contains)) return child;
            return null;
        }

        /// <summary>Where the instrument rests once attached. Primitive instruments and AED pads sit on the anchor
        /// as before; the modelled oximeter lies along the index finger, the glucose strip touches the fingertip
        /// and the monitor stands beside the patient while its cuff is wrapped around the upper arm.</summary>
        void RestPose(Transform target, out Vector3 position, out Quaternion rotation)
        {
            position = target.position; rotation = target.rotation;
            if (!Modelled) return;
            if (Kind == MedicalToolKind.Oximeter || Kind == MedicalToolKind.Glucose)
            {
                var finger = target.parent;
                if (finger == null || !finger.name.Contains("Finger")) return;
                var tip = ChildBone(finger, "Finger");
                var axis = tip != null ? tip.position - finger.position : finger.parent != null ? finger.position - finger.parent.position : Vector3.zero;
                if (axis.sqrMagnitude < 1e-6f) return;
                axis.Normalize();
                var up = Vector3.ProjectOnPlane(Vector3.up, axis);
                if (up.sqrMagnitude < .01f) up = Vector3.ProjectOnPlane(finger.up, axis);
                up.Normalize();
                var joint = tip != null ? tip.position : finger.position + axis * .025f;
                if (Kind == MedicalToolKind.Oximeter)
                {
                    // The finger enters from the front (-z) and its tip rests near the hinge (+z).
                    rotation = Quaternion.LookRotation(axis, up);
                    position = joint + up * .001f;
                }
                else
                {
                    // The strip (at +z of the meter) touches the fingertip from beyond it.
                    rotation = Quaternion.LookRotation(-axis, up);
                    position = joint + axis * .105f + up * .004f;
                }
                return;
            }
            if (Kind == MedicalToolKind.BloodPressure && restsOnSurface) { position = restPosition; rotation = restRotation; }
        }

        /// <summary>Closes the cuff around the upper arm and finds where the monitor stands beside the patient.</summary>
        void WrapCuff(Transform target)
        {
            ReleaseCuff();
            var upper = target.parent;
            var forearm = upper == null || !upper.name.Contains("UpperArm") ? null : ChildBone(upper, "Forearm");
            if (forearm == null) return;
            var axis = forearm.position - upper.position; float length = axis.magnitude;
            if (length < .05f) return;
            axis /= length;
            var centre = upper.position + axis * (length * .52f);
            wrappedCuff = rig.ModelPart(upper.gameObject, "BP_CuffWrapped", "Blood pressure cuff (wrapped)", MedicalProcedureRig.Kit);
            if (wrappedCuff == null) return;
            // Socket (+y of the cuff) on the outer side of the arm, away from the chest.
            var chest = rig.Visuals.ChestAnchor;
            var outward = chest == null ? Vector3.up : Vector3.ProjectOnPlane(centre - chest.position, axis);
            if (outward.sqrMagnitude < 1e-4f) outward = Vector3.ProjectOnPlane(Vector3.up, axis);
            wrappedCuff.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(axis, outward.normalized));
            // The model is authored for a 47 mm arm radius; a clothed arm needs a little more room.
            var bone = upper.lossyScale;
            cuffScale = 1.08f / Mathf.Max(.2f, bone.x);
            wrappedCuff.transform.localScale = new Vector3(cuffScale, cuffScale, 1 / Mathf.Max(.2f, bone.z));
            if (foldedCuff == null) foldedCuff = transform.Find("Cuff");
            if (foldedCuff != null) foldedCuff.gameObject.SetActive(false);

            // Monitor: on the first surface under a point beside the arm (floor, bench, mat), facing the learner.
            var side = Vector3.ProjectOnPlane(outward, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.ProjectOnPlane(transform.position - centre, Vector3.up);
            side = side.sqrMagnitude < 1e-4f ? Vector3.right : side.normalized;
            var probe = centre + side * .24f + Vector3.up * .25f;
            int count = Physics.RaycastNonAlloc(probe, Vector3.down, surfaceHits, 2.2f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = surfaceHits[i];
                if (hit.collider == null || hit.distance >= best || hit.normal.y < .7f) continue;
                if (hit.collider.GetComponentInParent<MedicalPhysicalTool>() != null) continue;
                if (hit.collider.GetComponentInParent<EmergencyVR.Patient.PatientController>() != null) continue;
                best = hit.distance; restPosition = hit.point + Vector3.up * .0225f; restsOnSurface = true;
            }
            restRotation = Quaternion.LookRotation(-side, Vector3.up);

            var tube = new GameObject("Cuff tube", typeof(LineRenderer));
            tube.transform.SetParent(transform, false);
            cuffTube = tube.GetComponent<LineRenderer>();
            cuffTube.useWorldSpace = true; cuffTube.positionCount = 16; cuffTube.startWidth = cuffTube.endWidth = .0058f;
            cuffTube.numCornerVertices = 3; cuffTube.numCapVertices = 2;
            cuffTube.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            cuffTube.sharedMaterial = rig.TubeMaterial;
        }

        void ReleaseCuff()
        {
            if (wrappedCuff != null) Destroy(wrappedCuff);
            if (cuffTube != null) Destroy(cuffTube.gameObject);
            wrappedCuff = null; cuffTube = null; restsOnSurface = false;
            if (foldedCuff != null) foldedCuff.gameObject.SetActive(true);
        }

        void LateUpdate()
        {
            if (cuffTube == null || wrappedCuff == null) return;
            // Air tube from the cuff socket to the monitor port, sagging with its own weight.
            var from = wrappedCuff.transform.TransformPoint(new Vector3(0, .062f, -.03f));
            var to = transform.TransformPoint(new Vector3(.0745f, .002f, .024f));
            var sag = Vector3.down * Mathf.Clamp(Vector3.Distance(from, to) * .3f, .02f, .12f);
            var a = from + wrappedCuff.transform.up * .05f; var b = to + transform.right * .06f + sag;
            for (int i = 0; i < 16; i++)
            {
                float t = i / 15f, u = 1 - t;
                cuffTube.SetPosition(i, u * u * u * from + 3 * u * u * t * a + 3 * u * t * t * b + t * t * t * to);
            }
        }

        void OnDestroy() { if (wrappedCuff != null) Destroy(wrappedCuff); }

        public void FeedbackPulse(float amplitude,float seconds,string reason)
        {
            if(feedbackHand.HasValue) MedicalHaptics.Pulse(feedbackHand.Value,amplitude,seconds,reason);
            else MedicalHaptics.Pulse(amplitude,seconds,reason);
        }

        // Set only when selecting an environment, after the previous attempt has returned its tools.
        // The physical object and its patient attachment targets remain the same across all storage layouts.
        public void SetStoragePose(Vector3 localPosition, Quaternion localRotation)
        {
            originalPosition = localPosition;
            originalRotation = localRotation;
            ResetTool();
        }

        /// <summary>World pose of the storage place (cabinet shelf, team cooler, street AED column).</summary>
        public Pose StoragePose
        {
            get
            {
                var parent = originalParent;
                return parent == null ? new Pose(originalPosition, originalRotation) :
                    new Pose(parent.TransformPoint(originalPosition), parent.rotation * originalRotation);
            }
        }
        public bool IsAtStorage => !IsHeld && !IsCarried && !attached && Vector3.Distance(transform.position, StoragePose.position) < .05f;

        // ---------------------------------------------------------------- AED: stowed pads, carried and set down

        public void SetStowed(bool stowed)
        {
            if (stowed == IsStowed) return;
            IsStowed = stowed;
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = !stowed;
            foreach (var c in GetComponentsInChildren<Collider>(true)) c.enabled = !stowed;
            if (grab != null) grab.enabled = !stowed && !(attached && IsPad);
        }

        /// <summary>A character picks the device up: it follows <see cref="CarryTo"/> until it is set down.</summary>
        public void BeginCarry()
        {
            StopAllCoroutines(); reading = false; heldOnDesktop = false; attached = false;
            IsCarried = true; RestSurfaceY = float.NaN;
            transform.SetParent(originalParent, true);
            body.isKinematic = true; body.useGravity = false;
            if (grab != null) grab.enabled = false;
        }
        public void CarryTo(Vector3 position, Quaternion rotation) { if (IsCarried) transform.SetPositionAndRotation(position, rotation); }

        /// <summary>Rests the device with its sole on a surface point, upright and still (kinematic).</summary>
        public void PlaceAt(Vector3 surfacePoint, Quaternion rotation)
        {
            StopAllCoroutines(); reading = false; heldOnDesktop = false; attached = false; IsCarried = false;
            transform.SetParent(originalParent, true);
            body.isKinematic = true; body.useGravity = false;
            transform.SetPositionAndRotation(surfacePoint + Vector3.up * (Kind == MedicalToolKind.AED ? AEDSoleOffset + .002f : .01f), rotation);
            RestSurfaceY = surfacePoint.y;
            if (grab != null) grab.enabled = true;
            Physics.SyncTransforms();
            StartCoroutine(KeepResting());
        }
        IEnumerator KeepResting()
        {
            // XR restores the pre-grab Rigidbody settings after selectExited; stay kinematic and in place.
            yield return new WaitForEndOfFrame();
            if (body != null && !IsHeld && !IsCarried) { body.isKinematic = true; body.useGravity = false; }
        }

        /// <summary>Sets the AED down on the first walkable surface below it, upright with its current heading.
        /// A release over the patient moves it to the floor beside the body, on the side it came from.</summary>
        public bool RestBelow()
        {
            var point = transform.position;
            var footprint = PatientFootprint.Of(rig.Visuals);
            if (footprint.Valid)
            {
                float clearance = footprint.Distance(point);
                if (clearance < .42f) point = footprint.PushOut(point, .5f);
            }
            if (!FindSurface(point + Vector3.up * .3f, 3.5f, out var surface)) return false;
            var heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (heading.sqrMagnitude < .01f) heading = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            if (heading.sqrMagnitude < .01f) heading = Vector3.forward;
            PlaceAt(surface, Quaternion.LookRotation(heading.normalized, Vector3.up));
            return true;
        }

        static readonly RaycastHit[] restHits = new RaycastHit[24];
        /// <summary>Nearest upward-facing surface below <paramref name="from"/>, ignoring equipment, people and the learner.</summary>
        public static bool FindSurface(Vector3 from, float depth, out Vector3 point)
        {
            point = default;
            int count = Physics.RaycastNonAlloc(from, Vector3.down, restHits, depth, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = restHits[i];
                if (hit.collider == null || hit.normal.y < .7f || hit.distance >= best || IgnoredSurface(hit.collider)) continue;
                best = hit.distance; point = hit.point;
            }
            return best < float.MaxValue;
        }
        public static bool IgnoredSurface(Collider collider) =>
            collider.GetComponentInParent<MedicalPhysicalTool>() != null ||
            collider.GetComponentInParent<EmergencyVR.Patient.PatientController>() != null ||
            collider.GetComponentInParent<EmergencyVR.Patient.Presentation.SupportingActor>() != null ||
            collider.GetComponentInParent<EmergencyVR.Patient.Presentation.CharacterAnimator>() != null ||
            collider.GetComponentInParent<EmergencyVR.Desktop.DesktopDemoController>() != null ||
            collider.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>() != null;
    }
}

