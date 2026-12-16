using EmergencyVR.Patient.Presentation;
using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    public sealed class CPRInteractionController : MonoBehaviour
    {
        MedicalProcedureRig rig;
        PatientVisualController visuals;
        CPRSampleEvaluator evaluator;
        Transform leftHand,rightHand;
        float shownDepth;
        float lastError,lastAngle;
        bool manualContact,proximityContact,lastBothHands,hasSample;
        string lastSource="NONE";
        // Live rhythm feedback (presentation only: it reads what the evaluator already produces and never submits actions).
        readonly double[] beatTimes=new double[6];int beatCount;
        double lastBeatClock=double.NegativeInfinity;
        float cyclePeak,lastPeak,lastContactAt=-100;
        int cycleCount;
        public const int CompressionsPerCycle=30;
        public const float MetronomeRate=110;
        /// <summary>The rhythm panel is shown while the patient needs CPR and the learner has hands on or near the chest (and for 8 s after).</summary>
        public bool FeedbackVisible => CanCompress&&(manualContact||proximityContact||EmergencyVR.Desktop.GameplayVideoRecorder.Clock-lastContactAt<8f);
        public bool Touching => manualContact||proximityContact;
        public bool HasManualContact => manualContact;
        public string LastSource => lastSource;
        /// <summary>Current virtual travel of the hands (metres); 0 when released.</summary>
        public float ShownDepth => shownDepth;
        /// <summary>Peak travel of the last completed compression (metres).</summary>
        public float LastPeakDepth => lastPeak;
        /// <summary>The depth comes from controller travel, not from a mouse drag, so it is shown to the learner as a measure.</summary>
        public bool DepthIsMeasured => lastSource!="WINDOWS_POINTER"&&lastSource!="NONE";
        // Real time, like the metronome the learner follows (the simulation clock can be accelerated by the scenario).
        double Clock => EmergencyVR.Desktop.GameplayVideoRecorder.ClockDouble;
        /// <summary>Compressions per minute over the last compressions; 0 while there is no recent rhythm.</summary>
        public float LiveRate
        {
            get {
                if(beatCount<2||Clock-lastBeatClock>2.5)return 0;
                int n=Mathf.Min(beatCount,beatTimes.Length);
                double newest=beatTimes[(beatCount-1)%beatTimes.Length],oldest=beatTimes[(beatCount-n)%beatTimes.Length];
                return newest>oldest?(float)(60*(n-1)/(newest-oldest)):0;
            }
        }
        /// <summary>Compressions in the current series (0..30); a pause of more than 3 s starts a new series.</summary>
        public int CycleCount => beatCount>0&&Clock-lastBeatClock<=3?cycleCount:0;
        /// <summary>The learner has hands on the chest and is allowed to compress: the metronome sounds. It stops in the pauses
        /// (hands lifted for more than 1.2 s, AED analysis or shock, patient no longer needing CPR, paused session).</summary>
        public bool CompressionActive =>
            rig!=null&&CanCompress&&!DeviceRequiresNoContact&&!rig.Manager.IsPaused&&(manualContact||EmergencyVR.Desktop.GameplayVideoRecorder.Clock-lastContactAt<1.2f);
        public bool WindowsEngaged {get;private set;}
        public CPRMetrics Metrics => evaluator.Metrics;
        public Transform ChestAnchor => visuals.ChestAnchor;
        public Vector3 ChestRestPosition => visuals.ChestRestPosition;
        public bool IsPatientContact(Vector3 worldPosition) => visuals!=null && visuals.IsPatientContact(worldPosition);
        public void Initialize(MedicalProcedureRig rig,PatientVisualController visuals)
        {
            this.rig=rig;this.visuals=visuals;evaluator=new CPRSampleEvaluator(rig.Settings);
            leftHand=Hand("CPR left hand");rightHand=Hand("CPR right hand");
            gameObject.AddComponent<WindowsCPRInput>().Initialize(this);
            gameObject.AddComponent<VRCPRInput>().Initialize(this);
            gameObject.AddComponent<CPRRhythmFeedback>().Initialize(this,rig);
        }
        Transform Hand(string name)
        {
            var root=new GameObject(name).transform;root.SetParent(transform,false);
            var palm=GameObject.CreatePrimitive(PrimitiveType.Sphere);palm.transform.SetParent(root,false);palm.transform.localScale=new Vector3(.08f,.023f,.11f);Destroy(palm.GetComponent<Collider>());palm.GetComponent<Renderer>().sharedMaterial=rig.GloveMaterial;
            for(int i=0;i<4;i++){var finger=GameObject.CreatePrimitive(PrimitiveType.Capsule);finger.transform.SetParent(root,false);finger.transform.localPosition=new Vector3((i-1.5f)*.016f,0,.06f);finger.transform.localRotation=Quaternion.Euler(90,0,0);finger.transform.localScale=new Vector3(.016f,.035f,.016f);Destroy(finger.GetComponent<Collider>());finger.GetComponent<Renderer>().sharedMaterial=rig.GloveMaterial;}
            root.gameObject.SetActive(false);return root;
        }
        public void ResetAttempt() {beatCount=0;cycleCount=0;lastBeatClock=double.NegativeInfinity;cyclePeak=lastPeak=0;lastContactAt=-100;lastCompressionAt=-10;hasSample=false;manualContact=false;proximityContact=false;WindowsEngaged=false;evaluator=new CPRSampleEvaluator(rig.Settings);ReleaseContact();}
        public bool CanCompress
        {
            get {
                if(rig==null||rig.Review==null||rig.Manager==null||!rig.Manager.AcceptsInput||rig.Manager.MedicalSession==null)return false;
                var patient=rig.Manager.MedicalSession.Patient;
                return patient.consciousness=="Unresponsive"&&(patient.respiration=="absent"||patient.respiration=="agonal");
            }
        }
        // Includes the AED's "stop CPR" warning before it analyses again on its own.
        public bool DeviceRequiresNoContact => rig!=null&&rig.AED!=null&&rig.AED.RequiresNoContact;
        float lastCompressionAt=-10;
        /// <summary>A compression cycle was completed in the last 1.6 s (real time): the learner is doing CPR now.</summary>
        public bool RecentlyCompressing => EmergencyVR.Desktop.GameplayVideoRecorder.Clock-lastCompressionAt<1.6f;
        public void SetProximityContact(bool touching) {proximityContact=touching;}
        public void SetWindowsEngaged(bool enabled){WindowsEngaged=enabled;if(!enabled)ReleaseContact();}
        public void Feed(float depth,float error,float angle,bool bothHands,string source)
        {
            if(!CanCompress){ReleaseContact();return;}
            manualContact=true;
            if(DeviceRequiresNoContact)
            {
                FinishSample();shownDepth=0;visuals.SetCompressionDepth(0);ShowHands(true);
                rig.Hint="Retira las manos durante el análisis y antes de una descarga.";return;
            }
            shownDepth=Mathf.Clamp(depth,0,.075f);visuals.SetCompressionDepth(shownDepth);
            lastContactAt=EmergencyVR.Desktop.GameplayVideoRecorder.Clock;cyclePeak=Mathf.Max(cyclePeak,shownDepth);
            lastError=error;lastAngle=angle;lastBothHands=bothHands;lastSource=source;hasSample=true;
            if(evaluator.Sample(rig.Manager.SimulationClock,shownDepth,error,angle,bothHands,source))CompletedCycle();
            if(rig.TrainingMode)rig.Hint=error>rig.Settings.maximumHandError?"Centra ambas manos sobre el tórax.":$"Compresiones: {Metrics.compressions} · recorrido virtual {shownDepth*100:0.0} cm";
            ShowHands(true);
        }
        public void ReleaseContact()
        {
            FinishSample();manualContact=false;shownDepth=0;if(visuals!=null)visuals.SetCompressionDepth(0);ShowHands(false);
        }
        void FinishSample()
        {
            if(!hasSample||evaluator==null)return;
            hasSample=false;
            if(rig.Manager.IsPaused){evaluator.CancelPendingCycle();return;}
            if(evaluator.Sample(rig.Manager.SimulationClock,0,lastError,lastAngle,lastBothHands,lastSource))CompletedCycle();
        }
        void CompletedCycle()
        {
            // Both pointer recoil and physical release pass through the same completion path.
            // Evaluator emits once per cycle, so a Feed(0) followed by ReleaseContact cannot double-count.
            if(!CanCompress||DeviceRequiresNoContact)return;
            lastCompressionAt=EmergencyVR.Desktop.GameplayVideoRecorder.Clock;
            RegisterBeat();
            rig.SubmitNext("StartCPR");rig.SubmitNext("ChestCompression");rig.SubmitNext("ContinueCPR");
            rig.Audio.Pulse(.045f,180);MedicalHaptics.Pulse(.2f,.035f);
        }
        void RegisterBeat()
        {
            double now=Clock;
            if(beatCount>0&&now-lastBeatClock>3){beatCount=0;cycleCount=0;}
            cycleCount=cycleCount>=CompressionsPerCycle?1:cycleCount+1;
            if(beatCount>0&&(beatCount<=8||cycleCount%10==0))Debug.Log("[CPR-BEAT] n="+cycleCount+" interval="+(now-lastBeatClock).ToString("0.000")+" s ("+(60/System.Math.Max(.001,now-lastBeatClock)).ToString("0")+"/min) depth peak="+(cyclePeak*100).ToString("0.0")+" cm");
            beatTimes[beatCount%beatTimes.Length]=now;beatCount++;lastBeatClock=now;
            lastPeak=cyclePeak;cyclePeak=0;
        }
        void ShowHands(bool visible)
        {
            if(leftHand==null)return;
            // The articulated hands already take the compression pose; the primitive ones are only a fallback.
            if(rig.Hands!=null&&rig.Hands.HasArticulatedHands)visible=false;
            leftHand.gameObject.SetActive(visible);rightHand.gameObject.SetActive(visible);
            if(!visible)return;
            var anchor=ChestAnchor;var contact=ChestRestPosition-anchor.up*shownDepth;
            leftHand.SetPositionAndRotation(contact+anchor.up*.012f,anchor.rotation);rightHand.SetPositionAndRotation(contact+anchor.up*.036f,anchor.rotation*Quaternion.Euler(0,25,0));
        }
        void OnDisable(){ReleaseContact();proximityContact=false;}
    }
}
