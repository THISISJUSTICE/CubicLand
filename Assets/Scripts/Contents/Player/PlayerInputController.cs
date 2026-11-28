using Commar.CubicLand.Cube;
using UnityEngine;
using VContainer;

namespace Commar.CubicLand.Player
{
    [DisallowMultipleComponent]
    public sealed class PlayerInputController : MonoBehaviour
    {
        [SerializeField, Range(0f, 1f)] private float _inputBufferDuration = 0.15f;

        private IPlayerInputSource _inputSource;
        private IGolemMotionController _motionController;

        private PlayerInputType _bufferedInput;
        private float _bufferedInputTime;

        [Inject]
        public void Construct(IPlayerInputSource inputSource)
        {
            _inputSource = inputSource;
        }

        public void Initialize(IGolemMotionController motionController)
        {
            _motionController = motionController;

            ResetBufferedInput();
        }

        private void Update()
        {
            if (_inputSource == null || _motionController == null)
                return;

            HandleJumpInput();

            if (_motionController.MoveState == GolemMoveState.Charging || _motionController.IsStun)
                return;

            BufferMoveInput();
            RefreshBufferedInput();

            if (_motionController.MoveState != GolemMoveState.Idle)
                return;

            ExecuteBufferedInput();
        }

        private void HandleJumpInput()
        {
            PlayerInputType inputType = PlayerInputType.Jump;

            if (!_inputSource.GetInput(inputType) || _inputSource.GetInputUp(inputType))
            {
                if (_motionController.ReleaseJump())
                    ResetBufferedInput();
            }
            else if (_inputSource.GetInput(inputType))
            {
                if (_motionController.StartJumpCharge())
                    ResetBufferedInput();
            }
        }

        private void BufferMoveInput()
        {
            if (BufferClickInput(PlayerInputType.MoveFront))
                return;

            if (BufferClickInput(PlayerInputType.MoveRight))
                return;

            if (BufferClickInput(PlayerInputType.MoveLeft))
                return;

            if (BufferClickInput(PlayerInputType.MoveBack))
                return;

            if (BufferClickInput(PlayerInputType.RotateRight))
                return;

            if (BufferClickInput(PlayerInputType.RotateLeft))
                return;
        }

        private void ResetBufferedInput()
        {
            _bufferedInput = PlayerInputType.None;
            _bufferedInputTime = 0f;
        }

        private void ExecuteBufferedInput()
        {
            if (_bufferedInput == PlayerInputType.None)
                return;

            if (Time.time - _bufferedInputTime > _inputBufferDuration)
            {
                ResetBufferedInput();
                return;
            }

            bool isSuccess = false;

            switch (_bufferedInput)
            {
                case PlayerInputType.MoveFront:
                    isSuccess = _motionController.Move(Direction.Front);
                    break;

                case PlayerInputType.MoveRight:
                    isSuccess = _motionController.Move(Direction.Right);
                    break;

                case PlayerInputType.MoveLeft:
                    isSuccess = _motionController.Move(Direction.Left);
                    break;

                case PlayerInputType.MoveBack:
                    isSuccess = _motionController.Move(Direction.Back);
                    break;

                case PlayerInputType.RotateRight:
                    isSuccess = _motionController.Rotate(true);
                    break;

                case PlayerInputType.RotateLeft:
                    isSuccess = _motionController.Rotate(false);
                    break;
            }

            if (!_inputSource.GetInput(_bufferedInput) && isSuccess)
                ResetBufferedInput();
        }

        private bool BufferClickInput(PlayerInputType inputType)
        {
            if (_inputSource.GetInputDown(inputType)
                || (_bufferedInput == PlayerInputType.None && _inputSource.GetInput(inputType)))
            {
                _bufferedInput = inputType;
                _bufferedInputTime = Time.time;
                return true;
            }

            return false;
        }

        private void RefreshBufferedInput()
        {
            if (_bufferedInput != PlayerInputType.None && _inputSource.GetInput(_bufferedInput))
                _bufferedInputTime = Time.time;
        }
    }
}