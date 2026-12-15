using EmergencyVR.Desktop;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace EmergencyVR.UI
{
    /// <summary>Lectura de los mandos para la guia y el tutorial: el simulador del visor o los mandos reales.</summary>
    public static class GuideInput
    {
        public static bool TryHand(XROrigin origin, XRNode node, out Vector3 position)
        {
            if (QuestLookSimulation.TryGetControllerPose(node, out position, out _, out var tracked)) return tracked;
            position = default;
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (origin == null || !device.isValid || !device.TryGetFeatureValue(CommonUsages.devicePosition, out var local) ||
                !device.TryGetFeatureValue(CommonUsages.isTracked, out var isTracked) || !isTracked) return false;
            var frame = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : origin.transform;
            position = frame.TransformPoint(local);
            return true;
        }

        public static void TriggerGrip(XRNode node, out float trigger, out float grip)
        {
            if (QuestLookSimulation.TryGetGripTrigger(node, out grip, out trigger)) return;
            var device = InputDevices.GetDeviceAtXRNode(node);
            trigger = grip = 0;
            device.TryGetFeatureValue(CommonUsages.trigger, out trigger);
            device.TryGetFeatureValue(CommonUsages.grip, out grip);
        }
    }
}
