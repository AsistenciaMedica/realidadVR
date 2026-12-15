using EmergencyVR.Desktop;
using EmergencyVR.Medical.Interaction;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Mano fantasma semitransparente que ensena el gesto del paso actual, en bucle y en su sitio: sacudir el hombro,
    /// compresiones, golpes en la espalda, compresion abdominal, colocar un parche, apretar el boton del DEA.
    /// Se apaga en cuanto el alumno acerca su mando y empieza a hacerlo. Reutiliza el modelo de mano del proyecto
    /// (Resources/Visual/RightHand y LeftHand) sin modificar ArticulatedHand ni ProcedureHandAnimator.
    /// La posicion de cada mano fantasma es la posicion en que debe estar el mando del alumno.
    /// </summary>
    public sealed class GuideGhostHand : MonoBehaviour
    {
        const float NearDistance = .17f;
        GuidedPracticeDirector director;
        ArticulatedHand left, right;
        Material ghost;
        Renderer[] leftRenderers, rightRenderers;
        XROrigin origin;
        float lookupAt, alpha;
        bool learnerStarted;

        /// <summary>Gesto que se esta ensenando ahora mismo (null si la mano esta oculta). Lo lee el piloto automatico.</summary>
        public GuideGesture Showing { get; private set; }
        public bool Visible => alpha > .05f;

        public void Initialize(GuidedPracticeDirector owner)
        {
            director = owner;
            var saved = Resources.Load<Material>("Visual/Materials/GuideGhost");
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            ghost = saved != null ? new Material(saved) : new Material(shader);
            ghost.name = "Guide ghost hand";
            right = Create("RightHand", out rightRenderers);
            left = Create("LeftHand", out leftRenderers);
        }

        ArticulatedHand Create(string name, out Renderer[] renderers)
        {
            renderers = System.Array.Empty<Renderer>();
            var prefab = Resources.Load<GameObject>("Visual/" + name);
            if (prefab == null) return null;
            var instance = Instantiate(prefab, transform);
            instance.name = "Guide ghost " + name;
            foreach (var collider in instance.GetComponentsInChildren<Collider>(true)) Destroy(collider);
            renderers = instance.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                var materials = new Material[renderer.sharedMaterials.Length];
                for (int i = 0; i < materials.Length; i++) materials[i] = ghost;
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            instance.SetActive(false);
            return instance.GetComponent<ArticulatedHand>();
        }

        void LateUpdate()
        {
            var step = director == null ? null : director.Current;
            var gesture = step == null ? GuideGesture.None : step.Gesture;
            bool wanted = gesture != GuideGesture.None && gesture != GuideGesture.LeanIn && director.TryAnchor(step, out _, out _) ;
            Showing = wanted ? gesture : GuideGesture.None;
            if (!wanted || right == null) { Fade(0); return; }

            var rig = director.Rig;
            var anchor = Vector3.zero; float radius = .1f;
            director.TryAnchor(step, out anchor, out radius);
            var eye = director.Viewer == null ? anchor + Vector3.back : director.Viewer.transform.position;
            float t = Time.unscaledTime;
            Vector3 centre = anchor;
            bool bothHands = false;
            Vector3 rightPosition = anchor, leftPosition = anchor;
            Quaternion rightRotation = Quaternion.identity, leftRotation = Quaternion.identity;
            var rightPose = MedicalHandPose.Relaxed; var leftPose = MedicalHandPose.Relaxed;
            float rightCurl = 1, leftCurl = 1;

            var toward = Vector3.ProjectOnPlane(anchor - eye, Vector3.up);
            if (toward.sqrMagnitude < 1e-4f) toward = Vector3.forward;
            toward.Normalize();
            var lateral = Vector3.Cross(Vector3.up, toward);

            switch (gesture)
            {
                case GuideGesture.Shake:
                {
                    float sway = Mathf.Sin(t * Mathf.PI * 3.2f) * .05f;
                    rightPosition = anchor + Vector3.up * .06f + lateral * sway;
                    rightRotation = Quaternion.LookRotation(toward, Vector3.up);
                    rightPose = MedicalHandPose.Relaxed; rightCurl = .35f;
                    break;
                }
                case GuideGesture.Hold:
                {
                    float press = .5f - .5f * Mathf.Cos(t * Mathf.PI * 2f / 1.6f);
                    rightPosition = anchor + Vector3.up * (.075f - .03f * press);
                    rightRotation = Quaternion.LookRotation(toward, Vector3.up);
                    rightPose = MedicalHandPose.Relaxed; rightCurl = .35f;
                    break;
                }
                case GuideGesture.Press:
                {
                    // Dedo indice hacia el boton o la zona: se acerca, aprieta y vuelve.
                    float phase = .5f - .5f * Mathf.Cos(t * Mathf.PI * 2f / 1.5f);
                    var approach = (Vector3.up * .55f - toward * .85f).normalized;
                    rightPosition = anchor + approach * (.16f - .1f * phase);
                    rightRotation = Quaternion.LookRotation(-approach, Vector3.Cross(-approach, lateral).normalized);
                    rightPose = MedicalHandPose.Point; rightCurl = 1;
                    break;
                }
                case GuideGesture.Grab:
                {
                    float cycle = t % 2.6f / 2.6f;
                    float reach = Mathf.SmoothStep(0, 1, Mathf.Clamp01(cycle / .45f));
                    rightPosition = anchor + Vector3.up * (.15f - .1f * reach);
                    rightRotation = Quaternion.LookRotation(toward, Vector3.up);
                    rightPose = MedicalHandPose.Grip; rightCurl = cycle > .5f && cycle < .9f ? 1 : .15f;
                    break;
                }
                case GuideGesture.CarryPad:
                {
                    var step2 = step.Point2 ?? anchor;
                    float cycle = t % 4.2f / 4.2f;
                    float carry = Mathf.SmoothStep(0, 1, Mathf.Clamp01((cycle - .25f) / .5f));
                    rightPosition = Vector3.Lerp(anchor, step2, carry) + Vector3.up * (.06f + .08f * Mathf.Sin(carry * Mathf.PI));
                    var face = Vector3.ProjectOnPlane(step2 - anchor, Vector3.up);
                    rightRotation = Quaternion.LookRotation(face.sqrMagnitude < 1e-4f ? toward : face.normalized, Vector3.up);
                    rightPose = MedicalHandPose.Pinch; rightCurl = cycle > .12f && cycle < .8f ? 1 : .1f;
                    centre = rightPosition;
                    break;
                }
                case GuideGesture.Compress:
                {
                    if (rig == null || rig.Visuals == null || rig.Visuals.ChestAnchor == null) { Fade(0); return; }
                    var normal = rig.Visuals.ChestAnchor.up;
                    var rest = rig.Visuals.ChestRestPosition;
                    var axis = Vector3.ProjectOnPlane(rig.Visuals.ChinAnchor == null ? rig.Visuals.ChestAnchor.forward : rig.Visuals.ChinAnchor.position - rest, normal);
                    axis = axis.sqrMagnitude < 1e-5f ? Vector3.ProjectOnPlane(rig.Visuals.ChestAnchor.forward, normal).normalized : axis.normalized;
                    var across = Vector3.Cross(normal, axis);
                    // 110 por minuto: baja unos cinco centimetros y vuelve a subir.
                    float push = .5f - .5f * Mathf.Cos(t * Mathf.PI * 2f * 1.8f);
                    var mid = rest + normal * (.045f - .05f * push);
                    rightPosition = mid + across * .045f; leftPosition = mid - across * .045f;
                    rightRotation = leftRotation = Quaternion.LookRotation(axis, normal);
                    rightPose = leftPose = MedicalHandPose.Compression; rightCurl = leftCurl = 1;
                    bothHands = true; centre = mid;
                    break;
                }
                case GuideGesture.BackBlow:
                case GuideGesture.Abdominal:
                {
                    var choking = rig == null ? null : rig.Choking;
                    if (choking == null || rig.Visuals == null) { Fade(0); return; }
                    var direction = choking.GestureDirection;
                    var head = choking.HeadDirection;
                    var side = Vector3.Cross(direction, head).normalized;
                    float strike = .5f - .5f * Mathf.Cos(t * Mathf.PI * 2f / 1.1f);
                    var moving = choking.RestPosition + direction * (.075f * strike);
                    bothHands = true;
                    if (gesture == GuideGesture.BackBlow)
                    {
                        rightPosition = moving;
                        rightRotation = Quaternion.LookRotation(head, -direction);
                        rightPose = MedicalHandPose.Grip; rightCurl = 1;
                        leftPosition = choking.SupportPosition;
                        leftRotation = Quaternion.LookRotation(head, direction);
                        leftPose = MedicalHandPose.Support; leftCurl = 1;
                        centre = moving;
                    }
                    else
                    {
                        rightPosition = moving + side * .04f; leftPosition = moving - side * .04f;
                        rightRotation = leftRotation = Quaternion.LookRotation(head, -direction);
                        rightPose = leftPose = MedicalHandPose.Grip; rightCurl = leftCurl = 1;
                        centre = moving;
                    }
                    break;
                }
            }

            // El alumno ya esta haciendolo: la mano fantasma se retira.
            learnerStarted = LearnerNear(centre, bothHands ? NearDistance * 1.2f : NearDistance);
            float target = learnerStarted ? 0 : .42f + .1f * Mathf.Sin(t * 3f);
            Fade(target);
            if (alpha < .02f) return;

            Apply(right, rightRenderers, rightPosition, rightRotation, rightPose, rightCurl);
            if (bothHands) Apply(left, leftRenderers, leftPosition, leftRotation, leftPose, leftCurl);
            else if (left != null) left.gameObject.SetActive(false);
        }

        void Apply(ArticulatedHand hand, Renderer[] renderers, Vector3 position, Quaternion rotation, MedicalHandPose pose, float curl)
        {
            if (hand == null) return;
            if (!hand.gameObject.activeSelf) hand.gameObject.SetActive(true);
            hand.transform.SetPositionAndRotation(position, rotation);
            hand.SetPose(pose, curl);
        }

        void Fade(float target)
        {
            alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime * 2.2f);
            if (ghost != null)
            {
                var color = new Color(.42f, .95f, .9f, alpha);
                ghost.SetColor("_BaseColor", color);
                if (ghost.HasProperty("_Color")) ghost.SetColor("_Color", color);
            }
            if (alpha < .02f)
            {
                if (right != null && right.gameObject.activeSelf) right.gameObject.SetActive(false);
                if (left != null && left.gameObject.activeSelf) left.gameObject.SetActive(false);
            }
        }

        bool LearnerNear(Vector3 centre, float distance)
        {
            foreach (var node in new[] { XRNode.LeftHand, XRNode.RightHand })
                if (TryHand(node, out var hand) && Vector3.Distance(hand, centre) < distance) return true;
            return false;
        }

        bool TryHand(XRNode node, out Vector3 position)
        {
            if (QuestLookSimulation.TryGetControllerPose(node, out position, out _, out var tracked)) return tracked;
            if (origin == null && Time.unscaledTime >= lookupAt) { origin = FindFirstObjectByType<XROrigin>(); lookupAt = Time.unscaledTime + 1; }
            var device = InputDevices.GetDeviceAtXRNode(node);
            position = default;
            if (origin == null || !device.isValid || !device.TryGetFeatureValue(CommonUsages.devicePosition, out var local) ||
                !device.TryGetFeatureValue(CommonUsages.isTracked, out var isTracked) || !isTracked) return false;
            var frame = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : origin.transform;
            position = frame.TransformPoint(local);
            return true;
        }

        void OnDestroy()
        {
            if (ghost != null) Destroy(ghost);
        }
    }
}
