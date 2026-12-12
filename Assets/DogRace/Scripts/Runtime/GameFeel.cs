using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DogRace
{
    /// <summary>Hitstop, time-scale dips and gamepad rumble. Only the player's racer should call these.</summary>
    public class GameFeel : MonoBehaviour
    {
        static GameFeel _i;
        float _baseScale = 1f;
        Coroutine _time, _rumble;

        static GameFeel I
        {
            get
            {
                if (_i) return _i;
                _i = new GameObject("GameFeel").AddComponent<GameFeel>();
                return _i;
            }
        }

        /// <summary>Freeze-frame for <paramref name="seconds"/> (real time). 40-100 ms reads as impact.</summary>
        public static void Hitstop(float seconds) => I.StartTime(I.TimeRoutine(0.02f, seconds, 0f));

        /// <summary>Drop to <paramref name="scale"/> then ease back over <paramref name="ease"/> seconds.</summary>
        public static void TimeDip(float scale, float hold, float ease) => I.StartTime(I.TimeRoutine(scale, hold, ease));

        public static void Rumble(float low, float high, float seconds)
        {
            if (Gamepad.current == null) return;
            if (I._rumble != null) I.StopCoroutine(I._rumble);
            I._rumble = I.StartCoroutine(I.RumbleRoutine(low, high, seconds));
        }

        void StartTime(IEnumerator r)
        {
            if (_time != null) StopCoroutine(_time);
            _time = StartCoroutine(r);
        }

        IEnumerator TimeRoutine(float scale, float hold, float ease)
        {
            Time.timeScale = scale;
            yield return new WaitForSecondsRealtime(hold);
            float t = 0;
            while (t < ease)
            {
                t += Time.unscaledDeltaTime;
                float k = 1 - Mathf.Pow(1 - Mathf.Clamp01(t / ease), 3); // ease-out cubic
                Time.timeScale = Mathf.Lerp(scale, _baseScale, k);
                yield return null;
            }
            Time.timeScale = _baseScale;
            _time = null;
        }

        IEnumerator RumbleRoutine(float low, float high, float s)
        {
            Gamepad.current?.SetMotorSpeeds(low, high);
            yield return new WaitForSecondsRealtime(s);
            Gamepad.current?.SetMotorSpeeds(0, 0);
            _rumble = null;
        }

        void OnDisable()
        {
            Time.timeScale = 1f;
            Gamepad.current?.SetMotorSpeeds(0, 0);
        }
    }
}
