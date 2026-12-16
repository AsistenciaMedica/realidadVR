using System.Collections.Generic;
using UnityEngine;

namespace EmergencyVR.Environment.Presentation
{
    internal sealed partial class EnvironmentModuleBuilder
    {
        // Box ambulance (type C van) in its own local frame: ground at y 0, nose towards +z, driver's side -x. White body with
        // a red band, blue star-of-life, open rear doors showing the stretcher, and a roof light bar split in two halves
        // ("Ambulance lights A/B") that AmbulanceVehicle alternates.
        public void BuildAmbulance()
        {
            g.Cluster("Ambulance body");
            // Underbody, wheels and bumpers.
            B(new Vector3(0, .50f, .1f), new Vector3(1.9f, .30f, 5.7f), "rubber");
            foreach (float x in new[] { -.93f, .93f })
                foreach (float z in new[] { 2.2f, -1.6f })
                {
                    g.Shape("cylinder", new Vector3(x, .37f, z), new Vector3(.74f, .26f, .74f), "rubber", Quaternion.Euler(0, 0, 90));
                    g.Shape("cylinder", new Vector3(x * 1.07f, .37f, z), new Vector3(.40f, .03f, .40f), "metal", Quaternion.Euler(0, 0, 90));
                }
            Soft(new Vector3(0, .60f, -2.95f), new Vector3(1.9f, .24f, .22f), "ironwork");
            B(new Vector3(0, .46f, -3.08f), new Vector3(1.0f, .04f, .30f), "metal");
            Soft(new Vector3(0, .60f, 3.10f), new Vector3(2.0f, .26f, .30f), "rubber");

            // Cargo box: floor, two walls with inner lining, roof and the bulkhead behind the cab. The rear is open.
            B(new Vector3(0, .76f, -.8f), new Vector3(2.0f, .12f, 4.1f), "metal");
            foreach (float s in new[] { -1f, 1f })
            {
                Soft(new Vector3(s * .995f, 1.68f, -.8f), new Vector3(.07f, 1.88f, 4.1f), "carWhite");
                B(new Vector3(s * .945f, 1.68f, -.8f), new Vector3(.03f, 1.8f, 4.0f), "plaster");
            }
            Soft(new Vector3(0, 2.60f, -.8f), new Vector3(2.05f, .08f, 4.1f), "carWhite");
            B(new Vector3(0, 2.54f, -.8f), new Vector3(1.9f, .03f, 4.0f), "plaster");
            Soft(new Vector3(0, 1.68f, 1.2f), new Vector3(2.0f, 1.88f, .08f), "carWhite");
            B(new Vector3(0, 1.68f, 1.15f), new Vector3(1.9f, 1.8f, .03f), "plaster");
            // Stretcher, medical cabinet, oxygen cylinder and ceiling lamp inside.
            B(new Vector3(-.1f, .84f, -1.1f), new Vector3(.6f, .05f, 1.8f), "metal");
            B(new Vector3(-.1f, .98f, -1.1f), new Vector3(.12f, .26f, 1.6f), "metal");
            B(new Vector3(-.1f, 1.12f, -1.1f), new Vector3(.62f, .05f, 2.0f), "metal");
            Soft(new Vector3(-.1f, 1.19f, -1.1f), new Vector3(.58f, .09f, 1.9f), "navy");
            Soft(new Vector3(-.1f, 1.245f, -1.3f), new Vector3(.54f, .03f, 1.4f), "white");
            B(new Vector3(-.74f, 1.4f, .35f), new Vector3(.34f, 1.1f, 1.5f), "white");
            B(new Vector3(-.565f, 1.4f, .35f), new Vector3(.01f, 1.0f, 1.4f), "metal");
            R(new Vector3(.8f, 1.30f, .75f), new Vector3(.16f, 1.0f, .16f), "white");
            R(new Vector3(.8f, 1.84f, .75f), new Vector3(.10f, .08f, .10f), "metal");
            B(new Vector3(.78f, 1.02f, -.6f), new Vector3(.34f, .08f, 1.8f), "navy");
            B(new Vector3(0, 2.50f, -.8f), new Vector3(.30f, .03f, 1.2f), "ceilingLamp");

            // Rear doors folded back flat against the sides, hinges on the rear posts.
            foreach (float s in new[] { -1f, 1f })
            {
                Soft(new Vector3(s * 1.085f, 1.68f, -2.36f), new Vector3(.05f, 1.86f, .95f), "carWhite");
                B(new Vector3(s * 1.115f, 2.0f, -2.36f), new Vector3(.02f, .55f, .5f), "streetGlass");
                B(new Vector3(s * 1.07f, 1.68f, -2.86f), new Vector3(.06f, 1.8f, .06f), "ironwork");
                B(new Vector3(s * .93f, 1.10f, -2.88f), new Vector3(.14f, .42f, .04f), "accent");
            }

            // Cab: lower body, hood, raked windscreen, side glass, roof, mirrors, grille and headlights.
            Soft(new Vector3(0, 1.08f, 2.1f), new Vector3(2.0f, .76f, 1.7f), "carWhite");
            Soft(new Vector3(0, 1.0f, 2.95f), new Vector3(1.96f, .55f, .5f), "carWhite");
            B(new Vector3(0, 1.86f, 2.52f), new Vector3(1.86f, .75f, .07f), "streetGlass", false, Quaternion.Euler(-28, 0, 0));
            Soft(new Vector3(0, 2.2f, 1.95f), new Vector3(2.0f, .10f, 1.4f), "carWhite");
            foreach (float s in new[] { -1f, 1f })
            {
                B(new Vector3(s * 1.01f, 1.82f, 2.0f), new Vector3(.04f, .62f, 1.15f), "streetGlass");
                B(new Vector3(s * 1.03f, 1.15f, 1.55f), new Vector3(.02f, .85f, .02f), "ironwork");
                T(new Vector3(s * 1.0f, 1.95f, 2.65f), new Vector3(s * 1.16f, 1.95f, 2.72f), .012f, "ironwork");
                B(new Vector3(s * 1.18f, 1.95f, 2.73f), new Vector3(.06f, .24f, .14f), "ironwork");
                B(new Vector3(s * .72f, 1.02f, 3.19f), new Vector3(.34f, .16f, .05f), "white");
            }
            B(new Vector3(0, .92f, 3.20f), new Vector3(.7f, .22f, .04f), "ironwork");

            // Livery: red band along the whole side, blue cross and name on the cargo box.
            foreach (float s in new[] { -1f, 1f })
            {
                B(new Vector3(s * 1.04f, 1.30f, -.8f), new Vector3(.02f, .26f, 4.1f), "accent");
                B(new Vector3(s * 1.015f, 1.0f, 2.05f), new Vector3(.02f, .20f, 1.5f), "accent");
                B(new Vector3(s * 1.045f, 2.10f, -.8f), new Vector3(.02f, .60f, .17f), "roadSign");
                B(new Vector3(s * 1.045f, 2.10f, -.8f), new Vector3(.02f, .17f, .60f), "roadSign");
                g.Text("AMBULANCIA", new Vector3(s * 1.05f, 1.62f, -.8f), .07f, s > 0 ? -90 : 90);
            }
            g.Solid("Ambulance", new Vector3(0, 1.45f, .1f), new Vector3(2.1f, 2.0f, 6.0f));

            // Light bar on the cargo roof plus front and rear strobes: two groups that flash alternately.
            B(new Vector3(0, 2.68f, .9f), new Vector3(1.7f, .08f, .34f), "ironwork");
            g.Cluster("Ambulance lights A");
            B(new Vector3(-.45f, 2.77f, .9f), new Vector3(.78f, .10f, .30f), "ambulanceBlue");
            B(new Vector3(-.55f, .88f, 3.215f), new Vector3(.22f, .08f, .03f), "ambulanceBlue");
            B(new Vector3(-.93f, 2.42f, -2.89f), new Vector3(.10f, .22f, .04f), "ambulanceBlue");
            g.Cluster("Ambulance lights B");
            B(new Vector3(.45f, 2.77f, .9f), new Vector3(.78f, .10f, .30f), "ambulanceBlue");
            B(new Vector3(.55f, .88f, 3.215f), new Vector3(.22f, .08f, .03f), "ambulanceBlue");
            B(new Vector3(.93f, 2.42f, -2.89f), new Vector3(.10f, .22f, .04f), "ambulanceBlue");
            g.Finish();
        }
    }

    /// <summary>
    /// The ambulance of the 112 service, created when the crew arrives (the vehicle is not part of the baked environment:
    /// it does not exist until the call is answered). The street one drives in along the kerb; the pitch one is already
    /// backed up to the service gate. Its blue light bar flashes. Presentation only.
    /// </summary>
    public sealed class AmbulanceVehicle : MonoBehaviour
    {
        EnvironmentPalette palette;
        readonly List<Mesh> meshes = new List<Mesh>();
        Transform lightsA, lightsB;
        float clock, driveTime;
        Vector3 parked, from;
        bool driving;
        const float DriveSeconds = 3.2f;

        /// <summary>Null for environments without a vehicle access (the gym: the crew just comes in through the door).</summary>
        public static AmbulanceVehicle Create(string environment, Transform parent)
        {
            Vector3 position; float yaw; bool drive;
            switch (environment)
            {
                case "street": position = new Vector3(5.35f, -.14f, -5.0f); yaw = 0; drive = true; break;
                // Backed up to the service gate in the end fence: rear doors towards the pitch.
                case "football": position = new Vector3(-2f, .006f, -19.8f); yaw = 180; drive = false; break;
                default: return null;
            }
            // In Daniel's pitch case the environment is turned: place the vehicle in its frame.
            var heading = DugoutStaging.Rotation(Quaternion.Euler(0, yaw, 0));
            position = DugoutStaging.Point(position);
            var go = new GameObject("Ambulance (112)");
            go.transform.SetParent(parent, false);
            var vehicle = go.AddComponent<AmbulanceVehicle>();
            vehicle.palette = new EnvironmentPalette(null);
            new EnvironmentModuleBuilder(go.transform, vehicle.palette, vehicle.meshes).BuildAmbulance();
            // Depth-tested lettering: the default font material showed the far-side "AMBULANCIA" through the body, mirrored.
            go.AddComponent<EmergencyVR.UI.WorldSignage>();
            foreach (Transform child in go.transform)
            {
                if (child.name == "Ambulance lights A/ambulanceBlue") vehicle.lightsA = child;
                else if (child.name == "Ambulance lights B/ambulanceBlue") vehicle.lightsB = child;
            }
            foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
            vehicle.parked = position;
            // Drives in from far down the street, nose first, and brakes to the parking spot.
            vehicle.from = drive ? position + heading * new Vector3(0, 0, -26f) : position;
            vehicle.driving = drive;
            go.transform.SetPositionAndRotation(vehicle.from, heading);
            return vehicle;
        }

        void Update()
        {
            clock += Time.deltaTime;
            if (driving)
            {
                driveTime += Time.deltaTime;
                float k = Mathf.Clamp01(driveTime / DriveSeconds);
                transform.position = Vector3.Lerp(from, parked, 1 - (1 - k) * (1 - k));
                if (k >= 1) driving = false;
            }
            bool phase = Mathf.Repeat(clock, .5f) < .25f;
            if (lightsA != null) lightsA.gameObject.SetActive(phase);
            if (lightsB != null) lightsB.gameObject.SetActive(!phase);
        }

        void OnDestroy()
        {
            palette?.Dispose();
            foreach (var mesh in meshes) if (mesh != null) Destroy(mesh);
        }
    }
}
