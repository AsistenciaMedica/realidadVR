using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EmergencyVR.Dialogue;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.Patient.Presentation;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Piloto automatico de la vista Quest (-vital-quest-look). Hace lo que haria una persona con el visor:
    /// elige entorno y prueba con el rayo y el gatillo, sigue la guia paso a paso y ejecuta los gestos con los
    /// mandos simulados (mano en el hombro, compresiones con los dos grips, parches, golpes en la espalda...).
    /// No llama al motor: cada accion llega por el mismo camino que con un mando real.
    ///
    /// Argumentos:
    ///   -vital-vr-autopilot &lt;dir&gt;            activa el piloto y guarda capturas PNG y result.txt en &lt;dir&gt;
    ///   -vital-vr-autopilot-case &lt;id&gt;        una sola prueba (street-dizziness, gym-arrest, football-choking...)
    ///   -vital-vr-autopilot-from-start        empieza en la pantalla inicial con el tutorial de controles
    /// Todo el ritmo usa GameplayVideoRecorder.ClockDelta (compatible con Time.captureFramerate); no acelera el tiempo clinico.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class QuestLookAutopilot : MonoBehaviour
    {
        public const string Argument = "-vital-vr-autopilot";
        public const string CaseArgument = "-vital-vr-autopilot-case";
        public const string FromStartArgument = "-vital-vr-autopilot-from-start";
        static readonly string[] DefaultCases = { "street-dizziness", "gym-arrest", "football-choking" };

        sealed class Limb
        {
            public XRNode Node;
            public Vector3 Offset;
            public Vector3 Pos, Vel, TargetPos;
            public Quaternion Rot = Quaternion.identity, TargetRot = Quaternion.identity;
            public bool Rest = true, Direct;
            public float Roll;
        }

        public static bool Requested => System.Environment.GetCommandLineArgs().Contains(Argument);

        QuestLookSimulation sim;
        TrainingExperience flow;
        string output;
        readonly List<string> log = new List<string>();
        readonly List<string> results = new List<string>();
        int shots;
        string caseId = "";

        // Pose del alumno (suavizada): cabeza y dos mandos.
        Vector3 headPos, headVel, headTarget;
        Quaternion headRot = Quaternion.identity, headRotTarget = Quaternion.identity;
        // Reposo relajado: manos bajas a los lados (antes iban estiradas delante y abrian el menu de muñeca sin querer).
        readonly Limb left = new Limb { Node = XRNode.LeftHand, Offset = new Vector3(-.21f, -.55f, .16f), Roll = 12 };
        readonly Limb right = new Limb { Node = XRNode.RightHand, Offset = new Vector3(.21f, -.55f, .16f), Roll = -12 };
        bool poseReady, ok;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            if (!Requested || !QuestLookSimulation.Requested) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }

        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom") new GameObject("VITAL VR autopilot").AddComponent<QuestLookAutopilot>();
        }

        static string Arg(string name)
        {
            var args = System.Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[i + 1] : null;
        }

        // ---------------------------------------------------------------------------------------------- arranque

        IEnumerator Start()
        {
            Application.runInBackground = true;
            output = Arg(Argument) ?? Path.Combine(Application.persistentDataPath, "Autopilot");
            Directory.CreateDirectory(output);
            string only = Arg(CaseArgument);
            var cases = only == null ? DefaultCases : only.Split(',');
            bool fromStart = System.Environment.GetCommandLineArgs().Contains(FromStartArgument);
            int failures = 0;
            yield return Drive(Boot(), e => { Log("FALLO al arrancar: " + e); failures++; });
            bool first = true;
            foreach (var id in cases)
            {
                if (failures > 0 && flow == null) break;
                caseId = id; shots = 0; string failure = null;
                Log("=== " + id + " ===");
                yield return Drive(RunCase(id, first && fromStart), e => failure = e.GetType().Name + ": " + e.Message);
                first = false;
                if (failure != null)
                {
                    failures++; Log("FALLO: " + failure);
                    yield return Capture("fallo");
                }
                results.Add((failure == null ? "PASS " : "FAIL ") + id + (failure == null ? "" : " - " + failure));
                WriteResult();
                if (failure != null) break;
            }
            WriteResult();
            Log("AUTOPILOT " + (failures == 0 ? "PASS" : "FAIL"));
            yield return null;
            Application.Quit(failures == 0 ? 0 : 1);
        }

#if UNITY_STANDALONE_WIN
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int count);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int processId);
        static IntPtr ownWindow;
#endif
        /// <summary>Titulo de la ventana que tiene el foco ahora (para el registro cuando el visor lo pierde).</summary>
        static string ForegroundTitle()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try { var w = GetForegroundWindow(); var text = new System.Text.StringBuilder(128); GetWindowText(w, text, 128); return text.ToString(); }
            catch (Exception) { return "?"; }
#else
            return "?";
#endif
        }

        /// <summary>Intenta recuperar el foco de la ventana (sin foco el visor pausa el caso).</summary>
        static void Focus()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                if (ownWindow == IntPtr.Zero) ownWindow = GetActiveWindow();
                if (ownWindow == IntPtr.Zero)
                {
                    int me = System.Diagnostics.Process.GetCurrentProcess().Id;
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName))
                        if (p.Id == me && p.MainWindowHandle != IntPtr.Zero) ownWindow = p.MainWindowHandle;
                }
                if (ownWindow == IntPtr.Zero || GetForegroundWindow() == ownWindow) return;
                ShowWindow(ownWindow, 9); BringWindowToTop(ownWindow); SetForegroundWindow(ownWindow);
            }
            catch (Exception) { }
#endif
        }

        void WriteResult()
        {
            var text = new StringBuilder();
            foreach (var line in results) text.AppendLine(line);
            text.AppendLine(results.Count > 0 && results.All(r => r.StartsWith("PASS")) ? "RESULT PASS" : "RESULT FAIL");
            File.WriteAllText(Path.Combine(output, "result.txt"), text.ToString());
        }

        void Log(string message)
        {
            string line = "[" + GameplayVideoRecorder.Clock.ToString("0.0") + "]" + (GameplayVideoRecorder.Active ? "[v" + GameplayVideoRecorder.FramesWritten + "]" : "") + " " + message;
            log.Add(line); Debug.Log("AUTOPILOT " + line);
            try { File.AppendAllText(Path.Combine(output, "autopilot.log"), line + "\n"); } catch (IOException) { }
        }

        /// <summary>Runs nested coroutines and turns any exception into a callback instead of a silent stop.</summary>
        IEnumerator Drive(IEnumerator root, Action<Exception> failed)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(root);
            while (stack.Count > 0)
            {
                object current = null; bool more;
                try
                {
                    more = stack.Peek().MoveNext();
                    if (more) current = stack.Peek().Current;
                }
                catch (Exception error) { failed(error); yield break; }
                if (!more) { stack.Pop(); continue; }
                if (current is IEnumerator nested) { stack.Push(nested); continue; }
                yield return current;
            }
        }

        IEnumerator Boot()
        {
            float t0 = GameplayVideoRecorder.Clock;
            while ((sim = QuestLookSimulation.Instance) == null || (flow = FindFirstObjectByType<TrainingExperience>()) == null || flow.Review == null)
            {
                if (GameplayVideoRecorder.Clock - t0 > 40) throw new TimeoutException("No arranca la vista Quest o el flujo de entrenamiento.");
                yield return null;
            }
            sim.ManualControlsEnabled = false; Focus();
            TrainingExperience.IgnoreFocusLoss = true;
            // Los mandos simulados siguen funcionando aunque otra ventana robe el foco (el visor pausa el caso y el piloto lo reanuda).
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            yield return WaitIdle(() => !flow.IsTransitioning, 20);
            SyncFromCamera();
            yield return Seconds(1);
        }

        // --------------------------------------------------------------------------------------------- una prueba

        IEnumerator RunCase(string id, bool tutorial)
        {
            var entry = flow.Review.Catalog.entries.FirstOrDefault(e => e.medical != null && e.medical.id == id);
            if (entry == null) throw new InvalidOperationException("Prueba desconocida: " + id);
            string environment = entry.medical.environment;

            if (tutorial) yield return Tutorial();
            yield return NavigateToTraining(id, environment);
            yield return Seconds(1);
            SyncFromCamera();
            yield return Capture("inicio");
            if (!hudShown) { hudShown = true; yield return HudShowcase(); }
            yield return Play(id);
            yield return Finish(id);
        }

        IEnumerator Tutorial()
        {
            yield return WaitFor(() => flow.Page == ExperiencePage.Welcome, 30);
            yield return Seconds(1.5f);
            yield return Capture("tutorial-0-inicio");
            yield return Press(() => Find("Learn controls"), "Learn controls");
            yield return WaitFor(() => flow.Page == ExperiencePage.Tutorial && flow.Tutorial != null, 10);
            if (!ok) throw new InvalidOperationException("No se abre el tutorial de controles.");
            SyncFromCamera();
            var tutorial = flow.Tutorial;
            yield return LookAtPoint(tutorial.Diagram != null ? tutorial.Diagram.transform.position : headTarget + headRot * Vector3.forward);
            yield return Seconds(3.5f);
            yield return Capture("tutorial-1-controles");
            yield return Press(() => Find("Tutorial target"), "Tutorial target");
            yield return WaitFor(() => tutorial.Step == XRIntroStep.Touch, 5);

            // Tocar la esfera con la mano y apretar el gatillo.
            yield return LookAtPoint(tutorial.TouchTarget.position);
            yield return Seconds(1.2f);
            yield return Capture("tutorial-2-tocar");
            float t0 = GameplayVideoRecorder.Clock;
            while (tutorial.Step == XRIntroStep.Touch && GameplayVideoRecorder.Clock - t0 < 14)
            {
                AimHand(right, tutorial.TouchTarget.position, HandRotation(tutorial.TouchTarget.position));
                yield return HandArrive(right, 3);
                sim.SetTrigger(XRNode.RightHand, true); yield return Seconds(.35f);
                sim.SetTrigger(XRNode.RightHand, false); yield return Seconds(.4f);
            }
            RestHand(right);
            if (tutorial.Step == XRIntroStep.Touch) throw new TimeoutException("El tutorial no registra el toque con gatillo.");

            // Empujar la almohadilla con los dos grips hacia abajo.
            yield return WaitFor(() => tutorial.Step == XRIntroStep.Push, 4);
            var pad = tutorial.PushTarget.position;
            yield return LookAtPoint(pad);
            yield return Seconds(1.2f);
            yield return Capture("tutorial-3-empujar");
            t0 = GameplayVideoRecorder.Clock;
            while (tutorial.Step == XRIntroStep.Push && GameplayVideoRecorder.Clock - t0 < 14)
            {
                var up = pad + Vector3.up * .09f; var down = pad + Vector3.up * .02f;
                AimHand(left, up + Vector3.left * .06f, HandRotation(pad)); AimHand(right, up + Vector3.right * .06f, HandRotation(pad));
                yield return HandArrive(left, 3); yield return HandArrive(right, 3);
                sim.SetGrip(XRNode.LeftHand, true); sim.SetGrip(XRNode.RightHand, true); yield return Seconds(.3f);
                left.Direct = right.Direct = true;
                for (float s = 0; s < .6f; s += GameplayVideoRecorder.ClockDelta)
                {
                    float k = Mathf.SmoothStep(0, 1, s / .6f);
                    left.TargetPos = Vector3.Lerp(up, down, k) + Vector3.left * .06f; right.TargetPos = Vector3.Lerp(up, down, k) + Vector3.right * .06f;
                    yield return null;
                }
                yield return Seconds(.2f);
                sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
                left.Direct = right.Direct = false; yield return Seconds(.4f);
            }
            RestHand(left); RestHand(right);
            if (tutorial.Step == XRIntroStep.Push) throw new TimeoutException("El tutorial no registra el empuje con dos grips.");
            yield return Seconds(1.5f);
            yield return Capture("tutorial-4-listo");
            yield return WaitFor(() => flow.Page != ExperiencePage.Tutorial, 8);
        }

        IEnumerator NavigateToTraining(string id, string environment)
        {
            float t0 = GameplayVideoRecorder.Clock; var seen = new HashSet<ExperiencePage>();
            while (flow.Page != ExperiencePage.Training)
            {
                if (GameplayVideoRecorder.Clock - t0 > 90) throw new TimeoutException("El menu no llega al entrenamiento desde " + flow.Page);
                if (flow.IsTransitioning) { yield return null; continue; }
                string target = null;
                switch (flow.Page)
                {
                    case ExperiencePage.Welcome: target = "Start learning"; break;
                    case ExperiencePage.Environments: target = "Environment " + environment; break;
                    case ExperiencePage.Catalog: target = Find("Case " + id) != null ? "Case " + id : "Back environments"; break;
                    case ExperiencePage.Briefing: target = "Begin training"; break;
                    case ExperiencePage.Results: target = "Return catalog"; break;
                    case ExperiencePage.Pause: target = "Resume training"; break;
                    case ExperiencePage.Tutorial: target = "Skip tutorial"; break;
                    default: target = Find("Back home") != null ? "Back home" : null; break;
                }
                if (target == null) { yield return null; continue; }
                if (seen.Add(flow.Page)) { yield return Seconds(1); yield return Capture("menu-" + flow.Page.ToString().ToLowerInvariant()); }
                string name = target;
                yield return Press(() => Find(name), name);
                yield return Seconds(.4f);
            }
            yield return WaitIdle(() => !flow.IsTransitioning, 20);
        }

        // --------------------------------------------------------------------------------------- jugar la prueba

        bool hudShown, pauseLogged;
        float nextFocusAt;

        /// <summary>Muestra el diseño nuevo: la barra fija en varias posiciones de cabeza, ocultarla con Y y el menu de la muñeca.</summary>
        IEnumerator HudShowcase()
        {
            var point = PatientPoint() ?? headTarget + Vector3.forward * 2;
            var yaw0 = headRotTarget;
            yield return Seconds(2f);
            yield return Capture("hud-1-visible");
            // La barra se mantiene en la parte baja al girar la cabeza a los lados y hacia abajo.
            var look = headRotTarget.eulerAngles;
            headRotTarget = Quaternion.Euler(look.x, look.y - 40f, 0); yield return Seconds(2.6f); yield return Capture("hud-2-cabeza-izquierda");
            headRotTarget = Quaternion.Euler(look.x, look.y + 40f, 0); yield return Seconds(3.2f); yield return Capture("hud-3-cabeza-derecha");
            headRotTarget = Quaternion.Euler(35f, look.y, 0); yield return Seconds(2.8f); yield return Capture("hud-4-mirando-abajo");
            headRotTarget = yaw0; yield return Seconds(2.4f);
            // Y del mando izquierdo oculta la barra y vuelve a mostrarla.
            sim.SetSecondaryButton(XRNode.LeftHand, true); yield return Seconds(.2f); sim.SetSecondaryButton(XRNode.LeftHand, false);
            yield return Seconds(1.2f); yield return Capture("hud-5-oculta-con-Y");
            sim.SetSecondaryButton(XRNode.LeftHand, true); yield return Seconds(.2f); sim.SetSecondaryButton(XRNode.LeftHand, false);
            yield return Seconds(1.2f); yield return Capture("hud-6-visible-otra-vez");
            // Menu de la muñeca: al girar la muñeca aparece; al bajarla desaparece.
            RaiseWrist();
            yield return Seconds(2.4f); yield return Capture("muneca-1-girada");
            RestHand(left);
            yield return Seconds(2.6f); yield return Capture("muneca-2-bajada");
        }

        string lastId = "", lastKey = "";
        float stepStart, readAt;
        bool finishSeen;

        IEnumerator Play(string id)
        {
            var guide = flow.Guide;
            if (guide == null) throw new InvalidOperationException("No hay guia.");
            float caseStart = GameplayVideoRecorder.Clock; finishSeen = false; lastId = lastKey = ""; int count = 0;
            while (flow.Page == ExperiencePage.Training || flow.Page == ExperiencePage.Pause)
            {
                if (GameplayVideoRecorder.Clock - caseStart > 1500) throw new TimeoutException("La prueba supera 25 min sin llegar al final.");
                if (flow.Page == ExperiencePage.Pause)
                {
                    // El visor pausa el caso si la ventana pierde el foco: se reanuda como lo haria el alumno.
                    if (!pauseLogged) { pauseLogged = true; Log("PAUSA en el paso " + (guide.Current == null ? "?" : guide.Current.Id) + "; foco=" + Application.isFocused + "; ventana activa: " + ForegroundTitle()); yield return Capture("pausa"); }
                    Focus();
                    yield return Press(() => Find("Resume training"), "Resume training");
                    yield return Seconds(.5f); continue;
                }
                pauseLogged = false;
                if (GameplayVideoRecorder.Clock >= nextFocusAt) { nextFocusAt = GameplayVideoRecorder.Clock + 1.5f; if (!Application.isFocused) { Log("Sin foco; ventana activa: " + ForegroundTitle()); Focus(); } }
                var step = guide.Current;
                if (step == null) { yield return Seconds(.3f); continue; }
                if (step.Id == "finish") { finishSeen = true; break; }
                if (step.Id != lastId) { lastId = step.Id; stepStart = GameplayVideoRecorder.Clock; count++; Log("Paso " + guide.StepNumber + "/" + guide.StepCount + " [" + step.Id + "] " + step.Title); }
                bool changedKey = step.Key != lastKey; lastKey = step.Key;
                if (changedKey) yield return ReadCard(step);
                if (guide.Current != step && guide.Current != null && guide.Current.Id != step.Id) continue;
                float limit = IsWaiting(step) ? 900 : 150;
                if (GameplayVideoRecorder.Clock - stepStart > limit) throw new TimeoutException("Paso atascado: " + step.Id + " (" + step.Key + ")");
                yield return Perform(step);
            }
            if (!finishSeen && (flow.Page == ExperiencePage.Training || flow.Page == ExperiencePage.Pause)) throw new InvalidOperationException("Fin sin llegar al paso final.");
            Log("Pasos recorridos: " + count);
        }

        static bool IsWaiting(GuidedPracticeDirector.Step s) =>
            s.Key == "a-handover-wait" || s.Key == "a-cpr-wait" || s.Key == "a-cpr-aed" || s.Key == "d-wait" || s.Key == "c-wait" || s.Key == "a-hands-off";

        IEnumerator ReadCard(GuidedPracticeDirector.Step step)
        {
            // La barra de la guia esta fija abajo en la vista: se lee con los ojos, sin mover la cabeza. Se mira al paciente.
            var point = PatientPoint();
            if (point.HasValue) { var d = point.Value - headTarget; if (d.sqrMagnitude > .0004f) headRotTarget = HeadLook(d); }
            yield return Seconds(2.4f);
            yield return Capture(step.Id + "-leer");
        }
        IEnumerator Perform(GuidedPracticeDirector.Step step)
        {
            var guide = flow.Guide; var rig = guide.Rig;
            Func<bool> stop = () => guide.Current == null || guide.Current.Id != step.Id || guide.Current.Key != step.Key;
            // Las compresiones siguen aunque cambie el texto del paso; solo paran al apartar las manos del paciente.
            Func<bool> stopId = () => guide.Current == null || guide.Current.Id != step.Id || guide.Current.Key == "a-hands-off";

            if (step.Id == "prevent-rise") { yield return PressControl(step); yield break; }
            if (step.Zone == "witness" || step.Zone == "paramedic") { yield return ZoneBubble(step, stop); yield break; }
            if (step.Gesture == GuideGesture.Compress || (step.Key == "a-handover-wait" && rig.CPR != null && rig.CPR.CanCompress))
            { yield return Compress(step.Key == "a-handover-wait" ? stop : stopId); yield break; }
            if (step.Gesture == GuideGesture.BackBlow || step.Gesture == GuideGesture.Abdominal) { yield return Choke(step.Gesture, stopId); yield break; }
            if (step.Gesture == GuideGesture.CarryPad) { yield return CarryPad(step, stop); yield break; }
            if (step.Gesture == GuideGesture.Grab) { yield return UsePhone(step, stop); yield break; }
            if (step.Gesture == GuideGesture.LeanIn) { yield return LeanIn(step, stop); yield break; }
            if (!string.IsNullOrEmpty(step.Zone) && step.Gesture != GuideGesture.None)
            {
                float t0 = GameplayVideoRecorder.Clock;
                yield return ZoneGesture(step, stop);
                // Sin respuesta tras el gesto: la misma accion existe en el panel y llega al mismo sitio.
                if (!stop() && step.Controls != null && GameplayVideoRecorder.Clock - t0 > 6) { Log("Respaldo por el panel: " + step.Id); yield return PressControl(step); }
                yield break;
            }
            if (step.Key == "a-hands-off" || step.Key == "a-handover-wait" || step.Key == "c-wait" || step.Key == "d-wait")
            { yield return Idle(step); yield break; }
            if (step.WalkOnly || step.Controls != null)
            {
                var point = PatientPoint();
                if (point.HasValue) yield return Approach(point.Value, step.WalkOnly ? 1.05f : 1.0f);
                if (step.Controls != null) yield return PressControl(step); else yield return Seconds(.5f);
                yield break;
            }
            yield return Idle(step);
        }

        /// <summary>Esperando: quieto, mirando al paciente, con las manos libres.</summary>
        IEnumerator Idle(GuidedPracticeDirector.Step step)
        {
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            RestHand(left); RestHand(right);
            var point = PatientPoint();
            if (point.HasValue) { yield return Approach(point.Value, 1.0f); yield return LookAtPoint(point.Value); }
            yield return Seconds(1f);
        }

        // --------------------------------------------------------------------------------------- pulsar el panel

        /// <summary>Mirar al testigo o a los sanitarios: aparece la burbuja con la accion y se elige con el rayo.</summary>
        IEnumerator ZoneBubble(GuidedPracticeDirector.Step step, Func<bool> stop)
        {
            var hands = flow.Guide.Rig.HandsOn;
            float t0 = GameplayVideoRecorder.Clock; Vector3 p;
            while (!hands.TryGetZonePoint(step.Zone, out p, out _) || !hands.ZoneActionable(step.Zone)) { if (stop() || GameplayVideoRecorder.Clock - t0 > 8) yield break; yield return null; }
            RestHand(left); RestHand(right);
            yield return Approach(p, 2.4f, 1.6f);
            var look = p + Vector3.up * .2f - headTarget; headRotTarget = HeadLook(look);
            yield return HeadArrive(6, positionToo: false);
            yield return WaitFor(() => flow.BubbleNames.Contains("Zone " + step.Zone), 4);
            yield return Seconds(.8f);
            yield return Capture(step.Id + "-burbuja");
            yield return Press(() => flow.ControlPath(new[] { "Zone " + step.Zone }), "burbuja " + step.Zone);
            yield return Seconds(.8f);
        }

        bool phoneGripHeld;

        /// <summary>Saca el movil como una persona: mano izquierda al bolsillo, grip medio segundo y se sube hasta la vista.</summary>
        IEnumerator TakePhone()
        {
            if (flow.PhoneRaised) yield break;
            var point = PatientPoint();
            if (point.HasValue) yield return Approach(point.Value, 1.2f);
            var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
            left.Rest = false; left.Direct = false;
            left.TargetPos = headTarget + yaw * new Vector3(-.2f, -.72f, .04f); left.TargetRot = yaw;
            yield return HandArrive(left, 5);
            sim.SetGrip(XRNode.LeftHand, true); phoneGripHeld = true;
            yield return WaitFor(() => flow.PhoneRaised, 4);
            if (!ok) throw new InvalidOperationException("El gesto del bolsillo no saca el móvil.");
            yield return Seconds(.3f);
            RaiseWrist();
            yield return HandArrive(left, 4);
            yield return Seconds(.8f);
            yield return Capture("movil-en-mano");
            RestHand(left); // el movil sigue en la mano, pero baja: la muñeca no debe quedar girada hacia la cara durante la llamada
        }

        IEnumerator PressControl(GuidedPracticeDirector.Step step)
        {
            var guide = flow.Guide;
            if (step.Controls == null) yield break;
            if (step.Controls.Any(n => n.StartsWith("Phone") || n.StartsWith("Call option")) && !flow.PhoneRaised && !flow.Review.Procedures.Manager.IsPaused) yield return TakePhone();
            if (!flow.PhoneRaised && phoneGripHeld) { sim.SetGrip(XRNode.LeftHand, false); phoneGripHeld = false; RestHand(left); }
            // Arrodillado pegado a un paciente en el suelo, la franja queda baja y el rayo choca con su cuerpo: para hablar o
            // esperar, el rescatador se incorpora y da medio paso atras, como haria cualquiera.
            var patient = PatientPoint();
            if (headTarget.y < 1.2f && patient.HasValue && patient.Value.y < .6f) yield return Approach(patient.Value, .75f, 1.5f);
            string name = null;
            yield return Press(() => { var b = flow.ControlPath(step.Controls); name = b == null ? null : b.name; return b; }, "guia:" + step.Id,
                hold: false, holdWhile: null);
            if (name == null) { yield return Seconds(.4f); yield break; }
            // "Mantener": el boton de ayuda para tumbarle se mantiene apretado hasta que termina el movimiento.
            if (name == "Action AssistPatient") yield return HoldAssistance();
            if (name.StartsWith("Intent")) { yield return Seconds(1.2f); yield return Capture("respuesta-paciente"); }
            yield return Seconds(name.StartsWith("Intent") || name.StartsWith("Phone") || name.StartsWith("Call") ? 1.6f : .6f);
        }

        IEnumerator HoldAssistance()
        {
            var body = flow.Review.GetComponent<Case01PatientPresentation>();
            if (body == null) yield break;
            var button = flow.ControlPath(new[] { "Action AssistPatient" });
            // El primer toque ya inicio la ayuda: se vuelve a apuntar al boton y se mantiene el gatillo.
            float t0 = GameplayVideoRecorder.Clock;
            while (button == null && GameplayVideoRecorder.Clock - t0 < 3) { button = flow.ControlPath(new[] { "Action AssistPatient" }); yield return null; }
            if (button == null || body.FinalPositionValidated) yield break;
            float nextLog = 0;
            yield return Press(() => flow.ControlPath(new[] { "Action AssistPatient" }), "AssistPatient",
                hold: true, holdWhile: () => { if (GameplayVideoRecorder.Clock > nextLog) { nextLog = GameplayVideoRecorder.Clock + 2; Log("Ayuda a tumbarse: asistiendo=" + body.IsAssisting + ", progreso=" + body.Progress.ToString("0.00") + ", " + body.Instruction); } return !body.FinalPositionValidated && flow.Page == ExperiencePage.Training && GameplayVideoRecorder.Clock - t0 < body.assistanceSeconds + 14; });
        }

        Button Find(string name)
        {
            foreach (var b in flow.GetComponentsInChildren<Button>())
                if (b != null && b.name == name && b.gameObject.activeInHierarchy && b.IsInteractable()) return b;
            return null;
        }

        /// <summary>Apunta con el rayo del mando derecho y aprieta el gatillo, como la prueba XR de recorrido.</summary>
        IEnumerator Press(Func<Button> get, string label, bool hold = false, Func<bool> holdWhile = null)
        {
            ok = false;
            sim.SetTrigger(XRNode.RightHand, false);
            var rays = FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None)
                .Where(r => r.handedness == InteractorHandedness.Right && r.enableUIInteraction).ToArray();
            Button button = null; int stable = 0; float t0 = GameplayVideoRecorder.Clock; bool straight = false;
            bool wrist = false; // solo Pausa, Finalizar, Guia y Repetir estan en la muñeca izquierda; lo demas son burbujas
            while (GameplayVideoRecorder.Clock - t0 < 8 && stable < 3)
            {
                if (flow.IsTransitioning) { stable = 0; yield return null; continue; }
                var current = get();
                if (current != button) { button = current; stable = 0; }
                // El panel de la muñeca esta oculto con la mano baja: se gira para que aparezca antes de buscar el boton.
                if (button == null && left.Rest && (label == "Finish training" || label == "Pause training" || label == "Toggle guide" || label == "Repeat instruction")) RaiseWrist();
                if (button == null) { yield return null; continue; }
                Canvas.ForceUpdateCanvases();
                var center = button.transform.TransformPoint(((RectTransform)button.transform).rect.center);
                var buttonCanvas = button.GetComponentInParent<Canvas>();
                var forward = (buttonCanvas != null ? buttonCanvas.rootCanvas : flow.InterfaceCanvas).transform.forward;
                bool strip = flow.BubbleNames.Contains(button.name);
                right.Rest = false; right.Direct = false;
                wrist = flow.UsesSidePanel && (button.name == "Pause training" || button.name == "Finish training" || button.name == "Toggle guide" || button.name == "Repeat instruction");
                if (wrist && left.Rest) RaiseWrist();   // una sola vez: si se recalcula con la cabeza girando, el panel nunca se queda quieto
                Vector3 position;
                if (straight) position = center - forward * .8f;
                else position = headTarget + Quaternion.Euler(0, headRot.eulerAngles.y, 0) * new Vector3(.22f, -.26f, .36f);
                right.TargetPos = position;
                right.TargetRot = straight ? Quaternion.LookRotation(forward, Vector3.up) : Quaternion.LookRotation(center - position, Vector3.up);
                // La franja de dialogo y la muñeca no se persiguen con la cabeza: la franja sigue a la vista y se alcanza con la mano.
                if (!strip && !wrist) headRotTarget = HeadLook(center - headTarget);
                yield return null;
                if (flow.IsTransitioning || button == null || !button.gameObject.activeInHierarchy || get() != button) { stable = 0; continue; }
                bool hovered = false;
                foreach (var ray in rays)
                {
                    if (!ray.isActiveAndEnabled) continue;
                    if (!ray.TryGetCurrentUIRaycastResult(out var hit)) continue;
                    var hitButton = hit.gameObject == null ? null : hit.gameObject.GetComponentInParent<Button>();
                    if (ray.TryGetCurveEndPoint(out _) == EndPointType.UI && hitButton == button) { hovered = true; break; }
                }
                // Solo cuenta con las dos manos quietas: si la mano (o el panel de la muñeca que lleva encima) aun se esta
                // colocando, el sistema de interfaz toma el gatillo por un arrastre y no hay clic (pasaba al grabar el video).
                bool settled = (right.Pos - right.TargetPos).sqrMagnitude < .004f * .004f && right.Vel.sqrMagnitude < .02f * .02f &&
                    (!wrist || (left.Pos - left.TargetPos).sqrMagnitude < .004f * .004f && left.Vel.sqrMagnitude < .02f * .02f);
                stable = hovered && settled ? stable + 1 : 0;
                if (!straight && GameplayVideoRecorder.Clock - t0 > 3.5f) straight = true;
            }
            if (stable < 3 || button == null)
            {
                string why = "";
                if (button != null)
                {
                    var target = button.transform.TransformPoint(((RectTransform)button.transform).rect.center);
                    var toTarget = target - right.Pos; float far = toTarget.magnitude;
                    foreach (var hit in Physics.RaycastAll(right.Pos, toTarget / Mathf.Max(far, .01f), far, ~0, QueryTriggerInteraction.Collide))
                        why += " [bloquea " + hit.collider.name + " a " + hit.distance.ToString("0.00") + " m]";
                    why += " (boton a " + far.ToString("0.00") + " m, " + (flow.BubbleNames.Contains(button.name) ? "franja" : "otro") + ")";
                }
                RestHand(right); if (wrist) RestHand(left); Log("No se pudo apuntar a " + label + why); yield break;
            }
            int received = 0; var listener = new UnityEngine.Events.UnityAction(() => received++);
            button.onClick.AddListener(listener);
            sim.SetTrigger(XRNode.RightHand, true);
            if (hold)
            {
                float h0 = GameplayVideoRecorder.Clock;
                while ((holdWhile == null || holdWhile()) && GameplayVideoRecorder.Clock - h0 < 30) yield return null;
            }
            else yield return Seconds(.12f);
            sim.SetTrigger(XRNode.RightHand, false);
            yield return Seconds(.35f);
            if (button != null) button.onClick.RemoveListener(listener);
            ok = received > 0 || hold;
            RestHand(right);
            if (wrist) RestHand(left);
        }

        /// <summary>Gira la muñeca izquierda hacia la cara, como al mirar el reloj: el panel de acciones aparece sobre la mano.</summary>
        void RaiseWrist()
        {
            var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
            var position = headTarget + yaw * new Vector3(-.15f, -.32f, .40f);
            var up = (headTarget - position).normalized;
            left.Rest = false; left.Direct = false;
            left.TargetPos = position;
            left.TargetRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(yaw * Vector3.forward, up), up);
        }

        // ---------------------------------------------------------------------------------------- gestos del cuerpo

        Vector3? PatientPoint()
        {
            var rig = flow.Guide?.Rig;
            if (rig != null && rig.Visuals != null && rig.Visuals.ChestAnchor != null && rig.Choking != null && rig.CPR != null && rig.Manager != null
                && rig.Manager.MedicalSession != null && !rig.Manager.MedicalSession.Capabilities.usesObservedPatientData)
                return rig.Visuals.ChestRestPosition;
            var body = flow.Review.GetComponent<Case01PatientPresentation>();
            if (body != null && body.IsActive) return Vector3.Lerp(body.PelvisPosition, body.HeadPosition, .6f);
            return null;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        /// <summary>Mirada sin alabeo: yaw y cabeceo limitados (una persona no mira en vertical ni tumba la cabeza). LookRotation con una direccion casi vertical daba vistas giradas 90 grados en el video.</summary>
        Quaternion HeadLook(Vector3 d)
        {
            var flat = Flat(d); float yaw = flat.sqrMagnitude > .0001f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : headRot.eulerAngles.y;
            float pitch = -Mathf.Atan2(d.y, Mathf.Max(flat.magnitude, .0001f)) * Mathf.Rad2Deg;
            return Quaternion.Euler(Mathf.Clamp(pitch, -50f, 72f), yaw, 0);
        }

        /// <summary>Camina (suave) hasta quedar a esa distancia horizontal del punto, mirando hacia el.</summary>
        IEnumerator Approach(Vector3 point, float distance, float height = -1)
        {
            var away = Flat(headTarget - point);
            if (away.magnitude > distance + .25f || away.sqrMagnitude < .0004f)
            {
                var dir = away.sqrMagnitude < .0004f ? Vector3.back : away.normalized;
                var pos = point + dir * distance;
                headTarget = new Vector3(pos.x, height > 0 ? height : headTarget.y, pos.z);
            }
            else if (height > 0) headTarget = new Vector3(headTarget.x, height, headTarget.z);
            headRotTarget = HeadLook(point - headTarget);
            yield return HeadArrive(14);
        }

        IEnumerator LookAtPoint(Vector3 point)
        {
            var d = point - headTarget; if (d.sqrMagnitude < .0004f) yield break;
            headRotTarget = HeadLook(d);
            yield return HeadArrive(4, positionToo: false);
        }

        IEnumerator ZoneGesture(GuidedPracticeDirector.Step step, Func<bool> stop)
        {
            var hands = flow.Guide.Rig.HandsOn;
            float t0 = GameplayVideoRecorder.Clock; Vector3 p; float radius;
            while (!hands.TryGetZonePoint(step.Zone, out p, out radius) || !hands.ZoneActionable(step.Zone))
            {
                if (stop() || GameplayVideoRecorder.Clock - t0 > 6) yield break;
                yield return null;
            }
            // Paciente en el suelo: arrodillado cerca (con .6 m los brazos no llegaban sin estirarse). Sentado o de pie: a un paso,
            // de frente, sin meter la cabeza en la suya.
            bool floor = p.y < .55f;
            float height = floor ? Mathf.Clamp(p.y + .65f, .95f, 1.6f) : Mathf.Clamp(p.y + .45f, 1.35f, 1.65f);
            float distance = step.Zone == "witness" || step.Zone == "paramedic" ? 1.1f : (step.Zone.StartsWith("aed") || step.Zone.StartsWith("tool") ? .75f : floor ? .3f : .62f);
            // Atragantamiento: tras las maniobras se reevalua DE FRENTE (la guia dice «Ponte delante»), no desde la espalda.
            var choke = flow.Guide.Rig.Choking;
            if (choke != null && choke.IsChokingCase && step.Zone == "shoulders" && !floor)
            {
                var front = Flat(choke.Anterior);
                if (front.sqrMagnitude > 1e-4f && Vector3.Dot(Flat(headTarget - p), front) < .1f)
                {
                    // La rodea por su costado (sin atravesarla) y queda delante.
                    front.Normalize(); var aside = Vector3.Cross(Vector3.up, front).normalized;
                    if (Vector3.Dot(aside, Flat(headTarget - p)) < 0) aside = -aside;
                    headTarget = new Vector3(p.x, height, p.z) + aside * .85f; headRotTarget = HeadLook(p - headTarget);
                    yield return HeadArrive(8);
                    headTarget = new Vector3(p.x, height, p.z) + front * (distance + .6f);
                }
            }
            yield return Approach(p, distance, height);
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            // La mano llega al punto con la palma hacia el paciente.
            right.Rest = false; right.Direct = false;
            // La mano se apoya SOBRE la ropa: el punto de la zona esta en la superficie del cuerpo, asi que se para unos cm antes,
            // del lado del rescatador (el contacto se acepta dentro del margen de HandsOnInteraction).
            Func<Vector3> pointNow = () =>
            {
                var q = hands.TryGetZonePoint(step.Zone, out var z, out _) ? z : p;
                if (step.Zone == "witness" || step.Zone == "paramedic" || step.Zone.StartsWith("aed") || step.Zone.StartsWith("tool")) return q;
                var toward = headTarget - q; toward.y = Mathf.Max(toward.y, 0);
                return toward.sqrMagnitude < 1e-4f ? q : q + toward.normalized * .045f;
            };
            right.TargetPos = pointNow(); right.TargetRot = HandRotation(pointNow());
            for (float s = 0; s < 3 && !HandNear(right, pointNow(), .05f) && !stop(); s += GameplayVideoRecorder.ClockDelta) { right.TargetPos = pointNow(); yield return null; }
            Log("Zona " + step.Zone + ": mano a " + Vector3.Distance(right.Pos, pointNow()).ToString("0.00") + " m del punto " + pointNow().ToString("0.00") + ", cabeza " + headTarget.ToString("0.00") + ", accion=" + (hands.ZoneLabel(step.Zone) ?? "ninguna") + ", actuable=" + hands.ZoneActionable(step.Zone));
            yield return Capture(step.Id + "-mano");
            var side = Vector3.Cross(Vector3.up, Flat(p - headTarget)).normalized;
            float end;
            switch (step.Gesture)
            {
                case GuideGesture.Shake:
                    sim.SetTrigger(XRNode.RightHand, true); right.Direct = true; end = GameplayVideoRecorder.Clock + 4.5f;
                    for (float s = 0; GameplayVideoRecorder.Clock < end && !stop(); s += GameplayVideoRecorder.ClockDelta)
                    { right.TargetPos = pointNow() + side * Mathf.Sin(s * 18f) * .03f; yield return null; }
                    break;
                case GuideGesture.Hold:
                    sim.SetTrigger(XRNode.RightHand, true); end = GameplayVideoRecorder.Clock + 9f;
                    while (GameplayVideoRecorder.Clock < end && !stop()) { right.TargetPos = pointNow(); yield return null; }
                    break;
                default: // Press
                    for (int attempt = 0; attempt < 3 && !stop(); attempt++)
                    {
                        sim.SetTrigger(XRNode.RightHand, true);
                        end = GameplayVideoRecorder.Clock + (step.Zone == "aed-shock" ? 1.2f : .5f);
                        while (GameplayVideoRecorder.Clock < end && !stop()) { right.TargetPos = pointNow(); yield return null; }
                        sim.SetTrigger(XRNode.RightHand, false);
                        yield return Seconds(.7f);
                    }
                    break;
            }
            sim.SetTrigger(XRNode.RightHand, false);
            right.Direct = false;
            yield return Seconds(.4f);
            RestHand(right);
        }

        IEnumerator LeanIn(GuidedPracticeDirector.Step step, Func<bool> stop)
        {
            var hands = flow.Guide.Rig.HandsOn;
            float t0 = GameplayVideoRecorder.Clock; Vector3 p;
            while (!hands.TryGetZonePoint(step.Zone, out p, out _)) { if (stop() || GameplayVideoRecorder.Clock - t0 > 6) yield break; yield return null; }
            RestHand(left); RestHand(right);
            var away = Flat(headTarget - p); away = away.sqrMagnitude < .01f ? Vector3.back : away.normalized;
            // Tumbado: la cabeza queda encima de la cara; de pie: frente a frente.
            headTarget = p.y < .8f ? p + Vector3.up * .3f + away * .12f : p + away * .3f + Vector3.up * .08f;
            headRotTarget = HeadLook(p - headTarget);
            yield return HeadArrive(10);
            yield return Capture(step.Id + "-cara");
            float end = GameplayVideoRecorder.Clock + 9f;
            while (GameplayVideoRecorder.Clock < end && !stop()) yield return null;
            if (stop()) yield return Seconds(.5f);
            // Se incorpora de nuevo.
            headTarget += Vector3.up * .25f + away * .35f;
            headRotTarget = HeadLook(p - headTarget);
            yield return HeadArrive(4);
        }

        /// <summary>Compresiones con los dos grips: el recorrido de las manos reproduce la profundidad y el ritmo del caso.</summary>
        IEnumerator Compress(Func<bool> stop)
        {
            var cpr = flow.Guide.Rig.CPR; var visuals = flow.Guide.Rig.Visuals;
            if (cpr == null || visuals == null) { yield return Seconds(.5f); yield break; }
            var rest = cpr.ChestRestPosition; var n = cpr.ChestAnchor.up;
            var headDir = Vector3.ProjectOnPlane(visuals.ChinAnchor.position - rest, n);
            headDir = headDir.sqrMagnitude < 1e-4f ? cpr.ChestAnchor.forward : headDir.normalized;
            var side = Vector3.Cross(n, headDir).normalized;
            if (Vector3.Dot(side, Flat(headTarget - rest)) < 0) side = -side;
            // De rodillas junto al pecho.
            // Hombros encima de las manos: la cabeza queda sobre el pecho, como en la RCP real (brazos rectos y verticales).
            headTarget = rest - side * .08f + n * .68f;   // ojos algo pasada la linea media; el juego decide el lado por el cuerpo, no por los ojos
            headRotTarget = HeadLook(rest - side * .3f - headTarget);
            yield return HeadArrive(14);
            var rotation = Quaternion.LookRotation(headDir, n);
            left.Rest = right.Rest = false; left.Direct = right.Direct = false;
            Func<float, Vector3> mid = e => cpr.ChestRestPosition + cpr.ChestAnchor.up * e;
            left.TargetRot = right.TargetRot = rotation;
            left.TargetPos = mid(.06f) - side * .04f; right.TargetPos = mid(.06f) + side * .04f;
            yield return HandArrive(left, 6); yield return HandArrive(right, 6);
            sim.SetGrip(XRNode.LeftHand, true); sim.SetGrip(XRNode.RightHand, true);
            yield return Seconds(.35f);
            yield return Capture("rcp-manos");
            left.Direct = right.Direct = true;
            // Ritmo fijo de 110/min: un ciclo cada 0,545 s del reloj sin escala (GameplayVideoRecorder.Clock). La fase sale del reloj, no se
            // acumula fotograma a fotograma: sin aleatoriedad y con Time.captureFramerate sigue siendo el reloj de simulacion.
            const float period = .545f;
            float captured = 0, started = GameplayVideoRecorder.Clock;
            while (!stop() && cpr.CanCompress)
            {
                float phase = (GameplayVideoRecorder.Clock - started) / period;
                float depth = .0275f * (1 - Mathf.Cos(phase * Mathf.PI * 2));
                float e = .04f - depth;
                var n2 = cpr.ChestAnchor.up;
                left.TargetPos = cpr.ChestRestPosition + n2 * e - side * .04f; right.TargetPos = cpr.ChestRestPosition + n2 * e + side * .04f;
                left.TargetRot = right.TargetRot = Quaternion.LookRotation(headDir, n2);
                // Una sola captura (guardar el PNG detiene un instante las compresiones): despues de unos segundos de ritmo estable.
                if (captured == 0 && GameplayVideoRecorder.Clock - started > 6f && depth > .05f) { captured = 1; yield return Capture("rcp-comprimiendo"); }
                yield return null;
            }
            // Retira las manos hacia arriba (analisis del DEA o fin de las compresiones).
            left.Direct = right.Direct = false;
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            left.TargetPos = mid(.3f) - side * .1f; right.TargetPos = mid(.3f) + side * .1f;
            yield return Seconds(.5f);
            RestHand(left); RestHand(right);
            // Se incorpora sobre sus rodillas, en su lado: para analizar, descargar o pasar al siguiente paso.
            headTarget = rest + side * .45f + n * .5f; headTarget.y = Mathf.Max(headTarget.y, .85f);
            headRotTarget = HeadLook(rest - headTarget);
            yield return HeadArrive(6);
        }

        /// <summary>Golpes en la espalda o compresiones abdominales detras del paciente.</summary>
        IEnumerator Choke(GuideGesture gesture, Func<bool> stop)
        {
            var choking = flow.Guide.Rig.Choking; var visuals = flow.Guide.Rig.Visuals;
            if (choking == null || visuals == null) { yield return Seconds(.5f); yield break; }
            var chest = visuals.ChestRestPosition;
            // Detras del paciente, algo por encima del pecho para mirar por encima del hombro.
            // Pegado a la espalda del paciente, asomado por encima de su hombro: los brazos le rodean sin atravesarle.
            var chokeSide = Vector3.Cross(choking.Anterior, choking.HeadDirection).normalized;
            Func<Vector3> behind = () => gesture == GuideGesture.BackBlow
                ? chest - choking.Anterior * .42f + chokeSide * .3f + Vector3.up * .36f
                : chest - choking.Anterior * .42f + chokeSide * .22f + Vector3.up * .38f;   // ojos por encima del hombro, nunca dentro del pelo
            headTarget = behind(); headTarget.y = Mathf.Max(headTarget.y, 1.3f);
            headRotTarget = HeadLook(chest - headTarget + Vector3.down * .1f);
            yield return HeadArrive(14);
            left.Rest = right.Rest = false; left.Direct = right.Direct = false;
            bool back = gesture == GuideGesture.BackBlow;
            PoseChoking(choking, back, 0, true);
            yield return HandArrive(left, 6); yield return HandArrive(right, 6);
            sim.SetGrip(XRNode.LeftHand, true); sim.SetGrip(XRNode.RightHand, true);
            yield return Seconds(.4f);
            yield return Capture(back ? "golpes-manos" : "abdominal-manos");
            left.Direct = right.Direct = true;
            int done = 0; bool shot = false;
            while (!stop() && choking.CanAct && (choking.PendingAction == (back ? ChokingInteractionController.BackBlows : ChokingInteractionController.AbdominalThrusts)))
            {
                // Un gesto: reposo, empujar unos 5 cm y volver al reposo.
                const float down = .25f, up = .3f, pause = .22f;
                for (float s = 0; s < down; s += GameplayVideoRecorder.ClockDelta)
                { PoseChoking(choking, back, .055f * Mathf.SmoothStep(0, 1, s / down), false); yield return null; }
                PoseChoking(choking, back, .055f, false);
                if (!shot && done == 2) { shot = true; yield return Capture(back ? "golpes-golpe" : "abdominal-empuje"); }
                yield return null;
                for (float s = 0; s < up; s += GameplayVideoRecorder.ClockDelta)
                { PoseChoking(choking, back, .055f * (1 - Mathf.SmoothStep(0, 1, s / up)), false); yield return null; }
                for (float s = 0; s < pause; s += GameplayVideoRecorder.ClockDelta) { PoseChoking(choking, back, 0, false); yield return null; }
                done++;
            }
            left.Direct = right.Direct = false;
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            yield return Seconds(.4f);
            RestHand(left); RestHand(right);
        }

        void PoseChoking(ChokingInteractionController choking, bool back, float travel, bool smooth)
        {
            var direction = choking.GestureDirection; var rest = choking.RestPosition;
            var rotation = Quaternion.LookRotation(choking.HeadDirection, choking.Anterior);
            if (back)
            {
                left.TargetPos = choking.SupportPosition; left.TargetRot = rotation;
                right.TargetPos = rest + direction * travel; right.TargetRot = rotation;
            }
            else
            {
                var side = Vector3.Cross(choking.Anterior, choking.HeadDirection).normalized * .045f;
                left.TargetPos = rest + direction * travel - side; right.TargetPos = rest + direction * travel + side;
                left.TargetRot = right.TargetRot = rotation;
            }
        }

        /// <summary>Coge el movil con el grip y lo usa con el gatillo; si no se deja coger, usa la misma accion del panel.</summary>
        IEnumerator UsePhone(GuidedPracticeDirector.Step step, Func<bool> stop)
        {
            SelectByState();
            var rig = flow.Guide.Rig;
            var tool = rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == MedicalToolKind.Phone && t.gameObject.activeInHierarchy);
            if (tool == null) { Log("Movil: no hay herramienta del telefono en la escena"); yield return FallbackCall(step); yield break; }
            Log("Movil: herramienta en " + tool.transform.position.ToString("0.00") + ", cabeza en " + headTarget.ToString("0.00"));
            yield return Approach(tool.transform.position, .35f, tool.transform.position.y + .7f);
            for (int attempt = 0; attempt < 3 && !stop(); attempt++)
            {
                right.Rest = false; right.Direct = false;
                right.TargetPos = tool.transform.position; right.TargetRot = HandRotation(tool.transform.position);
                yield return HandArrive(right, 5);
                sim.SetGrip(XRNode.RightHand, true);
                yield return WaitFor(() => tool.IsHeld, 1.5f);
                if (!ok) { Log("Movil: no se agarra (mano a " + Vector3.Distance(right.Pos, tool.transform.position).ToString("0.00") + " m; CanBeGrabbed=" + tool.CanBeGrabbed + ", visible=" + tool.GetComponentsInChildren<Renderer>().Any(r => r.enabled) + ")"); LogInteractors(tool); sim.SetGrip(XRNode.RightHand, false); yield return Seconds(.4f); continue; }
                // Lo acerca para mirarlo y lo usa con el gatillo.
                right.TargetPos = headTarget + Quaternion.Euler(0, headRot.eulerAngles.y, 0) * new Vector3(.12f, -.18f, .38f);
                yield return Seconds(.8f);
                yield return Capture("movil-en-mano");
                sim.SetTrigger(XRNode.RightHand, true); yield return Seconds(.3f); sim.SetTrigger(XRNode.RightHand, false);
                float t0 = GameplayVideoRecorder.Clock;
                while (!stop() && GameplayVideoRecorder.Clock - t0 < 4) yield return null;
                break;
            }
            sim.SetGrip(XRNode.RightHand, false);
            yield return Seconds(.4f);
            RestHand(right);
            if (!stop()) yield return FallbackCall(step);
        }

        /// <summary>El simulador mantiene el grip pulsado: con "StateChange" la seleccion se perdia si el borde llegaba antes del hover.</summary>
        static void SelectByState()
        {
            foreach (var n in FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None))
                n.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
        }

        /// <summary>Diagnostico: que ve cada interactor de mano al intentar agarrar un instrumento.</summary>
        void LogInteractors(MedicalPhysicalTool tool)
        {
            var grab = tool.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
            var cols = tool.GetComponentsInChildren<Collider>(true);
            Log("Agarre: interactable=" + (grab != null) + ", enabled=" + (grab != null && grab.enabled) + ", capas=" + (grab != null ? grab.interactionLayers.value : 0) + ", colliders=" + cols.Length + "/" + cols.Count(c => c.enabled && c.gameObject.activeInHierarchy));
            foreach (var n in FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None))
                Log("Agarre: " + n.name + " mano=" + n.handedness + " activo=" + n.isActiveAndEnabled + " hover=" + n.hasHover + " select=" + n.hasSelection + " capas=" + n.interactionLayers.value + " dist=" + Vector3.Distance(n.transform.position, tool.transform.position).ToString("0.00") + " selIn=" + n.selectInput.ReadIsPerformed() + "/" + n.selectInput.ReadValue().ToString("0.00") + " manager=" + (n.interactionManager != null) + " selMode=" + n.selectActionTrigger + " sobre=" + string.Join(",", n.interactablesHovered.Select(h => h.transform.name)) + " allowSel=" + n.allowSelect + " activa=" + n.isSelectActive + " selectable=" + (grab != null && n.hasHover && grab.IsSelectableBy((UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor)n)));
        }

        IEnumerator FallbackCall(GuidedPracticeDirector.Step step)
        {
            var rule = flow.Review.Manager.MedicalDefinition.actions.FirstOrDefault(a => a.action == "CallEmergencyServices");
            if (rule == null) yield break;
            var phoneTool = flow.Guide.Rig == null ? null : flow.Guide.Rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == MedicalToolKind.Phone && t.gameObject.activeInHierarchy);
            if (phoneTool != null && flow.ControlPath(new[] { "Action " + rule.id, "Open actions" }) == null)
            { Log("Respaldo: se acciona el telefono con Use() (el gatillo del mando)"); phoneTool.Use(); yield return Seconds(.8f); yield break; }
            Log("Respaldo por el panel: llamada al 112");
            var path = new[] { "Action " + rule.id, "Open actions" };
            yield return Press(() => flow.ControlPath(path), "llamar 112");
            yield return Seconds(.8f);
        }

        /// <summary>Coge el parche pelado y lo lleva al recuadro del pecho.</summary>
        IEnumerator CarryPad(GuidedPracticeDirector.Step step, Func<bool> stop)
        {
            SelectByState();
            var rig = flow.Guide.Rig; var aed = rig.AED;
            bool isRight = !aed.State.RightPad;
            var kind = isRight ? MedicalToolKind.RightPad : MedicalToolKind.LeftPad;
            var tool = rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == kind);
            var anchor = isRight ? rig.Visuals.AedRightPadAnchor : rig.Visuals.AedLeftPadAnchor;
            if (tool == null || anchor == null) { yield return Seconds(.5f); yield break; }
            var hand = right;
            for (int attempt = 0; attempt < 4 && !stop(); attempt++)
            {
                yield return Approach(tool.transform.position, .7f, 1.2f);
                hand.Rest = false; hand.Direct = false;
                hand.TargetPos = tool.transform.position; hand.TargetRot = HandRotation(tool.transform.position);
                yield return HandArrive(hand, 5);
                sim.SetGrip(XRNode.RightHand, true);
                yield return WaitFor(() => tool.IsHeld, 1.5f);
                if (!ok) { Log("Parche: no se agarra"); LogInteractors(tool); sim.SetGrip(XRNode.RightHand, false); yield return Seconds(.4f); continue; }
                yield return Seconds(.3f);
                // El parche conserva su giro respecto a la mano: se gira la mano para que quede como el recuadro.
                var delta = anchor.rotation * Quaternion.Inverse(tool.transform.rotation);
                var handRotation = delta * hand.Rot;
                var from = hand.Pos; var target = anchor.position;
                yield return Approach(target, .35f, target.y + .7f);
                hand.TargetRot = handRotation;
                for (float s = 0; s < 1.4f; s += GameplayVideoRecorder.ClockDelta)
                {
                    hand.TargetPos = Vector3.Lerp(from, target, Mathf.SmoothStep(0, 1, s / 1.4f)) + Vector3.up * .05f * Mathf.Sin(Mathf.Clamp01(s / 1.4f) * Mathf.PI);
                    yield return null;
                }
                hand.TargetPos = target; yield return Seconds(.4f);
                yield return Capture("parche-sobre-pecho");
                sim.SetGrip(XRNode.RightHand, false);
                yield return Seconds(.8f);
                if (stop()) break;
            }
            sim.SetGrip(XRNode.RightHand, false);
            RestHand(right);
            yield return Seconds(.3f);
        }

        // ----------------------------------------------------------------------------------------- terminar

        IEnumerator Finish(string id)
        {
            yield return Capture("final-paso");
            for (int attempt = 0; attempt < 3 && flow.Page != ExperiencePage.Finish; attempt++)
            {
                yield return Press(() => Find("Finish training"), "Finish training");
                Log("Finalizar intento " + (attempt + 1) + ": clic=" + ok + ", pagina=" + flow.Page);
                yield return WaitFor(() => flow.Page == ExperiencePage.Finish, 4);
            }
            yield return Seconds(.6f);
            yield return Press(() => Find("Confirm finish"), "Confirm finish");
            Log("Confirmar: clic=" + ok + ", pagina=" + flow.Page);
            yield return WaitFor(() => flow.Page == ExperiencePage.Results, 15);
            if (!ok) throw new InvalidOperationException("No se llega a la pantalla de resultados.");
            yield return Seconds(1.2f);
            yield return Capture("resultados");
            for (int tab = 1; tab <= 2; tab++)
            {
                int index = tab;
                yield return Press(() => Find("Results tab " + index), "Results tab " + tab);
                yield return Seconds(.8f);
                yield return Capture("resultados-" + (tab + 1));
            }
            if (!flow.Review.HasResult) throw new InvalidOperationException("La prueba terminó sin resultado.");
            if (!finishSeen) throw new InvalidOperationException("No se recorrio la guia completa.");
            var own = uiProblems.Where(p => p.Key.StartsWith(caseId + ":")).Select(p => p.Value).ToArray();
            if (own.Length > 0) throw new InvalidOperationException("Interfaz fuera de la zona comoda: " + string.Join("; ", own));
        }

        // ----------------------------------------------------------------------------------------- pose y ritmo

        void SyncFromCamera()
        {
            var view = sim.View != null ? sim.View.transform : Camera.main.transform;
            headPos = headTarget = view.position; headRot = headRotTarget = view.rotation; headVel = Vector3.zero;
            foreach (var limb in new[] { left, right }) { limb.Rest = true; limb.Direct = false; limb.Vel = Vector3.zero; limb.Pos = limb.TargetPos = headPos; limb.Rot = limb.TargetRot = headRot; }
            poseReady = true;
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            sim.SetTrigger(XRNode.LeftHand, false); sim.SetTrigger(XRNode.RightHand, false);
        }

        void AimHand(Limb limb, Vector3 position, Quaternion rotation) { limb.Rest = false; limb.Direct = false; limb.TargetPos = position; limb.TargetRot = rotation; }
        void RestHand(Limb limb) { limb.Rest = true; limb.Direct = false; }

        Quaternion HandRotation(Vector3 toward)
        {
            var d = Flat(toward - headTarget);
            return Quaternion.LookRotation(d.sqrMagnitude < 1e-4f ? Vector3.forward : d.normalized, Vector3.up) * Quaternion.Euler(25, 0, 0);
        }

        static bool HandNear(Limb limb, Vector3 point, float distance) => (limb.Pos - point).sqrMagnitude < distance * distance;

        void LateUpdate()
        {
            if (!poseReady || sim == null) return;
            float dt = GameplayVideoRecorder.ClockDelta; if (dt <= 0) return;
            headPos = Vector3.SmoothDamp(headPos, headTarget, ref headVel, .45f, 1.25f, dt);
            float turn = 1 - Mathf.Exp(-4.5f * dt);
            headRot = Quaternion.RotateTowards(headRot, Quaternion.Slerp(headRot, headRotTarget, turn), 140f * dt);
            // Un balanceo minimo de la cabeza: se nota que hay una persona, no una camara fija.
            float t = GameplayVideoRecorder.Clock;
            var sway = new Vector3(Mathf.Sin(t * .9f) * .0025f, Mathf.Sin(t * 1.3f) * .003f, Mathf.Sin(t * .7f) * .002f);
            var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
            foreach (var limb in new[] { left, right })
            {
                if (limb.Rest)
                {
                    // Mientras el DEA analiza o va a descargar nadie toca al paciente: el rescatador levanta las manos
                    // y se aparta (en reposo bajo, arrodillado sobre un paciente en el suelo, las manos quedaban encima de el).
                    var aedNow = flow != null && flow.Guide != null && flow.Guide.Rig != null ? flow.Guide.Rig.AED : null;
                    bool handsOff = aedNow != null && aedNow.RequiresNoContact;
                    var offset = handsOff ? new Vector3(Mathf.Sign(limb.Offset.x) * .26f, -.2f, .06f) : limb.Offset;
                    limb.TargetPos = headPos + yaw * offset;
                    limb.TargetRot = handsOff ? yaw * Quaternion.Euler(-55, 0, limb.Roll) : yaw * Quaternion.Euler(35, 0, limb.Roll);
                }
                if (limb.Direct) { limb.Pos = limb.TargetPos; limb.Rot = limb.TargetRot; limb.Vel = Vector3.zero; }
                else
                {
                    limb.Pos = Vector3.SmoothDamp(limb.Pos, limb.TargetPos, ref limb.Vel, .16f, 2.4f, dt);
                    limb.Rot = Quaternion.Slerp(limb.Rot, limb.TargetRot, 1 - Mathf.Exp(-9f * dt));
                }
            }
            sim.SetHeadPose(headPos + sway, headRot);
            sim.SetControllerPose(XRNode.LeftHand, left.Pos + sway * 1.5f, left.Rot);
            sim.SetControllerPose(XRNode.RightHand, right.Pos + sway * 1.5f, right.Rot);
        }

        IEnumerator HeadArrive(float timeout, bool positionToo = true)
        {
            float t0 = GameplayVideoRecorder.Clock;
            while (GameplayVideoRecorder.Clock - t0 < timeout)
            {
                bool near = (!positionToo || (headPos - headTarget).sqrMagnitude < .0009f) && Quaternion.Angle(headRot, headRotTarget) < 4f;
                if (near) break;
                yield return null;
            }
            yield return Seconds(.1f);
        }

        IEnumerator HandArrive(Limb limb, float timeout)
        {
            float t0 = GameplayVideoRecorder.Clock;
            while (GameplayVideoRecorder.Clock - t0 < timeout && ((limb.Pos - limb.TargetPos).sqrMagnitude > .0004f || Quaternion.Angle(limb.Rot, limb.TargetRot) > 6)) yield return null;
        }

        static IEnumerator Seconds(float seconds) { for (float s = 0; s < seconds; s += GameplayVideoRecorder.ClockDelta) yield return null; }

        IEnumerator WaitFor(Func<bool> condition, float timeout)
        {
            float t0 = GameplayVideoRecorder.Clock; ok = false;
            while (GameplayVideoRecorder.Clock - t0 < timeout) { if (condition()) { ok = true; yield break; } yield return null; }
            ok = condition();
        }

        IEnumerator WaitIdle(Func<bool> condition, float timeout)
        {
            yield return WaitFor(condition, timeout);
            if (!ok) throw new TimeoutException("Espera agotada.");
        }

        readonly Dictionary<string, string> uiProblems = new Dictionary<string, string>();

        /// <summary>Cada lienzo visible debe estar a 0,7 m o mas del ojo y ocupar menos de 40 grados en horizontal.</summary>
        void CheckUiComfort(string label)
        {
            foreach (var problem in flow.UiComfortProblems())
            {
                bool near = problem.Contains(" esta a "); int cut = problem.IndexOf(near ? " esta a " : " ocupa ", StringComparison.Ordinal);
                string key = caseId + ": " + problem.Substring(0, cut) + (near ? " cerca" : " ancho");
                if (uiProblems.ContainsKey(key)) continue;
                uiProblems[key] = problem + " (captura " + label + ")";
                Log("UI INCOMODA: " + uiProblems[key]);
            }
        }

        IEnumerator Capture(string label)
        {
            yield return new WaitForEndOfFrame();
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); texture.Apply();
            CheckUiComfort(label);
            string path = Path.Combine(output, caseId + "-" + (++shots).ToString("00") + "-" + label + ".png");
            File.WriteAllBytes(path, RuntimeCapture.EncodePng(texture));
            Destroy(texture);
        }
    }
}
