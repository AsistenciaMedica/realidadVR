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
                chokingCase=rig.Choking!=null&&rig.Choking.IsChokingCase;
                lookupTime=Time.unscaledTime+1;
            }
            actionTime+=Time.deltaTime;
            if(dialogue==null&&rig.Manager.Dialogue!=null){dialogue=rig.Manager.Dialogue;dialogue.ResponsePresented+=OnDialogue;}
            foreach(var extra in wristExtras)if(extra!=null)extra.enabled=desktop!=null;
            if(watchDisplay!=null)watchDisplay.text=System.TimeSpan.FromSeconds(rig.Manager.ElapsedSeconds).ToString(@"mm\:ss");
            if(!rig.Manager.IsRunning)ResetPose();
            if(desktop==null)
            {
                CprHandsActive=CprWanted();if(!CprHandsActive)cprSideKnown=false;
                Track(left,XRNode.LeftHand);Track(right,XRNode.RightHand);
                if(CprHandsActive){PoseCprHands();holdTool[0]=holdTool[1]=null;holdBlend[0]=holdBlend[1]=0;}
                else{HoldInstrument(left,0);HoldInstrument(right,1);}
                KeepOutOfPatient(left,0);KeepOutOfPatient(right,1);
                if(HeldProp!=null&&right.gameObject.activeSelf)HoldPhone();else phoneBlend=0;
                PoseBody();
                return;
            }
            if(body!=null&&body.gameObject.activeSelf)body.gameObject.SetActive(false);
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
        // Headset only: the learner's arms under the gloves (two-bone IK from shoulders that hang from the eyes).
        EmergencyVR.XR.RescuerBody body;
        bool bodyFailed;
        public EmergencyVR.XR.RescuerBody Body => body;
        /// <summary>True while the gloves are held in the CPR position (both hands on the chest in the headset).</summary>
        public bool CprHandsActive {get;private set;}
        Vector3 cprPoint,cprAcross;
        void PoseBody()
        {
            var eye=origin!=null&&origin.Camera!=null?origin.Camera.transform:null;
            if(eye==null)return;
            if(body==null&&!bodyFailed){body=EmergencyVR.XR.RescuerBody.Create(transform,left,right);bodyFailed=body==null;}
            if(body==null)return;
            if(!body.gameObject.activeSelf)body.gameObject.SetActive(true);
            float floor=origin.transform.position.y;
            patientShape.Bind(rig.Visuals);body.Solve(eye,floor,left.gameObject.activeSelf,right.gameObject.activeSelf,patientShape,chokingCase,CprHandsActive,cprPoint,cprAcross);
        }

        // ---- CPR hand position (ERC/AHA): heel of the lower hand on the lower half of the sternum, the other hand on top with
        // the fingers interlocked and lifted off the ribs, both hands across the body (fingers away from the learner), going
        // down with the chest on every stroke. The gloves take this pose whatever the controllers' exact angle is.
        readonly Vector3[] gloveFinger=new Vector3[2],glovePalm=new Vector3[2],gloveHeel=new Vector3[2],glovePinch=new Vector3[2],gloveRadial=new Vector3[2];
        readonly bool[] gloveFrame=new bool[2];
        bool CprWanted() => desktop==null&&rig.CPR!=null&&rig.CPR.HasManualContact&&rig.Visuals!=null&&rig.Visuals.ChestAnchor!=null&&
            left.gameObject.activeSelf&&right.gameObject.activeSelf&&origin!=null&&origin.Camera!=null;
        /// <summary>Lower-sternum point where the gloves were put last frame (headset CPR).</summary>
        public Vector3 CprPoint => cprPoint;
        // The patient's CPR contact anchor sits high on the sternum; the hands go on the centre of the chest, the lower half of the
        // sternum, about this far from the chin along the body (at most CprShiftMax further toward the feet than the anchor).
        const float CprChinDistance=.21f,CprShiftMax=.09f;
        bool cprSideKnown;float cprSide=1;
        void PoseCprHands()
        {
            var anchor=rig.Visuals.ChestAnchor;var n=anchor.up;
            var chest=rig.CPR.ChestRestPosition-n*rig.Visuals.CompressionDepthMetres;
            var toChin=rig.Visuals.ChinAnchor!=null?Vector3.ProjectOnPlane(rig.Visuals.ChinAnchor.position-chest,n):anchor.forward*.1f;
            var headAxis=toChin.sqrMagnitude>1e-4f?toChin.normalized:anchor.forward;
            chest-=headAxis*Mathf.Clamp(CprChinDistance-toChin.magnitude,0,CprShiftMax);
            var across=Vector3.Cross(n,headAxis).normalized;
            // Fingers point to the far side of the patient, away from the learner. Which side the learner kneels on is decided
            // once per contact from the hips (behind the eyes, which lean out over the sternum), so it never flips mid-stroke.
            if(!cprSideKnown)
            {
                var eye=origin.Camera.transform;
                var facing=eye.forward.y<0?eye.forward+eye.up:eye.forward-eye.up;facing.y=0;
                var hips=eye.position-(facing.sqrMagnitude>1e-4f?facing.normalized:Vector3.zero)*.4f;
                cprSide=Vector3.Dot(across,chest-hips)<0?-1:1;cprSideKnown=true;
            }
            across*=cprSide;
            cprPoint=chest;cprAcross=across;
            // Lower hand: heel of the hand on the sternum, fingers straight and lifted off the ribs.
            PlaceGlove(left,0,chest+n*.004f,(across+n*.16f).normalized,n,.03f);
            // Upper hand: heel on the back of the lower hand, a few degrees across, fingers hooked down between the lower fingers.
            PlaceGlove(right,1,chest+n*.034f-across*.006f+headAxis*.006f,Quaternion.AngleAxis(-7,n)*across,n,.03f);
            left.SetPose(MedicalHandPose.Compression,0);
            right.SetPose(MedicalHandPose.Grip,.78f);
        }
        /// <summary>Puts the glove so that the heel of its palm is at <paramref name="heel"/>, fingers along <paramref name="fingers"/>
        /// and the back of the hand toward <paramref name="back"/>.</summary>
        void PlaceGlove(ArticulatedHand glove,int side,Vector3 heel,Vector3 fingers,Vector3 back,float along)
        {
            if(GlovePose(glove,side,heel,fingers,back,along,out var position,out var rotation))glove.transform.SetPositionAndRotation(position,rotation);
        }
        /// <summary>Glove root pose that puts the palm surface point <paramref name="along"/> metres from the wrist (0.03 = heel of
        /// the hand, 0.055 = middle of the palm) at <paramref name="point"/>, fingers along <paramref name="fingers"/>, back of the
        /// hand toward <paramref name="back"/>.</summary>
        bool GlovePose(ArticulatedHand glove,int side,Vector3 point,Vector3 fingers,Vector3 back,float along,out Vector3 position,out Quaternion rotation)
        {
            position=glove.transform.position;rotation=glove.transform.rotation;
            if(!GloveFrame(glove,side))return false;
            var local=Quaternion.LookRotation(gloveFinger[side],-glovePalm[side]);
            rotation=Quaternion.LookRotation(fingers,back)*Quaternion.Inverse(local);
            position=point-rotation*(gloveHeel[side]+gloveFinger[side]*(along-.03f));
            return true;
        }
        bool GloveFrame(ArticulatedHand glove,int side)
        {
            if(gloveFrame[side])return true;
            // Hand frame from the glove's own skeleton (glove-root space): wrist, index, middle and little finger roots.
            string s=side==0?"Bip01 L ":"Bip01 R ";
            var wrist=FindBone(glove.transform,s+"Hand");var index=FindBone(glove.transform,s+"Finger1");
            var middle=FindBone(glove.transform,s+"Finger2");var little=FindBone(glove.transform,s+"Finger4");
            if(wrist==null||index==null||middle==null||little==null)return false;
            var w=glove.transform.InverseTransformPoint(wrist.position);
            var f=(glove.transform.InverseTransformPoint(middle.position)-w).normalized;
            var acrossPalm=glove.transform.InverseTransformPoint(index.position)-glove.transform.InverseTransformPoint(little.position);
            var palm=Vector3.Cross(f,acrossPalm).normalized*(side==1?1:-1);
            gloveFinger[side]=f;glovePalm[side]=palm;gloveHeel[side]=w+f*.03f+palm*.02f;gloveFrame[side]=true;
            gloveRadial[side]=Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(acrossPalm,f),palm).normalized;
            // Where thumb and index meet in a pinch: in front of the index root, a little toward the palm.
            glovePinch[side]=glove.transform.InverseTransformPoint(index.position)+f*.035f+palm*.03f;
            return true;
        }

        // ---- Holding instruments in the headset. The controller grabs with XRI (dynamic attach, so the instrument keeps where it
        // was taken); the glove then closes on it instead of floating where the controller is: a pinch for the oximeter clip and
        // the AED pads, the whole hand round the phone, glucometer, cuff monitor, chest piece and AED handle. It eases onto the
        // instrument in 0.15 s and back to the controller in 0.18 s; an instrument that snaps onto the patient on release is
        // followed for a moment first, so the hand is seen putting it in place.
        const float HoldIn=.15f,HoldOut=.18f,PlaceDwell=.22f,HoldMaxOffset=.16f;
        readonly List<UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInteractor> handInteractors=new List<UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInteractor>();
        readonly MedicalPhysicalTool[] holdTool=new MedicalPhysicalTool[2];
        readonly float[] holdBlend=new float[2],holdDwell=new float[2],holdCurl=new float[2];
        readonly bool[] holdGrip=new bool[2],holdReleased=new bool[2];
        readonly Vector3[] holdLocalPosition=new Vector3[2],holdReleasePosition=new Vector3[2];
        readonly Quaternion[] holdLocalRotation=new Quaternion[2],holdReleaseRotation=new Quaternion[2];
        float interactorLookup;
        /// <summary>The instrument a headset glove is closing on or has just let go of (null when free).</summary>
        public MedicalPhysicalTool HeldInstrument(int side) => holdTool[side]!=null&&!holdReleased[side]?holdTool[side]:null;
        MedicalPhysicalTool SelectedTool(int side)
        {
            if(origin==null)return null;
            if(Time.unscaledTime>=interactorLookup||handInteractors.Count==0)
            {
                handInteractors.Clear();
                foreach(var found in origin.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInteractor>(true))
                    if(found.handedness!=UnityEngine.XR.Interaction.Toolkit.Interactors.InteractorHandedness.None)handInteractors.Add(found);
                interactorLookup=Time.unscaledTime+2;
            }
            var wanted=side==0?UnityEngine.XR.Interaction.Toolkit.Interactors.InteractorHandedness.Left:UnityEngine.XR.Interaction.Toolkit.Interactors.InteractorHandedness.Right;
            for(int i=0;i<handInteractors.Count;i++)
            {
                var interactor=handInteractors[i];
                if(interactor==null||interactor.handedness!=wanted||!interactor.hasSelection||interactor.firstInteractableSelected==null)continue;
                var tool=interactor.firstInteractableSelected.transform.GetComponent<MedicalPhysicalTool>();
                if(tool!=null)return tool;
            }
            return null;
        }
        void HoldInstrument(ArticulatedHand glove,int side)
        {
            if(!glove.gameObject.activeSelf){holdTool[side]=null;holdBlend[side]=0;return;}
            var selected=SelectedTool(side);
            if(selected!=null&&(selected!=holdTool[side]||holdReleased[side]))
            {
                // New grip: work out once, in the instrument's own space, where the glove closes on it.
                if(GripOn(selected,glove,side,out holdLocalPosition[side],out holdLocalRotation[side],out holdGrip[side],out holdCurl[side]))
                {
                    if(selected!=holdTool[side])holdBlend[side]=0;
                    holdTool[side]=selected;holdReleased[side]=false;holdDwell[side]=0;
                }
            }
            else if(selected==null&&holdTool[side]!=null&&!holdReleased[side])
            {
                holdReleased[side]=true;holdDwell[side]=holdTool[side].IsAttached?PlaceDwell:0;
                holdReleasePosition[side]=holdTool[side].transform.TransformPoint(holdLocalPosition[side]);
                holdReleaseRotation[side]=holdTool[side].transform.rotation*holdLocalRotation[side];
            }
            var tool=holdTool[side];
            if(tool==null)return;
            float dt=Time.deltaTime;
            Vector3 position;Quaternion rotation;
            if(!holdReleased[side])
            {
                holdBlend[side]=Mathf.MoveTowards(holdBlend[side],1,dt/HoldIn);
                position=tool.transform.TransformPoint(holdLocalPosition[side]);rotation=tool.transform.rotation*holdLocalRotation[side];
            }
            else
            {
                bool placed=tool.IsAttached&&holdDwell[side]>0;
                if(placed){holdDwell[side]-=dt;position=tool.transform.TransformPoint(holdLocalPosition[side]);rotation=tool.transform.rotation*holdLocalRotation[side];}
                else{holdBlend[side]=Mathf.MoveTowards(holdBlend[side],0,dt/HoldOut);position=holdReleasePosition[side];rotation=holdReleaseRotation[side];}
                if(placed){holdReleasePosition[side]=position;holdReleaseRotation[side]=rotation;}
                if(holdBlend[side]<=0){holdTool[side]=null;return;}
            }
            // Never pull the glove far from the real hand (a grip worked out on a moving instrument, an odd release).
            float gap=Vector3.Distance(position,glove.transform.position);
            float t=Mathf.SmoothStep(0,1,holdBlend[side])*Mathf.Clamp01((HoldMaxOffset*1.5f-gap)/(HoldMaxOffset*.5f));
            glove.transform.SetPositionAndRotation(Vector3.Lerp(glove.transform.position,position,t),Quaternion.Slerp(glove.transform.rotation,rotation,t));
            float curl=holdReleased[side]?holdCurl[side]*holdBlend[side]:holdCurl[side];
            glove.SetPose(holdGrip[side]?MedicalHandPose.Grip:MedicalHandPose.Pinch,Mathf.Max(.15f,curl));
        }
        /// <summary>Where the glove closes on the instrument, in the instrument's space. The hand keeps the angle the learner
        /// holds the controller at (no twisting of the real wrist); only its position moves, at most a few centimetres: the palm
        /// slides along its own normal until it rests on the instrument (whole-hand grip), or the pinch between thumb and index
        /// moves onto the nearest point of the instrument (oximeter clip, AED pads).</summary>
        bool GripOn(MedicalPhysicalTool tool,ArticulatedHand glove,int side,out Vector3 localPosition,out Quaternion localRotation,out bool wrap,out float curl)
        {
            localPosition=default;localRotation=Quaternion.identity;
            bool pinch=tool.Kind==MedicalToolKind.Oximeter||tool.IsPad;
            wrap=!pinch;
            curl=tool.Kind switch{MedicalToolKind.Oximeter=>1f,MedicalToolKind.RightPad=>.85f,MedicalToolKind.LeftPad=>.85f,MedicalToolKind.Phone=>.55f,
                MedicalToolKind.Glucose=>.6f,MedicalToolKind.Stethoscope=>.45f,MedicalToolKind.AutoInjector=>.85f,MedicalToolKind.AED=>.8f,_=>.5f};
            if(!GloveFrame(glove,side))return false;
            var collider=tool.GetComponent<Collider>();
            if(collider==null||!collider.enabled)return false;
            var g=glove.transform;
            var palmDir=g.TransformDirection(glovePalm[side]);
            var gp=g.TransformPoint(pinch?glovePinch[side]:gloveHeel[side]+gloveFinger[side]*.03f+glovePalm[side]*.005f);
            Vector3 target;
            if(pinch)target=collider.ClosestPoint(gp);
            else if(collider.Raycast(new Ray(gp-palmDir*.2f,palmDir),out var hit,.4f))target=hit.point-palmDir*.006f;
            else{var closest=collider.ClosestPoint(gp);var away=gp-closest;target=closest+(away.sqrMagnitude>1e-8f?away.normalized:-palmDir)*.006f;}
            var offset=target-gp;
            if(offset.magnitude>HoldMaxOffset)return false;
            localPosition=tool.transform.InverseTransformPoint(g.position+offset);
            localRotation=Quaternion.Inverse(tool.transform.rotation)*g.rotation;
            return true;
        }
        // ---- The gloves never sink into the patient (headset, presentation only: zones, triggers and scoring keep reading the
        // controllers). When the real hand goes into his body the glove stays on the clothes: pushed out along the shortest way,
        // and turned palm-onto-the-surface when the palm already faces it. The correction grows at once and fades in about a
        // quarter of a second, so the glove comes away smoothly. A held instrument is kept out too (its visible parts move with
        // the glove; the instrument's own transform, which placement reads, is left alone). CPR keeps its fixed pose.
        const float SurfaceGap=.008f,ToolGap=.003f,ContactFade=12,ContactGrow=40;
        readonly EmergencyVR.XR.RescuerBodyContact patientShape=new EmergencyVR.XR.RescuerBodyContact();
        /// <summary>The patient's body shape the gloves and the learner's forearms are kept out of.</summary>
        public EmergencyVR.XR.RescuerBodyContact PatientShape => patientShape;
        readonly Vector3[] contactPush=new Vector3[2];
        readonly Quaternion[] contactTurn={Quaternion.identity,Quaternion.identity};
        readonly float[] contactDepth=new float[2];
        readonly MedicalPhysicalTool[] shiftedTool=new MedicalPhysicalTool[2];
        readonly Transform[][] shiftedParts=new Transform[2][];
        readonly Vector3[][] shiftedRest=new Vector3[2][];
        readonly Vector3[] shiftedOffset=new Vector3[2];
        bool chokingCase;
        /// <summary>How far the real hand was inside the patient this frame (metres, 0 when outside); for verification.</summary>
        public float GloveContactDepth(int side) => contactDepth[side];
        /// <summary>Middle of the palm in the glove's own space (the glove root is the controller pose); for verification.</summary>
        public Vector3 PalmCentreLocal(int side) => GloveFrame(side==0?left:right,side)?gloveHeel[side]+gloveFinger[side]*.03f:Vector3.zero;
        /// <summary>How deep the visible glove (heel, palm, finger tips, back) still is inside the patient; for verification.</summary>
        public float GloveInside(int side)
        {
            var glove=side==0?left:right;
            if(glove==null||!glove.gameObject.activeSelf||!patientShape.IsBound||!GloveFrame(glove,side))return 0;
            float worst=0;
            for(int i=0;i<4;i++)
            {
                var local=i==0?gloveHeel[side]:i==1?gloveHeel[side]+gloveFinger[side]*.03f:i==2?gloveHeel[side]+gloveFinger[side]*.13f-glovePalm[side]*.01f:gloveHeel[side]+gloveFinger[side]*.03f-glovePalm[side]*.045f;
                worst=Mathf.Max(worst,patientShape.Penetration(glove.transform.TransformPoint(local),0,chokingCase,out _,out _));
            }
            return worst;
        }
        void KeepOutOfPatient(ArticulatedHand glove,int side)
        {
            var tool=holdTool[side]!=null&&!holdReleased[side]?holdTool[side]:null;
            contactDepth[side]=0;
            if(!glove.gameObject.activeSelf||rig.Visuals==null||CprHandsActive||!GloveFrame(glove,side)){ContactReset(side);return;}
            patientShape.Bind(rig.Visuals);
            if(!patientShape.IsBound){ContactReset(side);return;}
            float dt=Time.deltaTime;
            var g=glove.transform;
            // 1. Palm onto the surface.
            var palmPoint=g.TransformPoint(gloveHeel[side]+gloveFinger[side]*.03f);
            float depth=patientShape.Penetration(palmPoint,SurfaceGap,chokingCase,out _,out var n);
            var turn=Quaternion.identity;
            if(depth>0&&tool==null)
            {
                var palmDir=g.TransformDirection(glovePalm[side]);
                float facing=Vector3.Dot(palmDir,-n);
                if(facing>.2f)turn=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(palmDir,-n),Mathf.Clamp01(depth/.05f)*Mathf.Clamp01((facing-.2f)/.3f));
            }
            bool growing=Quaternion.Angle(Quaternion.identity,turn)>=Quaternion.Angle(Quaternion.identity,contactTurn[side]);
            contactTurn[side]=Quaternion.Slerp(contactTurn[side],turn,1-Mathf.Exp(-dt*(growing?ContactGrow:ContactFade)));
            g.SetPositionAndRotation(palmPoint+contactTurn[side]*(g.position-palmPoint),contactTurn[side]*g.rotation);
            // 2. Out of the body: the deepest of the glove's points (heel, palm, finger tips, back of the hand) and the
            // instrument's corners; again while some point is still inside (a push out of one part can go into another).
            var total=Vector3.zero;
            var box=tool!=null?tool.GetComponent<BoxCollider>():null;
            for(int pass=0;pass<4;pass++)
            {
                float worst=0;var worstPush=Vector3.zero;
                for(int i=0;i<4;i++)
                {
                    var local=i==0?gloveHeel[side]:i==1?gloveHeel[side]+gloveFinger[side]*.03f:i==2?gloveHeel[side]+gloveFinger[side]*.13f-glovePalm[side]*.01f:gloveHeel[side]+gloveFinger[side]*.03f-glovePalm[side]*.045f;
                    float d=patientShape.Penetration(g.TransformPoint(local)+total,SurfaceGap,chokingCase,out var push,out _);
                    if(d>worst){worst=d;worstPush=push;}
                }
                if(box!=null)
                    for(int c=0;c<8;c++)
                    {
                        var corner=box.center+Vector3.Scale(box.size*.5f,new Vector3((c&1)==0?-1:1,(c&2)==0?-1:1,(c&4)==0?-1:1));
                        float d=patientShape.Penetration(tool.transform.TransformPoint(corner)+total,ToolGap,chokingCase,out var push,out _);
                        if(d>worst){worst=d;worstPush=push;}
                    }
                if(worst<=0)break;
                total+=worstPush;
                if(pass==0)contactDepth[side]=worst;
            }
            contactPush[side]=total.sqrMagnitude>=contactPush[side].sqrMagnitude?Vector3.Lerp(contactPush[side],total,1-Mathf.Exp(-dt*ContactGrow*4)):
                Vector3.Lerp(contactPush[side],total,1-Mathf.Exp(-dt*ContactFade));
            g.position+=contactPush[side];
            ShiftTool(side,tool,contactPush[side]);
        }
        void ContactReset(int side)
        {
            contactPush[side]=Vector3.zero;contactTurn[side]=Quaternion.identity;
            ShiftTool(side,null,Vector3.zero);
        }
        /// <summary>Moves the visible parts of a held instrument with the glove's correction; restores them when it ends.</summary>
        void ShiftTool(int side,MedicalPhysicalTool tool,Vector3 push)
        {
            if(shiftedTool[side]!=null&&(shiftedTool[side]!=tool||push.sqrMagnitude<1e-10f))
            {
                var parts=shiftedParts[side];var rest=shiftedRest[side];
                // Only parts still where this left them: the instrument may have moved a part itself (cuff wrapped on release).
                for(int i=0;i<parts.Length;i++)
                    if(parts[i]!=null&&parts[i].parent==shiftedTool[side].transform&&(parts[i].localPosition-(rest[i]+shiftedOffset[side])).sqrMagnitude<1e-8f)parts[i].localPosition=rest[i];
                shiftedTool[side]=null;
            }
            if(tool==null||push.sqrMagnitude<1e-10f)return;
            var root=tool.transform;
            if(shiftedTool[side]!=tool)
            {
                // Once per grip: the instrument's direct children and where they sit.
                if(shiftedParts[side]==null||shiftedParts[side].Length!=root.childCount){shiftedParts[side]=new Transform[root.childCount];shiftedRest[side]=new Vector3[root.childCount];}
                for(int i=0;i<root.childCount;i++){shiftedParts[side][i]=root.GetChild(i);shiftedRest[side][i]=shiftedParts[side][i].localPosition;}
                shiftedTool[side]=tool;
            }
            var offset=root.InverseTransformVector(push);shiftedOffset[side]=offset;
            for(int i=0;i<shiftedParts[side].Length;i++)if(shiftedParts[side][i]!=null)shiftedParts[side][i].localPosition=shiftedRest[side][i]+offset;
        }

        // ---- Phone call (headset): held like a real phone. The handset lies in the right palm with its back on the palm and
        // its top toward the index, the fingers round its far edge and the thumb on the near one; the wrist turns the screen
        // toward the eyes, upright. The hand stays where the controller is; only its roll and tilt are those of someone
        // reading a phone. Eases in over 0.2 s when the call starts.
        float phoneBlend;
        void HoldPhone()
        {
            const int side=1;
            var glove=right;var g=glove.transform;
            if(!GloveFrame(glove,side)||origin==null||origin.Camera==null)
            {
                HeldProp.SetPositionAndRotation(g.TransformPoint(new Vector3(0,.03f,.07f)),g.rotation*Quaternion.Euler(-90,0,0));
                glove.SetPose(MedicalHandPose.Grip,.6f);return;
            }
            phoneBlend=Mathf.MoveTowards(phoneBlend,1,Time.deltaTime/.2f);
            var palmLocal=gloveHeel[side]+gloveFinger[side]*.03f;
            var centre=g.TransformPoint(palmLocal);
            var eye=origin.Camera.transform;
            var screen=eye.position-centre;screen=screen.sqrMagnitude>1e-4f?screen.normalized:-eye.forward;
            // Upright on screen, leaning back a little like a phone being read.
            var up=Vector3.ProjectOnPlane(Vector3.up,screen);up=up.sqrMagnitude>1e-4f?up.normalized:eye.up;
            var held=Quaternion.LookRotation(screen,up)*Quaternion.Inverse(Quaternion.LookRotation(glovePalm[side],gloveRadial[side]));
            var rotation=Quaternion.Slerp(g.rotation,held,Mathf.SmoothStep(0,1,phoneBlend));
            g.SetPositionAndRotation(centre-rotation*palmLocal,rotation);
            var phoneUp=rotation*gloveRadial[side];var phoneFace=rotation*glovePalm[side];var fingers=rotation*gloveFinger[side];
            // Handset origin is the middle of its bottom edge; screen on +Z, top on +Y, 12 mm thick.
            HeldProp.SetPositionAndRotation(centre+phoneFace*.011f+fingers*.012f-phoneUp*.07f,Quaternion.LookRotation(phoneFace,phoneUp));
            glove.SetPose(MedicalHandPose.Grip,.55f);
        }
        static Transform FindBone(Transform root,string name)
        {
            if(root.name==name)return root;
            for(int i=0;i<root.childCount;i++){var found=FindBone(root.GetChild(i),name);if(found!=null)return found;}
            return null;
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
            // CPR, a held instrument and the phone call set their own finger poses.
            int side=node==XRNode.LeftHand?0:1;
            if(CprHandsActive||holdTool[side]!=null||(side==1&&HeldProp!=null))return;
            hand.SetPose(rig.CPR.HasManualContact?MedicalHandPose.Compression:rig.Choking.HasContact?(rig.Choking.IsBackBlow?MedicalHandPose.Support:MedicalHandPose.Grip):grip>.15f?MedicalHandPose.Grip:trigger>.15f?MedicalHandPose.Pinch:MedicalHandPose.Relaxed,Mathf.Max(.2f,Mathf.Max(grip,trigger)));
        }
        void OnDisable()
        {
            foreach(var pair in originalRendering)if(pair.Key!=null)pair.Key.forceRenderingOff=pair.Value;
            if(left!=null)left.gameObject.SetActive(false);
            if(right!=null)right.gameObject.SetActive(false);
            if(body!=null)body.gameObject.SetActive(false);
            ShiftTool(0,null,Vector3.zero);ShiftTool(1,null,Vector3.zero);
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
