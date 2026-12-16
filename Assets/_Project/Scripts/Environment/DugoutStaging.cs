using UnityEngine;

namespace EmergencyVR.Environment
{
    /// <summary>
    /// Daniel's football case (the seated "dizziness" case, V2 engine) builds its own seat at a fixed world point,
    /// (.60, 0, .48) facing -Z, which would put him on a bench in the middle of the pitch. Rather than move the case, the
    /// football environment is turned 90 degrees and shifted so that the centre seat of the substitutes' dugout (touchline,
    /// local (-16.5, 0, 5), facing the pitch along +X) coincides with that point. The patient is then seated in the dugout
    /// and lies down on the grass in front of it, towards the pitch. Every other football case keeps the environment as it was.
    /// Anything placed by the code in world coordinates for the football module goes through <see cref="Point"/> /
    /// <see cref="Rotation"/>, which are the identity when the environment is not turned.
    /// </summary>
    public static class DugoutStaging
    {
        /// <summary>The Case01PatientPresentation seat origin (kept in sync by hand: it is private there).</summary>
        public static readonly Vector3 CaseOrigin = new Vector3(.60f, 0, .48f);
        /// <summary>Centre seat of the dugout, in football module coordinates (see EnvironmentModuleBuilder "Team bench").</summary>
        public static readonly Vector3 DugoutSeat = new Vector3(-16.5f, 0, 5f);
        static readonly Quaternion Turn = Quaternion.Euler(0, 90, 0);

        static Transform root;
        static bool staged;

        public static bool IsStaged => staged && Root != null && Root.rotation == Turn;

        static Transform Root
        {
            get
            {
                if (root == null) { var found = GameObject.Find("Environment_football"); root = found == null ? null : found.transform; }
                return root;
            }
        }

        /// <summary>The case that sits Daniel in the dugout: football and the V2 clinical engine (his case only).</summary>
        public static bool Wants(EmergencyVR.Medical.MedicalScenarioDefinition definition) =>
            definition != null && definition.environment == "football" && definition.clinicalV2 != null;

        /// <summary>Turns or restores the football environment for the given case. Returns true when it changed.</summary>
        public static bool Apply(EmergencyVR.Medical.MedicalScenarioDefinition definition)
        {
            bool want = Wants(definition);
            var r = Root;
            if (r == null) return false;
            if (want == staged && (!want || r.rotation == Turn)) return false;
            if (want) r.SetPositionAndRotation(CaseOrigin - Turn * DugoutSeat, Turn);
            else r.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            staged = want;
            return true;
        }

        /// <summary>Football module coordinates to world coordinates.</summary>
        public static Vector3 Point(Vector3 local) => IsStaged ? Root.TransformPoint(local) : local;
        public static Quaternion Rotation(Quaternion local) => IsStaged ? Root.rotation * local : local;
    }
}
