using System.Collections.Generic;
using UnityEngine;

namespace EmergencyVR.Environment.Presentation
{
    /// <summary>Small shared opaque URP palette. Owned runtime materials never mutate imported assets.</summary>
    internal sealed class EnvironmentPalette : System.IDisposable
    {
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        public Material this[string name] => materials[name];

        public EnvironmentPalette(Material template)
        {
            Add("plaster", new Color(.88f, .87f, .83f), map: "plastered_wall", tiling: Vector2.one, saved: "SharedPlaster", normalScale: .18f);
            Add("white", new Color(.88f, .91f, .90f));
            Add("stone", new Color(.49f, .53f, .51f), smooth: .18f);
            Add("streetAsphalt", new Color(.14f, .16f, .17f), smooth: .035f,
                map: "street_asphalt", tiling: Vector2.one, saved: "StreetAsphalt", normalScale: .6f);
            Add("streetBrick", new Color(.51f, .28f, .19f), smooth: .07f,
                map: "street_brick", tiling: Vector2.one, saved: "StreetBrick", normalScale: .6f);
            Add("streetPaving", new Color(.84f, .82f, .75f), smooth: .1f,
                map: "street_paving", tiling: Vector2.one, saved: "StreetPaving", normalScale: .6f);
            // Geometry UVs are in metres: one repeat of each photograph covers this many metres.
            // Asphalt ~3 m, paving ~2 m, brick ~1.7 m (a brick course is then about 21 cm long).
            materials["streetAsphalt"].SetTextureScale("_BaseMap", new Vector2(1 / 3f, 1 / 3f));
            materials["streetPaving"].SetTextureScale("_BaseMap", new Vector2(.5f, .5f));
            materials["streetBrick"].SetTextureScale("_BaseMap", new Vector2(1 / 1.7f, 1 / 1.7f));
            Add("streetPaint", new Color(.88f, .78f, .43f), smooth: .08f);
            // Facades: Poly Haven beige_wall_001 (CC0) tinted per building; one repeat covers ~2.2 m.
            Add("facadeOchre", new Color(.93f, .80f, .56f), smooth: .06f, map: "beige_wall_001", tiling: Vector2.one, saved: "StreetStucco", normalScale: .5f);
            Add("facadeCream", new Color(.96f, .91f, .78f), smooth: .06f, map: "beige_wall_001", tiling: Vector2.one, saved: "StreetStucco", normalScale: .5f);
            Add("facadeSalmon", new Color(.90f, .66f, .55f), smooth: .06f, map: "beige_wall_001", tiling: Vector2.one, saved: "StreetStucco", normalScale: .5f);
            Add("facadeWhite", new Color(.95f, .95f, .92f), smooth: .06f, map: "beige_wall_001", tiling: Vector2.one, saved: "StreetStucco", normalScale: .5f);
            foreach (string facade in new[] { "facadeOchre", "facadeCream", "facadeSalmon", "facadeWhite" })
                materials[facade].SetTextureScale("_BaseMap", new Vector2(1 / 2.2f, 1 / 2.2f));
            materials["facadeOchre"].SetColor("_BaseColor", new Color(.93f, .80f, .56f));
            materials["facadeCream"].SetColor("_BaseColor", new Color(.96f, .91f, .78f));
            materials["facadeSalmon"].SetColor("_BaseColor", new Color(.90f, .66f, .55f));
            materials["facadeWhite"].SetColor("_BaseColor", new Color(.95f, .95f, .92f));
            // Poly Haven ceramic_roof_01 (CC0): Spanish clay tiles, ~1.6 m per repeat.
            Add("roofTile", new Color(.95f, .82f, .75f), smooth: .1f, map: "ceramic_roof_01", tiling: Vector2.one, saved: "StreetRoof", normalScale: .6f);
            materials["roofTile"].SetTextureScale("_BaseMap", new Vector2(1 / 1.6f, 1 / 1.6f));
            // Poly Haven bark_brown_02 (CC0) for the plane trees; leaves are an original cut-out atlas.
            Add("streetBark", new Color(.80f, .76f, .72f), smooth: .05f, map: "bark_brown_02", tiling: Vector2.one, saved: "StreetBark", normalScale: .8f);
            materials["streetBark"].SetTextureScale("_BaseMap", new Vector2(1 / .9f, 1 / .9f));
            Add("streetLeaves", new Color(.88f, .95f, .78f), smooth: .06f, map: "street_leaves", tiling: Vector2.one, saved: "StreetLeaves");
            // Reflective glazing: dark tinted, high smoothness so it mirrors the sky without any transparency cost.
            Add("streetGlass", new Color(.20f, .30f, .37f), metallic: .20f, smooth: .90f);
            Add("windowFrame", new Color(.86f, .87f, .84f), smooth: .32f);
            Add("ironwork", new Color(.035f, .04f, .045f), metallic: .55f, smooth: .42f);
            Add("shutterGreen", new Color(.09f, .22f, .14f), smooth: .25f);
            Add("roomDark", new Color(.07f, .062f, .055f), smooth: .05f);
            Add("curtain", new Color(.84f, .80f, .70f), smooth: .04f);
            Add("binGreen", new Color(.05f, .20f, .11f), metallic: .35f, smooth: .35f);
            Add("soil", new Color(.20f, .14f, .09f), smooth: .02f);
            Add("roadSign", new Color(.04f, .18f, .52f), smooth: .3f);
            Add("carWhite", new Color(.88f, .89f, .90f), metallic: .55f, smooth: .72f);
            Add("carRed", new Color(.55f, .06f, .07f), metallic: .55f, smooth: .72f);
            Add("carSilver", new Color(.50f, .53f, .56f), metallic: .75f, smooth: .70f);
            Add("carBlue", new Color(.08f, .16f, .34f), metallic: .55f, smooth: .72f);
            Add("footballStand", new Color(.77f, .78f, .75f), smooth: .12f,
                map: "concrete_floor_02", tiling: Vector2.one, saved: "FootballStand");
            // Painted pitch markings are unlit: a 9 cm line is narrower than one lightmap texel and would sample the shade.
            Add("pitchLine", new Color(.84f, .87f, .84f), saved: "PitchLine");
            Add("shopInterior", Color.white, smooth: .1f, saved: "MallShopInterior");
            Add("navy", new Color(.055f, .10f, .14f), smooth: .13f);
            Add("blue", new Color(.19f, .34f, .39f), smooth: .22f);
            Add("rubber", new Color(.065f, .071f, .073f), smooth: .05f);
            Add("metal", new Color(.46f, .51f, .54f), metallic: .45f, smooth: .35f);
            Add("wood", new Color(.79f, .72f, .61f), smooth: .24f, map: "wood_floor", tiling: new Vector2(.5f, 1), saved: "SharedWood", normalScale: .22f);
            Add("displayStone", new Color(.84f, .82f, .75f), smooth: .2f, map: "concrete_floor_02", tiling: Vector2.one, saved: "DisplayStone", normalScale: .18f);
            Add("glass", new Color(.23f, .37f, .42f), metallic: .15f, smooth: .48f);
            Add("green", new Color(.14f, .28f, .12f), smooth: .04f);
            Add("grass", new Color(.54f, .95f, .55f), smooth: .03f,
                map: "pitch_turf", tiling: new Vector2(18, 26), saved: "FootballGrass");
            Add("grassStripe", new Color(.54f, .95f, .55f), smooth: .03f,
                map: "pitch_turf", tiling: new Vector2(15.5f, 2), saved: "FootballGrass");
            // Both the 36x52m pitch and its 31x4m cut strips repeat every two metres.
            // Keep the UV origin continuous where the two surfaces meet.
            materials["grassStripe"].SetTextureScale("_BaseMap", new Vector2(15.5f, 2));
            materials["grassStripe"].SetTextureOffset("_BaseMap", new Vector2(.25f, 0));
            materials["grassStripe"].SetColor("_BaseColor", new Color(.48f, .56f, .44f));
            // Licensed field models (Assets/ThirdParty/FieldModels) share these two photographs.
            Add("fieldBark", new Color(.78f, .76f, .72f), smooth: .05f, map: "poplar_bark", tiling: Vector2.one, saved: "FieldBark");
            Add("fieldFoliage", new Color(.80f, .86f, .74f), smooth: .08f, map: "poplar_leaves", tiling: Vector2.one, saved: "FieldFoliage");
            Add("mallFloor", Color.white, smooth: .55f,
                map: "terrazzo_tiles", tiling: new Vector2(7, 8), saved: "MallFloor");
            Add("accent", new Color(.60f, .15f, .13f), smooth: .17f);
            Add("safetyGreen", new Color(.025f, .38f, .13f), smooth: .15f);
            Add("lamp", new Color(.82f, .88f, .86f), emission: new Color(.32f, .36f, .34f));
            Add("ambulanceBlue", new Color(.04f, .18f, .95f), smooth: .3f, emission: new Color(.5f, 1.6f, 6f));
            // Corporate signage has its own token; clinical furniture and surfaces retain their existing palette.
            Add("brandNavy", EmergencyVR.UI.VitalBrand.Navy);
            // Gym-only finishes: the rubber photograph has four tiles per 2 m repeat.
            // Architectural surfaces stay neutral; warm wood and painted steel have distinct responses.
            Add("gymFloor", Color.white, smooth: .24f,
                map: "rubber_tiles", tiling: new Vector2(3.5f, 4), saved: "GymFloor", normalScale: .4f);
            Add("gymWall", new Color(.92f, .91f, .88f), smooth: .1f,
                map: "plastered_wall", tiling: new Vector2(3, 1.5f), saved: "GymWall", normalScale: .2f);
            Add("gymWood", new Color(.92f, .88f, .8f), smooth: .28f,
                map: "wood_floor", tiling: new Vector2(.5f, 1), saved: "GymWood", normalScale: .25f);
            Add("gymCeiling", new Color(.79f, .78f, .74f), smooth: .06f,
                map: "plastered_wall", tiling: new Vector2(3, 3), saved: "GymCeiling", normalScale: .12f);
            Add("gymTrim", new Color(.16f, .17f, .17f), smooth: .3f, saved: "GymTrim");
            Add("gymSteel", new Color(.63f, .65f, .65f), metallic: .92f, smooth: .43f, saved: "GymSteel");
            Add("gymUpholstery", new Color(.28f, .285f, .27f), smooth: .15f, saved: "GymUpholstery");
            Add("gymAccent", new Color(.45f, .32f, .16f), smooth: .18f, saved: "GymAccent");
            Add("ceilingLamp", new Color(.95f, .96f, .95f), emission: new Color(2.2f, 2.13f, 2.02f), saved: "CeilingLamp");
            Add("exterior", Color.white, saved: "ExteriorView");

            void Add(string name, Color color, float metallic = 0, float smooth = .12f, Color emission = default,
                string map = null, Vector2 tiling = default, string saved = null, float normalScale = 1)
            {
                // Saved assets keep their shader keywords in players; the runtime copy never edits the asset.
                var asset = saved == null ? null : Resources.Load<Material>("Visual/Materials/" + saved);
                if (asset != null) { materials.Add(name, new Material(asset) { name = "Vital environment / " + name }); return; }
                var shader = template == null ? Shader.Find("Universal Render Pipeline/Lit") : template.shader;
                var material = new Material(shader) { name = "Vital environment / " + name, enableInstancing = true };
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Metallic", metallic);
                material.SetFloat("_Smoothness", smooth);
                material.SetFloat("_BumpScale", normalScale);
                if (emission.maxColorComponent > 0)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", emission);
                }
                if (map != null)
                {
                    var albedo = Resources.Load<Texture2D>("Visual/Textures/" + map + "_color");
                    var normal = Resources.Load<Texture2D>("Visual/Textures/" + map + "_normal");
                    if (albedo != null)
                    {
                        material.SetTexture("_BaseMap", albedo);
                        material.SetTextureScale("_BaseMap", tiling);
                    }
                    if (normal != null)
                    {
                        material.SetTexture("_BumpMap", normal);
                        material.EnableKeyword("_NORMALMAP");
                    }
                }
                materials.Add(name, material);
            }
        }

        public void Dispose()
        {
            foreach (var material in materials.Values) if (material != null) Object.Destroy(material);
            materials.Clear();
        }
    }
}
