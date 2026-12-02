using UdonSharp;
using UnityEngine;

namespace MauDevVR.UdonProfiler.Demo
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class CrowdProximityScanner : UdonSharpBehaviour
    {
        public MauDevVR.UdonProfiler.UdonProfiler profiler;
        public int baseSampleId = 0;

        [Header("Crowd Simulation")]
        public Transform[] agents;
        public Vector3 arenaCenter = new Vector3(0f, 1.0f, 5.5f);
        public float arenaRadius = 3.5f;
        public float repulsionRadius = 1.15f;
        public float repulsionStrength = 4.5f;
        public float cohesionStrength = 0.65f;
        public float maxSpeed = 2.4f;
        public float damping = 0.94f;

        private Vector3[] _positions;
        private Vector3[] _velocities;
        private Vector3[] _forces;
        private int _count;
        private bool _ready;

        private void Start()
        {
            if (profiler != null)
            {
                profiler.RegisterSample(baseSampleId + 0, "CrowdProximityScanner.SimulateCrowdStep");
                profiler.RegisterSample(baseSampleId + 1, "CrowdProximityScanner.ComputePairwiseRepulsion");
                profiler.RegisterSample(baseSampleId + 2, "CrowdProximityScanner.ApplyAgentTransforms");
            }

            if (agents == null || agents.Length == 0) return;

            _count = agents.Length;
            _positions = new Vector3[_count];
            _velocities = new Vector3[_count];
            _forces = new Vector3[_count];

            for (int i = 0; i < _count; i++)
            {
                if (agents[i] != null)
                {
                    _positions[i] = agents[i].position;
                }
                else
                {
                    _positions[i] = arenaCenter;
                }

                float angle = i * 0.785398f;
                _velocities[i] = new Vector3(Mathf.Cos(angle) * 0.8f, 0f, Mathf.Sin(angle) * 0.8f);
            }

            _ready = true;
        }

        private void Update()
        {
            if (!_ready) return;
            SimulateCrowdStep();
        }

        private void SimulateCrowdStep()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 0);

            ComputePairwiseRepulsion();
            ApplyAgentTransforms();

            if (profiler != null) profiler.EndSample(baseSampleId + 0);
        }

        private void ComputePairwiseRepulsion()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 1);

            float repRadSq = repulsionRadius * repulsionRadius;
            float cx = arenaCenter.x;
            float cy = arenaCenter.y;
            float cz = arenaCenter.z;

            for (int i = 0; i < _count; i++)
            {
                Vector3 pi = _positions[i];
                float fx = 0f;
                float fy = 0f;
                float fz = 0f;

                for (int j = 0; j < _count; j++)
                {
                    if (i == j) continue;

                    Vector3 pj = _positions[j];
                    float dx = pi.x - pj.x;
                    float dy = pi.y - pj.y;
                    float dz = pi.z - pj.z;
                    float distSq = dx * dx + dy * dy + dz * dz;

                    if (distSq < repRadSq && distSq > 0.0001f)
                    {
                        float dist = Mathf.Sqrt(distSq);
                        float push = (1.0f - (dist / repulsionRadius)) * repulsionStrength / dist;
                        fx += dx * push;
                        fy += dy * push * 0.25f;
                        fz += dz * push;
                    }
                    else if (distSq > 0.0001f)
                    {
                        float invDist = 1.0f / Mathf.Sqrt(distSq);
                        fx -= dx * invDist * (cohesionStrength * 0.04f);
                        fz -= dz * invDist * (cohesionStrength * 0.04f);
                    }
                }

                float toCenterX = cx - pi.x;
                float toCenterY = cy - pi.y;
                float toCenterZ = cz - pi.z;
                float centerDist = Mathf.Sqrt(toCenterX * toCenterX + toCenterZ * toCenterZ);
                if (centerDist > arenaRadius)
                {
                    float pull = (centerDist - arenaRadius) * 3.0f / centerDist;
                    fx += toCenterX * pull;
                    fz += toCenterZ * pull;
                }
                fy += toCenterY * 2.5f;

                _forces[i] = new Vector3(fx, fy, fz);
            }

            if (profiler != null) profiler.EndSample(baseSampleId + 1);
        }

        private void ApplyAgentTransforms()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 2);

            float dt = Time.deltaTime;
            if (dt > 0.05f) dt = 0.05f;
            float maxSpdSq = maxSpeed * maxSpeed;

            for (int i = 0; i < _count; i++)
            {
                Vector3 vel = (_velocities[i] + _forces[i] * dt) * damping;
                float spdSq = vel.x * vel.x + vel.y * vel.y + vel.z * vel.z;
                if (spdSq > maxSpdSq)
                {
                    float scale = maxSpeed / Mathf.Sqrt(spdSq);
                    vel = new Vector3(vel.x * scale, vel.y * scale, vel.z * scale);
                }

                Vector3 pos = _positions[i] + vel * dt;
                _velocities[i] = vel;
                _positions[i] = pos;

                Transform tr = agents[i];
                if (tr != null)
                {
                    tr.position = pos;
                    if (spdSq > 0.01f)
                    {
                        Vector3 flatDir = new Vector3(vel.x, 0f, vel.z);
                        if (flatDir.sqrMagnitude > 0.001f)
                        {
                            tr.rotation = Quaternion.Slerp(tr.rotation, Quaternion.LookRotation(flatDir, Vector3.up), dt * 8f);
                        }
                    }
                }
            }

            if (profiler != null) profiler.EndSample(baseSampleId + 2);
        }
    }
}
