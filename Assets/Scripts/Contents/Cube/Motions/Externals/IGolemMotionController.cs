namespace Commar.CubicLand.Cube
{
    public enum GolemMoveState
    {
        Idle, Moving, Charging
    }

    public interface IGolemMotionController
    {
        public GolemMoveState MoveState { get; }
        public bool IsStun { get; }
        public bool IsAirborne { get; }
        public IGolemGeometryProvider GeometryProvider { get; }

        public bool Move(Direction direction);
        public bool Rotate(bool isRight);
        public bool StartJumpCharge();
        public bool ReleaseJump();
    }
}