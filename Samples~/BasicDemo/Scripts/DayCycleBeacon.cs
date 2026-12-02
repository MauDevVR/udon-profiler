using UdonSharp;
using UnityEngine;

namespace MauDevVR.UdonProfiler.Demo
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class DayCycleBeacon : UdonSharpBehaviour
    {
        public MauDevVR.UdonProfiler.UdonProfiler profiler;
        public int baseSampleId = 6;

        [Header("Ambient Beacon")]
        public Transform beaconTransform;
        public float spinDegreesPerSecond = 35f;
        public float bobAmplitude = 0.12f;
        public float bobSpeed = 1.6f;

        private Vector3 _basePosition;
        private bool _hasBasePosition;

        private void Start()
        {
            if (profiler != null)
            {
                profiler.RegisterSample(baseSampleId, "DayCycleBeacon.StepRotation");
            }

            if (beaconTransform != null)
            {
                _basePosition = beaconTransform.position;
                _hasBasePosition = true;
            }
        }

        private void Update()
        {
            if (beaconTransform == null) return;
            StepRotation();
        }

        private void StepRotation()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId);

            beaconTransform.Rotate(Vector3.up, spinDegreesPerSecond * Time.deltaTime, Space.Self);
            if (_hasBasePosition)
            {
                float offsetY = Mathf.Sin(Time.time * bobSpeed) * bobAmplitude;
                beaconTransform.position = new Vector3(_basePosition.x, _basePosition.y + offsetY, _basePosition.z);
            }

            if (profiler != null) profiler.EndSample(baseSampleId);
        }
    }
}
