using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Rival driver for the arcade-car racer. Pure pursuit gives the curvature to the look-ahead point; the yaw rate
    /// that needs (v·k) divided by the speed-sensitive steering limit is the stick value. Brakes with a proper
    /// braking-distance check to the grip / steering-limited corner speed, drifts long corners (mapping the needed
    /// turn rate onto into/against-the-slide steering), dodges crates and jumps the log hurdles.
    /// </summary>
    public class AIDogInput : MonoBehaviour, IDogInputSource
    {
        public TrackPath track;
        [Tooltip("Preferred lateral offset from the racing line (m, + = right).")] public float lane;
        [Range(0, 1)] public float skill = 0.85f;
        public float driftCornerAngle = 65f;

        bool _drifting;
        float _wobbleSeed, _laneNow, _lastHop;

        void Awake() { _wobbleSeed = Random.value * 100f; _laneNow = lane; }

        /// <summary>Highest speed at which a corner of curvature k (1/m) can be held, by grip and by steering lock.</summary>
        float CornerSpeed(DogRacerController r, float k, bool drift)
        {
            k = Mathf.Max(1e-3f, k);
            float grip = drift ? r.driftGripG * 0.9f : r.GripNow(0f) * 0.95f;
            float vGrip = Mathf.Sqrt(grip * 9.81f / k);
            float vSteer = r.maxSpeed * 1.5f;
            if (!drift)
                for (int i = 0; i < 4; i++) vSteer = Mathf.Min(r.maxSpeed * 1.5f, r.SteerYawMax(vSteer) * 0.92f * Mathf.Deg2Rad / k);
            return Mathf.Min(vGrip, vSteer);
        }

        public DogInput Read(DogRacerController r)
        {
            var input = new DogInput { throttle = 1 };
            if (!track || track.Length <= 0) return input;
            float d = r.TrackDistance >= 0 ? r.TrackDistance : track.ClosestDistance(r.transform.position);
            float v = Mathf.Max(0, r.ForwardSpeed);

            // ---- lane choice: dodge obstacles in the next stretch, jump hurdles ----
            float laneTarget = lane + (Mathf.PerlinNoise(_wobbleSeed, Time.time * 0.2f) - 0.5f) * 2f * (1 - skill);
            float half = track.HalfWidth - 0.8f;
            if (track.obstacles != null)
                foreach (var ob in track.obstacles)
                {
                    float ahead = Mathf.Repeat(ob.distance - d, track.Length);
                    if (ahead > 22f) continue;
                    if (ob.hurdle)
                    {
                        float hopAt = 1.2f + v * 0.16f;
                        if (ahead < hopAt && ahead > 0.3f && Mathf.Abs(_laneNow - ob.lateral) < ob.radius + 0.4f && Time.time - _lastHop > 0.3f && r.Grounded)
                        {
                            input.jumpPressed = true; _lastHop = Time.time;
                        }
                        continue;
                    }
                    float clear = ob.radius + 1.0f;
                    if (Mathf.Abs(laneTarget - ob.lateral) < clear)
                    {
                        float side = Mathf.Abs(ob.lateral + clear) <= half ? 1f : -1f;
                        if (Mathf.Abs(ob.lateral - clear) <= half && laneTarget < ob.lateral) side = -1f;
                        laneTarget = ob.lateral + side * clear;
                    }
                }
            laneTarget = Mathf.Clamp(laneTarget, -half, half);
            _laneNow = Mathf.MoveTowards(_laneNow, laneTarget, Time.deltaTime * 3.5f);

            // ---- pure pursuit -> yaw rate -> stick ----
            float look = 3.5f + v * 0.38f;
            Vector3 tan = track.TangentAt(d + look);
            Vector3 target = track.PointAt(d + look) + Vector3.Cross(Vector3.up, tan).normalized * _laneNow;
            Vector3 to = target - r.transform.position; to.y = 0;
            float alpha = Vector3.SignedAngle(r.TravelForward, to, Vector3.up) * Mathf.Deg2Rad;
            float L = Mathf.Max(1f, to.magnitude);
            float kappa = 2f * Mathf.Sin(alpha) / L;                         // 1/m, + = right
            float yawReq = Mathf.Max(v, 2.5f) * kappa * Mathf.Rad2Deg;       // deg/s
            float steer = yawReq / Mathf.Max(1f, r.SteerYawMax(v));
            steer += (yawReq - r.YawRate) * 0.004f;                          // close the loop on the actual turn rate
            // far off line (pursuit curvature collapses when the target is far away): turn straight towards it
            if (Mathf.Abs(alpha) > 35f * Mathf.Deg2Rad || track.LateralOffset(r.transform.position, d) is var off && Mathf.Abs(off) > track.HalfWidth + 3f)
                steer = Mathf.Max(Mathf.Abs(steer), Mathf.Clamp01(Mathf.Abs(alpha) * Mathf.Rad2Deg / 25f)) * Mathf.Sign(alpha);
            input.steer = Mathf.Clamp(steer, -1, 1);

            // ---- corner speed with braking distance ----
            float corner = track.TurnAngle(d + 3f, 20f);
            float abs = Mathf.Abs(corner);
            float decel = r.brakeDecel * 0.85f;
            float allowed = float.MaxValue;
            for (int w = 0; w < 6; w++)
            {
                float s = w * Mathf.Max(3f, v * 0.3f);
                float ang = Mathf.Abs(track.TurnAngle(d + 3f + s, 20f));
                float kk = ang * Mathf.Deg2Rad / 20f;
                float vc = CornerSpeed(r, kk, _drifting || r.IsDrifting) * (0.9f + 0.12f * skill);
                allowed = Mathf.Min(allowed, Mathf.Sqrt(vc * vc + 2f * decel * s));
            }
            if (v > allowed + 0.6f) { input.throttle = 0f; input.brake = Mathf.Clamp01((v - allowed) / 2.5f); }
            else if (v > allowed - 0.4f) input.throttle = 0.15f;      // lift: also gains the lift-off grip
            // way off line (after a crash / off-track): slow down and turn on the spot like a dog would
            if (Mathf.Abs(alpha) > 50f * Mathf.Deg2Rad)
            {
                input.throttle = v < 3f ? 0.6f : 0f;
                if (v > 5f) input.brake = 1f;
            }

            // ---- drift the long corners ----
            float after = track.TurnAngle(d + 23f, 20f);
            bool sBend = Mathf.Abs(after) > 30f && Mathf.Sign(after) != Mathf.Sign(corner);
            if (!_drifting && r.OnTrack && !sBend && abs > driftCornerAngle && v > r.driftMinSpeed + 3f
                && Mathf.Sign(corner) == Mathf.Sign(input.steer) && Mathf.Abs(input.steer) > 0.3f && r.Grounded)
                _drifting = true;
            if (_drifting)
            {
                input.driftHeld = true;
                if (r.IsDrifting)
                {
                    // map the turn rate pursuit wants onto drift steering (into the slide = tighter)
                    float maxDriftYaw = Mathf.Rad2Deg * 9.81f * r.driftGripG / Mathf.Max(v, 4f);
                    float turn = Mathf.Abs(yawReq) / maxDriftYaw * Mathf.Sign(yawReq) * r.DriftDir;
                    input.steer = Mathf.Clamp((turn - 0.55f) / 0.45f, -1f, 1f) * r.DriftDir;
                    if (turn > 1.05f) { input.throttle = 0f; input.brake = Mathf.Max(input.brake, 0.6f); }
                    float exitAngle = Mathf.Abs(track.TurnAngle(d + 2f, 12f));
                    if (exitAngle < 18f || turn < 0.05f) _drifting = false;
                }
                else if (Mathf.Abs(input.steer) < 0.2f || v < r.driftMinSpeed) _drifting = false;
                if (!_drifting) input.driftHeld = false;
            }
            return input;
        }
    }
}
