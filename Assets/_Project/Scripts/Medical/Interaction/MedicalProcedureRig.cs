using System;
using System.Collections.Generic;
using System.Linq;
using EmergencyVR.Scenarios;
using EmergencyVR.Patient.Presentation;
using EmergencyVR.Patient;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace EmergencyVR.Medical.Interaction
{
    public sealed class MedicalProcedureRig : MonoBehaviour
    {
        public ReviewCaseSession Review {get;private set;}
        public ScenarioManager Manager => Review == null ? null : Review.Manager;
        public MedicalInteractionSettings Settings {get;private set;}
        public PatientVisualController Visuals {get;private set;}
        public CPRInteractionController CPR {get;private set;}
        public ChokingInteractionController Choking {get;private set;}
        public ProcedureHandAnimator Hands {get;private set;}
        public AEDInteractionController AED {get;private set;}
        /// <summary>Witness, bystanders and paramedics of the cardiac arrest cases (null until attached).</summary>
        public CardiacArrestScene Arrest {get;set;}
        public HandsOnInteraction HandsOn {get;private set;}
        public MedicalProcedureAudio Audio {get;private set;}
        public Material GloveMaterial {get;private set;}
        public bool TrainingMode {get;set;}=true;
        public string Hint {get;set;}="Acércate al paciente. C: RCP · E: coger/soltar · Q: usar objeto.";
        public int Measurements {get;set;}
        public int UnsafeAttempts {get;set;}
        public event Action<MedicalToolKind, PatientSnapshot, double> MeasurementRecorded;
        public void RecordMeasurement(MedicalToolKind kind, PatientSnapshot snapshot)
        {
            var session=Manager?.MedicalSession;
            if(session==null || !Manager.AcceptsInput) return;
            if(session.Capabilities.usesObservedPatientData)
            {
                // Existing proximity tools cannot impersonate advanced validated acquisitions.
                // CASE 01 I0 has no measurement grants; future adapters submit their own evidence.
                return;
            }
            MeasurementRecorded?.Invoke(kind, snapshot.Copy(), Manager.MedicalSession.Elapsed);
        }
        public bool AllowsEquipment(MedicalToolKind kind)
        {
            var config=Manager?.MedicalDefinition?.clinicalV2;
            if(config==null || !config.capabilities.usesObservedPatientData) return true;
            // Professional exam kit (the client's teams are clinicians): vital-sign instruments in every case.
            if(IsExamInstrument(kind)) return true;
            var profile=Manager.MedicalSession?.TrainingProfile ?? config.trainingProfiles.First(p=>p.ExportId==config.metadata.trainingProfile);
            var name=kind==MedicalToolKind.Oximeter?"SpO2":kind==MedicalToolKind.RightPad||kind==MedicalToolKind.LeftPad?"AED":kind.ToString();
            return profile.allowedEquipment.Contains(name);
        }
        public static bool IsExamInstrument(MedicalToolKind kind) =>
            kind==MedicalToolKind.BloodPressure||kind==MedicalToolKind.Oximeter||kind==MedicalToolKind.Glucose||kind==MedicalToolKind.Stethoscope;
        public bool IsWindows => FindFirstObjectByType<EmergencyVR.Desktop.DesktopDemoController>()!=null;
        readonly List<Material> materials=new List<Material>();
        readonly List<MedicalPhysicalTool> tools=new List<MedicalPhysicalTool>();
        bool kitPlaced,kitFrozen;float nextKitCheck;
        bool modelledKit;
        /// <summary>True when the instruments use the modelled kit (ExamKit.glb) instead of primitive boxes.</summary>
        public bool ModelledKit => modelledKit;
        Material white,navy,red,cyan,metal,green;
        GameObject equipment,airway,hiddenSceneryAED;bool hiddenSceneryWasActive;MedicalScenarioRuntime lastSession;bool wasRunning;
        public static MedicalProcedureRig Attach(ReviewCaseSession review)
        {
            if(review==null)throw new ArgumentNullException(nameof(review));
            var existing=FindFirstObjectByType<MedicalProcedureRig>();if(existing!=null&&existing.Review==review)return existing;
            var go=new GameObject("VITAL VR medical interaction kit");var rig=go.AddComponent<MedicalProcedureRig>();rig.Initialize(review);return rig;
        }
        void Initialize(ReviewCaseSession review)
        {
            Review=review;Settings=JsonUtility.FromJson<MedicalInteractionSettings>(Resources.Load<TextAsset>("MedicalInteractionSettings").text);Settings.Validate();
            Visuals=PatientVisualController.Install(FindFirstObjectByType<PatientController>());
            Material Make(Color color){var m=new Material(Shader.Find("Universal Render Pipeline/Lit"));m.SetColor("_BaseColor",color);m.SetFloat("_Smoothness",.25f);materials.Add(m);return m;}
            white=Make(new Color(.85f,.87f,.86f));navy=Make(new Color(.025f,.045f,.07f));red=Make(new Color(.65f,.02f,.045f));cyan=Make(new Color(.1f,.45f,.53f));metal=Make(new Color(.32f,.4f,.43f));green=Make(new Color(.05f,.5f,.25f));GloveMaterial=Make(new Color(.48f,.65f,.74f));
            Audio=gameObject.AddComponent<MedicalProcedureAudio>();Audio.Initialize(Visuals.ChestAnchor);
            AED=gameObject.AddComponent<AEDInteractionController>();AED.Initialize(this);
            CPR=gameObject.AddComponent<CPRInteractionController>();CPR.Initialize(this,Visuals);
            Choking=gameObject.AddComponent<ChokingInteractionController>();Choking.Initialize(this,Visuals);
            Hands=gameObject.AddComponent<ProcedureHandAnimator>();Hands.Initialize(this);
            BuildKit();HandsOn=gameObject.AddComponent<HandsOnInteraction>();HandsOn.Initialize(this);Review.SelectionChanged+=Selected;Manager.Changed+=StateChanged;Selected();
        }
        public bool IsPhysicalAction(string id)
        {
            var action=Review.Selected.medical?.actions.FirstOrDefault(a=>a.id==id)?.action;
            // Asking the witness for the AED is a decision taken from the panel (or by speaking to the witness).
            if(action=="BringAED"&&Arrest!=null&&Arrest.HandlesAEDRequests)return false;
            return new[]{"StartCPR","ChestCompression","ContinueCPR","BringAED","AttachAEDPads","AnalyzeRhythm","DeliverAEDShock","FollowNoShock","CheckBloodPressure","CheckSpO2","CheckGlucose","CallEmergencyServices","OpenAirway","ApplyBandage","UseEpinephrineAutoInjector","ChokingBackBlows","ChokingAbdominalThrusts"}.Contains(action);
        }
        public bool SubmitNext(string action)
        {
            if(Manager==null||!Manager.AcceptsInput||Manager.MedicalSession==null||Manager.MedicalDefinition==null)return false;
            var done=Manager.MedicalSession.Completed;
            var rule=Manager.MedicalDefinition.actions.FirstOrDefault(r=>r.action==action&&(!done.Contains(r.id)||r.repeatPolicy!=ActionRepeatPolicy.LegacySingleUse)&&r.kind!="dangerous"&&r.kind!="incorrect"&&r.prerequisites.All(done.Contains)&&Manager.MedicalSession.Elapsed>=Manager.MedicalSession.EarliestTime(r.id));
            if(rule==null)return false;
            return Manager.TrySubmitAction(rule.id);
        }
        public string NextId(string action)
        {
            var session=Manager?.MedicalSession;var definition=Manager?.MedicalDefinition;
            if(session==null||definition==null||!Manager.IsRunning)return null;
            var done=session.Completed;
            return definition.actions.FirstOrDefault(a=>a.action==action&&!done.Contains(a.id)&&a.kind=="required")?.id;
        }
        void Selected()
        {
            // Return attached instruments to their owner before hiding the kit or switching patients/environments.
            ResetTools();AED.ResetAttempt();CPR.ResetAttempt();CPR.SetWindowsEngaged(false);Choking.ResetAttempt();RestoreSceneryAED();
            bool medical=Review.Selected.medical!=null;
            bool initialResponder=medical&&Review.Selected.medical.clinicalV2?.capabilities.usesObservedPatientData==true;
            // The bag is visible in every case; each instrument is then shown only when the case allows it.
            foreach(Transform child in equipment.transform)child.gameObject.SetActive(true);
            equipment.SetActive(medical);if(airway!=null)airway.SetActive(medical);
            // Daniel's cases: the phone is the one in the rescuer's pocket (gesture), never a handset left on a table.
            foreach(var tool in tools) tool.gameObject.SetActive(medical && AllowsEquipment(tool.Kind) && !(initialResponder && tool.Kind==MedicalToolKind.Phone));
            if(medical && Review.Selected.medical.clinicalV2?.capabilities.usesObservedPatientData==true && airway!=null) airway.SetActive(false);
            Measurements=0;UnsafeAttempts=0;
            if(!medical)return;
            var anchor=GameObject.Find("PortableEquipmentAnchor");
            kitPlaced=false;EmergencyVR.Environment.DugoutStaging.Apply(Review.Selected.medical);
            if(!PlaceKit(true)){equipment.transform.SetPositionAndRotation(anchor!=null?anchor.transform.position:new Vector3(-1.8f,.98f,3.75f),Quaternion.identity);ConfigureStorage(Review.Selected.medical.environment);}
            DecorateAEDCabinet(anchor==null?null:anchor.transform.parent);
            var scenery=anchor==null?null:anchor.transform.parent.Find("Reused medical equipment/DefibrillatorPlaceholder");
            if(scenery!=null){hiddenSceneryAED=scenery.gameObject;hiddenSceneryWasActive=hiddenSceneryAED.activeSelf;hiddenSceneryAED.SetActive(false);}
            Hint=Review.Selected.medical.clinicalV2?.capabilities.usesObservedPatientData==true?"Habla con el paciente y registra tus observaciones.":"E: coger/soltar · Q: usar equipo · C: RCP manual";
            if(Review.Selected.medical.actions.Any(a=>a.action==ChokingInteractionController.BackBlows))Hint="Completa la valoración; acércate detrás del paciente. H: activar maniobra de desobstrucción.";
        }
        void StateChanged()
        {
            if(Manager.MedicalSession!=lastSession){lastSession=Manager.MedicalSession;ResetTools();AED.ResetAttempt();CPR.ResetAttempt();Choking.ResetAttempt();Measurements=0;UnsafeAttempts=0;}
            if(!Manager.AcceptsInput)Choking.SetWindowsEngaged(false);
            Audio.SetPatient(Manager.MedicalSession?.Patient??Review.Selected.medical?.initialState,
                Manager.MedicalSession?.Capabilities.usesClinicalStateMachine==true);
            if(wasRunning&&!Manager.IsRunning&&Manager.MedicalResult!=null)Manager.MedicalResult.procedures=Report();
            wasRunning=Manager.IsRunning;
        }
        public ProcedureMetrics Report()=>new ProcedureMetrics {mode=TrainingMode?"TRAINING":"EVALUATION",cpr=CPR.Metrics,rightPadPlaced=AED.State.RightPad,leftPadPlaced=AED.State.LeftPad,shocks=AED.State.Shocks,measurements=Measurements,unsafeDeviceAttempts=UnsafeAttempts,chokingBackBlows=Choking.BackBlowGestures,chokingAbdominalThrusts=Choking.AbdominalGestures,chokingObjectExpelled=Choking.ObjectExpelled};
        void ResetTools()
        {
            foreach(var tool in tools)if(tool!=null)tool.ResetTool();
        }
        void ConfigureStorage(string environment)
        {
            foreach (var tool in tools)
            {
                Vector3 position; var rotation = Quaternion.identity;
                switch (tool.Kind)
                {
                    // The AED is portable and kept where a real one would be, with its sign: the wall cabinet at the back of the
                    // gym (or mall), the cabinet on the club house at the pitch, the pharmacy cabinet in the street. A bystander
                    // fetches it from there; it is used on the floor beside the patient. World poses, so they do not move with the bag.
                    case MedicalToolKind.AED:
                    {
                        var eq = equipment.transform; var worldRotation = Quaternion.identity; Vector3 world;
                        if (environment == "football") { world = EmergencyVR.Environment.DugoutStaging.Point(FootballAEDSpot); worldRotation = EmergencyVR.Environment.DugoutStaging.Rotation(Quaternion.Euler(0, -90, 0)); }
                        else if (environment == "street") { world = StreetAEDColumn + new Vector3(.02f, StreetAEDShelf + MedicalPhysicalTool.AEDSoleOffset + .002f, 0); worldRotation = Quaternion.Euler(0, -90, 0); }
                        else if (environment == "gym" || environment == "mall") world = new Vector3(-2.48f, 1.165f, 4.68f);
                        else { position = new Vector3(-.65f, .03f, 0); break; }
                        position = eq.InverseTransformPoint(world); rotation = Quaternion.Inverse(eq.rotation) * worldRotation;
                        break;
                    }
                    // Pads travel inside the AED (pre-connected); they come out beside it when it is opened.
                    case MedicalToolKind.RightPad: position = new Vector3(.255f, -.056f, -.06f); break;
                    case MedicalToolKind.LeftPad: position = new Vector3(.255f, -.056f, .075f); break;
                    case MedicalToolKind.BloodPressure: position = new Vector3(.12f, .035f, .10f); break;
                    case MedicalToolKind.Oximeter: position = new Vector3(.29f, .035f, .10f); break;
                    case MedicalToolKind.Glucose: position = new Vector3(.43f, .035f, .10f); break;
                    case MedicalToolKind.Phone: position = new Vector3(.44f, .025f, -.10f); break;
                    case MedicalToolKind.Stethoscope: position = new Vector3(.27f, .03f, -.12f); break;
                    case MedicalToolKind.AutoInjector: position = new Vector3(.07f, .03f, -.10f); break;
                    default: position = new Vector3(.25f, .04f, -.10f); break;
                }
                // Modelled kit: each instrument lies in its own foam well (matches tools/Build-ExamKitModel.py),
                // resting on the foam instead of floating above the tray.
                if (modelledKit)
                    switch (tool.Kind)
                    {
                        case MedicalToolKind.BloodPressure: position = new Vector3(.07f, .031f, .10f); break;
                        case MedicalToolKind.Oximeter: position = new Vector3(.29f, .0295f, .10f); break;
                        case MedicalToolKind.Glucose: position = new Vector3(.40f, .0225f, .10f); break;
                        case MedicalToolKind.Phone: position = new Vector3(.50f, .017f, .08f); break;
                        case MedicalToolKind.Stethoscope: position = new Vector3(.05f, .0145f, -.10f); break;
                        case MedicalToolKind.AutoInjector: position = new Vector3(-.10f, .022f, -.10f); break;
                        case MedicalToolKind.Bandage: position = new Vector3(-.24f, .036f, -.10f); break;
                    }
                tool.SetStoragePose(position, rotation);
            }
        }

        void BuildKit()
        {
            equipment=new GameObject("Portable medical tools");equipment.transform.SetParent(transform,false);
            // Modelled case with a foam insert; the primitive tray remains as a fallback.
            modelledKit=ModelPart(equipment,"Case","First aid case",Kit)!=null;
            if(!modelledKit)
            {
                Shape(equipment,"First aid case base",new Vector3(.12f,-.012f,0),new Vector3(.92f,.04f,.46f),red);
                foreach(float x in new[]{-.35f,.59f})
                    Shape(equipment,"First aid case side",new Vector3(x,.035f,0),new Vector3(.025f,.08f,.46f),red);
                foreach(float z in new[]{-.225f,.225f})
                    Shape(equipment,"First aid case rim",new Vector3(.12f,.035f,z),new Vector3(.92f,.08f,.025f),red);
                Shape(equipment,"Open first aid case lid",new Vector3(.12f,.25f,.22f),new Vector3(.94f,.43f,.025f),red);
                Shape(equipment,"First aid white cross vertical",new Vector3(.12f,.25f,.204f),new Vector3(.04f,.18f,.01f),white);
                Shape(equipment,"First aid white cross horizontal",new Vector3(.12f,.25f,.203f),new Vector3(.18f,.04f,.01f),white);
            }
            var trayCollider=new GameObject("First aid case physics",typeof(BoxCollider));trayCollider.transform.SetParent(equipment.transform,false);trayCollider.transform.localPosition=new Vector3(.12f,-.012f,0);trayCollider.GetComponent<BoxCollider>().size=new Vector3(.92f,.04f,.46f);
            var caseRoot=new GameObject("Interactive AED");caseRoot.transform.SetParent(equipment.transform,false);caseRoot.transform.localPosition=new Vector3(0,.09f,0);
            // Modelled AED (tools/Build-AEDModel.py); the primitive version remains as a fallback.
            var modelShell=ModelPart(caseRoot,"Body","AED shell");var modelLid=ModelPart(caseRoot,"Lid","AED lid");
            if(modelShell!=null&&modelLid!=null)AED.Lid=modelLid.transform;
            else
            {
                if(modelShell!=null)Destroy(modelShell);if(modelLid!=null)Destroy(modelLid);
                Shape(caseRoot,"AED shell",Vector3.zero,new Vector3(.32f,.12f,.25f),white);
                Shape(caseRoot,"Rubber trim",new Vector3(0,-.025f,0),new Vector3(.34f,.05f,.27f),navy);
                var aedLid=Shape(caseRoot,"AED lid",new Vector3(0,.075f,.06f),new Vector3(.32f,.03f,.13f),cyan);AED.Lid=aedLid.transform;
                Shape(caseRoot,"AED carry handle",new Vector3(0,.08f,.15f),new Vector3(.14f,.025f,.035f),navy);
                Shape(caseRoot,"AED display glass",new Vector3(-.035f,.067f,-.06f),new Vector3(.215f,.005f,.09f),navy);
                Shape(caseRoot,"Shock button",new Vector3(.09f,.075f,-.06f),new Vector3(.04f,.025f,.04f),red);
            }
            AED.Display=Display(caseRoot,"AED screen",new Vector3(-.035f,.071f,-.06f),.022f);AED.Display.transform.localRotation=Quaternion.Euler(90,0,0);
            MedicalDeviceTextFit.Fit(AED.Display,.185f,.065f);
            var aedTool=AddTool(caseRoot,MedicalToolKind.AED,new Vector3(.36f,.16f,.3f));AED.Device=caseRoot.transform;AED.RegisterDevice(aedTool);
            Pad(true,new Vector3(.255f,-.056f,-.06f));Pad(false,new Vector3(.255f,-.056f,.075f));
            Instrument("Tensiómetro",MedicalToolKind.BloodPressure,new Vector3(.38f,.035f,0),new Vector3(.14f,.045f,.1f),white);
            Instrument("Pulsioxímetro",MedicalToolKind.Oximeter,new Vector3(.58f,.035f,0),new Vector3(.055f,.045f,.075f),cyan);
            Instrument("Glucómetro",MedicalToolKind.Glucose,new Vector3(.72f,.035f,0),new Vector3(.07f,.03f,.11f),navy);
            Instrument("Teléfono de emergencias",MedicalToolKind.Phone,new Vector3(.86f,.025f,0),new Vector3(.07f,.018f,.14f),navy);
            Stethoscope(new Vector3(.27f,.03f,-.12f));
            Instrument("Autoinyector de entrenamiento",MedicalToolKind.AutoInjector,new Vector3(-.7f,.03f,0),new Vector3(.035f,.035f,.16f),cyan);
            Instrument("Vendaje",MedicalToolKind.Bandage,new Vector3(-.86f,.03f,0),new Vector3(.09f,.06f,.07f),white);
            airway=new GameObject("Airway interaction");airway.transform.SetParent(Visuals.ChinAnchor,false);airway.transform.localPosition=Vector3.zero;
            var collider=airway.AddComponent<BoxCollider>();collider.size=new Vector3(.1f,.08f,.12f);
            var target=airway.AddComponent<MedicalWorldButton>();target.Initialize(this,()=>{if(SubmitNext("OpenAirway")){Visuals.SetAirwayTilt(1);Hint="Vía aérea representada; revisar respiración.";}});
            var simple=airway.AddComponent<XRSimpleInteractable>();simple.selectEntered.AddListener(_=>target.Use());
            // Measurements remain on the actual instruments; public first-aid kits have no hospital monitor.
        }
        void Pad(bool right,Vector3 position)
        {
            var go=new GameObject(right?"AED right upper pad":"AED left lateral pad");go.transform.SetParent(AED.Device,false);go.transform.localPosition=position;
            var electrode=ModelPart(go,"PadElectrode","Electrode");var backing=ModelPart(go,"PadBacking","Peel backing");
            if(electrode==null||backing==null)
            {
                if(electrode!=null)Destroy(electrode);if(backing!=null)Destroy(backing);
                Shape(go,"Electrode",Vector3.zero,new Vector3(.09f,.008f,.12f),white);Shape(go,"Peel backing",new Vector3(0,.006f,0),new Vector3(.087f,.005f,.117f),cyan);
            }
            var label=Display(go,right?"R":"L",new Vector3(0,.009f,0),.025f);label.text=right?"R":"L";label.transform.localRotation=Quaternion.Euler(90,0,0);
            MedicalDeviceTextFit.Fit(label,.032f,.04f);
            var tool=AddTool(go,right?MedicalToolKind.RightPad:MedicalToolKind.LeftPad,new Vector3(.1f,.025f,.13f));AED.RegisterPad(tool,right);
        }
        void Instrument(string name,MedicalToolKind kind,Vector3 position,Vector3 size,Material material)
        {
            var root=new GameObject(name);root.transform.SetParent(equipment.transform,false);root.transform.localPosition=position;
            var reading=new Vector3(0,size.y*.65f,0);var fit=new Vector2(size.x*.65f,size.z*.48f);bool hasScreen=true;
            bool modelled=modelledKit&&InstrumentModel(root,kind,ref reading,ref fit,out hasScreen);
            if(!modelled)
            {
                hasScreen=true;
                Shape(root,name+" body",Vector3.zero,size,material);
                Shape(root,"Screen",new Vector3(0,size.y*.55f,0),new Vector3(size.x*.65f,.005f,size.z*.55f),navy);
                if(kind==MedicalToolKind.Glucose)Shape(root,"Test strip",new Vector3(0,0,size.z*.65f),new Vector3(.013f,.004f,.055f),white);
                if(kind==MedicalToolKind.BloodPressure){Shape(root,"Cuff",new Vector3(.11f,0,0),new Vector3(.1f,.018f,.16f),metal);}
            }
            var tool=AddTool(root,kind,size+Vector3.one*.02f);tool.Modelled=modelled;
            if(modelled&&kind==MedicalToolKind.Oximeter){tool.ClipOpen=Quaternion.Euler(18,0,0);tool.ClipOnFinger=Quaternion.Euler(7,0,0);}
            if(!hasScreen)return;
            tool.Display=Display(root,"Reading",reading,.008f);tool.Display.transform.localRotation=Quaternion.Euler(90,0,0);tool.Display.text=kind==MedicalToolKind.Phone?"SOS":"--";
            MedicalDeviceTextFit.Fit(tool.Display,fit.x,fit.y);
            // The oximeter's readout is on its upper jaw and opens with it.
            var jaw=modelled&&kind==MedicalToolKind.Oximeter?root.transform.Find("Screen"):null;
            if(jaw!=null)tool.Display.transform.localRotation=Quaternion.Euler(90,-90,0);
            if(jaw!=null)tool.Display.transform.SetParent(jaw,true);
        }
        /// <summary>Builds the instrument from the modelled kit. Sets where its readout goes and how large it may be;
        /// false when the model is not in the build, so the caller falls back to primitive boxes.</summary>
        bool InstrumentModel(GameObject root,MedicalToolKind kind,ref Vector3 reading,ref Vector2 fit,out bool hasScreen)
        {
            hasScreen=true;
            switch(kind)
            {
                case MedicalToolKind.BloodPressure:
                    if(ModelPart(root,"BP_Monitor","Tensiómetro body",Kit)==null)return false;
                    ModelPart(root,"BP_CuffFolded","Cuff",Kit);
                    reading=new Vector3(0,.0252f,0);fit=new Vector2(.082f,.046f);return true;
                case MedicalToolKind.Oximeter:
                    if(ModelPart(root,"Oximeter_Base","Pulsioxímetro body",Kit)==null)return false;
                    ModelPart(root,"Oximeter_Top","Screen",Kit);
                    // Text runs along the clip (finger direction), so its width is the jaw's length.
                    reading=new Vector3(0,.0246f,-.004f);fit=new Vector2(.032f,.021f);return true;
                case MedicalToolKind.Glucose:
                    if(ModelPart(root,"Glucometer","Glucómetro body",Kit)==null)return false;
                    ModelPart(root,"Glucometer_Strip","Test strip",Kit);
                    reading=new Vector3(0,.0166f,.006f);fit=new Vector2(.042f,.054f);return true;
                case MedicalToolKind.Phone:
                    if(ModelPart(root,"Phone","Teléfono body",Kit)==null)return false;
                    reading=new Vector3(0,.0096f,.012f);fit=new Vector2(.05f,.07f);return true;
                case MedicalToolKind.AutoInjector:
                    hasScreen=false;return ModelPart(root,"AutoInjector","Autoinyector body",Kit)!=null;
                case MedicalToolKind.Bandage:
                    hasScreen=false;return ModelPart(root,"Bandage","Vendaje body",Kit)!=null;
                default:return false;
            }
        }
        /// <summary>Flexible dark tubing shared by the cuff hose and the stethoscope.</summary>
        public Material TubeMaterial => navy;
        void Stethoscope(Vector3 position)
        {
            var root=new GameObject("Fonendoscopio");root.transform.SetParent(equipment.transform,false);root.transform.localPosition=position;
            GameObject Disc(string name,Vector3 at,Vector3 scale,Material material)
            {
                var go=GameObject.CreatePrimitive(PrimitiveType.Cylinder);go.name=name;go.transform.SetParent(root.transform,false);
                go.transform.localPosition=at;go.transform.localScale=scale;Destroy(go.GetComponent<Collider>());
                go.GetComponent<Renderer>().sharedMaterial=material;return go;
            }
            if(!modelledKit||ModelPart(root,"Stetho_Chestpiece","Chest piece",Kit)==null)
            {
                Disc("Diaphragm",Vector3.zero,new Vector3(.046f,.004f,.046f),metal);
                Disc("Diaphragm membrane",new Vector3(0,-.0045f,0),new Vector3(.04f,.001f,.04f),white);
                Disc("Bell",new Vector3(0,.008f,0),new Vector3(.024f,.006f,.024f),metal);
                Disc("Stem",new Vector3(0,.016f,.012f),new Vector3(.008f,.012f,.008f),metal);
            }
            var tubing=new GameObject("Tubing",typeof(LineRenderer));tubing.transform.SetParent(root.transform,false);
            var line=tubing.GetComponent<LineRenderer>();line.sharedMaterial=navy;line.startWidth=line.endWidth=.007f;line.numCornerVertices=3;line.useWorldSpace=true;
            line.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            root.AddComponent<StethoscopeTubing>().Initialize(line,metal);
            AddTool(root,MedicalToolKind.Stethoscope,new Vector3(.07f,.04f,.07f));
        }
        MedicalPhysicalTool AddTool(GameObject go,MedicalToolKind kind,Vector3 size)
        {
            var collider=go.AddComponent<BoxCollider>();collider.size=size;var body=go.AddComponent<Rigidbody>();body.mass=kind==MedicalToolKind.AED?1.8f:.08f;body.interpolation=RigidbodyInterpolation.Interpolate;body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
            var grab=go.AddComponent<XRGrabInteractable>();grab.movementType=XRBaseInteractable.MovementType.Kinematic;grab.throwOnDetach=false;grab.useDynamicAttach=true;
            var tool=go.AddComponent<MedicalPhysicalTool>();tool.Initialize(this,kind);tools.Add(tool);return tool;
        }
        /// <summary>Instruments and case modelled by tools/Build-ExamKitModel.py.</summary>
        public const string Kit="ExamKit";
        static readonly Dictionary<string,GameObject> equipmentModels=new Dictionary<string,GameObject>();
        /// <summary>Copies one node of Resources/Visual/Equipment/&lt;model&gt; (a glTF imported by glTFast) under parent,
        /// keeping the node's authored pivot; null when the model is not in the build.</summary>
        public GameObject ModelPart(GameObject parent,string node,string name,string model="AED")
        {
            if(!equipmentModels.TryGetValue(model,out var asset)||asset==null){asset=Resources.Load<GameObject>("Visual/Equipment/"+model);equipmentModels[model]=asset;}
            if(asset==null)return null;
            Transform source=null;
            foreach(var t in asset.GetComponentsInChildren<Transform>(true))if(t.name==node){source=t;break;}
            if(source==null)return null;
            var copy=Instantiate(source.gameObject,parent.transform,false);copy.name=name;
            copy.transform.localPosition=source.localPosition;copy.transform.localRotation=source.localRotation;copy.transform.localScale=source.localScale;
            foreach(var collider in copy.GetComponentsInChildren<Collider>(true))Destroy(collider);
            foreach(var renderer in copy.GetComponentsInChildren<Renderer>(true)){renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;renderer.receiveShadows=true;}
            return copy;
        }
        public GameObject Shape(GameObject parent,string name,Vector3 position,Vector3 scale,Material material)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.SetParent(parent.transform,false);go.transform.localPosition=position;go.transform.localScale=scale;go.GetComponent<Collider>().enabled=false;Destroy(go.GetComponent<Collider>());var renderer=go.GetComponent<Renderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;return go;
        }
        public TextMesh Display(GameObject parent,string label,Vector3 position,float size)
        {
            var go=new GameObject(label,typeof(TextMesh));go.transform.SetParent(parent.transform,false);go.transform.localPosition=position;var text=go.GetComponent<TextMesh>();text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");text.characterSize=size;text.fontSize=32;text.anchor=TextAnchor.MiddleCenter;text.color=new Color(.45f,.9f,.83f);go.GetComponent<MeshRenderer>().sharedMaterial=text.font.material;
            // Depth-tested lettering: device labels no longer show through the glove holding the device.
            go.AddComponent<EmergencyVR.UI.WorldSignage>();return text;
        }
        // The wall cabinet signed "DEA" looked broken empty. When the case has no interactive AED, a closed modelled
        // AED rests on its shelf (decoration only: no collider, not grabbable).
        GameObject cabinetAED;
        void DecorateAEDCabinet(Transform environment)
        {
            if(cabinetAED!=null){Destroy(cabinetAED);cabinetAED=null;}
            if(environment==null || AllowsEquipment(MedicalToolKind.AED))return;
            Transform shelf=null;
            foreach(var t in environment.GetComponentsInChildren<Transform>(true))if(t.name=="AED cabinet shelf collider"){shelf=t;break;}
            if(shelf==null)return;
            var holder=new GameObject("Cabinet AED");holder.transform.SetParent(shelf,false);
            var body=ModelPart(holder,"Body","Cabinet AED body");var lid=ModelPart(holder,"Lid","Cabinet AED lid");
            if(body==null){Destroy(holder);return;}
            // Shelf box is 3.5 cm thick; the AED sole is 6 cm below its origin.
            holder.transform.localPosition=new Vector3(0,.0175f+.06f,0);holder.transform.localRotation=Quaternion.identity;
            cabinetAED=holder;
        }
        /// <summary>The AED of the football cases hangs in the signed cabinet on the club house facade (Football module "Club house"),
        /// shelf top at 1.10 m, open front towards the pitch.</summary>
        public static readonly Vector3 FootballAEDSpot = new Vector3(-18.83f, 1.10f + MedicalPhysicalTool.AEDSoleOffset + .002f, -2.0f);
        /// <summary>The AED of the street cases is in the cabinet on the pharmacy facade (Street module "Pharmacy AED cabinet").</summary>
        public static readonly Vector3 StreetAEDColumn = new Vector3(-5.81f, 0, 5.01f);
        const float StreetAEDShelf = 1.10f;
        /// <summary>The rescuer arrives with their own bag: open on the ground, never on furniture. The bag is 3 cm above the floor.</summary>
        const float KitFloor = .03f;
        static bool OutdoorOrGym(string environment) => environment == "street" || environment == "football" || environment == "gym" || environment == "mall";

        /// <summary>Where the bag goes for this case: on the learner's side, beside the head or chest of the patient, with the lid
        /// away from the patient and the instruments facing the learner. Never at the feet, where the legs will be when Daniel
        /// lies down, or where the learner kneels (about 40 cm from the body).</summary>
        bool KitPose(MedicalScenarioDefinition definition,out Vector3 position,out Quaternion rotation)
        {
            position=default;rotation=Quaternion.identity;
            if(definition==null||!OutdoorOrGym(definition.environment)||Visuals==null)return false;
            Vector3 flat;
            if(definition.clinicalV2!=null)
            {
                // Daniel sits on the bench at (.60, .48) facing -Z and lies back on the mat towards -Z; the learner works on his -X side.
                flat=new Vector3(-1.15f,0,EmergencyVR.Environment.DugoutStaging.IsStaged?-.25f:.05f);rotation=Quaternion.LookRotation(Vector3.left,Vector3.up);
            }
            else
            {
                var fp=PatientFootprint.Of(Visuals);if(!fp.Valid)return false;
                var viewer=Camera.main!=null?Camera.main.transform.position-Vector3.ProjectOnPlane(Camera.main.transform.forward,Vector3.up).normalized*.35f:fp.Chest+Vector3.left; // body, not eyes
                if(definition.actions.Any(a=>a.action==ChokingInteractionController.BackBlows))
                {
                    // Upright patient: the bag stands on the floor beside them, a little towards where the learner is.
                    var toPatient=Vector3.ProjectOnPlane(fp.Chest-viewer,Vector3.up);toPatient=toPatient.sqrMagnitude<.01f?Vector3.forward:toPatient.normalized;
                    var side=Vector3.Cross(Vector3.up,toPatient);
                    flat=fp.Chest-toPatient*.35f+side*1.05f;rotation=Quaternion.LookRotation(side,Vector3.up);
                }
                else
                {
                    float side=fp.SideOf(viewer);var away=fp.Lateral*side;
                    flat=fp.Chest+away*1.0f+fp.HeadAxis*.5f;rotation=Quaternion.LookRotation(away,Vector3.up);
                }
            }
            float y=0;
            if(MedicalPhysicalTool.FindSurface(new Vector3(flat.x,1.2f,flat.z),3f,out var surface))y=surface.y;
            position=new Vector3(flat.x,y+KitFloor,flat.z);
            return true;
        }
        /// <summary>Puts the bag where <see cref="KitPose"/> says and re-seats every instrument (and the AED in its cabinet).</summary>
        bool PlaceKit(bool force)
        {
            var definition=Review.Selected.medical;
            if(equipment==null||definition==null||!KitPose(definition,out var position,out var rotation))return false;
            if(!force&&kitPlaced&&Vector3.Distance(position,equipment.transform.position)<.03f&&Quaternion.Angle(rotation,equipment.transform.rotation)<2f)return true;
            equipment.transform.SetPositionAndRotation(position,rotation);
            ConfigureStorage(definition.environment);
            kitPlaced=true;return true;
        }
        void Update()
        {
            if(Review==null||Manager==null||equipment==null)return;
            var definition=Review.Selected.medical;if(definition==null||Time.unscaledTime<nextKitCheck)return;
            nextKitCheck=Time.unscaledTime+.4f;
            bool restaged=EmergencyVR.Environment.DugoutStaging.Apply(definition);
            HideCaseTable(definition.environment);
            if(restaged)PlaceKit(true);
            // Until the attempt starts the patient may still be settling into place: follow it. Once it runs the bag stays put.
            if(!Manager.IsRunning){if(kitFrozen)kitFrozen=false;PlaceKit(false);}
            else if(!kitFrozen){PlaceKit(false);kitFrozen=true;}
        }
        /// <summary>The Case 01 assembly (Case01PatientPresentation) still builds a phone table with a loose handset in the
        /// middle of the pavement, the pitch or the gym floor. Out of place anywhere: hide its renderers and colliders (the
        /// phone anchor stays, it is only a transform).</summary>
        void HideCaseTable(string environment)
        {
            var area=GameObject.Find("CASE 01 assistance area / "+environment);if(area==null)return;
            foreach(var t in area.GetComponentsInChildren<Transform>(true))
            {
                // In the pitch dugout Daniel sits on the dugout seat: the case keeps only the (invisible) support colliders of its own bench.
                if(EmergencyVR.Environment.DugoutStaging.IsStaged&&(t.name=="Stable cardio bench seat"||t.name=="Bench leg"||t.name=="Bench back support"||t.name=="Bench non-slip foot"||t.name=="Bench lower frame rail"))
                {foreach(var r in t.GetComponentsInChildren<Renderer>(true))if(r.enabled)r.enabled=false;continue;}
                if(t.name!="Portable assistance table"&&t.name!="Assistance table support"&&t.name!="Cardio reception shelf"&&t.name!="Reception support")continue;
                foreach(var r in t.GetComponentsInChildren<Renderer>(true))if(r.enabled)r.enabled=false;
                foreach(var c in t.GetComponentsInChildren<Collider>(true))if(c.enabled)c.enabled=false;
            }
        }
        void RestoreSceneryAED(){if(hiddenSceneryAED!=null)hiddenSceneryAED.SetActive(hiddenSceneryWasActive);hiddenSceneryAED=null;}
        void OnDestroy(){RestoreSceneryAED();if(airway!=null)Destroy(airway);if(Review!=null){Review.SelectionChanged-=Selected;if(Review.Manager!=null)Review.Manager.Changed-=StateChanged;}foreach(var material in materials)Destroy(material);}
    }
    public sealed class MedicalWorldButton : MonoBehaviour
    {
        Action action;MedicalProcedureRig rig;
        public void Initialize(MedicalProcedureRig rig,Action action){this.rig=rig;this.action=action;}
        public void Use(){if(rig.Manager.IsRunning)action();}
    }
}
