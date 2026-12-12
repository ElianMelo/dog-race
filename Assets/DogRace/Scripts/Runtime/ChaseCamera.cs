using UnityEngine;
using UnityEngine.InputSystem;

namespace DogRace
{
    /// <summary>
    /// Close motorcycle-style chase camera:
    ///  * tight framing (dog + plush fill the lower third), pulls back a little and widens FOV with speed
    ///  * follows the TRAVEL direction (velocity), so power slides show the dog's body crossed up
    ///  * rolls with a fraction of the dog's lean like an onboard bike cam, looks into the corner
    ///  * vertical follow lags more than horizontal, so jumps and crests read big
    ///  * trauma shake (shake = trauma^2, Perlin) - Nijman / Eiserloh; tiny top-speed buzz
    ///  * never dips under the ground / road; C / gamepad Y toggles the side "chase car" view
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class ChaseCamera : MonoBehaviour
    {
        public static ChaseCamera Instance { get; private set; }
        public DogRacerController target;
        public DogBodyDynamics body;

        [Header("Framing")]
        public float distance = 1.75f, distanceAtTop = 2.25f;
        public float height = 0.95f, heightAtTop = 0.82f;
        public float lookHeight = 0.55f, lookAhead = 1.8f;
        public float positionSmooth = 0.07f, verticalSmooth = 0.2f, yawSmooth = 0.16f;
        [Header("FOV")]
        public float fovMin = 56f, fovMax = 68f, boostKick = 7f;
        [Header("Roll")]
        [Range(0, 1)] public float leanRoll = 0.35f;
        public float maxRoll = 14f;
        [Header("Shake")]
        public float traumaDecay = 1.6f;
        public float maxShakeOffset = 0.16f, maxShakeAngle = 3f;
        [Header("Side cam (video)")]
        public bool sideCam;
        public Vector3 sideOffset = new(2.6f, 0.85f, 0.5f);

        Camera _cam;
        Vector3 _posVel, _offset;
        float _yaw, _yawVel, _fov, _fovVel, _roll, _fovKick, _trauma, _seed, _y, _yVel;
        bool _snap = true;
        readonly RaycastHit[] _hits = new RaycastHit[16];

        void Awake()
        {
            Instance = this;
            _cam = GetComponent<Camera>();
            _seed = Random.value * 100f;
        }

        public void AddTrauma(float t) => _trauma = Mathf.Clamp01(_trauma + t);
        public void KickFov(float deg) => _fovKick = Mathf.Max(_fovKick, deg);
        public void Snap() => _snap = true;

        void LateUpdate()
        {
            if (!target) return;
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0) return;
            var k = Keyboard.current; var g = Gamepad.current;
            if ((k != null && k.cKey.wasPressedThisFrame) || (g != null && g.buttonNorth.wasPressedThisFrame)) { sideCam = !sideCam; _snap = true; }

            float sp = target.Speed01;
            Vector3 tp = target.transform.position;
            float aimYaw = Mathf.LerpAngle(target.TravelYaw, target.Heading, target.IsSliding ? 0.25f : 0.1f);
            aimYaw += Mathf.Clamp(target.YawRate * 0.12f, -10f, 10f);   // look into the corner
            if (_snap) { _yaw = aimYaw; _y = tp.y; }
            _yaw = Mathf.SmoothDampAngle(_yaw, aimYaw, ref _yawVel, yawSmooth, Mathf.Infinity, dt);
            // vertical anchor lags (more in the air) so jumps feel big and landings punch
            _y = Mathf.SmoothDamp(_y, tp.y, ref _yVel, target.Grounded ? verticalSmooth * 0.5f : verticalSmooth, Mathf.Infinity, dt);
            Vector3 anchor = new(tp.x, _y, tp.z);
            Quaternion yawRot = Quaternion.Euler(0, _yaw, 0);

            Vector3 desired, look;
            if (sideCam)
            {
                Quaternion hr = Quaternion.Euler(0, target.Heading, 0);
                desired = anchor + hr * sideOffset;
                look = anchor + Vector3.up * 0.5f + hr * Vector3.forward * 0.4f;
            }
            else
            {
                float dist = Mathf.Lerp(distance, distanceAtTop, sp) + (target.IsBoosting ? 0.35f : 0f);
                float h = Mathf.Lerp(height, heightAtTop, sp);
                desired = anchor - yawRot * Vector3.forward * dist + Vector3.up * h;
                look = anchor + Vector3.up * lookHeight + yawRot * Vector3.forward * (lookAhead * (0.5f + sp));
            }
            // smooth the OFFSET from the dog, not the world position: no speed-proportional lag, so the camera
            // stays tight at full gallop while still swinging smoothly through corners and slides
            Vector3 wantOff = desired - anchor;
            _offset = _snap ? wantOff : Vector3.SmoothDamp(_offset, wantOff, ref _posVel, positionSmooth, Mathf.Infinity, dt);
            Vector3 pos = anchor + _offset;
            // keep the lens out of the ground/road
            float floor = GroundUnder(pos) + 0.35f;
            if (pos.y < floor) pos.y = floor;
            _snap = false;

            float lean = body ? body.Lean : target.Lean;
            _roll = Mathf.Lerp(_roll, Mathf.Clamp(lean * leanRoll, -maxRoll, maxRoll), 1 - Mathf.Exp(-5f * dt));
            Quaternion rot = Quaternion.LookRotation(look - pos) * Quaternion.Euler(0, 0, sideCam ? 0 : _roll);

            _trauma = Mathf.Max(0, _trauma - traumaDecay * dt);
            float shake = _trauma * _trauma;
            if (shake > 0)
            {
                float t = Time.unscaledTime * 22f;
                Vector3 off = new(Noise(t, 0), Noise(t, 1), Noise(t, 2));
                pos += rot * off * (maxShakeOffset * shake);
                rot *= Quaternion.Euler(Noise(t, 3) * maxShakeAngle * shake, Noise(t, 4) * maxShakeAngle * shake, Noise(t, 5) * maxShakeAngle * shake);
            }
            if (sp > 0.85f && target.Grounded)
            {
                float b = (sp - 0.85f) / 0.15f * 0.01f;
                pos += rot * new Vector3(Noise(Time.time * 40, 7), Noise(Time.time * 40, 8), 0) * b;
            }
            transform.SetPositionAndRotation(pos, rot);

            _fovKick = Mathf.MoveTowards(_fovKick, 0, dt * 9f);
            float fovT = Mathf.Lerp(fovMin, fovMax, sp * sp) + (target.IsBoosting ? boostKick * 0.6f : 0) + _fovKick;
            _fov = _fov <= 1 ? fovT : Mathf.SmoothDamp(_fov, fovT, ref _fovVel, 0.2f, Mathf.Infinity, dt);
            if (_cam) _cam.fieldOfView = sideCam ? 45f : _fov;
        }

        float GroundUnder(Vector3 p)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 3f, Vector3.down, _hits, 10f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (target && _hits[i].transform.IsChildOf(target.transform)) continue;
                if (_hits[i].normal.y > 0.5f && _hits[i].point.y < p.y + 1.5f) best = Mathf.Max(best, _hits[i].point.y);
            }
            return best;
        }

        float Noise(float t, int ch) => Mathf.PerlinNoise(_seed + ch * 13.37f, t) * 2f - 1f;
    }
}
