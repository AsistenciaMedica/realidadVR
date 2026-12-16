using System.Collections.Generic;
using UnityEngine;

namespace EmergencyVR.Environment.Presentation
{
    /// <summary>Reusable structural/secondary props; hero furniture remains replaceable by licensed assets.</summary>
    internal sealed partial class EnvironmentModuleBuilder
    {
        readonly EnvironmentGeometry g;
        readonly Transform root;
        readonly bool forBaking;
        public EnvironmentModuleBuilder(Transform root, EnvironmentPalette palette, List<Mesh> meshes, bool forBaking = false)
        { this.root = root; this.forBaking = forBaking; g = new EnvironmentGeometry(root, palette, meshes); }

        public void Build(string id)
        {
            if (id == "football") Football();
            else if (id == "street") Street();
            else
            {
                Interior(id);
                if (id == "dental") Dental();
                else if (id == "gym") Gym();
                else Mall();
            }
            FirstAidStation(id);
            if (id == "gym" || id == "mall") PublicInteriorDetails(id);
            g.Finish();
        }

        void FirstAidStation(string id)
        {
            // The rescuer arrives with their own bag and sets it on the ground: no environment keeps a table or "station"
            // for it. What a real place does have is a signed AED point: a wall cabinet at reception (gym, mall), on the
            // pharmacy facade (street) and on the club house (football ground), built with their environment.
            if (id != "gym" && id != "mall") return;
            AedWallCabinet(new Vector3(-2.48f, 1.40f, 4.77f), id == "gym" ? .055f : .095f);
        }

        // Open-front cabinet with its green "DEA" panel; the real, grabbable AED stands on the shelf collider.
        void AedWallCabinet(Vector3 cabinet, float textSize)
        {
            g.Cluster("Wall AED cabinet");
            B(cabinet + new Vector3(0, 0, .115f), new Vector3(.62f, .64f, .045f), "white");
            foreach (float x in new[] { -.30f, .30f }) B(cabinet + new Vector3(x, 0, 0), new Vector3(.035f, .64f, .28f), "white");
            foreach (float y in new[] { -.31f, .31f }) B(cabinet + new Vector3(0, y, 0), new Vector3(.62f, .035f, .28f), "white");
            g.Solid("AED cabinet shelf", cabinet + new Vector3(0, -.31f, 0), new Vector3(.62f, .035f, .28f));
            B(cabinet + new Vector3(0, .59f, .115f), new Vector3(.62f, .28f, .035f), "safetyGreen");
            g.Text("DEA", cabinet + new Vector3(0, .59f, .093f), textSize, light: true);
        }

        void Interior(string id)
        {
            g.Cluster("Room shell");
            string floor = id == "gym" ? "rubber" : id == "mall" ? "mallFloor" : "stone";
            B(new Vector3(0, -.10f, 1), new Vector3(7, .2f, 8), floor, true);
            B(new Vector3(0, 1.55f, 5.06f), new Vector3(7.2f, 3.1f, .12f), "plaster", true);
            B(new Vector3(-3.56f, 1.55f, 1), new Vector3(.12f, 3.1f, 8), "plaster", true);
            if (id == "gym") WindowWall();
            else B(new Vector3(3.56f, 1.55f, 1), new Vector3(.12f, 3.1f, 8), "plaster", true);
            B(new Vector3(0, 1.55f, -3.06f), new Vector3(7.2f, 3.1f, .12f), "plaster", true);
            if (id == "gym")
            {
                // Tiled rubber flooring and plaster finish just proud of the untextured shell.
                g.Surface("Rubber flooring", new Vector3(0, .002f, 1), Quaternion.Euler(90, 0, 0), new Vector2(7, 8), "gymFloor");
                g.Surface("Wall finish front", new Vector3(0, 1.55f, -2.995f), Quaternion.Euler(0, 180, 0), new Vector2(7, 3.1f), "gymWall");
                g.Surface("Wall finish left", new Vector3(-3.495f, 1.55f, 1), Quaternion.Euler(0, -90, 0), new Vector2(8, 3.1f), "gymWall");
            }
            B(new Vector3(0, 3.16f, 1), new Vector3(7.2f, .12f, 8.2f), id == "gym" ? "gymCeiling" : "white");
            foreach (float x in new[] { -3.47f, 3.47f })
            {
                B(new Vector3(x, .07f, 1), new Vector3(.04f, .14f, 8), id == "gym" ? "gymTrim" : "navy");
                B(new Vector3(x, 3.05f, 1), new Vector3(.06f, .12f, 8), "white");
            }
            foreach (float z in new[] { -2.97f, 4.97f })
                B(new Vector3(0, .07f, z), new Vector3(7, .14f, .04f), id == "gym" ? "gymTrim" : "navy");
            g.Cluster("Floor finish");
            // Welded clinical flooring and rubber flooring read as continuous surfaces, not a debug grid.
            if (id == "mall")
            {
                for (int i = -1; i <= 1; i++) B(new Vector3(i * 2, .003f, 1), new Vector3(.003f, .004f, 8), "plaster");
                for (int i = -1; i <= 2; i++) B(new Vector3(0, .003f, i * 2), new Vector3(7, .004f, .003f), "plaster");
            }
            g.Cluster("Entrance");
            B(new Vector3(0, 1.16f, -2.965f), new Vector3(1.30f, 2.32f, .04f), id == "gym" ? "gymTrim" : "navy");
            B(new Vector3(0, 1.14f, -2.925f), new Vector3(1.14f, 2.20f, .05f), id == "gym" ? "gymWood" : "blue");
            B(new Vector3(0, 1.55f, -2.888f), new Vector3(.79f, .63f, .016f), "glass");
            T(new Vector3(.43f, .87f, -2.85f), new Vector3(.43f, 1.22f, -2.85f), .021f, "metal");
            B(new Vector3(0, .24f, -2.889f), new Vector3(1.08f, .31f, .014f), "metal");
            B(new Vector3(0, 2.51f, -2.94f), new Vector3(.66f, .2f, .04f), "green");
            g.Text("SALIDA", new Vector3(0, 2.51f, -2.905f), .016f, 180, true);
            g.Cluster("Ceiling fittings");
            if (id == "gym") { CeilingPanels(); return; }
            for (int i = 0; i < 3; i++)
            {
                float z = -1.65f + i * 2.5f;
                B(new Vector3(0, 3.04f, z), new Vector3(id == "gym" ? 2.6f : 1.3f, .09f, .48f), "metal");
                B(new Vector3(0, 2.984f, z), new Vector3(id == "gym" ? 2.46f : 1.18f, .018f, .36f), "lamp");
            }
            for (int i = -2; i < 4; i++) B(new Vector3(0, 3.086f, i * 1.25f), new Vector3(7, .024f, .014f), "stone");
            // An opaque privacy window: no expensive transparency/recursive mirror rendering.
            g.Cluster("Interior privacy glazing");
            B(new Vector3(3.483f, 1.72f, -.95f), new Vector3(.035f, 1.17f, 1.9f), "metal");
            B(new Vector3(3.452f, 1.72f, -.95f), new Vector3(.023f, 1.04f, 1.77f), "glass");
            for (int i = 0; i < 3; i++) B(new Vector3(3.433f, 1.50f + i * .13f, -.95f), new Vector3(.014f, .035f, 1.77f), "white");
        }

        // Street-facing glazing: sill, header and piers around a 6.8 m opening with slim mullions, a street
        // photograph beyond it and an invisible barrier. Sunlight enters only through the opening.
        void WindowWall()
        {
            const float x = 3.56f, sill = .95f, head = 2.6f, from = -2.4f, to = 4.4f;
            B(new Vector3(x, sill * .5f, 1), new Vector3(.12f, sill, 8), "plaster", true);
            B(new Vector3(x, (head + 3.1f) * .5f, 1), new Vector3(.12f, 3.1f - head, 8), "plaster", true);
            B(new Vector3(x, (sill + head) * .5f, (from - 3) * .5f), new Vector3(.12f, head - sill, from + 3), "plaster", true);
            B(new Vector3(x, (sill + head) * .5f, (to + 5) * .5f), new Vector3(.12f, head - sill, 5 - to), "plaster", true);
            g.Surface("Wall finish right low", new Vector3(3.495f, sill * .5f, 1), Quaternion.Euler(0, 90, 0), new Vector2(8, sill), "gymWall");
            g.Surface("Wall finish right high", new Vector3(3.495f, (head + 3.1f) * .5f, 1), Quaternion.Euler(0, 90, 0), new Vector2(8, 3.1f - head), "gymWall");
            g.Surface("Wall finish right pier", new Vector3(3.495f, (sill + head) * .5f, (from - 3) * .5f), Quaternion.Euler(0, 90, 0), new Vector2(from + 3, head - sill), "gymWall");
            g.Surface("Wall finish right pier 2", new Vector3(3.495f, (sill + head) * .5f, (to + 5) * .5f), Quaternion.Euler(0, 90, 0), new Vector2(5 - to, head - sill), "gymWall");
            g.Cluster("Window frames");
            for (int i = 0; i <= 4; i++)
                B(new Vector3(x - .04f, (sill + head) * .5f, from + i * (to - from) / 4), new Vector3(.12f, head - sill, .045f), "gymTrim");
            B(new Vector3(x - .08f, sill + .015f, 1), new Vector3(.2f, .03f, to - from + .06f), "white");
            B(new Vector3(x - .04f, head, 1), new Vector3(.12f, .05f, to - from + .06f), "gymTrim");
            B(new Vector3(x - .04f, sill + .02f, 1), new Vector3(.12f, .05f, to - from + .06f), "gymTrim");
            // Deep reveals and small opening handles give the glazing a readable physical thickness.
            foreach (float z in new[] { from, to })
                B(new Vector3(x - .12f, (sill + head) * .5f, z), new Vector3(.25f, head - sill, .04f), "gymWall");
            foreach (float z in new[] { -.72f, 2.68f })
                T(new Vector3(x - .13f, 1.64f, z), new Vector3(x - .13f, 1.77f, z), .009f, "gymSteel");
            g.Solid("Window glazing", new Vector3(x, (sill + head) * .5f, 1), new Vector3(.06f, head - sill, to - from));
            g.Cluster("Street outside");
            g.Surface("Street view", new Vector3(9.5f, 3.52f, 1), Quaternion.Euler(0, 90, 0), new Vector2(24, 9.6f), "exterior");
            g.Surface("Pavement", new Vector3(6.56f, -.02f, 1), Quaternion.Euler(90, 0, 0), new Vector2(5.9f, 24), "stone");
        }

        // Recessed LED panels in two rows; desktop adds real spot lights beneath them (see GymPropSet).
        void CeilingPanels()
        {
            foreach (float x in new[] { -1.6f, 1.6f })
                foreach (float z in new[] { -1.4f, 1.2f, 3.6f })
                {
                    B(new Vector3(x, 3.075f, z), new Vector3(1.24f, .05f, .64f), "gymCeiling");
                    B(new Vector3(x, 3.05f, z), new Vector3(1.16f, .012f, .56f), "ceilingLamp");
                }
            for (int i = -2; i < 4; i++) B(new Vector3(0, 3.086f, i * 1.25f), new Vector3(7, .024f, .014f), "stone");
        }

        void Dental()
        {
            g.Cluster("Dental chair - replacement mount");
            var c = new Vector3(1.55f, 0, 2.1f);
            S(c + new Vector3(0, .08f, 0), new Vector3(.88f, .16f, 1.33f), "white");
            R(c + new Vector3(0, .39f, -.06f), new Vector3(.24f, .55f, .24f), "metal");
            R(c + new Vector3(0, .58f, -.06f), new Vector3(.36f, .22f, .36f), "white");
            Soft(c + new Vector3(0, .77f, -.10f), new Vector3(.74f, .20f, 1.41f), "white");
            Soft(c + new Vector3(0, .875f, -.33f), new Vector3(.66f, .09f, .65f), "blue");
            Soft(c + new Vector3(0, .871f, .32f), new Vector3(.63f, .10f, .80f), "blue");
            Soft(c + new Vector3(0, .919f, .81f), new Vector3(.34f, .11f, .31f), "blue");
            Soft(c + new Vector3(0, .72f, -.89f), new Vector3(.55f, .10f, .59f), "blue", Quaternion.Euler(-16, 0, 0));
            Soft(c + new Vector3(0, .61f, -1.13f), new Vector3(.59f, .08f, .20f), "rubber");
            for (int side = -1; side <= 1; side += 2)
            {
                T(c + new Vector3(side * .34f, .70f, -.18f), c + new Vector3(side * .42f, .91f, -.18f), .027f, "metal");
                Soft(c + new Vector3(side * .43f, .94f, -.15f), new Vector3(.095f, .08f, .49f), "blue");
            }
            g.Solid("Dental chair support", c + new Vector3(0, .46f, -.08f), new Vector3(.76f, .87f, 1.66f));
            Soft(c + new Vector3(-.58f, .055f, -.70f), new Vector3(.19f, .11f, .27f), "stone");

            g.Cluster("Articulated examination lamp");
            R(new Vector3(3.22f, 2.35f, 2.9f), new Vector3(.10f, .55f, .10f), "white");
            T(new Vector3(3.22f, 2.62f, 2.9f), new Vector3(2.6f, 2.60f, 2.9f), .045f, "white");
            T(new Vector3(2.6f, 2.60f, 2.9f), new Vector3(1.85f, 2.23f, 2.6f), .043f, "white");
            R(new Vector3(2.6f, 2.60f, 2.9f), Vector3.one * .16f, "metal");
            Soft(new Vector3(1.85f, 2.19f, 2.6f), new Vector3(.42f, .12f, .25f), "white", Quaternion.Euler(8, 0, 0));
            Soft(new Vector3(1.85f, 2.119f, 2.6f), new Vector3(.31f, .027f, .17f), "lamp", Quaternion.Euler(8, 0, 0));
            foreach (float x in new[] { 1.60f, 2.10f }) T(new Vector3(x, 2.14f, 2.51f), new Vector3(x, 2.14f, 2.69f), .021f, "metal");

            g.Cluster("Sink and storage");
            Soft(new Vector3(-3.11f, .44f, 1.9f), new Vector3(.63f, .84f, 2.55f), "white");
            B(new Vector3(-3.07f, .90f, 1.9f), new Vector3(.73f, .08f, 2.64f), "stone");
            B(new Vector3(-3.14f, 1.07f, 1.9f), new Vector3(.04f, .28f, 2.6f), "glass");
            for (int i = 0; i < 4; i++)
            {
                float z = .96f + i * .62f;
                B(new Vector3(-2.784f, .45f, z), new Vector3(.017f, .70f, .58f), "plaster");
                T(new Vector3(-2.75f, .71f, z - .09f), new Vector3(-2.75f, .71f, z + .09f), .012f, "metal");
            }
            S(new Vector3(-3.06f, .938f, 2.55f), new Vector3(.53f, .04f, .57f), "metal");
            S(new Vector3(-3.06f, .962f, 2.55f), new Vector3(.40f, .014f, .43f), "navy");
            T(new Vector3(-3.33f, .95f, 2.55f), new Vector3(-3.33f, 1.19f, 2.55f), .024f, "metal");
            T(new Vector3(-3.33f, 1.19f, 2.55f), new Vector3(-3.10f, 1.19f, 2.55f), .024f, "metal");
            Bottle(new Vector3(-3.10f, .946f, 1.13f), "white");
            Soft(new Vector3(-3.10f, .986f, 1.5f), new Vector3(.37f, .07f, .27f), "blue");
            g.Solid("Sink cabinets", new Vector3(-3.08f, .47f, 1.9f), new Vector3(.78f, .94f, 2.66f));
            Bin(new Vector3(-3.02f, 0, -.1f));
            g.BrandLockup(new Vector3(.7f, 2.61f, 4.91f), 1.8f);
            g.Text("CLÍNICA DENTAL", new Vector3(.7f, 2.30f, 4.91f), .020f);
            g.Text("HIGIENE DE MANOS", new Vector3(-3.46f, 1.71f, 2.6f), .012f, -90);
            g.Text("01", new Vector3(3.42f, 2.50f, 1.3f), .045f, 90);
        }

        void Gym()
        {
            g.Cluster("Gym feature wall");
            g.Surface("Gym rear plaster", new Vector3(0, 1.55f, 4.994f), Quaternion.identity, new Vector2(7, 3.1f), "gymWall");
            // A compact timber acoustic panel gives the strength area a material and human scale.
            B(new Vector3(.2f, 1.74f, 4.955f), new Vector3(2.68f, 2.1f, .055f), "gymTrim");
            for (int i = 0; i < 27; i++)
                B(new Vector3(-1.1f + i * .10f, 1.74f, 4.908f), new Vector3(.065f, 2.1f, .045f), "gymWood");
            g.BrandLockup(new Vector3(.2f, 2.60f, 4.858f), 1.55f);
            // The power rack's crossbar and orange J-hooks reach ~2.1 m: keep the caption well above them.
            B(new Vector3(.2f, 2.30f, 4.862f), new Vector3(1.02f, .075f, .012f), "brandNavy");
            g.Text("ENTRENAMIENTO", new Vector3(.2f, 2.30f, 4.852f), .012f, light: true);
            GymInteriorDetails();
            g.Text("HIDRATACIÓN", new Vector3(1.15f, 1.55f, -2.905f), .012f, 180);
            g.Text("ZONA DE ENTRENAMIENTO", new Vector3(3.44f, 2.84f, 2.2f), .019f, 90);
            if (GymPropSet.Available)
            {
                GymPropSet.Build(root, !forBaking);
                return;
            }

            g.Cluster("Weight bench and free weights");
            Vector3 c = new Vector3(-2.17f, 0, 1.05f);
            Soft(c + Vector3.up * .012f, new Vector3(.95f, .018f, 1.9f), "rubber");
            foreach (float z in new[] { -.5f, .5f })
            {
                T(c + new Vector3(-.32f, .07f, z), c + new Vector3(.32f, .07f, z), .044f, "metal");
                T(c + new Vector3(0, .07f, z), c + new Vector3(0, .40f, z), .05f, "metal");
            }
            T(c + new Vector3(0, .30f, -.56f), c + new Vector3(0, .30f, .56f), .052f, "metal");
            Soft(c + new Vector3(0, .48f, -.36f), new Vector3(.42f, .10f, .47f), "gymUpholstery");
            Soft(c + new Vector3(0, .59f, .24f), new Vector3(.43f, .10f, .72f), "gymUpholstery", Quaternion.Euler(-16, 0, 0));
            g.Solid("Weight bench", c + new Vector3(0, .32f, 0), new Vector3(.7f, .65f, 1.45f));
            Dumbbell(c + new Vector3(.49f, .085f, -.8f), .22f);
            Soft(c + new Vector3(0, .68f, .47f), new Vector3(.45f, .037f, .18f), "white", Quaternion.Euler(-16, 0, 0));
            Bottle(new Vector3(-2.9f, .025f, .15f), "blue");

            g.Cluster("Dumbbell rack");
            foreach (float x in new[] { 1.32f, 2.70f })
            {
                T(new Vector3(x, .05f, 4.07f), new Vector3(x, .99f, 4.42f), .04f, "metal");
                T(new Vector3(x, .05f, 4.85f), new Vector3(x, .99f, 4.42f), .04f, "metal");
            }
            foreach (float y in new[] { .58f, .91f })
            {
                B(new Vector3(2.0f, y, 4.4f), new Vector3(1.54f, .05f, .34f), "metal");
                for (int i = 0; i < 4; i++) Dumbbell(new Vector3(1.45f + .36f * i, y + .10f, 4.4f), .21f);
            }
            g.Solid("Dumbbell rack", new Vector3(2.0f, .53f, 4.43f), new Vector3(1.65f, 1.06f, .8f));

            g.Cluster("Cardio equipment - replacement mount");
            var t = new Vector3(2.68f, 0, -.56f);
            Soft(t + new Vector3(0, .13f, 0), new Vector3(.85f, .24f, 1.73f), "metal");
            B(t + new Vector3(0, .265f, -.12f), new Vector3(.63f, .024f, 1.30f), "rubber");
            for (int i = 0; i < 8; i++) B(t + new Vector3(0, .28f, -.66f + i * .16f), new Vector3(.6f, .004f, .009f), "stone");
            foreach (float x in new[] { -.36f, .36f })
            {
                T(t + new Vector3(x, .20f, .53f), t + new Vector3(x, 1.14f, .64f), .038f, "metal");
                T(t + new Vector3(x, 1.05f, .55f), t + new Vector3(x, 1.05f, -.22f), .027f, "rubber");
            }
            Soft(t + new Vector3(0, 1.15f, .65f), new Vector3(.74f, .15f, .31f), "navy", Quaternion.Euler(-12, 0, 0));
            B(t + new Vector3(0, 1.229f, .61f), new Vector3(.27f, .012f, .14f), "glass", rotation: Quaternion.Euler(-12, 0, 0));
            g.Solid("Treadmill", t + new Vector3(0, .52f, 0), new Vector3(.92f, 1.04f, 1.8f));
            g.Cluster("Recovery corner");
            Bench(new Vector3(-2.7f, 0, -1.84f), .95f, 90);
        }

        void GymInteriorDetails()
        {
            // Durable lower wall panels replace the former opaque panel labelled as a mirror.
            g.Cluster("Gym wall protection and fittings");
            B(new Vector3(-3.456f, .65f, .8f), new Vector3(.055f, 1.14f, 4.2f), "gymWood");
            B(new Vector3(-3.415f, 1.225f, .8f), new Vector3(.055f, .025f, 4.2f), "gymTrim");
            foreach (float z in new[] { -.6f, .8f, 2.2f })
                B(new Vector3(-3.422f, .65f, z), new Vector3(.012f, 1.11f, .006f), "gymTrim");

            // Realistic small fittings stay on the perimeter, outside the clinical working area.
            foreach (float z in new[] { -.55f, 2.9f })
            {
                Soft(new Vector3(-3.412f, .30f, z), new Vector3(.025f, .09f, .145f), "white");
                foreach (float dz in new[] { -.032f, .032f })
                    B(new Vector3(-3.397f, .30f, z + dz), new Vector3(.009f, .035f, .023f), "gymTrim");
            }
            foreach (float z in new[] { -.35f, 2.5f })
            {
                B(new Vector3(-2.72f, 3.087f, z), new Vector3(.42f, .018f, .7f), "gymSteel");
                for (int i = 0; i < 9; i++)
                    B(new Vector3(-2.72f, 3.074f, z - .27f + i * .0675f), new Vector3(.33f, .012f, .025f), "gymTrim");
            }

            g.Cluster("Gym towel and bottle station");
            var shelf = new Vector3(-3.16f, 0, -.75f);
            Soft(shelf + new Vector3(0, .87f, 0), new Vector3(.53f, .045f, .86f), "gymWood");
            foreach (float z in new[] { -.30f, .30f })
            {
                T(shelf + new Vector3(-.24f, .72f, z), shelf + new Vector3(.21f, .84f, z), .012f, "gymSteel");
                B(shelf + new Vector3(-.25f, .78f, z), new Vector3(.016f, .18f, .045f), "gymSteel");
            }
            for (int i = 0; i < 3; i++)
                Soft(shelf + new Vector3(.015f, .916f + .026f * i, .17f), new Vector3(.36f, .024f, .25f), "white");
            Bottle(shelf + new Vector3(.07f, .895f, -.22f), "gymSteel");
            g.Text("TOALLAS", new Vector3(-3.405f, 1.37f, -.75f), .010f, -90);
            // Shelf is decorative and cannot block tool pickup or the authored patient contacts.
        }

        void Mall()
        {
            // Compact interior is a recognisable corridor segment, not a claim to a complete shopping centre asset.
            g.Cluster("Mall corridor inlay");
            foreach (float x in new[] { -1.25f, 1.25f }) B(new Vector3(x, .006f, 1), new Vector3(.035f, .007f, 8), "wood");
            g.Cluster("Shopfronts");
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 3.46f;
                foreach (float z in new[] { -.6f, 3.13f })
                {
                    // Real shallow display volumes: the eye sees parallax, shelves and object shadows
                    // when walking past, instead of a flat illustration stretched across the window.
                    B(new Vector3(x, 1.35f, z), new Vector3(.045f, 2.30f, 2.92f), "plaster");
                    foreach (float offset in new[] { -1.38f, 1.38f })
                        B(new Vector3(x - side * .22f, 1.35f, z + offset), new Vector3(.48f, 2.30f, .065f), "wood");
                    foreach (float y in new[] { .27f, 2.43f })
                        B(new Vector3(x - side * .22f, y, z), new Vector3(.48f, .10f, 2.78f), "wood");
                    B(new Vector3(x - side * .20f, 2.35f, z), new Vector3(.14f, .022f, 2.48f), "ceilingLamp");
                    B(new Vector3(x - side * .46f, 2.58f, z), new Vector3(.06f, .25f, 2.92f), "navy");
                    g.Text(z < 1 ? "ATELIER" : "CASA  /  OBJETOS", new Vector3(x - side * .50f, 2.58f, z), .022f, side < 0 ? -90 : 90, true);
                    for (int shelf = 0; shelf < 2; shelf++)
                    {
                        float y = .68f + shelf * .72f;
                        B(new Vector3(x - side * .23f, y, z), new Vector3(.38f, .045f, 2.54f), "wood");
                        for (int item = 0; item < 4; item++)
                        {
                            var p = new Vector3(x - side * .24f, y + .025f, z - .91f + item * .60f);
                            if (z < 1)
                            {
                                Soft(p + Vector3.up * .11f, new Vector3(.19f, .22f, .30f), item % 2 == 0 ? "blue" : "gymUpholstery");
                                T(p + new Vector3(0, .20f, -.075f), p + new Vector3(0, .31f, -.075f), .008f, "wood");
                                T(p + new Vector3(0, .20f, .075f), p + new Vector3(0, .31f, .075f), .008f, "wood");
                                T(p + new Vector3(0, .31f, -.075f), p + new Vector3(0, .31f, .075f), .008f, "wood");
                            }
                            else
                            {
                                float h = .21f + (item % 3) * .07f;
                                S(p + Vector3.up * h * .46f, new Vector3(.19f, h * .90f, .19f), item % 2 == 0 ? "white" : "blue");
                                R(p + Vector3.up * h * .87f, new Vector3(.09f, h * .25f, .09f), item % 2 == 0 ? "white" : "blue");
                            }
                        }
                    }
                }
            }
            g.Cluster("Public seating and planting");
            Bench(new Vector3(-2.59f, 0, .30f), 1.5f, 90);
            Planter(new Vector3(-2.62f, 0, 1.66f));
            Planter(new Vector3(-2.62f, 0, -1.13f));
            Bin(new Vector3(-2.87f, 0, 2.53f));
            g.Cluster("Wayfinding and end arcade");
            B(new Vector3(.25f, 1.6f, 4.965f), new Vector3(3.22f, 2.62f, .035f), "glass");
            foreach (float x in new[] { -1.35f, .25f, 1.85f }) B(new Vector3(x, 1.55f, 4.926f), new Vector3(.07f, 2.72f, .05f), "white");
            B(new Vector3(.25f, 2.76f, 4.88f), new Vector3(3.3f, .42f, .06f), "navy");
            g.Text("GALERÍA CENTRAL", new Vector3(.25f, 2.77f, 4.833f), .028f, light: true);
            B(new Vector3(.05f, 2.62f, .26f), new Vector3(2.18f, .31f, .075f), "navy");
            T(new Vector3(-.83f, 2.80f, .26f), new Vector3(-.83f, 3.06f, .26f), .012f, "metal");
            T(new Vector3(.9f, 2.80f, .26f), new Vector3(.9f, 3.06f, .26f), .012f, "metal");
            g.Text("SALIDA  ←    SERVICIOS  →", new Vector3(.05f, 2.62f, .205f), .016f, light: true);
            g.Text("INFORMACIÓN", new Vector3(2.8f, 1.86f, 4.90f), .016f);
            B(new Vector3(2.78f, 1.19f, 4.87f), new Vector3(.65f, .93f, .06f), "white");
            B(new Vector3(2.78f, 1.24f, 4.828f), new Vector3(.50f, .58f, .024f), "blue");
            g.Text("01  ·  TIENDAS\n02  ·  SERVICIOS\n03  ·  SALIDA", new Vector3(2.78f, 1.24f, 4.807f), .010f, light: true);
        }

        void Football()
        {
            g.Cluster("Pitch and treatment sideline");
            B(new Vector3(0, -.10f, 10), new Vector3(36, .20f, 52), "grass", true);
            // A clear outdoor training pitch with long sight lines and full-height goals; no indoor walls/ceiling.
            for (int i = 0; i < 13; i++)
                if (i % 2 == 0) B(new Vector3(0, .002f, -14 + i * 4), new Vector3(31, .004f, 4), "grassStripe");
            foreach (float x in new[] { -15f, 15f }) B(new Vector3(x, .010f, 10), new Vector3(.085f, .009f, 48), "pitchLine");
            foreach (float z in new[] { -14f, 10f, 34f }) B(new Vector3(0, .011f, z), new Vector3(30, .009f, .085f), "pitchLine");
            // Painted lines lie flat on the turf (same 9 mm relief as the straight lines): never a raised tube.
            FlatRing(new Vector3(0, .011f, 10), 5, .12f, 72);
            g.Shape("cylinder", new Vector3(0, .0115f, 10), new Vector3(.30f, .009f, .30f), "pitchLine");
            foreach (float end in new[] { -14f, 34f })
            {
                float direction = end < 0 ? 1 : -1;
                B(new Vector3(0, .013f, end + direction * 5.5f), new Vector3(14, .009f, .08f), "pitchLine");
                foreach (float x in new[] { -7f, 7f }) B(new Vector3(x, .013f, end + direction * 2.75f), new Vector3(.08f, .009f, 5.5f), "pitchLine");
            }
            Goal(new Vector3(0, 0, 34), 0);
            Goal(new Vector3(0, 0, -14), 180);
            g.Cluster("Near training equipment");
            // Training cones are left tidily on the touchline, beside the drainage strip, not in the middle of the pitch.
            for (int i = 0; i < 4; i++)
            {
                var c = new Vector3(-16.25f, 0, -9.5f + i * .8f);
                Soft(c + Vector3.up * .017f, new Vector3(.25f, .035f, .25f), "accent");
                g.Shape("cone", c + Vector3.up * .16f, new Vector3(.15f, .29f, .15f), "accent");
                R(c + Vector3.up * .17f, new Vector3(.088f, .045f, .088f), "white");
            }
            Ball(new Vector3(6.4f, .115f, -2.2f));
            Ball(new Vector3(-2.7f, .115f, 2.6f));
            g.Cluster("Team bench");
            // The substitutes' dugout stands on the touchline, between the pitch line and the rail, facing the play.
            const float bx = -16.5f, bz = 5.0f;
            DugoutSeats(bx, bz);
            foreach (float dz in new[] { -1.9f, 1.9f })
            {
                T(new Vector3(bx - .58f, 0, bz + dz), new Vector3(bx - .58f, 2.02f, bz + dz), .045f, "metal");
                T(new Vector3(bx - .58f, 2.02f, bz + dz), new Vector3(bx + .45f, 2.17f, bz + dz), .04f, "metal");
            }
            B(new Vector3(bx - .08f, 2.16f, bz), new Vector3(1.29f, .07f, 4.13f), "blue");
            B(new Vector3(bx - .59f, 1.35f, bz), new Vector3(.045f, 1.37f, 4.03f), "glass");
            Bottle(new Vector3(bx + .62f, 0, bz - 1.95f), "blue");
            Soft(new Vector3(bx + .35f, .22f, bz + 2.55f), new Vector3(.55f, .42f, .42f), "blue");
            Soft(new Vector3(bx + .35f, .448f, bz + 2.55f), new Vector3(.57f, .055f, .43f), "white");
            g.Solid("Team cooler", new Vector3(bx + .35f, .24f, bz + 2.55f), new Vector3(.6f, .48f, .46f));
            g.Cluster("Pitch perimeter");
            foreach (float x in new[] { -17.6f, 17.6f })
            {
                for (int z = -16; z <= 36; z += 4) T(new Vector3(x, 0, z), new Vector3(x, 1.35f, z), .035f, "metal");
                if (x > 0)
                {
                    foreach (float y in new[] { .4f, 1.2f }) T(new Vector3(x, y, -16), new Vector3(x, y, 36), .028f, "metal");
                    g.Solid("Perimeter", new Vector3(x, .8f, 10), new Vector3(.12f, 1.6f, 52));
                }
                else
                {
                    // Gate between the posts at z -4 and 0: the way out to the club house and its AED.
                    foreach (float y in new[] { .4f, 1.2f })
                    {
                        T(new Vector3(x, y, -16), new Vector3(x, y, -4), .028f, "metal");
                        T(new Vector3(x, y, 0), new Vector3(x, y, 36), .028f, "metal");
                    }
                    g.Solid("Perimeter", new Vector3(x, .8f, -10), new Vector3(.12f, 1.6f, 12));
                    g.Solid("Perimeter", new Vector3(x, .8f, 18), new Vector3(.12f, 1.6f, 36));
                }
            }
            foreach (float z in new[] { -15.75f, 35.75f })
            {
                for (int x = -16; x <= 16; x += 4) T(new Vector3(x, 0, z), new Vector3(x, 1.35f, z), .035f, "metal");
                if (z > 0)
                {
                    foreach (float y in new[] { .4f, 1.2f }) T(new Vector3(-17.6f, y, z), new Vector3(17.6f, y, z), .028f, "metal");
                    g.Solid("End perimeter", new Vector3(0, .8f, z), new Vector3(35.4f, 1.6f, .12f));
                }
                else
                {
                    // Service gate between the posts at x -4 and 0, where the ambulance backs in from the access road.
                    foreach (float y in new[] { .4f, 1.2f })
                    {
                        T(new Vector3(-17.6f, y, z), new Vector3(-4, y, z), .028f, "metal");
                        T(new Vector3(0, y, z), new Vector3(17.6f, y, z), .028f, "metal");
                    }
                    g.Solid("End perimeter", new Vector3(-10.85f, .8f, z), new Vector3(13.7f, 1.6f, .12f));
                    g.Solid("End perimeter", new Vector3(8.85f, .8f, z), new Vector3(17.7f, 1.6f, .12f));
                }
            }
            ClubHouse();
            ServiceRoad();
            g.Cluster("Far club facilities");
            B(new Vector3(-11, .75f, 33.8f), new Vector3(8, 1.5f, 1.7f), "stone");
            B(new Vector3(-11, 1.58f, 33.8f), new Vector3(8.5f, .16f, 2.1f), "navy");
            g.BrandLockup(new Vector3(-11, 1.04f, 32.90f), 3.1f);
            g.Text("CAMPO DE ENTRENAMIENTO", new Vector3(-11, .53f, 32.90f), .027f, light: true);
            AdvertisingBoards();
            g.Cluster("Spectator bleachers");
            // Aluminium bleachers behind the right touchline rail give scale without an NPC crowd.
            bool bleachers = true;
            foreach (float z in new[] { 3.5f, 16.5f })
                bleachers &= g.Model("Field/bleachers", new Vector3(20.6f, 0, z), -90, new Vector3(7.5f, 0, 0), _ => "metal");
            if (!bleachers)
                for (int i = 0; i < 3; i++)
                {
                    B(new Vector3(10.8f, .20f + i * .3f, 33 + i * .5f), new Vector3(7.5f, .3f, .60f), "footballStand");
                    for (int seat = 0; seat < 10; seat++) Soft(new Vector3(7.55f + seat * .72f, .378f + i * .3f, 33 + i * .5f), new Vector3(.50f, .065f, .39f), "blue");
                }
            SmallStand();
            FootballGroundDetails();
            FootballTreeLine();
        }

        // Changing rooms of the club behind the left rail, opposite the gate in the fence. Its facade carries the signed AED
        // cabinet (storage point of the football cases, see MedicalProcedureRig.FootballAEDSpot).
        void ClubHouse()
        {
            g.Cluster("Club house");
            const float face = -19f, z0 = -3f;
            B(new Vector3(face - 2.5f, 1.55f, z0), new Vector3(5f, 3.1f, 8f), "facadeCream", true);
            B(new Vector3(face + .04f, .22f, z0), new Vector3(.08f, .44f, 8.1f), "stone");
            B(new Vector3(face - 2.3f, 3.2f, z0), new Vector3(5.6f, .18f, 8.8f), "navy");
            B(new Vector3(face - 2.3f, 3.34f, z0), new Vector3(5.6f, .10f, .12f), "metal");
            // Forecourt between the rail and the building.
            B(new Vector3(-18.3f, .012f, z0), new Vector3(1.4f, .02f, 9f), "footballStand");
            // Door and two windows with painted frames.
            B(new Vector3(face + .03f, 1.05f, -6.0f), new Vector3(.06f, 2.1f, 1.10f), "roomDark");
            B(new Vector3(face + .06f, 1.05f, -6.0f), new Vector3(.04f, 2.16f, 1.22f), "windowFrame");
            B(new Vector3(face + .05f, 1.0f, -6.0f), new Vector3(.03f, 1.96f, 1.0f), "navy");
            T(new Vector3(face + .09f, .95f, -5.62f), new Vector3(face + .09f, 1.25f, -5.62f), .02f, "metal");
            foreach (float z in new[] { -4.2f, 0f })
            {
                B(new Vector3(face + .03f, 1.55f, z), new Vector3(.06f, .9f, 1.2f), "streetGlass");
                B(new Vector3(face + .05f, 1.55f, z), new Vector3(.03f, .96f, 1.28f), "windowFrame");
                B(new Vector3(face + .065f, 1.55f, z), new Vector3(.03f, .9f, 1.2f), "streetGlass");
                B(new Vector3(face + .08f, 1.55f, z), new Vector3(.02f, .9f, .04f), "windowFrame");
                B(new Vector3(face + .09f, 1.0f, z), new Vector3(.16f, .05f, 1.4f), "stone");
            }
            // Name band above the openings.
            B(new Vector3(face + .06f, 2.62f, z0), new Vector3(.08f, .46f, 7.4f), "navy");
            g.Text("VESTUARIOS", new Vector3(face + .105f, 2.62f, z0), .075f, -90, true);
            // Signed AED cabinet between the windows, opposite the gate in the rail: open front, shelf at 1.10 m.
            const float cz = -2.0f;
            B(new Vector3(face + .03f, 1.40f, cz), new Vector3(.04f, .70f, .66f), "white");
            foreach (float s in new[] { -.31f, .31f }) B(new Vector3(face + .20f, 1.40f, cz + s), new Vector3(.34f, .70f, .035f), "white");
            B(new Vector3(face + .20f, 1.755f, cz), new Vector3(.34f, .035f, .66f), "white");
            B(new Vector3(face + .17f, 1.0825f, cz), new Vector3(.34f, .035f, .60f), "white");
            g.Solid("AED cabinet shelf", new Vector3(face + .17f, 1.0825f, cz), new Vector3(.34f, .035f, .60f));
            B(new Vector3(face + .05f, 2.07f, cz), new Vector3(.08f, .54f, .66f), "safetyGreen");
            g.Text("DEA", new Vector3(face + .095f, 2.14f, cz), .10f, -90, true);
            g.Text("DESFIBRILADOR", new Vector3(face + .095f, 1.90f, cz), .022f, -90, true);
        }

        // Tarmac behind the service gate of the end fence: where the ambulance parks, rear doors towards the pitch.
        void ServiceRoad()
        {
            g.Cluster("Club access road");
            B(new Vector3(-2f, -.094f, -32f), new Vector3(6.4f, .2f, 32.2f), "streetAsphalt");
            foreach (float x in new[] { -5.3f, 1.3f }) B(new Vector3(x, -.03f, -32f), new Vector3(.14f, .1f, 32.2f), "stone");
            B(new Vector3(-2f, -.008f, -16.2f), new Vector3(4.6f, .04f, .9f), "footballStand");
        }

        // Generic hoardings (no real brands) along the right touchline and behind the far goal, outside the pitch markings.
        void AdvertisingBoards()
        {
            g.Cluster("Advertising boards");
            string[] fills = { "navy", "accent", "blue", "safetyGreen", "navy", "accent", "blue" };
            string[] words = { "TU ANUNCIO AQUÍ", "PUBLICIDAD", "ESPACIO LIBRE", "ANÚNCIATE", "SU EMPRESA", "PUBLICIDAD", "TU MARCA" };
            // Right touchline, facing the pitch; the floodlight columns at z -10 and 29 stay clear.
            float[] right = { -6.5f, -1.5f, 3.5f, 8.5f, 13.5f, 18.5f };
            for (int i = 0; i < right.Length; i++)
            {
                float z = right[i];
                B(new Vector3(17.05f, .50f, z), new Vector3(.07f, .90f, 4.9f), fills[i % fills.Length]);
                B(new Vector3(17.0f, .955f, z), new Vector3(.10f, .035f, 4.92f), "metal");
                foreach (float dz in new[] { -2.3f, 2.3f }) B(new Vector3(17.15f, .45f, z + dz), new Vector3(.05f, .9f, .05f), "metal");
                if (i % 2 == 0) g.Text(words[i % words.Length], new Vector3(17.0f, .52f, z), .062f, 90, true);
            }
            g.Solid("Advertising boards", new Vector3(17.05f, .5f, 6), new Vector3(.1f, 1f, 30));
            // Behind the far goal, facing the pitch.
            for (int i = 0; i < 4; i++)
            {
                float x = new[] { -11.5f, -5.5f, 5.5f, 11.5f }[i];
                B(new Vector3(x, .50f, 36.4f), new Vector3(5.8f, .90f, .07f), fills[(i + 2) % fills.Length]);
                B(new Vector3(x, .955f, 36.4f), new Vector3(5.82f, .035f, .10f), "metal");
                foreach (float dx in new[] { -2.8f, 2.8f }) B(new Vector3(x + dx, .45f, 36.55f), new Vector3(.05f, .9f, .05f), "metal");
                if (i % 2 == 1) g.Text(words[(i + 3) % words.Length], new Vector3(x, .52f, 36.35f), .062f, 0, true);
            }
        }

        // A small covered terrace on the left touchline, opposite the aluminium bleachers.
        void SmallStand()
        {
            g.Cluster("Small covered stand");
            const float x0 = -20.5f, z0 = 7.75f, depth = .8f; const int rows = 4; const float length = 7.5f;
            for (int row = 0; row < rows; row++)
            {
                B(new Vector3(x0 - row * depth - depth * .5f, .22f * (row + 1) - .11f, z0), new Vector3(depth, .22f * (row + 1), length), "footballStand", row == 0);
                for (int seat = 0; seat < 10; seat++)
                {
                    float z = z0 - length * .5f + .4f + seat * (length - .8f) / 9;
                    Soft(new Vector3(x0 - row * depth - .28f, .22f * (row + 1) + .035f, z), new Vector3(.38f, .06f, .36f), seat % 5 == 2 ? "accent" : "blue");
                }
            }
            // Roof on slim steel columns, with a back wall panel.
            foreach (float dz in new[] { -length * .5f + .3f, 0, length * .5f - .3f })
            {
                T(new Vector3(x0 - 3.4f, 0, z0 + dz), new Vector3(x0 - 3.4f, 3.9f, z0 + dz), .06f, "metal");
                T(new Vector3(x0 + .35f, 0, z0 + dz), new Vector3(x0 + .35f, 2.9f, z0 + dz), .05f, "metal");
            }
            B(new Vector3(x0 - 1.5f, 3.55f, z0), new Vector3(4.6f, .08f, length + .6f), "navy", false, Quaternion.Euler(0, 0, 9));
            B(new Vector3(x0 - 3.45f, 2.1f, z0), new Vector3(.05f, 3.9f, length), "footballStand");
            g.Solid("Small stand", new Vector3(x0 - 1.6f, 1f, z0), new Vector3(3.3f, 2f, length));
        }

        void PublicInteriorDetails(string id)
        {
            g.Cluster("Public interior fittings");
            // Physical-scale fittings establish scale without encroaching on the treatment space.
            foreach (float x in new[] { -.78f, .78f })
            {
                Soft(new Vector3(x, 1.16f, -2.972f), new Vector3(.075f, .12f, .026f), "white");
                B(new Vector3(x, 1.16f, -2.952f), new Vector3(.04f, .068f, .012f), "gymTrim");
            }
            g.Cluster("Wall clock");
            var c = new Vector3(1.48f, 2.38f, -2.94f);
            g.Shape("cylinder", c, new Vector3(.30f, .032f, .30f), "metal", Quaternion.Euler(90, 0, 0));
            g.Shape("cylinder", c + Vector3.forward * .02f, new Vector3(.27f, .008f, .27f), "white", Quaternion.Euler(90, 0, 0));
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI / 6;
                var v = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0);
                T(c + v * .105f + Vector3.forward * .026f, c + v * .119f + Vector3.forward * .026f, .003f, "navy");
            }
            T(c + Vector3.forward * .029f, c + new Vector3(.068f, .039f, .029f), .004f, "navy");
            T(c + Vector3.forward * .030f, c + new Vector3(-.053f, .091f, .030f), .003f, "navy");
            if (id != "mall") return;
            g.Cluster("Mall ceiling coffers");
            foreach (float x in new[] { -2.15f, 2.15f })
            {
                B(new Vector3(x, 2.91f, 1), new Vector3(.48f, .17f, 7.9f), "plaster");
                B(new Vector3(x - Mathf.Sign(x) * .26f, 2.99f, 1), new Vector3(.045f, .018f, 7.8f), "ceilingLamp");
            }
            foreach (float z in new[] { -2.3f, 1.2f, 4.7f })
                foreach (float x in new[] { -3.27f, 3.27f })
                    B(new Vector3(x, 1.46f, z), new Vector3(.40f, 2.92f, .15f), "displayStone");
        }

        // Poplar windbreak outside the rail: closes the horizon and gives the pitch a sense of place.
        void FootballTreeLine()
        {
            g.Cluster("Perimeter trees");
            string Material(string source) => source.Contains("001") ? "fieldFoliage" : "fieldBark";
            int index = 0;
            void Tree(float x, float z)
            {
                // Deterministic variation: no two neighbours share height or facing.
                float height = 10.5f + (index * 37 % 11) * .32f;
                g.Model("Field/poplar", new Vector3(x, 0, z), index * 67 % 360, new Vector3(0, height, 0), Material);
                index++;
            }
            for (int i = 1; i < 5; i++) Tree(-22.5f - (i % 2) * 1.4f, -8 + i * 10.5f); // none beside the club house
            for (int i = 0; i < 4; i++) Tree(26.5f + (i % 2) * 1.6f, -9 + i * 13.5f);
            for (int i = 0; i < 5; i++) Tree(-14 + i * 7f, 40.5f + (i % 2) * 1.5f);
            for (int i = 0; i < 3; i++) if (i != 1) Tree(-13 + i * 12.5f, -20.5f - (i % 2) * 1.5f); // the middle one would stand on the access road
        }

        void FootballGroundDetails()
        {
            g.Cluster("Ground edging and drainage");
            foreach (float x in new[] { -16.6f, 16.6f })
            {
                B(new Vector3(x, .008f, 10), new Vector3(1.65f, .028f, 51), "footballStand");
                B(new Vector3(x - Mathf.Sign(x) * .83f, .02f, 10), new Vector3(.08f, .05f, 51), "displayStone");
                for (int z = -14; z <= 34; z += 6)
                    B(new Vector3(x, .025f, z), new Vector3(.65f, .008f, .16f), "gymTrim");
            }
            g.Cluster("Pitch floodlight columns");
            foreach (float x in new[] { -17.2f, 17.2f })
                foreach (float z in new[] { -10f, 29f })
                {
                    R(new Vector3(x, .16f, z), new Vector3(.48f, .32f, .48f), "footballStand");
                    T(new Vector3(x, .15f, z), new Vector3(x, 7.5f, z), .075f, "metal");
                    B(new Vector3(x, 7.42f, z), new Vector3(1.8f, .09f, .10f), "metal");
                    for (int i = -1; i <= 1; i++)
                    {
                        Soft(new Vector3(x + i * .60f, 7.62f, z), new Vector3(.48f, .36f, .16f), "gymTrim");
                        B(new Vector3(x + i * .60f, 7.62f, z - .09f), new Vector3(.39f, .27f, .018f), "white");
                    }
                }
        }

        void Goal(Vector3 origin, float yaw)
        {
            g.Cluster("Goal " + yaw);
            var q = Quaternion.Euler(0, yaw, 0);
            Vector3 P(float x, float y, float z) => origin + q * new Vector3(x, y, z);
            // Licensed goal with a modelled net, fitted to the regulation 7.32 x 2.44 m mouth.
            if (!g.Model("Field/goal", P(0, 0, .94f), yaw, new Vector3(7.44f, 2.50f, 2), _ => "white"))
            {
                foreach (float x in new[] { -3.66f, 3.66f })
                {
                    T(P(x, 0, 0), P(x, 2.44f, 0), .055f, "white");
                    T(P(x, 2.44f, 0), P(x, .08f, 1.35f), .032f, "metal");
                    T(P(x, .08f, 0), P(x, .08f, 1.35f), .032f, "metal");
                }
                T(P(-3.66f, 2.44f, 0), P(3.66f, 2.44f, 0), .055f, "white");
                T(P(-3.66f, .08f, 1.35f), P(3.66f, .08f, 1.35f), .032f, "metal");
                // Fixed sparse net topology, not physics chains, alpha cards or per-frame splines.
                for (int i = 0; i <= 14; i++) { float x = -3.66f + i * (7.32f / 14); T(P(x, 2.39f, .04f), P(x, .09f, 1.32f), .007f, "white"); }
                for (int i = 1; i < 7; i++) { float t = i / 7f; T(P(-3.65f, 2.39f * (1 - t), 1.32f * t), P(3.65f, 2.39f * (1 - t), 1.32f * t), .007f, "white"); }
            }
            foreach (float x in new[] { -3.66f, 3.66f }) g.Solid("Goal post", P(x, 1.22f, 0), new Vector3(.14f, 2.44f, .14f));
        }

        void Bench(Vector3 c, float length, float yaw = 0)
        {
            var rotation = Quaternion.Euler(0, yaw, 0);
            Vector3 P(float x, float y, float z) => c + rotation * new Vector3(x, y, z);
            foreach (float x in new[] { -length * .34f, length * .34f })
            {
                T(P(x, .04f, -.20f), P(x, .44f, -.20f), .031f, "metal");
                T(P(x, .04f, .20f), P(x, .94f, .20f), .031f, "metal");
                T(P(x, .43f, -.23f), P(x, .43f, .23f), .031f, "metal");
            }
            for (int i = 0; i < 4; i++) Soft(P(0, .465f, -.185f + i * .12f), new Vector3(length, .05f, .10f), "wood", rotation);
            for (int i = 0; i < 3; i++) Soft(P(0, .64f + i * .13f, .225f), new Vector3(length, .10f, .045f), "wood", rotation);
            g.Solid("Bench", P(0, .46f, 0), new Vector3(length, .92f, .53f), rotation);
        }

        /// <summary>Substitutes' seats of a pitch dugout: a row of moulded plastic bucket seats (club colour, no timber) bolted to a
        /// steel beam on legs, back towards the glass, seat top at 50 cm. Facing +X (the pitch). No colliders at all: the learner
        /// kneels and walks right there when Daniel (seated on the middle seat, which brings its own support collider) is helped down.</summary>
        void DugoutSeats(float bx, float bz)
        {
            const float pitch = .70f;
            T(new Vector3(bx - .02f, .31f, bz - 1.9f), new Vector3(bx - .02f, .31f, bz + 1.9f), .04f, "metal");
            foreach (float dz in new[] { -1.75f, 0f, 1.75f })
            {
                T(new Vector3(bx - .02f, .05f, bz + dz), new Vector3(bx - .02f, .31f, bz + dz), .03f, "metal");
                T(new Vector3(bx - .22f, .02f, bz + dz), new Vector3(bx + .20f, .02f, bz + dz), .03f, "metal");
            }
            for (int k = -2; k <= 2; k++)
            {
                float z = bz + k * pitch;
                Soft(new Vector3(bx, .475f, z), new Vector3(.44f, .05f, .46f), "blue");
                Soft(new Vector3(bx + .13f, .42f, z), new Vector3(.17f, .06f, .44f), "blue");
                Soft(new Vector3(bx - .245f, .70f, z), new Vector3(.05f, .36f, .46f), "blue");
                Soft(new Vector3(bx - .235f, .50f, z), new Vector3(.07f, .10f, .20f), "blue");
            }
        }

        void Dumbbell(Vector3 c, float width)
        {
            T(c + Vector3.left * width * .65f, c + Vector3.right * width * .65f, .014f, "metal");
            foreach (float side in new[] { -1f, 1f })
            {
                g.Shape("cylinder", c + Vector3.right * width * .48f * side, new Vector3(.15f, .071f, .15f), "rubber", Quaternion.Euler(0, 0, 90));
                g.Shape("cylinder", c + Vector3.right * width * .68f * side, new Vector3(.052f, .008f, .052f), "metal", Quaternion.Euler(0, 0, 90));
            }
        }
        void Bottle(Vector3 p, string color)
        {
            R(p + Vector3.up * .11f, new Vector3(.075f, .22f, .075f), color);
            R(p + Vector3.up * .24f, new Vector3(.037f, .04f, .037f), "navy");
            R(p + Vector3.up * .12f, new Vector3(.078f, .08f, .078f), "white");
        }
        void Bin(Vector3 c)
        {
            Soft(c + Vector3.up * .29f, new Vector3(.34f, .55f, .34f), "white");
            Soft(c + Vector3.up * .582f, new Vector3(.37f, .05f, .37f), "navy");
            Soft(c + new Vector3(0, .045f, -.18f), new Vector3(.13f, .035f, .10f), "metal");
            g.Solid("Bin", c + Vector3.up * .3f, new Vector3(.39f, .6f, .43f));
        }
        void Planter(Vector3 c)
        {
            R(c + Vector3.up * .26f, new Vector3(.54f, .52f, .54f), "white");
            R(c + Vector3.up * .526f, new Vector3(.48f, .015f, .48f), "wood");
            for (int i = 0; i < 7; i++)
            {
                float angle = i * Mathf.PI * 2 / 7;
                var tip = c + new Vector3(Mathf.Cos(angle) * .34f, .94f + (i % 3) * .13f, Mathf.Sin(angle) * .34f);
                T(c + Vector3.up * .52f, tip, .011f, "green");
                S(tip, new Vector3(.17f, .40f, .065f), "green", Quaternion.Euler(24, -angle * Mathf.Rad2Deg, -23));
            }
            g.Solid("Planter", c + Vector3.up * .27f, new Vector3(.56f, .54f, .56f));
        }
        void Ball(Vector3 c)
        {
            S(c, Vector3.one * .23f, "white");
            for (int i = 0; i < 5; i++)
            {
                float angle = i * Mathf.PI * 2 / 5;
                var offset = new Vector3(Mathf.Cos(angle) * .107f, .008f, Mathf.Sin(angle) * .107f);
                S(c + offset, new Vector3(.065f, .068f, .020f), "navy", Quaternion.LookRotation(offset.normalized));
            }
            S(c + Vector3.up * .108f, new Vector3(.075f, .017f, .075f), "navy");
        }
        // Flat painted ring: overlapping thin boxes follow the circle, so the line has the same height as every other mark.
        void FlatRing(Vector3 c, float radius, float width, int segments)
        {
            float chord = 2 * radius * Mathf.Sin(Mathf.PI / segments) * 1.03f;
            for (int i = 0; i < segments; i++)
            {
                float a = (i + .5f) * Mathf.PI * 2 / segments;
                // Alternate the top by a fraction of a millimetre so the overlapping joints never z-fight.
                var position = c + new Vector3(Mathf.Cos(a), (i % 2) * .0004f, Mathf.Sin(a)) * radius;
                B(position, new Vector3(chord, .009f, width), "pitchLine", false, Quaternion.Euler(0, -a * Mathf.Rad2Deg + 90, 0));
            }
        }
        void Ring(Vector3 c, float radius, float thickness, string material, int segments)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments, b = (i + 1) * Mathf.PI * 2 / segments;
                T(c + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius, c + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * radius, thickness, material);
            }
        }
        void B(Vector3 p, Vector3 scale, string mat, bool solid = false, Quaternion rotation = default)
        { g.Shape("box", p, scale, mat, rotation); if (solid) g.Solid(mat, p, scale, rotation); }
        void Soft(Vector3 p, Vector3 scale, string mat, Quaternion rotation = default) => g.Shape("soft", p, scale, mat, rotation);
        void S(Vector3 p, Vector3 scale, string mat, Quaternion rotation = default) => g.Shape("sphere", p, scale, mat, rotation);
        void R(Vector3 p, Vector3 scale, string mat) => g.Shape("cylinder", p, scale, mat);
        void T(Vector3 a, Vector3 b, float radius, string mat) => g.Tube(a, b, radius, mat);
    }
}
