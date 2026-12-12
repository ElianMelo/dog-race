using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Feeds the AC_DogRacer animator. Handles the rotary-gallop LEAD CHANGE: a galloping dog leads with the
    /// inside foreleg in a bend, so when the turn direction flips we request the other lead; the controller's
    /// transition fires at the end of the stride (extended flight), like a horse's flying change.
    /// Gallop playback rate follows ground speed so paws don't skate.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class DogAnimationDriver : MonoBehaviour
    {
        public DogRacerController racer;
        public Animator animator;
        [Tooltip("Ground speed (m/s) at which the baked gallop plays at 1x (stride ~4.3 m at 0.2857 s).")]
        public float gallopReferenceSpeed = 14f;
        public float leadSwitchThreshold = 0.22f;
        public float leadSwitchDelay = 0.1f;
        [Tooltip("Optional rider animator kept in sync with the gallop rate.")]
        public Animator riderAnimator;

        public bool LeadRight { get; private set; }
        public float GaitRate { get; private set; } = 1;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int TurnId = Animator.StringToHash("Turn");
        static readonly int DriftId = Animator.StringToHash("Drift");
        static readonly int DriftDirId = Animator.StringToHash("DriftDir");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int SkidId = Animator.StringToHash("Skid");
        static readonly int LeadRightId = Animator.StringToHash("LeadRight");
        static readonly int GaitRateId = Animator.StringToHash("GaitRate");
        static readonly int WheelieId = Animator.StringToHash("Wheelie");
        static readonly int LandId = Animator.StringToHash("Land");
        static readonly int ScrabbleId = Animator.StringToHash("Scrabble");
        static readonly int ReverseId = Animator.StringToHash("Reverse");
        static readonly int ReverseRateId = Animator.StringToHash("ReverseRate");
        [Tooltip("Backing-up speed (m/s) at which the reversed walk plays at 1x.")] public float reverseReferenceSpeed = 1.6f;

        float _turn, _leadTimer, _driftDir;

        void Reset()
        {
            racer = GetComponentInParent<DogRacerController>();
            animator = GetComponentInChildren<Animator>();
        }

        void OnEnable() { if (racer) racer.OnLand += HandleLand; }
        void OnDisable() { if (racer) racer.OnLand -= HandleLand; }
        void HandleLand(float impact) { if (animator && impact > 4f) animator.SetTrigger(LandId); }

        void Update()
        {
            if (racer == null || animator == null) return;
            float dt = Time.deltaTime;
            _turn = Mathf.Lerp(_turn, racer.Turn01, 1 - Mathf.Exp(-8f * dt));
            bool wantRight = LeadRight;
            if (_turn > leadSwitchThreshold) wantRight = true;
            else if (_turn < -leadSwitchThreshold) wantRight = false;
            if (wantRight != LeadRight)
            {
                _leadTimer += dt;
                if (_leadTimer > leadSwitchDelay) { LeadRight = wantRight; _leadTimer = 0; }
            }
            else _leadTimer = 0;
            if (racer.IsSliding) _driftDir = racer.SlideDir;

            GaitRate = Mathf.Clamp(racer.ForwardSpeed / gallopReferenceSpeed, 0.7f, 1.4f) * (racer.IsBoosting ? 1.12f : 1f);
            animator.SetFloat(SpeedId, Mathf.Max(0, racer.ForwardSpeed));
            animator.SetFloat(TurnId, _turn);
            animator.SetBool(DriftId, racer.IsSliding);
            animator.SetFloat(DriftDirId, _driftDir, 0.08f, dt);
            animator.SetBool(GroundedId, !racer.AirborneVisual);
            animator.SetBool(SkidId, racer.Skidding);
            animator.SetBool(LeadRightId, LeadRight);
            animator.SetFloat(GaitRateId, GaitRate);
            animator.SetFloat(WheelieId, racer.Wheelie);
            animator.SetBool(ScrabbleId, racer.Scrabbling);
            animator.SetBool(ReverseId, racer.IsReversing);
            animator.SetFloat(ReverseRateId, Mathf.Clamp(-racer.ForwardSpeed / reverseReferenceSpeed, 0.6f, 2.6f));
            if (riderAnimator != null) riderAnimator.SetFloat(GaitRateId, racer.Speed01 > 0.35f ? GaitRate : 0.6f);
        }
    }
}
