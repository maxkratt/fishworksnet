using FishNet.Object;
using UnityEngine;
#if FISHWORKS_SAMPLES_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// Moves a player's object with WASD or the arrow keys on the peer that owns it, standing it on whatever ground is below, letting it
    /// fall off the edge, and putting it back above the origin once it has fallen too far.
    /// </summary>
    /// <remarks>
    /// Every other peer follows the motion a NetworkTransform beside it replicates, which must let its owner move it (client
    /// authoritative). It reads the Input System when the package is installed, otherwise the legacy Input Manager.
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Shared/README.md")]
    public class PlayerMover : NetworkBehaviour
    {
        /// <summary>
        /// How fast the object moves for the peer driving it, in metres per second.
        /// </summary>
        [SerializeField]
        [Tooltip("How fast the object moves for the peer driving it, in metres per second.")]
        private float _moveSpeed = 6f;
        /// <summary>
        /// How far the object's origin stands above the ground, in metres.
        /// </summary>
        [SerializeField]
        [Tooltip("How far the object's origin stands above the ground, in metres.")]
        private float _groundOffset = 1f;
        /// <summary>
        /// The height below which the object is put back at <see cref="_respawnPosition"/>, in metres.
        /// </summary>
        [SerializeField]
        [Tooltip("The height below which the object is put back at the respawn position, in metres.")]
        private float _respawnHeight = -20f;
        /// <summary>
        /// Where the object is put back after falling too far, a little above the ground.
        /// </summary>
        [SerializeField]
        [Tooltip("Where the object is put back after falling too far, a little above the ground.")]
        private Vector3 _respawnPosition = new(0f, 3f, 0f);
        /// <summary>
        /// How fast the object is falling, in metres per second.
        /// </summary>
        private float _fallSpeed;

        /// <summary>
        /// Moves the object by this frame's input and fall, on its owner only.
        /// </summary>
        private void Update()
        {
            if (!IsOwner)
                return;

            Vector3 position = transform.position;
            float deltaTime = Time.deltaTime;
            Vector2 input = ReadInput();

            position += new Vector3(input.x, 0f, input.y).normalized * (_moveSpeed * deltaTime);

            _fallSpeed -= Physics.gravity.y * deltaTime;
            float fallDistance = _fallSpeed * deltaTime;

            // The ray reaches as far as this frame's fall, so a fast fall lands on the ground instead of passing through it.
            if (Physics.Raycast(position, Vector3.down, out RaycastHit raycastHit, _groundOffset + fallDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                position.y = raycastHit.point.y + _groundOffset;
                _fallSpeed = 0f;
            }
            else
            {
                position.y -= fallDistance;
            }

            if (position.y < _respawnHeight)
            {
                position = _respawnPosition;
                _fallSpeed = 0f;
            }

            transform.position = position;
        }

        /// <summary>
        /// Reads the movement keys held this frame.
        /// </summary>
        /// <returns>Right on x and forward on y, each from -1 to 1.</returns>
        private static Vector2 ReadInput()
        {
#if FISHWORKS_SAMPLES_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;

            if (keyboard is null)
                return Vector2.zero;

            float right = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
            float forward = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);

            return new(right, forward);
#else
            return new(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
        }
    }
}
