using UnityEngine;
using UnityEngine.InputSystem;

namespace DogRace
{
    /// <summary>
    /// Retro arcade-racer layout (NFS Most Wanted / Simpsons Hit &amp; Run style), one job per button:
    ///   Keyboard: W/Up run, S/Down decelerate -> reverse, A/D or arrows steer, Space handbrake,
    ///             Left Shift drift, E or J jump.
    ///   Gamepad:  RT run, LT decelerate -> reverse, left stick steer, X handbrake, RB drift, A jump.
    /// The jump press is buffered for <see cref="jumpBuffer"/> s so a slightly early tap before landing still counts.
    /// </summary>
    public class PlayerDogInput : MonoBehaviour, IDogInputSource
    {
        [Tooltip("Seconds a jump press stays valid if it cannot be used yet (input buffering).")]
        public float jumpBuffer = 0.12f;
        float _jumpBufferedUntil = -1;

        public DogInput Read(DogRacerController racer)
        {
            var k = Keyboard.current;
            var g = Gamepad.current;
            var i = new DogInput();
            bool jump = false;
            if (k != null)
            {
                if (k.wKey.isPressed || k.upArrowKey.isPressed) i.throttle = 1;
                if (k.sKey.isPressed || k.downArrowKey.isPressed) i.brake = 1;
                if (k.aKey.isPressed || k.leftArrowKey.isPressed) i.steer -= 1;
                if (k.dKey.isPressed || k.rightArrowKey.isPressed) i.steer += 1;
                i.handbrake |= k.spaceKey.isPressed;
                i.driftHeld |= k.leftShiftKey.isPressed;
                i.driftPressed |= k.leftShiftKey.wasPressedThisFrame;
                jump |= k.eKey.wasPressedThisFrame || k.jKey.wasPressedThisFrame;
            }
            if (g != null)
            {
                i.throttle = Mathf.Max(i.throttle, g.rightTrigger.ReadValue());
                i.brake = Mathf.Max(i.brake, g.leftTrigger.ReadValue());
                float sx = g.leftStick.ReadValue().x;
                if (Mathf.Abs(sx) > 0.15f) i.steer = Mathf.Clamp(i.steer + sx, -1, 1);
                i.handbrake |= g.buttonWest.isPressed;
                i.driftHeld |= g.rightShoulder.isPressed;
                i.driftPressed |= g.rightShoulder.wasPressedThisFrame;
                jump |= g.buttonSouth.wasPressedThisFrame;
            }
            if (jump) _jumpBufferedUntil = Time.time + jumpBuffer;
            bool buffered = Time.time <= _jumpBufferedUntil;
            if (buffered && racer != null && racer.CanJump) _jumpBufferedUntil = -1;
            i.jumpPressed = buffered;
            return i;
        }
    }
}
