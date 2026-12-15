using UnityEngine;

namespace EmergencyVR.Environment.Presentation
{
    internal sealed partial class EnvironmentModuleBuilder
    {
        // A facade plane in world space: o is the point on the wall plane at floor level, outward points to the street.
        // Local coordinates: w = distance out of the wall, v = height, u = position along the wall.
        struct Wall
        {
            public Vector3 o, outward, along;
            public Vector3 P(float w, float v, float u) => o + outward * w + Vector3.up * v + along * u;
            public Vector3 Z(float dw, float dv, float du) => new Vector3(
                Mathf.Abs(outward.x) * dw + Mathf.Abs(along.x) * du, dv, Mathf.Abs(outward.z) * dw + Mathf.Abs(along.z) * du);
        }

        static int Hash(int a, int b) => ((a * 73856093) ^ (b * 19349663) ^ 0x5bd1e995) & 0x7fffffff;

        // Box from local ranges, so every facade element reads as "from..to" on the wall.
        void W(Wall f, float w0, float w1, float v0, float v1, float u0, float u1, string mat, bool solid = false) =>
            B(f.P((w0 + w1) * .5f, (v0 + v1) * .5f, (u0 + u1) * .5f), f.Z(w1 - w0, v1 - v0, u1 - u0), mat, solid);

        void Street()
        {
            // The full patient/tool area stays level with the other environments. The road is
            // beyond the curb on +X; no vehicles, street furniture or building walls enter it.
            g.Cluster("Safe pedestrian pavement");
            B(new Vector3(-1, -.10f, 8), new Vector3(10, .20f, 48), "streetPaving", true);
            g.Cluster("Road and curbs");
            B(new Vector3(8.15f, -.25f, 8), new Vector3(8.1f, .22f, 48), "streetAsphalt", true);
            B(new Vector3(4.05f, -.04f, 8), new Vector3(.14f, .20f, 48), "stone", true);
            B(new Vector3(14.15f, -.10f, 8), new Vector3(3.8f, .20f, 48), "streetPaving", true);
            B(new Vector3(12.18f, -.04f, 8), new Vector3(.14f, .20f, 48), "stone", true);
            for (int z = -14; z < 31; z += 5)
                B(new Vector3(8.15f, -.134f, z), new Vector3(.10f, .008f, 2.2f), "streetPaint");
            foreach (float x in new[] { 4.55f, 11.75f }) B(new Vector3(x, -.134f, 8), new Vector3(.10f, .008f, 48), "white");
            // Zebra crossing (bars run along the traffic) and the give-way line before it.
            for (int stripe = 0; stripe < 7; stripe++)
                B(new Vector3(4.65f + stripe * 1.14f, -.132f, 11), new Vector3(.57f, .009f, 2.4f), "white");
            B(new Vector3(8.15f, -.133f, 9.35f), new Vector3(7.8f, .008f, .30f), "white");
            g.Cluster("Manholes and drains");
            foreach (var spot in new[] { new Vector3(-1.2f, 0, -6.2f), new Vector3(1.6f, 0, 15.5f), new Vector3(-2.4f, 0, 26) })
                g.Shape("cylinder", new Vector3(spot.x, .006f, spot.z), new Vector3(.66f, .012f, .66f), "ironwork");
            foreach (float z in new[] { -2.5f, 5.5f, 17.5f })
            {
                B(new Vector3(4.42f, -.133f, z), new Vector3(.36f, .01f, .9f), "ironwork");
                for (int bar = 0; bar < 5; bar++) B(new Vector3(4.42f, -.127f, z - .32f + bar * .16f), new Vector3(.30f, .006f, .035f), "metal");
            }

            g.Cluster("Street frontage west");
            for (int block = 0; block < 6; block++)
                StreetFacade(new Vector3(-7.55f, 0, -11 + block * 7.5f), 7.4f + (block % 3 == 2 ? 2.5f : 0), true, block);
            g.Cluster("Street frontage east");
            for (int block = 0; block < 6; block++)
                StreetFacade(new Vector3(17.65f, 0, -9.8f + block * 7.5f), 8.0f + (block % 3 == 1 ? 2.5f : 0), false, block + 1);
            g.Cluster("Street end buildings");
            StreetEndBuilding(-14.75f, true);
            StreetEndBuilding(30.25f, false);

            g.Cluster("Pedestrian furniture");
            Bench(new Vector3(-4.7f, 0, 1.5f), 2.1f, 90);
            StreetBin(new Vector3(-5.35f, 0, 6.2f));
            StreetBin(new Vector3(3.3f, 0, 4.4f));
            foreach (float z in new[] { -7f, 7.5f, 21f })
            {
                StreetBollard(new Vector3(3.64f, 0, z));
                StreetLamp(new Vector3(3.50f, 0, z - 1.6f));
            }
            // Fernandina-style lamps and planted trees on the far pavement too, so the road reads as a street.
            foreach (float z in new[] { -4f, 11f, 26f }) StreetLamp(new Vector3(12.95f, 0, z));
            StreetTree(new Vector3(-4.9f, 0, -8.3f), 1);
            StreetTree(new Vector3(-4.9f, 0, 11.2f), 2);
            StreetTree(new Vector3(-4.9f, 0, 19.7f), 3);
            StreetTree(new Vector3(-4.9f, 0, 26.0f), 4);
            for (int i = 0; i < 5; i++) StreetTree(new Vector3(14.1f, 0, -10.5f + i * 8.4f), 10 + i);
            StreetTrafficLight(new Vector3(3.62f, 0, 9.0f));
            StreetTrafficLight(new Vector3(12.45f, 0, 13.3f));
            StreetRoadSign(new Vector3(12.55f, 0, 18.0f));
            StreetContainers(new Vector3(12.9f, 0, 1.2f));

            g.Cluster("Neighbourhood signage");
            B(new Vector3(-5.94f, 3.35f, .25f), new Vector3(.06f, .30f, 1.1f), "roadSign");
            g.Text("CALLE MAYOR  /  12", new Vector3(-5.89f, 3.35f, .25f), .022f, -90, true);
            g.Cluster("Parked cars beyond patient area");
            StreetCar(new Vector3(10.9f, -.14f, 19), "carBlue");
            StreetCar(new Vector3(10.9f, -.14f, -10), "carWhite");
            StreetCar(new Vector3(10.9f, -.14f, 26.5f), "carRed");
        }

        // ------------------------------------------------------------------ facades

        void StreetFacade(Vector3 origin, float height, bool near, int variant)
        {
            float outward = near ? 1 : -1;
            var f = new Wall { o = new Vector3(origin.x + outward * 1.55f, 0, origin.z), outward = Vector3.right * outward, along = Vector3.forward };
            Facade(f, 3.75f, height, variant, true, origin.z > -5 && origin.z < 15);
        }

        void StreetEndBuilding(float planeZ, bool south)
        {
            var f = new Wall { o = new Vector3(4.7f, 0, planeZ), outward = south ? Vector3.forward : Vector3.back, along = south ? Vector3.right : Vector3.left };
            Facade(f, 13.2f, 10.2f, south ? 2 : 5, false, false);
        }

        static readonly string[] wallMaterials = { "facadeOchre", "streetBrick", "facadeCream", "facadeSalmon", "streetBrick", "facadeWhite" };

        void Facade(Wall f, float half, float height, int variant, bool gabled, bool shops)
        {
            string wall = wallMaterials[variant % wallMaterials.Length];
            bool brick = wall == "streetBrick";
            string surround = brick ? "stone" : "facadeWhite";
            string trim = variant % 3 == 0 ? "blue" : variant % 3 == 1 ? "wood" : "green";
            const float skin = .22f, groundTop = 3.05f;
            // Solid core plus an outer skin 22 cm deep that is cut around every opening.
            W(f, -3.1f, -skin, 0, height, -half, half, wall, true);
            // Floors: sill/head heights. The first floor has French windows onto a balcony.
            int floors = height > 9 ? 3 : 2;
            var sills = new[] { 3.25f, 5.6f, 7.55f }; var heads = new[] { 5.1f, 7.0f, 8.95f };
            int count = Mathf.RoundToInt(half * 2 / 2.5f);
            float step = half * 2 / count;
            float prev = groundTop;
            for (int fl = 0; fl < floors; fl++)
            {
                W(f, -skin, 0, prev, sills[fl], -half, half, wall);
                float edge = -half;
                for (int k = 0; k < count; k++)
                {
                    float uc = -half + step * (k + .5f), ow = fl == 0 ? 1.0f : 1.15f;
                    W(f, -skin, 0, sills[fl], heads[fl], edge, uc - ow * .5f, wall);
                    edge = uc + ow * .5f;
                    Opening(f, uc, ow, sills[fl], heads[fl], fl, variant, k, surround, brick);
                }
                W(f, -skin, 0, sills[fl], heads[fl], edge, half, wall);
                prev = heads[fl];
            }
            W(f, -skin, 0, prev, height, -half, half, wall);

            GroundFloor(f, half, variant, trim, shops, count, step);

            // Cornice with a projecting moulding, then the roof.
            W(f, -.05f, .18f, height - .46f, height - .26f, -half - .03f, half + .03f, "stone");
            W(f, -.05f, .32f, height - .26f, height - .08f, -half - .06f, half + .06f, "facadeWhite");
            if (gabled)
            {
                const float rise = 1.3f, span = 1.9f;
                float angle = Mathf.Atan(rise / span) * Mathf.Rad2Deg, length = Mathf.Sqrt(span * span + rise * rise) + .12f;
                float sign = f.outward.x > 0 ? -1 : 1;
                float roofBase = height - .08f;
                var frontCentre = f.P(-1.55f + span * .5f - .02f, roofBase + rise * .5f, 0);
                var backCentre = f.P(-1.55f - span * .5f + .02f, roofBase + rise * .5f, 0);
                B(frontCentre, new Vector3(length, .16f, half * 2 + .08f), "roofTile", false, Quaternion.Euler(0, 0, sign * angle));
                B(backCentre, new Vector3(length, .16f, half * 2 + .08f), "roofTile", false, Quaternion.Euler(0, 0, -sign * angle));
                B(f.P(-1.55f, roofBase + rise + .02f, 0), f.Z(.22f, .12f, half * 2 + .1f), "roofTile");
                // Gable fillets close the end of the roof volume against the neighbours.
                if (variant % 3 == 0) { W(f, -2.45f, -1.95f, height, height + 1.9f, -2.2f, -1.6f, "streetBrick"); W(f, -2.5f, -1.9f, height + 1.9f, height + 2.0f, -2.25f, -1.55f, "stone"); }
            }
            else
            {
                W(f, -.20f, 0, height - .08f, height + .55f, -half - .06f, half + .06f, wall);
                W(f, -.26f, .06f, height + .55f, height + .63f, -half - .08f, half + .08f, "stone");
            }
            // Rain-water downpipe at one end of every building.
            T(f.P(.05f, .3f, -half + .12f), f.P(.05f, height - .5f, -half + .12f), .035f, "metal");
        }

        void Opening(Wall f, float uc, float ow, float sill, float head, int floor, int variant, int index, string surround, bool brick)
        {
            float l = uc - ow * .5f, r = uc + ow * .5f;
            int h = Hash(variant * 31 + floor, index);
            bool door = floor == 0;
            // Dark room behind reflective glass: the facade has depth, not a painted square.
            W(f, -.21f, -.17f, sill, head, l, r, "roomDark");
            W(f, -.125f, -.105f, sill + .03f, head - .03f, l + .03f, r - .03f, "streetGlass");
            if (h % 3 == 0) W(f, -.16f, -.14f, sill + (head - sill) * .22f, head - .06f, l + .05f, uc - ow * .08f, "curtain");
            else if (h % 3 == 1) W(f, -.16f, -.14f, sill + (head - sill) * .55f, head - .06f, uc + ow * .1f, r - .05f, "curtain");
            // Painted timber frame: jambs, head, sill, centre mullion and transom.
            W(f, -.16f, -.06f, sill, head, l, l + .055f, "windowFrame");
            W(f, -.16f, -.06f, sill, head, r - .055f, r, "windowFrame");
            W(f, -.16f, -.06f, head - .06f, head, l, r, "windowFrame");
            W(f, -.16f, -.06f, sill, sill + .06f, l, r, "windowFrame");
            W(f, -.15f, -.07f, sill, head, uc - .02f, uc + .02f, "windowFrame");
            if (!door) W(f, -.15f, -.07f, sill + (head - sill) * .66f, sill + (head - sill) * .66f + .035f, l, r, "windowFrame");
            // Surround and sill.
            W(f, 0, .045f, sill, head + .14f, l - .11f, l, surround);
            W(f, 0, .045f, sill, head + .14f, r, r + .11f, surround);
            W(f, 0, .06f, head, head + .14f, l - .13f, r + .13f, surround);
            W(f, 0, .15f, sill - .07f, sill, l - .09f, r + .09f, "stone");
            if (door)
            {
                // Balcony with a wrought-iron rail.
                float b0 = l - .28f, b1 = r + .28f;
                W(f, 0, .66f, sill - .16f, sill - .02f, b0, b1, "stone");
                W(f, .60f, .64f, sill + .86f, sill + .92f, b0, b1, "ironwork");
                W(f, .60f, .64f, sill + .04f, sill + .08f, b0, b1, "ironwork");
                int bars = Mathf.RoundToInt((b1 - b0) / .11f);
                for (int i = 0; i <= bars; i++)
                {
                    float u = b0 + (b1 - b0) * i / bars;
                    W(f, .61f, .63f, sill + .04f, sill + .88f, u - .008f, u + .008f, "ironwork");
                }
                foreach (float u in new[] { b0 + .008f, b1 - .008f })
                {
                    W(f, 0, .64f, sill + .86f, sill + .90f, u - .008f, u + .008f, "ironwork");
                    for (int i = 1; i < 6; i++) W(f, i * .105f - .008f, i * .105f + .008f, sill + .04f, sill + .88f, u - .008f, u + .008f, "ironwork");
                }
            }
            else
            {
                if (variant % 2 == 0)
                {
                    // Open timber shutters folded back against the wall.
                    W(f, 0, .035f, sill - .02f, head + .02f, l - .56f, l - .02f, "shutterGreen");
                    W(f, 0, .035f, sill - .02f, head + .02f, r + .02f, r + .56f, "shutterGreen");
                    for (int s = 1; s < 5; s++)
                    {
                        float v = sill + (head - sill) * s / 5f;
                        W(f, .035f, .05f, v - .012f, v + .012f, l - .52f, l - .06f, "windowFrame");
                        W(f, .035f, .05f, v - .012f, v + .012f, r + .06f, r + .52f, "windowFrame");
                    }
                }
                else if (h % 4 == 0)
                {
                    // Flower box on the sill.
                    W(f, .10f, .32f, sill - .04f, sill + .14f, l - .02f, r + .02f, "accent");
                    for (int i = 0; i < 5; i++) S(f.P(.21f, sill + .20f, l + (r - l) * (i + .5f) / 5), new Vector3(.20f, .16f, .20f), "green");
                }
            }
        }

        void GroundFloor(Wall f, float half, int variant, string trim, bool shops, int count, float step)
        {
            // Stone plinth.
            W(f, -.22f, .07f, 0, .55f, -half - .03f, half + .03f, "stone");
            if (!shops)
            {
                W(f, -.22f, 0, 0, 3.05f, -half, half, wallMaterials[variant % wallMaterials.Length]);
                for (int k = 0; k < count; k++)
                {
                    float uc = -half + step * (k + .5f);
                    if (k % 3 == 1) Portal(f, uc, variant); else Grille(f, uc);
                }
                return;
            }
            // Shopfront: the wall skin is cut around two display windows and the door, so the glass sits in a real reveal.
            string wall = wallMaterials[variant % wallMaterials.Length];
            float cur = -half;
            for (int k = 0; k < count; k++)
            {
                float uc = -half + step * (k + .5f);
                bool door = k == count / 2;
                float l = uc - (door ? .62f : 1.1f), r = uc + (door ? .62f : 1.1f);
                float bottom = door ? 0 : .62f;
                if (l > cur) W(f, -.22f, 0, 0, 3.05f, cur, l, wall);
                W(f, -.22f, 0, 2.38f, 3.05f, l, r, wall);
                if (!door) W(f, -.22f, 0, 0, bottom, l, r, wall);
                if (door) ShopDoor(f, uc, trim); else ShopWindow(f, uc, trim);
                cur = r;
            }
            if (cur < half) W(f, -.22f, 0, 0, 3.05f, cur, half, wall);
            // Fascia sign band across the shop, with its name.
            W(f, 0, .17f, 2.57f, 3.07f, -half + 1.2f, half - 1.2f, trim);
            string shop = variant % 3 == 0 ? "CAFETERIA" : variant % 3 == 1 ? "LIBRERIA" : "MERCADO";
            g.Text(shop, f.P(.19f, 2.82f, 0), .085f, f.outward.x > 0 ? -90 : 90, true);
            W(f, 0, .64f, 2.33f, 2.45f, -half + 1.2f, half - 1.2f, trim);
            if (variant % 3 == 0)
            {
                // Striped awning over the café front.
                for (int s = 0; s < 14; s++)
                {
                    float u0 = -half + 1.2f + (half * 2 - 2.4f) * s / 14f, u1 = -half + 1.2f + (half * 2 - 2.4f) * (s + 1) / 14f;
                    var centre = f.P(.50f, 2.56f, (u0 + u1) * .5f);
                    float tilt = f.outward.x > 0 ? 28 : -28;
                    B(centre, f.Z(1.0f, .035f, u1 - u0), s % 2 == 0 ? "accent" : "white", false, Quaternion.Euler(0, 0, tilt));
                }
            }
        }

        void ShopWindow(Wall f, float uc, string trim)
        {
            float l = uc - 1.1f, r = uc + 1.1f; const float v0 = .62f, v1 = 2.38f;
            W(f, -.21f, -.19f, v0, v1, l, r, "shopInterior");
            W(f, -.06f, -.045f, v0 + .06f, v1 - .06f, l + .06f, r - .06f, "streetGlass");
            // Painted frame: four borders and a centre mullion stand in the reveal.
            W(f, -.10f, .05f, v0, v0 + .08f, l, r, trim);
            W(f, -.10f, .05f, v1 - .08f, v1, l, r, trim);
            W(f, -.10f, .05f, v0, v1, l, l + .08f, trim);
            W(f, -.10f, .05f, v0, v1, r - .08f, r, trim);
            W(f, -.08f, .03f, v0, v1, uc - .025f, uc + .025f, trim);
            W(f, .02f, .10f, v0 - .12f, v0, l - .08f, r + .08f, "stone");
        }

        void ShopDoor(Wall f, float uc, string trim)
        {
            float l = uc - .62f, r = uc + .62f;
            W(f, -.21f, -.19f, .05f, 2.38f, l + .05f, r - .05f, "roomDark");
            W(f, -.06f, -.045f, .12f, 2.30f, l + .07f, r - .07f, "streetGlass");
            W(f, -.10f, .05f, 2.30f, 2.38f, l, r, trim);
            W(f, -.10f, .05f, 0, 2.38f, l, l + .07f, trim);
            W(f, -.10f, .05f, 0, 2.38f, r - .07f, r, trim);
            W(f, -.10f, .05f, .05f, .12f, l + .07f, r - .07f, trim);
            W(f, -.08f, .03f, 1.0f, 1.06f, l + .07f, r - .07f, trim);
            W(f, .05f, .08f, .9f, 1.15f, uc + .36f, uc + .40f, "metal");
            W(f, .02f, .34f, 0, .06f, uc - .75f, uc + .75f, "stone");
        }

        void Portal(Wall f, float uc, int variant)
        {
            // Stone-framed residential doorway with a timber leaf, a step and a bell panel.
            W(f, 0, .12f, 0, 2.62f, uc - .86f, uc - .68f, "stone");
            W(f, 0, .12f, 0, 2.62f, uc + .68f, uc + .86f, "stone");
            W(f, 0, .14f, 2.42f, 2.64f, uc - .9f, uc + .9f, "stone");
            W(f, .02f, .22f, 2.64f, 2.74f, uc - 1.0f, uc + 1.0f, "stone");
            W(f, -.14f, -.06f, 0, 2.42f, uc - .68f, uc + .68f, "wood");
            W(f, -.06f, -.04f, 0, 2.42f, uc - .015f, uc + .015f, "ironwork");
            foreach (float s in new[] { -1f, 1f })
                for (int p = 0; p < 2; p++)
                    W(f, -.07f, -.05f, .25f + p * 1.05f, .25f + p * 1.05f + .85f, uc + s * .12f - .09f, uc + s * .12f + .09f, "roomDark");
            W(f, -.06f, -.03f, 2.15f, 2.38f, uc - .55f, uc + .55f, "streetGlass");
            W(f, -.05f, -.01f, 1.1f, 1.18f, uc + .18f, uc + .28f, "metal");
            W(f, .02f, .36f, 0, .10f, uc - 1.0f, uc + 1.0f, "stone");
            W(f, .12f, .15f, 1.25f, 1.55f, uc + .98f, uc + 1.16f, "ironwork");
        }

        void Grille(Wall f, float uc)
        {
            // Barred ground-floor window: ironwork stands proud of the wall.
            const float v0 = .95f, v1 = 2.3f; float l = uc - .55f, r = uc + .55f;
            W(f, -.21f, -.17f, v0, v1, l, r, "roomDark");
            W(f, -.125f, -.105f, v0, v1, l, r, "streetGlass");
            W(f, -.16f, -.06f, v0, v1, l, l + .055f, "windowFrame");
            W(f, -.16f, -.06f, v0, v1, r - .055f, r, "windowFrame");
            W(f, -.16f, -.06f, v1 - .06f, v1, l, r, "windowFrame");
            W(f, -.16f, -.06f, v0, v0 + .06f, l, r, "windowFrame");
            W(f, 0, .06f, v0 - .06f, v0, l - .08f, r + .08f, "stone");
            for (int i = 0; i <= 6; i++) W(f, .10f, .12f, v0, v1, l + .03f + (r - l - .06f) * i / 6 - .01f, l + .03f + (r - l - .06f) * i / 6 + .01f, "ironwork");
            foreach (float v in new[] { v0 + .02f, (v0 + v1) * .5f, v1 - .02f }) W(f, .09f, .13f, v - .015f, v + .015f, l, r, "ironwork");
        }

        // ------------------------------------------------------------------ street furniture

        void StreetLamp(Vector3 p)
        {
            // Cast-iron Fernandina-style lamp: stepped base, fluted column, glazed lantern and finial.
            R(p + Vector3.up * .11f, new Vector3(.36f, .22f, .36f), "ironwork");
            R(p + Vector3.up * .27f, new Vector3(.26f, .12f, .26f), "ironwork");
            g.Shape("trunk", p + Vector3.up * 2.2f, new Vector3(.17f, 3.8f, .17f), "ironwork");
            R(p + Vector3.up * 1.15f, new Vector3(.23f, .06f, .23f), "ironwork");
            R(p + Vector3.up * 3.95f, new Vector3(.22f, .07f, .22f), "ironwork");
            R(p + Vector3.up * 4.06f, new Vector3(.34f, .06f, .34f), "ironwork");
            B(p + Vector3.up * 4.32f, new Vector3(.27f, .46f, .27f), "ceilingLamp");
            foreach (float s in new[] { -1f, 1f })
            {
                T(p + new Vector3(s * .14f, 4.08f, .14f), p + new Vector3(s * .14f, 4.55f, .14f), .012f, "ironwork");
                T(p + new Vector3(s * .14f, 4.08f, -.14f), p + new Vector3(s * .14f, 4.55f, -.14f), .012f, "ironwork");
            }
            g.Shape("cone", p + Vector3.up * 4.68f, new Vector3(.44f, .22f, .44f), "ironwork");
            S(p + Vector3.up * 4.84f, Vector3.one * .08f, "ironwork");
            g.Solid("Streetlamp", p + Vector3.up * 1.5f, new Vector3(.2f, 3, .2f));
        }

        void StreetBollard(Vector3 p)
        {
            g.Shape("trunk", p + Vector3.up * .4f, new Vector3(.17f, .8f, .17f), "ironwork");
            S(p + Vector3.up * .81f, Vector3.one * .17f, "ironwork");
            R(p + Vector3.up * .66f, new Vector3(.19f, .03f, .19f), "metal");
            R(p + Vector3.up * .56f, new Vector3(.175f, .06f, .175f), "white");
            g.Solid("Pavement bollard", p + Vector3.up * .4f, new Vector3(.18f, .8f, .18f));
        }

        void StreetBin(Vector3 p)
        {
            // Litter bin on two posts: dark green steel basket with a rim and ash tray.
            foreach (float s in new[] { -.23f, .23f }) T(p + new Vector3(s, 0, 0), p + new Vector3(s, 1.08f, 0), .022f, "ironwork");
            R(p + Vector3.up * .86f, new Vector3(.42f, .56f, .42f), "binGreen");
            R(p + Vector3.up * 1.15f, new Vector3(.45f, .035f, .45f), "ironwork");
            R(p + Vector3.up * .60f, new Vector3(.44f, .03f, .44f), "ironwork");
            B(p + new Vector3(0, 1.0f, -.215f), new Vector3(.20f, .13f, .02f), "roomDark");
            g.Solid("Bin", p + Vector3.up * .8f, new Vector3(.55f, 1.1f, .45f));
        }

        void StreetContainers(Vector3 p)
        {
            for (int i = 0; i < 3; i++)
            {
                var c = p + new Vector3(0, 0, i * 1.35f);
                Soft(c + Vector3.up * .55f, new Vector3(1.0f, 1.0f, 1.2f), i == 1 ? "blue" : "binGreen");
                Soft(c + Vector3.up * 1.08f, new Vector3(1.04f, .12f, 1.24f), "ironwork", Quaternion.Euler(0, 0, 0));
                foreach (float s in new[] { -.4f, .4f }) g.Shape("cylinder", c + new Vector3(s, .09f, .5f), new Vector3(.18f, .05f, .18f), "rubber", Quaternion.Euler(0, 0, 90));
                B(c + new Vector3(-.51f, .85f, 0), new Vector3(.03f, .2f, .5f), "roomDark");
            }
            g.Solid("Waste containers", p + new Vector3(0, .55f, 1.35f), new Vector3(1.1f, 1.1f, 4.0f));
        }

        void StreetTrafficLight(Vector3 p)
        {
            T(p, p + Vector3.up * 2.65f, .04f, "ironwork");
            B(p + new Vector3(0, 2.38f, 0), new Vector3(.24f, .62f, .26f), "ironwork");
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * .13f;
                B(p + new Vector3(x, 2.54f, 0), new Vector3(.015f, .17f, .17f), "accent");
                B(p + new Vector3(x, 2.25f, 0), new Vector3(.015f, .17f, .17f), "safetyGreen");
            }
            B(p + new Vector3(0, 1.45f, 0), new Vector3(.12f, .12f, .05f), "ironwork");
            g.Solid("Traffic light", p + Vector3.up * 1.3f, new Vector3(.2f, 2.6f, .2f));
        }

        void StreetRoadSign(Vector3 p)
        {
            T(p, p + Vector3.up * 2.4f, .03f, "ironwork");
            B(p + new Vector3(-.03f, 2.15f, 0), new Vector3(.035f, .5f, .5f), "roadSign");
            B(p + new Vector3(-.02f, 2.15f, 0), new Vector3(.03f, .42f, .42f), "white");
            B(p + new Vector3(-.015f, 2.15f, 0), new Vector3(.03f, .38f, .38f), "roadSign");
            g.Text("P", p + new Vector3(-.05f, 2.15f, 0), .06f, 90, true);
            g.Solid("Road sign", p + Vector3.up * 1.2f, new Vector3(.12f, 2.4f, .12f));
        }

        // Plane tree: tapered trunk, scaffold branches and ~60 cross-oriented leaf cards (alpha-tested, no transparency).
        void StreetTree(Vector3 p, int seed)
        {
            var rng = new System.Random(seed * 7919 + 13);
            float Next(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // Tree pit with a paving frame, soil and an iron grille.
            B(p + Vector3.up * .035f, new Vector3(1.35f, .07f, 1.35f), "stone");
            B(p + Vector3.up * .06f, new Vector3(1.12f, .03f, 1.12f), "soil");
            g.Shape("trunk", p + Vector3.up * 1.85f, new Vector3(.40f, 3.6f, .40f), "streetBark");
            R(p + Vector3.up * .22f, new Vector3(.52f, .3f, .52f), "streetBark");
            float yaw0 = Next(0, 360);
            for (int i = 0; i < 5; i++)
            {
                float a = (yaw0 + i * 72 + Next(-12, 12)) * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var from = p + Vector3.up * Next(2.6f, 3.3f);
                T(from, from + dir * Next(.8f, 1.3f) + Vector3.up * Next(1.1f, 1.6f), .07f, "streetBark");
            }
            for (int i = 0; i < 62; i++)
            {
                float a = Next(0, Mathf.PI * 2), r = Mathf.Sqrt(Next(0, 1)) * 2.0f;
                float y = 4.55f + Next(-1.5f, 1.7f) * Mathf.Sqrt(1 - Mathf.Min(1, r / 2.2f) * Mathf.Min(1, r / 2.2f)) * .9f;
                var offset = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                float size = Next(1.5f, 2.3f);
                var rotation = Quaternion.Euler(Next(-55, 55), Next(0, 360), Next(-35, 35));
                g.Shape("card", p + offset, new Vector3(size, size, 1), "streetLeaves", rotation);
            }
            g.Solid("Street tree trunk", p + Vector3.up, new Vector3(.34f, 2, .34f));
        }

        void StreetCar(Vector3 position, string paint)
        {
            // Compact hatchback parked nose-up along the kerb. Body, glazed cabin, wheels, lights and plates stay batched.
            Soft(position + new Vector3(0, .62f, 0), new Vector3(1.74f, .58f, 4.0f), paint);
            Soft(position + new Vector3(0, .98f, 1.35f), new Vector3(1.66f, .14f, 1.20f), paint, Quaternion.Euler(-7, 0, 0));
            Soft(position + new Vector3(0, 1.17f, -.18f), new Vector3(1.58f, .50f, 2.1f), "streetGlass");
            B(position + new Vector3(0, 1.45f, -.18f), new Vector3(1.52f, .07f, 1.72f), paint);
            foreach (float z in new[] { -1.14f, .82f })
                foreach (float x in new[] { -.77f, .77f })
                    B(position + new Vector3(x, 1.17f, z), new Vector3(.08f, .50f, .09f), paint);
            B(position + new Vector3(0, 1.17f, -1.20f), new Vector3(1.56f, .48f, .06f), paint, false, Quaternion.Euler(-14, 0, 0));
            foreach (float x in new[] { -.88f, .88f })
                foreach (float z in new[] { -1.22f, 1.22f })
                {
                    g.Shape("cylinder", position + new Vector3(x, .34f, z), new Vector3(.64f, .20f, .64f), "rubber", Quaternion.Euler(0, 0, 90));
                    g.Shape("cylinder", position + new Vector3(x * 1.047f, .34f, z), new Vector3(.36f, .03f, .36f), "metal", Quaternion.Euler(0, 0, 90));
                }
            Soft(position + new Vector3(0, .30f, 2.0f), new Vector3(1.68f, .20f, .14f), "ironwork");
            Soft(position + new Vector3(0, .30f, -2.0f), new Vector3(1.68f, .20f, .14f), "ironwork");
            foreach (float x in new[] { -.62f, .62f })
            {
                B(position + new Vector3(x, .74f, 2.0f), new Vector3(.34f, .13f, .05f), "white");
                B(position + new Vector3(x, .78f, -2.0f), new Vector3(.34f, .13f, .05f), "accent");
                B(position + new Vector3(x * 1.37f, 1.0f, .78f), new Vector3(.16f, .10f, .22f), paint);
            }
            B(position + new Vector3(0, .52f, -2.03f), new Vector3(.52f, .12f, .02f), "white");
            g.Solid("Parked vehicle", position + Vector3.up * .76f, new Vector3(1.8f, 1.52f, 4.05f));
        }

        // The medical kit rests at this height; a slim stainless trolley stands where the old bare table was.
        void StreetAidTrolley()
        {
            g.Cluster("Mobile first aid trolley");
            var c = new Vector3(-1.68f, 0, 3.75f);
            const float top = .92f;
            B(c + new Vector3(0, top, 0), new Vector3(1.30f, .06f, .60f), "metal");
            foreach (float z in new[] { -.29f, .29f }) B(c + new Vector3(0, top + .035f, z), new Vector3(1.30f, .015f, .02f), "metal");
            foreach (float x in new[] { -.64f, .64f }) B(c + new Vector3(x, top + .035f, 0), new Vector3(.02f, .015f, .60f), "metal");
            B(c + new Vector3(0, .30f, 0), new Vector3(1.22f, .03f, .52f), "metal");
            foreach (float x in new[] { -.60f, .60f })
                foreach (float z in new[] { -.25f, .25f })
                {
                    R(c + new Vector3(x, .47f, z), new Vector3(.04f, .86f, .04f), "metal");
                    T(c + new Vector3(x, .13f, z), c + new Vector3(x, .07f, z), .012f, "ironwork");
                    g.Shape("cylinder", c + new Vector3(x, .06f, z), new Vector3(.10f, .035f, .10f), "rubber", Quaternion.Euler(0, 0, 90));
                }
            // Push handle at the left end and a green cross on the front apron: this is the first-aid station.
            T(c + new Vector3(-.68f, .55f, -.25f), c + new Vector3(-.68f, 1.12f, -.25f), .014f, "metal");
            T(c + new Vector3(-.68f, .55f, .25f), c + new Vector3(-.68f, 1.12f, .25f), .014f, "metal");
            T(c + new Vector3(-.68f, 1.12f, -.25f), c + new Vector3(-.68f, 1.12f, .25f), .014f, "metal");
            B(c + new Vector3(0, .60f, -.305f), new Vector3(.62f, .34f, .012f), "safetyGreen");
            B(c + new Vector3(0, .60f, -.313f), new Vector3(.22f, .06f, .006f), "white");
            B(c + new Vector3(0, .60f, -.313f), new Vector3(.06f, .22f, .006f), "white");
            g.Solid("First aid trolley", c + new Vector3(0, .475f, 0), new Vector3(1.3f, .95f, .6f));
        }
    }
}
