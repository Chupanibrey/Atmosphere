using UnityEngine;

// Смена клипа — замена Motion в состоянии с тем же именем.
// Параметры и имена состояний не переименовывать: тело ищет их по этим строкам.
public static class PlayerAnim
{
    public const string Speed = "Speed";
    public const string Crouch = "Crouch";
    public const string Back = "Back";
    public const string Rate = "Rate";
    public const string Jump = "Jump";
    public const string Fall = "Fall";
    public const string Grounded = "Grounded";
    public const string AirRate = "AirRate";
    public const string Climb = "Climb";

    public const string StateCrouch = "Crouch";
    public const string StateFallingIdle = "Falling Idle";
    public const string StateLocomotion = "Locomotion";
    public const string StateLand = "Land";
    public const string StateFall = "Fall";
    public const string StateJump = "Jump";
    public const string StateClimb = "Climb";

    public static readonly int SpeedHash = Animator.StringToHash(Speed);
    public static readonly int CrouchHash = Animator.StringToHash(Crouch);
    public static readonly int BackHash = Animator.StringToHash(Back);
    public static readonly int RateHash = Animator.StringToHash(Rate);
    public static readonly int JumpHash = Animator.StringToHash(Jump);
    public static readonly int FallHash = Animator.StringToHash(Fall);
    public static readonly int GroundedHash = Animator.StringToHash(Grounded);
    public static readonly int AirRateHash = Animator.StringToHash(AirRate);
    public static readonly int ClimbHash = Animator.StringToHash(Climb);

    public static readonly int CrouchState = Animator.StringToHash(StateCrouch);
    public static readonly int FallingIdleState = Animator.StringToHash(StateFallingIdle);
    public static readonly int LocomotionState = Animator.StringToHash(StateLocomotion);
    public static readonly int LandState = Animator.StringToHash(StateLand);
    public static readonly int FallState = Animator.StringToHash(StateFall);
    public static readonly int JumpState = Animator.StringToHash(StateJump);
    public static readonly int ClimbState = Animator.StringToHash(StateClimb);

    public static readonly string[] Parameters =
    {
        Speed,
        Crouch,
        Back,
        Rate,
        Jump,
        Fall,
        Grounded,
        AirRate,
        Climb
    };
}
