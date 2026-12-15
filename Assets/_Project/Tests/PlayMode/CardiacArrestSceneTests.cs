using System.Collections;
using System.Linq;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.Scenarios;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace EmergencyVR.Tests
{
    /// <summary>Cardiac arrest in the scene: the witness brings the AED, the AED refuses to shock with contact.</summary>
    public sealed class CardiacArrestSceneTests
    {
        ReviewCaseSession review;

        [UnitySetUp]
        public IEnumerator Load()
        {
            Time.timeScale = 1;
            yield return SceneManager.LoadSceneAsync("TrainingRoom"); yield return null;
            review = Object.FindFirstObjectByType<ReviewCaseSession>();
        }

        [UnityTearDown]
        public IEnumerator Restore() { Time.timeScale = 1; yield return null; }

        MedicalPhysicalTool Tool(MedicalToolKind kind) => review.Procedures.GetComponentsInChildren<MedicalPhysicalTool>(true).Single(t => t.Kind == kind);

        IEnumerator Start(string id)
        {
            Assert.That(review.Select(System.Array.FindIndex(review.Catalog.entries, e => e.medical?.id == id)), Is.True);
            review.Manager.StartCase();
            yield return new WaitForSeconds(.4f);
        }

        [UnityTest] public IEnumerator GymWitnessBringsTheAedFromTheWallCabinet() => WitnessBringsTheAedAndSetsItOnTheFloorBesideThePatient("gym-arrest");
        [UnityTest] public IEnumerator StreetWitnessBringsTheAedFromThePublicColumn() => WitnessBringsTheAedAndSetsItOnTheFloorBesideThePatient("street-arrest");

        IEnumerator WitnessBringsTheAedAndSetsItOnTheFloorBesideThePatient(string id)
        {
            yield return Start(id);
            var arrest = review.Procedures.Arrest;
            var aed = Tool(MedicalToolKind.AED);
            Assert.That(arrest, Is.Not.Null);
            Assert.That(arrest.HandlesAEDRequests, Is.True);
            Assert.That(review.Procedures.IsPhysicalAction("BringAED"), Is.False, "Asking the witness is a panel decision in desktop and VR.");
            Assert.That(review.ActionButtonLabel("BringAED"), Does.StartWith("Pedir a " + arrest.WitnessName));
            Assert.That(aed.IsAtStorage, Is.True);
            var padsBefore = new[] { Tool(MedicalToolKind.RightPad), Tool(MedicalToolKind.LeftPad) };
            Assert.That(padsBefore.All(p => p.IsStowed), Is.True, "The pads stay inside the closed AED.");
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness");
            Tool(MedicalToolKind.Phone).Use();
            Assert.That(review.Manager.MedicalSession.Completed, Does.Contain("CallEmergencyServices"));
            // The panel button goes through the same entry point.
            review.Submit("BringAED");
            Assert.That(arrest.Stage, Is.EqualTo(CardiacArrestScene.ErrandStage.ToStorage));
            Assert.That(review.Manager.MedicalSession.Completed, Does.Not.Contain("BringAED"), "Nothing is registered until the AED is actually here.");
            Time.timeScale = 3;
            float deadline = Time.realtimeSinceStartup + 40;
            bool sawCarry = false;
            while (!arrest.AedDelivered && Time.realtimeSinceStartup < deadline)
            {
                sawCarry |= aed.IsCarried;
                yield return null;
            }
            Time.timeScale = 1;
            Assert.That(arrest.AedDelivered, Is.True, "The witness must come back with the AED.");
            Assert.That(sawCarry, Is.True);
            yield return null; yield return null;
            Physics.SyncTransforms();
            var footprint = PatientFootprint.Of(review.Procedures.Visuals);
            var position = aed.transform.position;
            Assert.That(aed.IsCarried, Is.False);
            Assert.That(aed.GetComponent<Rigidbody>().isKinematic, Is.True, "Set down, not dropped through the world.");
            Assert.That(float.IsNaN(aed.RestSurfaceY), Is.False);
            Assert.That(MedicalPhysicalTool.FindSurface(position + Vector3.up * .3f, 2, out var floor), Is.True);
            Assert.That(position.y - MedicalPhysicalTool.AEDSoleOffset, Is.EqualTo(floor.y).Within(.01f), "The AED stands on the floor.");
            Assert.That(floor.y, Is.LessThan(.06f), "On the floor, not on furniture.");
            Assert.That(Vector3.Angle(aed.transform.up, Vector3.up), Is.LessThan(2f), "Upright.");
            float fromChest = Vector3.Distance(PatientFootprint.Flat(position), footprint.Chest);
            Assert.That(fromChest, Is.InRange(.3f, .9f), "About half a metre from the chest.");
            Assert.That(footprint.Distance(position), Is.GreaterThan(.3f), "Beside the body, not on it.");
            Assert.That(footprint.SideOf(position), Is.EqualTo(footprint.SideOf(Camera.main != null ? Camera.main.transform.position : footprint.Chest + Vector3.left)), "On the learner's side.");
            Assert.That(review.Manager.MedicalSession.Completed, Does.Contain("BringAED"));
            Assert.That(aed.CanBeGrabbed, Is.True);
            // Opening it brings the pads out beside the device; their leads start at the AED on the floor.
            review.Procedures.AED.Use();
            yield return null;
            Assert.That(padsBefore.All(p => !p.IsStowed && p.CanBeGrabbed), Is.True);
            Assert.That(padsBefore.All(p => Vector3.Distance(p.transform.position, position) < .5f), Is.True);
            review.Manager.FinishCase();
            yield return null; yield return null;
            Assert.That(review.Procedures.GetComponentsInChildren<Transform>().Any(t => t.name.StartsWith("Paramedic")), Is.False);
        }

        [UnityTest]
        public IEnumerator TheAedNeverShocksWhileSomeoneTouchesThePatient()
        {
            yield return Start("gym-arrest");
            var rig = review.Procedures; var aed = Tool(MedicalToolKind.AED);
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness");
            Tool(MedicalToolKind.Phone).Use();
            review.Submit("CheckBreathing");
            rig.CPR.Feed(.055f, 0, 0, true, "AUTOMATED_COMPONENT_TEST"); yield return null; rig.CPR.ReleaseContact();
            var chest = rig.Visuals.ChestAnchor.position;
            aed.OnGrabbed(); aed.transform.position = chest + Vector3.left * .55f + Vector3.up * .3f;
            aed.OnReleased();
            Assert.That(aed.transform.position.y - MedicalPhysicalTool.AEDSoleOffset, Is.LessThan(.06f), "Released beside the patient, it rests on the floor.");
            rig.AED.Use(); rig.AED.Use();
            foreach (var kind in new[] { MedicalToolKind.RightPad, MedicalToolKind.LeftPad })
            {
                var pad = Tool(kind); pad.OnGrabbed(); pad.Use();
                pad.transform.SetPositionAndRotation(pad.PlacementTarget.position, pad.PlacementTarget.rotation);
                Assert.That(pad.OnReleased(), Is.True);
            }
            rig.AED.Use();
            Assert.That(rig.AED.State.Phase, Is.EqualTo(AEDPhase.Analysing));
            yield return new WaitForSeconds((float)rig.Settings.readingDelaySeconds + .3f);
            Assert.That(rig.AED.State.Phase, Is.EqualTo(AEDPhase.ShockAdvised));
            rig.CPR.SetProximityContact(true);
            rig.AED.Use();
            Assert.That(rig.AED.State.Shocks, Is.Zero, "Contact blocks the shock.");
            Assert.That(rig.AED.State.Phase, Is.EqualTo(AEDPhase.ShockAdvised));
            Assert.That(review.Manager.MedicalSession.Completed, Does.Not.Contain("DeliverAEDShock"));
            Assert.That(rig.AED.Display.text, Does.Contain("ALEJARSE"));
            rig.CPR.SetProximityContact(false);
            rig.AED.Use();
            Assert.That(rig.AED.State.Shocks, Is.EqualTo(1));
            Assert.That(review.Manager.MedicalSession.Completed, Does.Contain("DeliverAEDShock"));
            // Pressing again during the CPR interval explains the wait instead of analysing.
            rig.CPR.Feed(.055f, 0, 0, true, "AUTOMATED_COMPONENT_TEST"); yield return null; rig.CPR.ReleaseContact();
            yield return null;
            Assert.That(rig.AED.SecondsToNextAnalysis, Is.GreaterThan(100));
            rig.AED.Use();
            Assert.That(rig.AED.State.Phase, Is.EqualTo(AEDPhase.ContinueCPR));
            Assert.That(rig.AED.Notice, Does.Contain("analizará de nuevo"));
            review.Manager.FinishCase();
        }
    }
}
