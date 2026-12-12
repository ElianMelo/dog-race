namespace DogRace
{
    /// <summary>One frame of driver intent. Arcade-racer layout: every action has its own button.</summary>
    public struct DogInput
    {
        public float throttle;     // 0..1  run
        public float brake;        // 0..1  decelerate; held at a standstill = walk backwards (reverse)
        public float steer;        // -1..1
        public bool handbrake;     // plant the paws: hard stop / handbrake turn
        public bool driftHeld;     // power slide while held (starts the moment you steer)
        public bool driftPressed;  // edge this frame
        public bool jumpPressed;   // dedicated leap (buffered by the player input)
    }

    public interface IDogInputSource
    {
        DogInput Read(DogRacerController racer);
    }
}
