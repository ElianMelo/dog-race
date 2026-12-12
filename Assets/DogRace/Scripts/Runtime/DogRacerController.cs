using System;
using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Kinematic racer with retro ARCADE-CAR controls (Need for Speed Most Wanted / Simpsons Hit &amp; Run feel),
    /// played by a galloping dog.
    ///
    ///  * Steering sets a YAW RATE directly: instant, speed-sensitive (sharp at low speed, calmer at top speed) and
    ///    "glued to the track". Grip caps it; easing off the throttle adds grip so you can lift to turn in.
    ///  * The body LEAN is the visual consequence of cornering (lean = atan(v·w/g)), not the steering input.
    ///  * Drift (own button): the slide starts the moment you hold it and steer - no hop, no charge. Steering and
    ///    throttle set the angle and the line; let go and the hind paws hook up and drive out where the nose points.
    ///  * Handbrake (own button): paws planted - rear grip drops for tight handbrake turns, its braking fades as the
    ///    slide develops so you don't lose all your speed; under walking pace it simply stops the dog hard.
    ///  * Decelerate (own button): gentle brake; keep holding at a standstill and the dog walks backwards (reverse).
    ///  * Jump (own button): a leap that clears log hurdles; tap it just after a ramp lip for a bigger, pre-loaded jump.
    ///  * Real air off crests, ramps and jump pads; launch wheelie from a standstill; slopes add/subtract speed.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class DogRacerController : MonoBehaviour
    {
        [Header("Speed")]
        public float maxSpeed = 17f;
        public float acceleration = 9f;
        [Tooltip("Decelerate button: a gentle brake (m/s²).")] public float brakeDecel = 10f;
        public float coastDrag = 1.6f;
        public float reverseMaxSpeed = 4.5f;
        [Tooltip("Turn-rate scale while backing up.")] public float reverseSteer = 0.6f;
        public float reverseAccel = 6f;
        [Tooltip("Seconds the decelerate button must be held at a standstill before the dog starts backing up.")]
        public float reverseDelay = 0.2f;
        [Tooltip("Speed lost going uphill / gained downhill, as a fraction of g along the slope.")]
        public float slopeGravity = 0.55f;
        [Tooltip("AI skill / handicap multiplier on top speed.")] public float speedMultiplier = 1f;

        [Header("Steering (arcade car)")]
        [Tooltip("Turn rate (deg/s) when standing still - a dog can spin on the spot.")] public float pivotYaw = 150f;
        [Tooltip("Turn rate (deg/s) at steerSpeedLow.")] public float steerYawLow = 125f;
        [Tooltip("Turn rate (deg/s) at top speed (speed-sensitive steering).")] public float steerYawHigh = 64f;
        public float steerSpeedLow = 5f;
        [Tooltip("How fast the turn rate reaches the request (1/s). High = snappy arcade response.")]
        public float yawResponse = 12f;
        public float steerSmoothing = 9f;
        [Tooltip("Lateral grip in g on the track surface (arcade: well above a real dog).")] public float gripG = 1.55f;
        public float offTrackGripG = 1.1f;
        [Tooltip("Extra grip while off the throttle (weight on the front): lift to turn in.")] public float liftOffGrip = 0.15f;
        public float airYawRate = 40f;

        [Header("Body lean (result of cornering)")]
        public float maxLean = 40f;
        public float leanFrequency = 3.2f;
        [Range(0.2f, 1.5f)] public float leanDamping = 0.75f;

        [Header("Drift (starts on press, builds while held)")]
        public float driftMinSpeed = 6f;
        [Tooltip("Slide angle the moment you press drift - a gentle kick-out, not a snap sideways.")] public float driftEntrySlip = 15f;
        [Tooltip("Settled slide angle with neutral steering, reached after driftBuildTime of holding.")] public float driftSlip = 32f;
        [Tooltip("Hard cap on the slide angle.")] public float driftMaxSlip = 45f;
        [Tooltip("Seconds of holding for the slide to build from the entry angle to its full angle.")] public float driftBuildTime = 0.8f;
        [Tooltip("Steering into / against the slide widens / narrows the angle by this much.")] public float driftSlipRange = 10f;
        [Tooltip("Throttle adds this much angle (power-over).")] public float driftThrottleSlip = 5f;
        [Tooltip("Lateral grip while sliding (sets how tight a drift can go).")] public float driftGripG = 2.0f;
        public float driftScrub = 0.9f;
        [Range(0, 1)] public float driftHook = 0.6f;

        [Header("Handbrake")]
        public float handbrakeDecel = 18f;
        [Tooltip("Under this speed the handbrake only stops the dog.")] public float handbrakeMinSpeed = 5f;
        public float handbrakeSlip = 60f;
        public float handbrakeYawMul = 1.8f;
        public float handbrakeGripG = 2.6f;
        [Range(0, 1)] public float handbrakeHook = 0.5f;

        [Header("Boost (speed pads)")]
        public float[] boostDurations = { 0.6f, 1.15f, 1.8f };
        public float[] boostBonus = { 0.2f, 0.3f, 0.4f };

        [Header("Air")]
        public float gravity = 22f;
        [Tooltip("Jump: ~0.65 m apex, enough to clear log hurdles.")] public float jumpVelocity = 5.4f;
        public float stepUp = 0.45f;
        public float stepDown = 0.3f;
        public float preloadWindow = 0.18f;
        public float preloadBonus = 2.6f;

        [Header("Surface")]
        public TrackPath track;
        public float offTrackSpeedMul = 0.78f;

        [Header("Collision")]
        public float bodyRadius = 0.35f;
        public float restitution = 0.35f;

        public IDogInputSource InputSource { get; set; }
        public DogInput LastInput { get; private set; }

        // ----- outputs -----
        public Vector3 Velocity => TravelForward * _speed + _push + Vector3.up * _vY;
        public float Heading => _travelYaw + _slip;
        public float TravelYaw => _travelYaw;
        public Vector3 Forward => Quaternion.Euler(0, Heading, 0) * Vector3.forward;
        public Vector3 TravelForward => Quaternion.Euler(0, _travelYaw, 0) * Vector3.forward;
        /// <summary>Signed speed along the facing direction (negative = walking backwards).</summary>
        public float ForwardSpeed => _speed;
        public float Speed01 => Mathf.Clamp01(_speed / maxSpeed);
        public float YawRate { get; private set; }               // deg/s, + = right
        public float Turn01 { get; private set; }                // -1..1
        /// <summary>Body roll, degrees, + = leaning LEFT.</summary>
        public float Lean => -_lean;
        public float LeanRate => -_leanVel;
        public float SlipAngle => _slip;                         // + = body yawed right of travel
        public float Wheelie => Mathf.Clamp01(_wheelie.value);
        public float AirPitch { get; private set; }              // nose-up deg while airborne
        public float ForwardAccel { get; private set; }
        public bool Grounded { get; private set; } = true;
        public float AirTime { get; private set; }
        public float GroundHeight { get; private set; }
        public bool OnTrack { get; private set; } = true;
        public bool IsDrifting => DriftDir != 0;
        public int DriftDir { get; private set; }
        /// <summary>Handbrake turn in progress (rear stepped out), -1 / +1 = turning left / right.</summary>
        public int HandbrakeDir { get; private set; }
        public bool IsHandbraking { get; private set; }
        /// <summary>Any sideways slide (drift or handbrake turn) - drives the slide pose, spray and skid trails.</summary>
        public bool IsSliding => DriftDir != 0 || HandbrakeDir != 0;
        public int SlideDir => DriftDir != 0 ? DriftDir : HandbrakeDir;
        /// <summary>0-3 from the slide angle: drives spark colour / amount (replaces the old mini-turbo tiers).</summary>
        public int SlideIntensity => !IsSliding ? 0 : Mathf.Abs(_slip) > 42f ? 3 : Mathf.Abs(_slip) > 32f ? 2 : Mathf.Abs(_slip) > 20f ? 1 : 0;
        /// <summary>0..1, how far the current drift has built towards its full angle.</summary>
        public float DriftBuild { get; private set; }
        public bool IsReversing => _speed < -0.3f;
        public bool IsBoosting => _boostTimer > 0;
        public int BoostTier { get; private set; }
        public bool Skidding { get; private set; }
        public bool Scrabbling { get; private set; }              // asking for more grip than there is
        public float TrackDistance { get; private set; } = -1;
        public float TrackLateral { get; private set; }
        public bool CanJump => Grounded;
        public bool Frozen { get; set; }

        public event Action OnHop;                    // jump
        public event Action OnTakeoff;
        public event Action<float> OnLand;            // impact speed
        public event Action<int> OnDriftStart;        // dir (drift or handbrake turn)
        public event Action<int> OnBoost;             // tier (speed pads)
        public event Action<Vector3, float> OnBump;   // point, strength
        public event Action<TrackPad.Kind> OnPad;

        float _speed, _travelYaw, _slip, _slipVel, _yawRate;
        float _lean, _leanVel, _steerSm;
        float _vY, _groundVY;
        Vector3 _push;
        Spring _wheelie;
        float _boostTimer, _boostBonusNow, _stoppedHeld, _driftTime;
        float _prevSpeed, _sinceTakeoff = 99f;
        bool _rampTakeoff;
        readonly RaycastHit[] _hits = new RaycastHit[32];

        void Awake()
        {
            _travelYaw = transform.eulerAngles.y;
            InputSource ??= GetComponent<IDogInputSource>();
            SnapToGround();
        }

        public void Teleport(Vector3 pos, float heading)
        {
            transform.position = pos;
            _travelYaw = heading; _slip = 0; _slipVel = 0; _yawRate = 0;
            _speed = 0; _vY = 0; _push = Vector3.zero;
            _lean = _leanVel = 0;
            DriftDir = 0; HandbrakeDir = 0; _boostTimer = 0;
            transform.rotation = Quaternion.Euler(0, heading, 0);
            TrackDistance = -1;
            SnapToGround();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            dt = Mathf.Min(dt, 0.05f);
            var input = InputSource != null && !Frozen ? InputSource.Read(this) : default;
            LastInput = input;
            Step(input, dt);
        }

        /// <summary>Steering turn rate (deg/s) available at a given speed - speed-sensitive arcade steering.</summary>
        public float SteerYawMax(float speed)
        {
            float v = Mathf.Abs(speed);
            if (v < steerSpeedLow) return Mathf.Lerp(pivotYaw, steerYawLow, v / steerSpeedLow);
            return Mathf.Lerp(steerYawLow, steerYawHigh, (v - steerSpeedLow) / Mathf.Max(1f, maxSpeed - steerSpeedLow));
        }

        /// <summary>Lateral grip (g) on the current surface.</summary>
        public float GripNow(float throttle) => (OnTrack ? gripG : offTrackGripG) * (1f + (throttle < 0.1f ? liftOffGrip : 0f));

        void Step(DogInput input, float dt)
        {
            UpdateTrack();
            if (!Frozen) TrackPad.Process(this);

            _steerSm = Mathf.MoveTowards(_steerSm, input.steer, steerSmoothing * dt);
            float steer = _steerSm;

            // ---------------- boost bookkeeping (speed pads) ----------------
            if (_boostTimer > 0) { _boostTimer -= dt; if (_boostTimer <= 0) BoostTier = 0; }
            float bonusTarget = _boostTimer > 0 ? boostBonus[Mathf.Clamp(BoostTier - 1, 0, 2)] : 0;
            _boostBonusNow = Mathf.MoveTowards(_boostBonusNow, bonusTarget, dt * (_boostTimer > 0 ? 4f : 0.7f));
            float top = maxSpeed * speedMultiplier * (OnTrack ? 1 : offTrackSpeedMul) * (1 + _boostBonusNow);

            float v = Mathf.Abs(_speed);
            float yawTarget;
            float slipTarget = 0;
            float yawResp = yawResponse;
            Skidding = false;
            Scrabbling = false;
            IsHandbraking = false;

            if (Grounded)
            {
                // ================= steering: direct yaw rate, speed-sensitive, grip-limited =================
                float reverseSign = _speed < -0.5f ? -reverseSteer : 1f;     // backing up: the nose swings the other way, like a car
                yawTarget = steer * SteerYawMax(v) * reverseSign;
                float gripYaw = Mathf.Rad2Deg * 9.81f * GripNow(input.throttle) / Mathf.Max(v, 1f);
                if (Mathf.Abs(yawTarget) > gripYaw)
                {
                    Scrabbling = v > 6f && !IsSliding;
                    _speed -= Mathf.Sign(_speed) * (Mathf.Abs(yawTarget) - gripYaw) / gripYaw * 2.5f * dt;   // understeer scrub
                    yawTarget = Mathf.Sign(yawTarget) * gripYaw;
                }

                // ================= drift: starts the moment you hold it and steer =================
                if (!IsDrifting && input.driftHeld && !input.handbrake && _speed > driftMinSpeed)
                {
                    int dir = Mathf.Abs(input.steer) > 0.2f ? (int)Mathf.Sign(input.steer)
                            : Mathf.Abs(_yawRate) > 15f ? (int)Mathf.Sign(_yawRate) : 0;
                    if (dir != 0) StartSlide(dir, false);
                }
                if (IsDrifting)
                {
                    if (!input.driftHeld || input.handbrake || _speed < driftMinSpeed * 0.7f) EndSlide(input.handbrake ? 0f : driftHook);
                    else
                    {
                        // steering into the slide tightens the line, counter-steering opens it; throttle adds angle
                        // the slide builds while held: small kick-out on press, full angle (<= 45°) after driftBuildTime
                        _driftTime += dt;
                        float build = Mathf.SmoothStep(0f, 1f, _driftTime / Mathf.Max(0.05f, driftBuildTime));
                        DriftBuild = build;
                        float into = steer * DriftDir;
                        float turn = Mathf.Clamp(0.55f + 0.45f * into, 0.12f, 1f);
                        float driftYaw = DriftDir * turn * Mathf.Rad2Deg * 9.81f * driftGripG * (OnTrack ? 1f : 0.8f) / Mathf.Max(v, 4f);
                        yawTarget = Mathf.Lerp(yawTarget, driftYaw, Mathf.Lerp(0.35f, 1f, build));
                        float fullSlip = Mathf.Clamp(driftSlip + into * driftSlipRange + input.throttle * driftThrottleSlip, 10f, driftMaxSlip);
                        slipTarget = DriftDir * Mathf.Lerp(Mathf.Min(driftEntrySlip, fullSlip), fullSlip, build);
                        _speed -= driftScrub * dt;
                        yawResp = yawResponse * 0.8f;
                    }
                }

                // ================= handbrake: hard stop / handbrake turn =================
                if (input.handbrake)
                {
                    IsHandbraking = true;
                    if (v < handbrakeMinSpeed)
                    {
                        _speed = Mathf.MoveTowards(_speed, 0, handbrakeDecel * 1.3f * dt);
                        Skidding = v > 1f;
                        if (HandbrakeDir != 0) EndSlide(handbrakeHook);
                    }
                    else
                    {
                        int dir = Mathf.Abs(input.steer) > 0.15f ? (int)Mathf.Sign(input.steer) : HandbrakeDir;
                        if (dir != 0 && HandbrakeDir == 0) StartSlide(dir, true);
                        if (HandbrakeDir != 0)
                        {
                            // rear grip gone: the hindquarters swing out and the dog pivots around its front paws
                            float want = Mathf.Max(0.35f, Mathf.Abs(steer)) * HandbrakeDir;
                            float hbYaw = Mathf.Rad2Deg * 9.81f * handbrakeGripG / Mathf.Max(v, 3f);
                            yawTarget = Mathf.Clamp(want * SteerYawMax(v) * handbrakeYawMul, -hbYaw, hbYaw);
                            slipTarget = HandbrakeDir * handbrakeSlip * Mathf.Max(0.5f, Mathf.Abs(steer));
                            yawResp = yawResponse * 1.3f;
                        }
                        // braking fades once the slide is established, so a handbrake turn doesn't kill the run
                        float slide = Mathf.Clamp01(Mathf.Abs(_slip) / handbrakeSlip);
                        _speed = Mathf.MoveTowards(_speed, 0, handbrakeDecel * (1f - 0.6f * slide) * dt);
                        Skidding = true;
                    }
                    _boostTimer = 0f;
                }
                else if (HandbrakeDir != 0) EndSlide(handbrakeHook);

                // ================= throttle / decelerate / reverse =================
                if (!input.handbrake)
                {
                    if (input.throttle > 0.01f)
                    {
                        if (_speed < -0.05f) _speed = Mathf.MoveTowards(_speed, 0, brakeDecel * 1.5f * dt);   // stop backing up first
                        else if (_speed < top)
                            _speed += acceleration * input.throttle * (1.25f - Mathf.Pow(Mathf.Clamp01(_speed / top), 2.2f)) * dt;
                    }
                    if (_speed > top) _speed = Mathf.MoveTowards(_speed, top, 5f * dt);

                    if (input.brake > 0.01f)
                    {
                        _boostTimer = 0f;
                        if (_speed > 0.4f) { _speed = Mathf.MoveTowards(_speed, 0, brakeDecel * input.brake * dt); _stoppedHeld = 0; }
                        else if (input.throttle < 0.1f)
                        {
                            // held at a standstill: after a beat the dog starts backing up
                            _stoppedHeld += dt;
                            if (_stoppedHeld > reverseDelay || _speed < -0.05f)
                                _speed = Mathf.MoveTowards(_speed, -reverseMaxSpeed, reverseAccel * input.brake * dt);
                        }
                    }
                    else _stoppedHeld = 0;

                    if (input.throttle <= 0.01f && input.brake <= 0.01f) _speed = Mathf.MoveTowards(_speed, 0, coastDrag * dt);
                }
                if (_boostTimer > 0) _speed = Mathf.Max(_speed, Mathf.Min(top, _speed + 9f * dt));
                if (track) _speed -= 9.81f * slopeGravity * track.SlopeAt(TrackDistance) * Vector3.Dot(TravelForward, track.TangentAt(TrackDistance)) * dt;
                _speed = Mathf.Max(_speed, -reverseMaxSpeed);

                // launch wheelie: full throttle from low speed rears the dog up on its hind legs
                float wheelieTarget = input.throttle > 0.8f && !IsSliding && _speed >= 0f && _speed < 7f ? 1f - _speed / 7f : 0f;
                _wheelie.Step(wheelieTarget, 2.2f, 0.55f, dt);

                // ================= jump (own button) =================
                if (input.jumpPressed)
                {
                    Grounded = false;
                    _vY = jumpVelocity;
                    AirTime = 0;
                    _rampTakeoff = false;
                    _sinceTakeoff = 0;
                    OnHop?.Invoke();
                }
            }
            else
            {
                yawTarget = steer * airYawRate;
                if (IsSliding) slipTarget = _slip;                // hold the slide angle through the air
                _wheelie.Step(0, 2f, 0.6f, dt);
                // pre-load: tap jump just after leaving a ramp lip for extra air
                if (input.jumpPressed && _sinceTakeoff < preloadWindow && _rampTakeoff)
                {
                    _vY += preloadBonus;
                    _rampTakeoff = false;
                    OnHop?.Invoke();
                }
            }

            // turn rate eases to the request quickly (arcade snap, but no single-frame jerk)
            _yawRate = Mathf.Lerp(_yawRate, yawTarget, 1f - Mathf.Exp(-yawResp * dt));

            // slip spring (body yaw relative to travel)
            float sw = 2f * Mathf.PI * (IsSliding ? 3.0f : 4.0f);
            _slipVel += (sw * sw * (slipTarget - _slip) - 2f * 0.75f * sw * _slipVel) * dt;
            _slip += _slipVel * dt;

            // body lean = balanced-turn angle for the turn we're actually making (visual, bike-like bank)
            float leanTarget = Mathf.Atan(Mathf.Max(0f, _speed) * _yawRate * Mathf.Deg2Rad / 9.81f) * Mathf.Rad2Deg;
            if (HandbrakeDir != 0) leanTarget = SlideDir * maxLean * 0.75f + steer * 6f;
            else if (IsDrifting) leanTarget = Mathf.Lerp(leanTarget, DriftDir * maxLean * 0.75f + steer * 6f, Mathf.Lerp(0.4f, 1f, DriftBuild));
            leanTarget = Mathf.Clamp(leanTarget, -maxLean, maxLean);
            if (!Grounded) leanTarget *= 0.35f;
            float w = 2f * Mathf.PI * leanFrequency;
            _leanVel += (w * w * (leanTarget - _lean) - 2f * leanDamping * w * _leanVel) * dt;
            _lean = Mathf.Clamp(_lean + _leanVel * dt, -60f, 60f);

            _travelYaw += _yawRate * dt;
            _push = Vector3.MoveTowards(_push, Vector3.zero, 8f * dt);
            Move(dt);

            // ---------------- outputs ----------------
            ForwardAccel = Mathf.Lerp(ForwardAccel, (_speed - _prevSpeed) / dt, 1 - Mathf.Exp(-10 * dt));
            _prevSpeed = _speed;
            YawRate = _yawRate;
            Turn01 = Mathf.Clamp(_yawRate / 70f, -1, 1);
            AirPitch = Grounded ? 0 : Mathf.Clamp(Mathf.Atan2(_vY, Mathf.Max(4f, _speed)) * Mathf.Rad2Deg, -35f, 30f);
            transform.rotation = Quaternion.Euler(0, Heading, 0);
        }

        void StartSlide(int dir, bool handbrake)
        {
            if (handbrake) { HandbrakeDir = dir; if (IsDrifting) DriftDir = 0; }
            else DriftDir = dir;
            if (handbrake)
            {
                // handbrake: rear lets go at once
                _slip += dir * handbrakeSlip * 0.2f;
                _slipVel += dir * 160f;
                _leanVel += dir * 60f;
            }
            else
            {
                // drift: a small immediate kick-out so the press reads, the angle then builds while held
                _driftTime = 0f; DriftBuild = 0f;
                _slipVel += dir * 70f;
                _leanVel += dir * 25f;
            }
            OnDriftStart?.Invoke(dir);
        }

        /// <summary>End any slide. The hind paws hook up and drive the dog where its NOSE points (into the corner):
        /// a share of the slip angle is handed to the travel direction; heading stays continuous.</summary>
        void EndSlide(float hook)
        {
            DriftDir = 0;
            HandbrakeDir = 0;
            float h = _slip * hook;
            _travelYaw += h;
            _slip -= h;
            _slipVel *= 0.3f;
        }

        void StartBoost(int tier, float duration, float kick)
        {
            BoostTier = Mathf.Max(BoostTier, tier);
            _boostTimer = Mathf.Max(_boostTimer, duration);
            _speed = Mathf.Max(_speed, 0f) + kick;
            if (tier >= 3 && Grounded) _wheelie.velocity += 4f;
            OnBoost?.Invoke(tier);
        }

        /// <summary>Speed pad.</summary>
        public void PadBoost(int tier, Vector3 padForward)
        {
            StartBoost(tier, boostDurations[Mathf.Clamp(tier - 1, 0, 2)], 2f);
            OnPad?.Invoke(TrackPad.Kind.Speed);
        }

        /// <summary>Jump pad: guaranteed launch so slow racers still clear the gap.</summary>
        public void PadLaunch(float up, float minExitSpeed, Vector3 padForward)
        {
            Grounded = false;
            _vY = Mathf.Max(_vY, up);
            _speed = Mathf.Max(_speed, minExitSpeed);
            // align travel a little with the pad so you don't launch sideways off the edge
            float padYaw = Quaternion.LookRotation(new Vector3(padForward.x, 0, padForward.z)).eulerAngles.y;
            _travelYaw = Mathf.LerpAngle(_travelYaw, padYaw, 0.5f);
            if (IsSliding) EndSlide(0.3f);
            AirTime = 0; _sinceTakeoff = 0; _rampTakeoff = true;
            OnPad?.Invoke(TrackPad.Kind.Jump);
            OnTakeoff?.Invoke();
        }

        void Move(float dt)
        {
            Vector3 pos = transform.position;
            Vector3 flat = TravelForward * _speed + _push;
            float d = flat.magnitude * dt;
            if (d > 1e-4f)
            {
                Vector3 dir = flat.normalized;
                if (Physics.SphereCast(pos + Vector3.up * (bodyRadius + 0.15f), bodyRadius, dir, out var hit, d + 0.05f, ~0, QueryTriggerInteraction.Ignore)
                    && hit.normal.y < 0.6f && !hit.transform.IsChildOf(transform))
                {
                    Vector3 n = new Vector3(hit.normal.x, 0, hit.normal.z).normalized;
                    float into = -Vector3.Dot(flat, n);
                    if (into > 0)
                    {
                        Vector3 refl = (flat + n * into * (1 + restitution)) * 0.72f;
                        if (_speed < 0f) _speed = 0f;                 // backed into it: just stop
                        else
                        {
                            if (refl.sqrMagnitude > 0.04f) _travelYaw = Quaternion.LookRotation(refl).eulerAngles.y;
                            _speed = refl.magnitude;
                        }
                        _push = Vector3.zero;
                        float s = Mathf.Clamp01(into / maxSpeed);
                        _leanVel += Vector3.Dot(n, Quaternion.Euler(0, Heading, 0) * Vector3.right) * 220f * s; // tank-slapper wobble
                        _slipVel += UnityEngine.Random.Range(-1f, 1f) * 200f * s;
                        if (IsSliding) { DriftDir = 0; HandbrakeDir = 0; }
                        OnBump?.Invoke(hit.point, s);
                    }
                    pos += n * 0.02f;
                    flat = TravelForward * _speed;
                }
                pos += flat * dt;
            }

            _sinceTakeoff += dt;
            if (Grounded)
            {
                // Ballistic test: if the ground drops away faster than gravity can pull us down (ramp lip, crest,
                // cliff), we leave it with the vertical speed we had - crests launch you at speed, like a bike.
                bool found = SampleGround(pos, stepUp, out float g);
                float ballistic = pos.y + _groundVY * dt - 0.5f * gravity * dt * dt;
                if (found && g >= ballistic - 0.015f)
                {
                    // only real slopes feed the take-off speed; a ledge (kerb, tyre, step) is climbed without
                    // turning its height into a launch (else a 0.3 m step at speed throws you like a ramp)
                    float dy = g - pos.y;
                    bool step = Mathf.Abs(dy) > Mathf.Max(0.05f, _speed * dt * 0.5f);
                    if (!step) _groundVY = Mathf.Lerp(_groundVY, dy / dt, 1 - Mathf.Exp(-40f * dt));
                    pos.y = g;
                    GroundHeight = g;
                }
                else
                {
                    Grounded = false;
                    _vY = _groundVY;
                    _rampTakeoff = _groundVY > 1.2f;
                    AirTime = 0;
                    _sinceTakeoff = 0;
                    _takeoffSent = false;
                    if (IsSliding && _vY > 2f) EndSlide(0.3f);
                }
            }
            else
            {
                AirTime += dt;
                if (!_takeoffSent && AirTime > 0.1f) { _takeoffSent = true; OnTakeoff?.Invoke(); }
                _vY -= gravity * dt;
                pos.y += _vY * dt;
                if (SampleGround(pos, Mathf.Max(0.25f, -_vY * dt + 0.1f), out float g))
                {
                    GroundHeight = g;
                    if (_vY <= 0 && pos.y <= g + 0.01f) { pos.y = g; Land(); }
                }
            }
            transform.position = pos;
        }

        bool _takeoffSent;

        /// <summary>True once properly airborne (filters the micro-hops over bumps and kerbs).</summary>
        public bool AirborneVisual => !Grounded && AirTime > 0.12f;

        void Land()
        {
            float impact = -_vY;
            bool real = AirTime > 0.12f || impact > 2.5f;
            Grounded = true;
            _vY = 0; _groundVY = 0;
            if (!real) return;
            // crooked landing (big slip / lean / nose-down) costs speed and sets off a wobble
            // (a held drift angle is intentional, not crooked)
            float crooked = Mathf.Clamp01((IsSliding ? 0f : Mathf.Abs(_slip) / 35f) + (IsSliding ? 0f : Mathf.Abs(_lean) / 50f));
            float k = Mathf.Clamp01(impact / 9f);
            _speed *= 1f - 0.12f * k * (0.4f + crooked);
            _leanVel += UnityEngine.Random.Range(-1f, 1f) * 90f * k * (0.3f + crooked);
            // (holding drift + steer on touchdown drops straight into a slide on the next grounded frame)
            OnLand?.Invoke(impact);
        }

        bool SampleGround(Vector3 pos, float up, out float height)
        {
            height = float.MinValue;
            int n = Physics.RaycastNonAlloc(pos + Vector3.up * up, Vector3.down, _hits, up + 8f, ~0, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.normal.y < 0.55f || h.transform.IsChildOf(transform)) continue;
                if (h.point.y > height) { height = h.point.y; found = true; }
            }
            return found;
        }

        void SnapToGround()
        {
            Vector3 pos = transform.position;
            if (SampleGround(pos, 2f, out float g)) { pos.y = g; GroundHeight = g; }
            Grounded = true;
            _vY = 0;
            transform.position = pos;
        }

        void UpdateTrack()
        {
            if (track == null || track.Length <= 0) { OnTrack = true; return; }
            TrackDistance = track.ClosestDistance(transform.position, TrackDistance);
            TrackLateral = track.LateralOffset(transform.position, TrackDistance);
            OnTrack = Mathf.Abs(TrackLateral) <= track.HalfWidth + 0.3f && transform.position.y > track.HeightAt(TrackDistance) - 0.6f;
        }

        /// <summary>Shoulder bumps between racers.</summary>
        public void ApplyImpulse(Vector3 v)
        {
            v.y = 0;
            _push += v;
            _leanVel += Vector3.Dot(v, Quaternion.Euler(0, Heading, 0) * Vector3.right) * -30f;
        }
    }
}
