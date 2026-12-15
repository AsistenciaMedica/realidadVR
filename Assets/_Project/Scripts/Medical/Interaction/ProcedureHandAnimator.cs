using EmergencyVR.Desktop;
using System.Collections.Generic;
using EmergencyVR.Patient.Presentation;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

namespace EmergencyVR.Medical.Interaction
{
    [DefaultExecutionOrder(150)]
    public sealed class ProcedureHandAnimator : MonoBehaviour
    {
        MedicalProcedureRig rig;
        ArticulatedHand left, right;
        DesktopDemoController desktop;
        XROrigin origin;
        readonly Dictionary<XRNode,Renderer[]> controllerModels=new Dictionary<XRNode,Renderer[]>();
        readonly Dictionary<Renderer,bool> originalRendering=new Dictionary<Renderer,bool>();
        string action;
        float actionTime, lookupTime, actionDuration=1.8f;
        EmergencyVR.Dialogue.ClinicalDialogueController dialogue;
        TextMesh watchDisplay;
        // Glove cuff and wristwatch: shown in desktop first person only. In the headset the gloves follow the controllers and
        // a cuff pointing back at the eyes reads as a floating tube, so Quest shows the bare glove, as most Quest titles do.
        readonly List<Renderer> wristExtras=new List<Renderer>();
        // Desktop first person: virtual shoulders relative to the camera and an adult shoulder-to-wrist reach.
        static readonly Vector3 LeftShoulder=new Vector3(-.19f,-.24f,.02f), RightShoulder=new Vector3(.19f,-.24f,.02f);
        const float ArmReach=.68f;
        public bool HasArticulatedHands => left != null && right != null;
        /// <summary>A prop the right hand holds up in view, such as the learner's phone during a call.</summary>
        public Transform HeldProp {get;set;}
        public void Initialize(MedicalProcedureRig owner)
        {
            rig=owner;
            left=Create("LeftHand");right=Create("RightHand");
            rig.Manager.ActionAccepted+=OnAction;
            rig.Review.SelectionChanged+=ResetPose;
        }
        ArticulatedHand Create(string name)
        {
            var prefab=Resources.Load<GameObject>("Visual/"+name);
            var hand=prefab==null?null:Instantiate(prefab,transform).GetComponent<ArticulatedHand>();
            if(hand!=null)AddSleeve(hand.transform);
            if(hand!=null&&name=="LeftHand")AddWatch(hand.transform);
            return hand;
        }
        Material sleeveMaterial;
        Mesh sleeveMesh;
        Texture2D fadeTexture;
        readonly List<Mesh> forearmlessMeshes=new List<Mesh>();
        // Quest standard: gloved hands without a forearm. The extracted forearm (submesh 0) ends in a ragged cut, so it
        // is dropped from a private copy of the mesh, and a short glove cuff dissolves into nothing toward the arm:
        // there is never a hard tube end, whichever way the wrist points (e.g. down the arm during compressions).
        void AddSleeve(Transform hand)
        {
            var skinned=hand.GetComponentInChildren<SkinnedMeshRenderer>();
            Material glove=skinned!=null&&skinned.sharedMaterials.Length>1?skinned.sharedMaterials[1]:null;
            if(sleeveMesh==null)
            {
                sleeveMesh=Cuff();
                var fade=Resources.Load<Material>("Visual/Materials/HandCuffFade");
                if(fade!=null)
                {
                    sleeveMaterial=new Material(fade);
                    // Alpha ramp along the cuff (texture V): solid at the hand, gone at the open end.
                    fadeTexture=new Texture2D(1,32,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp,name="Glove cuff fade"};
                    for(int y=0;y<32;y++)
                    {
                        float t=y/31f,alpha=t<.22f?1:Mathf.Pow(1-(t-.22f)/.78f,1.6f);
                        fadeTexture.SetPixel(0,y,new Color(1,1,1,alpha));
                    }
                    fadeTexture.Apply(false,true);
                    sleeveMaterial.SetTexture("_BaseMap",fadeTexture);
                    if(glove!=null)sleeveMaterial.SetColor("_BaseColor",glove.GetColor("_BaseColor"));
                }
                else
                {
                    sleeveMaterial=glove!=null?new Material(glove):new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    sleeveMaterial.SetFloat("_Smoothness",.38f);
                }
                sleeveMaterial.name="Glove cuff";
            }
            if(skinned!=null&&skinned.sharedMesh!=null&&skinned.sharedMesh.subMeshCount>1)
            {
                var copy=Instantiate(skinned.sharedMesh);copy.name=skinned.sharedMesh.name+" (gloved hand)";
                copy.SetTriangles(new int[0],0);
                skinned.sharedMesh=copy;forearmlessMeshes.Add(copy);
            }
            var sleeve=new GameObject("Glove cuff",typeof(MeshFilter),typeof(MeshRenderer));
            sleeve.transform.SetParent(hand,false);
            sleeve.GetComponent<MeshFilter>().sharedMesh=sleeveMesh;
            var cuffRenderer=sleeve.GetComponent<MeshRenderer>();
            cuffRenderer.sharedMaterial=sleeveMaterial;
            cuffRenderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            cuffRenderer.receiveShadows=false;
            wristExtras.Add(cuffRenderer);
        }
        // Glove cuff along -Z (hand local space: +Z is wrist→fingers): outer and inner one-sided shells, UV.y = 0 at the hand → 1 at the open end.
        static Mesh Cuff()
        {
            const int segments=24;
            const float from=-.040f,to=-.125f;
            float[] oz={-.040f,-.047f,-.056f,-.075f,-.095f,-.110f,-.125f};
            float[] orr={.0255f,.0290f,.0298f,.0304f,.0314f,.0326f,.0340f};
            float[] iz={-.125f,-.100f,-.070f,-.046f};
            float[] ir={.0330f,.0300f,.0272f,.0245f};
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var triangles=new List<int>();var uvs=new List<Vector2>();
            void Shell(float[] z,float[] r,bool inward)
            {
                int start=vertices.Count;
                for(int ring=0;ring<z.Length;ring++)
                {
                    int prev=Mathf.Max(0,ring-1),next=Mathf.Min(z.Length-1,ring+1);
                    float slope=(r[next]-r[prev])/(z[next]-z[prev]);
                    for(int i=0;i<=segments;i++)
                    {
                        float a=i*Mathf.PI*2/segments;var d=new Vector3(Mathf.Cos(a),Mathf.Sin(a)*.86f,0);
                        vertices.Add(d*r[ring]+Vector3.forward*z[ring]);
                        var n=(new Vector3(d.x,d.y/.86f,0).normalized-Vector3.forward*slope).normalized;
                        normals.Add(inward?-n:n);
                        uvs.Add(new Vector2(.5f,Mathf.Clamp01((z[ring]-from)/(to-from))));
                    }
                }
                for(int ring=0;ring<z.Length-1;ring++)
                    for(int i=0;i<segments;i++)
                    {
                        int a=start+ring*(segments+1)+i,b=a+1,c=a+segments+1,e=c+1;
                        // Unity front faces are clockwise: pick the winding whose face normal agrees with the surface normal.
                        bool agree=Vector3.Dot(Vector3.Cross(vertices[c]-vertices[a],vertices[b]-vertices[a]),normals[a])>0;
                        if(agree)triangles.AddRange(new[]{a,c,b,b,c,e});else triangles.AddRange(new[]{a,b,c,b,e,c});
                    }
            }
            Shell(oz,orr,false);Shell(iz,ir,true);
            var mesh=new Mesh{name="Glove cuff"};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
            return mesh;
        }
        // Open tapered tube along -Z (hand local space: +Z is wrist→fingers), with a rolled cuff edge.
        static Mesh Tube(float wristRadius,float elbowRadius,float from,float to,int segments)
        {
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var triangles=new List<int>();
            float[] z={from+.008f,from,to};float[] r={wristRadius*.92f,wristRadius,elbowRadius};
            for(int ring=0;ring<z.Length;ring++)
                for(int i=0;i<=segments;i++)
                {
                    float a=i*Mathf.PI*2/segments;var d=new Vector3(Mathf.Cos(a),Mathf.Sin(a)*.86f,0);
                    vertices.Add(d*r[ring]+Vector3.forward*z[ring]);normals.Add(d.normalized);
                }
            for(int ring=0;ring<z.Length-1;ring++)
                for(int i=0;i<segments;i++)
                {
                    int a=ring*(segments+1)+i,b=a+1,c=a+segments+1,e=c+1;
                    triangles.AddRange(new[]{a,c,b,b,c,e,a,b,c,b,e,c});
                }
            var mesh=new Mesh{name="Responder sleeve"};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
            return mesh;
        }
        // A digital wristwatch on the dorsal (+Y) side of the left wrist, used to time breaths; it shows sim time.
        void AddWatch(Transform hand)
        {
            var watch=new GameObject("Wristwatch").transform;watch.SetParent(hand,false);watch.localPosition=new Vector3(0,.0345f,-.070f);
            var band=new GameObject("Band",typeof(MeshFilter),typeof(MeshRenderer));band.transform.SetParent(hand,false);
            band.GetComponent<MeshFilter>().sharedMesh=Tube(.0345f,.0345f,-.056f,-.084f,20);
            var dark=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Watch"};dark.SetColor("_BaseColor",new Color(.03f,.03f,.035f));dark.SetFloat("_Smoothness",.6f);
            band.GetComponent<MeshRenderer>().sharedMaterial=dark;
            var face=GameObject.CreatePrimitive(PrimitiveType.Cylinder);Destroy(face.GetComponent<Collider>());
            face.transform.SetParent(watch,false);face.transform.localScale=new Vector3(.036f,.004f,.04f);face.GetComponent<Renderer>().sharedMaterial=dark;
            var text=new GameObject("Display",typeof(TextMesh)).GetComponent<TextMesh>();
            text.transform.SetParent(watch,false);text.transform.localPosition=new Vector3(0,.0045f,0);text.transform.localRotation=Quaternion.Euler(90,0,0);
            text.fontSize=64;text.characterSize=.0022f;text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;text.color=new Color(.55f,1,.85f);
            watchDisplay=text;
            wristExtras.Add(band.GetComponent<MeshRenderer>());wristExtras.Add(face.GetComponent<Renderer>());wristExtras.Add(text.GetComponent<MeshRenderer>());
        }
        void OnDialogue(EmergencyVR.Medical.DialogueResponseDefinition response)
        {
            // Greeting, asking consent and checking how he feels come with a reassuring hand on his shoulder.
            if(response==null)return;
            var intent=response.intent;
            if(intent==EmergencyVR.Medical.DialogueIntent.GREETING||intent==EmergencyVR.Medical.DialogueIntent.CONSENT_HELP||intent==EmergencyVR.Medical.DialogueIntent.CURRENT_STATUS)
            {action="TalkShoulder";actionTime=0;actionDuration=2.4f;}
        }
        void OnAction(string name)
        {
            if(name=="StartCPR"||name=="ChestCompression"||name=="ContinueCPR")return;
            action=name;actionTime=0;
            actionDuration=name=="ObserveBreathing"?4.5f:name=="AssessResponsiveness"?2.8f:name=="ReassessPatient"?2.6f:1.8f;
            rig.Visuals.Rig.GetComponent<ArticulatedPatient>()?.React(name);
        }
        public void ResetPose()
        {
            action=null;actionTime=0;
            if(rig!=null && rig.Visuals!=null && rig.Visuals.Rig!=null)
                rig.Visuals.Rig.GetComponent<ArticulatedPatient>()?.ResetReactions();
        }
        void LateUpdate()
        {
            if(!HasArticulatedHands)return;
            if(Time.unscaledTime>=lookupTime)
            {
                desktop=FindFirstObjectByType<DesktopDemoController>();
                origin=desktop==null?FindFirstObjectByType<XROrigin>():null;
                if(origin!=null && controllerModels.Count==0)
                    foreach(var node in origin.GetComponentsInChildren<Transform>(true))
                        if(node.name=="Left Controller Visual"||node.name=="Right Controller Visual")
                        {
                            var models=node.GetComponentsInChildren<Renderer>(true);
                            controllerModels[node.name.StartsWith("Left")?XRNode.LeftHand:XRNode.RightHand]=models;
                            foreach(var model in models)originalRendering[model]=model.forceRenderingOff;
                        }
                lookupTime=Time.unscaledTime+1;
            }
            actionTime+=Time.deltaTime;
            if(dialogue==null&&rig.Manager.Dialogue!=null){dialogue=rig.Manager.Dialogue;dialogue.ResponsePresented+=OnDialogue;}
            foreach(var extra in wristExtras)if(extra!=null)extra.enabled=desktop!=null;
            if(watchDisplay!=null)watchDisplay.text=System.TimeSpan.FromSeconds(rig.Manager.ElapsedSeconds).ToString(@"mm\:ss");
            if(!rig.Manager.IsRunning)ResetPose();
            if(desktop==null)
            {
                Track(left,XRNode.LeftHand);Track(right,XRNode.RightHand);
                if(HeldProp!=null&&right.gameObject.activeSelf)
                    HeldProp.SetPositionAndRotation(right.transform.TransformPoint(new Vector3(0,.03f,.07f)),right.transform.rotation*Quaternion.Euler(-90,0,0));
                return;
            }
            var camera=desktop.View.transform;
            bool compress=rig.CPR.HasManualContact;
            if(compress)action=null;
            var held=desktop.HeldTool;
            for(int side=0;side<2;side++)
            {
                var hand=side==0?left:right;
                hand.gameObject.SetActive(true);
                // At rest the hands wait just below the view; they rise into frame only to act.
                var position=camera.TransformPoint(new Vector3(side==0?-.24f:.24f,-.62f,.22f));
                var rotation=camera.rotation*Quaternion.Euler(12,side==0?12:-12,side==0?-12:12);
                var pose=MedicalHandPose.Relaxed;
                Vector3 chokingPosition=default;Quaternion chokingRotation=Quaternion.identity;
                bool choking=rig.Choking!=null && rig.Choking.TryHandPose(side,out chokingPosition,out chokingRotation);
                if(choking)
                {
                    position=chokingPosition;rotation=chokingRotation;
                    pose=rig.Choking.IsBackBlow?MedicalHandPose.Support:MedicalHandPose.Grip;
                }
                else if(compress)
                {
                    var anchor=rig.Visuals.ChestAnchor;
                    var forward=Vector3.ProjectOnPlane(anchor.position-camera.position,anchor.up).normalized;
                    if(forward.sqrMagnitude<.01f)forward=anchor.forward;
                    rotation=Quaternion.LookRotation(forward,anchor.up)*Quaternion.Euler(0,side==0?0:20,0);
                    position=rig.CPR.ChestRestPosition-anchor.up*rig.Visuals.CompressionDepthMetres+
                        anchor.up*(side==0?.025f:.05f)-(rotation*Vector3.forward)*.06f;
                    pose=MedicalHandPose.Compression;
                }
                else if(HeldProp!=null && side==1)
                {
                    // Phone held low in the right of view, screen toward the learner, fingers wrapped behind it.
                    HeldProp.SetPositionAndRotation(camera.TransformPoint(new Vector3(.12f,-.13f,.34f)),camera.rotation*Quaternion.Euler(-12,180,-6));
                    position=HeldProp.position-HeldProp.up*.03f+camera.forward*.035f;
                    rotation=Quaternion.LookRotation(HeldProp.up,camera.forward);
                    pose=MedicalHandPose.Grip;
                }
                else if(held!=null && side==1)
                {
                    position=held.transform.TransformPoint(new Vector3(.025f,-.025f,-.06f));
                    rotation=held.transform.rotation;
                    pose=held.Kind==MedicalToolKind.RightPad||held.Kind==MedicalToolKind.LeftPad||held.Kind==MedicalToolKind.Oximeter?MedicalHandPose.Pinch:MedicalHandPose.Grip;
                }
                else if(Assisting(out var shoulderAnchor,out var backAnchor))
                {
                    // Supporting Daniel's descent: one hand on the near shoulder, the other on the upper back.
                    var target=side==0?shoulderAnchor:backAnchor;
                    if(Vector3.Distance(camera.TransformPoint(side==0?LeftShoulder:RightShoulder),target)<=ArmReach)
                    {
                        position=target;
                        rotation=Quaternion.LookRotation(Vector3.ProjectOnPlane(target-camera.position,Vector3.up).normalized+Vector3.down*.4f,Vector3.up);
                        pose=MedicalHandPose.Support;
                    }
                }
                else if(Contact(camera,side,out var contactPosition,out var contactOrientation,out var contactPose))
                {
                    position=contactPosition;rotation=contactOrientation;pose=contactPose;
                }
                else if(action=="ObserveBreathing" && actionTime<actionDuration)
                {
                    // Observe without touching: raise the left wrist into view and time breaths on the watch.
                    if(side==0)
                    {
                        float lift=Mathf.SmoothStep(0,1,Mathf.Clamp01(actionTime/.4f))*Mathf.SmoothStep(0,1,Mathf.Clamp01((actionDuration-actionTime)/.5f));
                        position=Vector3.Lerp(position,camera.TransformPoint(new Vector3(-.17f,-.17f,.33f)),lift);
                        rotation=Quaternion.Slerp(rotation,Quaternion.LookRotation(camera.forward+camera.right*.55f,-camera.forward+camera.up*.35f),lift);
                    }
                }
                else if(action!=null && actionTime<actionDuration)
                {
                    var target=action=="AssessResponsiveness"||action=="ReassessPatient"||action=="TalkShoulder"?NearShoulder(camera,side):Target(action,side);
                    var shoulder=camera.TransformPoint(side==0?LeftShoulder:RightShoulder);
                    // Only reach what an arm can physically touch; otherwise the hands stay at rest.
                    if(target!=null && Vector3.Distance(shoulder,target.position)<=ArmReach)
                    {
                        float reach=Mathf.SmoothStep(0,1,Mathf.Clamp01(actionTime/.35f))*Mathf.SmoothStep(0,1,Mathf.Clamp01((actionDuration-actionTime)/.45f));
                        var approach=Vector3.ProjectOnPlane(target.position-camera.position,target.up).normalized;
                        var contactRotation=approach.sqrMagnitude>.01f?Quaternion.LookRotation(approach,target.up):target.rotation;
                        var offset=target.up*.03f-(contactRotation*Vector3.forward)*.065f+(contactRotation*Vector3.right)*(side==0?-.025f:.025f);
                        // Two gentle taps on the shoulder while calling his name.
                        if(action=="AssessResponsiveness"&&actionTime>.45f&&actionTime<1.35f)offset-=target.up*.012f*Mathf.Abs(Mathf.Sin((actionTime-.45f)*Mathf.PI*2.2f));
                        position=Vector3.Lerp(position,target.position+offset,reach);
                        rotation=Quaternion.Slerp(rotation,contactRotation,reach);
                        pose=action.Contains("Pulse")||action.Contains("Airway")?MedicalHandPose.Point:MedicalHandPose.Support;
                    }
                }
                if(!compress)rotation=AlongForearm(position,rotation,camera.TransformPoint(side==0?LeftShoulder:RightShoulder));
                float rate=compress?35:18;
                hand.transform.SetPositionAndRotation(Vector3.Lerp(hand.transform.position,position,1-Mathf.Exp(-Time.deltaTime*rate)),
                    Quaternion.Slerp(hand.transform.rotation,rotation,1-Mathf.Exp(-Time.deltaTime*rate)));
                hand.SetPose(pose);
            }
        }
        float contactTime;
        /// <summary>While a body zone is being held on Windows, one hand rests there: two fingers on the radial pulse,
        /// a hand tapping the near shoulder, or a hand on the forehead. Only within an arm's reach.</summary>
        bool Contact(Transform camera,int side,out Vector3 position,out Quaternion rotation,out MedicalHandPose pose)
        {
            position=default;rotation=Quaternion.identity;pose=MedicalHandPose.Relaxed;
            if(rig.HandsOn==null||!rig.HandsOn.ActiveContact(out var zone,out var point)){if(side==1)contactTime=0;return false;}
            if(zone=="chest"||zone=="back")return false;
            if(side==0)contactTime+=Time.deltaTime;
            // The hand on the patient's side of the learner does the touching.
            var toPoint=point-camera.position;
            bool leftActs=Vector3.Dot(toPoint,camera.right)<0;
            if((side==0)!=leftActs)return false;
            var shoulder=camera.TransformPoint(side==0?LeftShoulder:RightShoulder);
            if(Vector3.Distance(shoulder,point)>ArmReach)return false;
            var approach=Vector3.ProjectOnPlane(toPoint,Vector3.up);
            if(approach.sqrMagnitude<.0001f)approach=camera.forward;
            approach.Normalize();
            rotation=Quaternion.LookRotation((approach+Vector3.down*.55f).normalized,Vector3.up);
            var forward=rotation*Vector3.forward;
            switch(zone)
            {
                case "pulse":
                    // Index and middle fingertips on the thumb side of the wrist.
                    position=point+Vector3.up*.018f-forward*.07f;pose=MedicalHandPose.Point;break;
                case "shoulders":
                    // Gentle taps while calling the patient.
                    position=point+Vector3.up*(.035f-.012f*Mathf.Abs(Mathf.Sin(contactTime*Mathf.PI*2.2f)))-forward*.065f;
                    pose=MedicalHandPose.Support;break;
                default:
                    position=point+Vector3.up*.04f-forward*.06f;pose=MedicalHandPose.Support;break;
            }
            return true;
        }
        // Touch the patient's shoulder nearest the learner, with the learner's hand on that side only.
        Transform nearShoulder;
        Transform NearShoulder(Transform camera,int side)
        {
            var anchor=rig.Visuals.UpperArmAnchor;var chest=rig.Visuals.ChestAnchor;
            if(anchor==null||chest==null)return side==0?anchor:null;
            if(nearShoulder==null)nearShoulder=new GameObject("Near shoulder contact").transform;
            var mirrored=new Vector3(2*chest.position.x-anchor.position.x,anchor.position.y,2*chest.position.z-anchor.position.z);
            var point=Vector3.Distance(camera.position,mirrored)<Vector3.Distance(camera.position,anchor.position)?mirrored:anchor.position;
            nearShoulder.SetPositionAndRotation(point,anchor.rotation);
            bool leftCloser=Vector3.Distance(camera.TransformPoint(LeftShoulder),point)<=Vector3.Distance(camera.TransformPoint(RightShoulder),point);
            return (side==0)==leftCloser?nearShoulder:null;
        }
        bool Assisting(out Vector3 shoulder,out Vector3 back)
        {
            shoulder=back=default;
            var body=rig.Review==null?null:rig.Review.GetComponent<Case01PatientPresentation>();
            if(body==null||!body.IsAssisting||rig.Visuals==null||rig.Visuals.UpperArmAnchor==null)return false;
            shoulder=rig.Visuals.UpperArmAnchor.position+Vector3.up*.03f;
            // Daniel faces -Z on the bench, so his upper back is on the +Z side of the spine.
            back=Vector3.Lerp(body.PelvisPosition,body.HeadPosition,.62f)+Vector3.forward*.14f;
            return true;
        }
        // The hand root's +Z runs wrist→fingers and its forearm extends along -Z, so aiming +Z away from the
        // shoulder keeps the forearm on the shoulder–wrist line instead of pointing into the camera.
        static Quaternion AlongForearm(Vector3 wrist,Quaternion desired,Vector3 shoulder)
        {
            var arm=wrist-shoulder;
            if(arm.sqrMagnitude<.0004f)return desired;
            var palm=Vector3.ProjectOnPlane(desired*Vector3.up,arm);
            if(palm.sqrMagnitude<.0001f)palm=Vector3.ProjectOnPlane(Vector3.up,arm);
            if(palm.sqrMagnitude<.0001f)return desired;
            return Quaternion.LookRotation(arm.normalized,palm.normalized);
        }
        Transform Target(string name,int side)
        {
            // Observing breathing in someone who talks is visual only; the chin is for airway manoeuvres.
            if(name=="ObserveBreathing")return null;
            if(name.Contains("Airway")||name.Contains("Breathing"))return rig.Visuals.ChinAnchor;
            if(name.Contains("Glucose")||name.Contains("SpO2"))return rig.Visuals.FingerAnchor;
            if(name.Contains("BloodPressure"))return rig.Visuals.UpperArmAnchor;
            if(name.Contains("Bandage")||name=="ApplyPressure"||name=="ControlBleeding")return rig.Visuals.WoundAnchor;
            if(name.Contains("Epinephrine"))return rig.Visuals.ThighAnchor;
            // A conscious patient is approached with one gentle hand on the shoulder, not both hands on the chest.
            if(name=="AssessResponsiveness")return side==0?rig.Visuals.UpperArmAnchor:null;
            if(name.Contains("Responsiveness"))return side==0?rig.Visuals.UpperArmAnchor:rig.Visuals.ChestAnchor;
            if(name.Contains("Recovery")||name.Contains("Position"))return side==0?rig.Visuals.UpperArmAnchor:rig.Visuals.ThighAnchor;
            if(name.Contains("Pulse"))return rig.Visuals.ChinAnchor;
            if(name=="CheckTemperature")return side==1?rig.Visuals.Rig.head:null;
            if(name=="ProtectFromInjury")return side==0?rig.Visuals.UpperArmAnchor:rig.Visuals.Rig.head;
            return null;
        }
        void Track(ArticulatedHand hand,XRNode node)
        {
            var device=InputDevices.GetDeviceAtXRNode(node);
            bool simulated=QuestLookSimulation.TryGetControllerPose(node,out var position,out var rotation,out var tracked);
            if(!simulated)
            {
                tracked=origin!=null&&device.TryGetFeatureValue(CommonUsages.isTracked,out var value)&&value;
                bool hasPose=device.TryGetFeatureValue(CommonUsages.devicePosition,out position)&device.TryGetFeatureValue(CommonUsages.deviceRotation,out rotation);
                tracked&=hasPose;
            }
            if(controllerModels.TryGetValue(node,out var models))
                foreach(var model in models)if(model!=null)model.forceRenderingOff=tracked||originalRendering[model];
            hand.gameObject.SetActive(tracked);
            if(!tracked)return;
            var frame=origin.CameraFloorOffsetObject!=null?origin.CameraFloorOffsetObject.transform:origin.transform;
            hand.transform.SetPositionAndRotation(simulated?position:frame.TransformPoint(position),simulated?rotation:frame.rotation*rotation);
            float grip,trigger;
            if(!QuestLookSimulation.TryGetGripTrigger(node,out grip,out trigger))
            {
                device.TryGetFeatureValue(CommonUsages.grip,out grip);
                device.TryGetFeatureValue(CommonUsages.trigger,out trigger);
            }
            hand.SetPose(rig.CPR.HasManualContact?MedicalHandPose.Compression:rig.Choking.HasContact?(rig.Choking.IsBackBlow?MedicalHandPose.Support:MedicalHandPose.Grip):grip>.15f?MedicalHandPose.Grip:trigger>.15f?MedicalHandPose.Pinch:MedicalHandPose.Relaxed,Mathf.Max(.2f,Mathf.Max(grip,trigger)));
        }
        void OnDisable()
        {
            foreach(var pair in originalRendering)if(pair.Key!=null)pair.Key.forceRenderingOff=pair.Value;
            if(left!=null)left.gameObject.SetActive(false);
            if(right!=null)right.gameObject.SetActive(false);
        }
        void OnDestroy()
        {
            if(sleeveMesh!=null)Destroy(sleeveMesh);
            foreach(var copy in forearmlessMeshes)if(copy!=null)Destroy(copy);
            if(dialogue!=null)dialogue.ResponsePresented-=OnDialogue;
            if(sleeveMaterial!=null)Destroy(sleeveMaterial);
            if(fadeTexture!=null)Destroy(fadeTexture);
            if(rig==null)return;
            if(rig.Manager!=null)rig.Manager.ActionAccepted-=OnAction;
            if(rig.Review!=null)rig.Review.SelectionChanged-=ResetPose;
        }
    }
}
