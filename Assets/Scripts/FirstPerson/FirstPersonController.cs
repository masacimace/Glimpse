using UnityEngine;
using UnityEngine.InputSystem;

namespace Glimpse.FirstPerson
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public sealed class FirstPersonController : MonoBehaviour
    {
        [Header("Movement (metres and seconds)")]
        [SerializeField, Min(0.1f)] private float walkSpeed = 2.35f;
        [SerializeField, Min(0.1f)] private float sprintSpeed = 4.65f;
        [SerializeField, Min(0.1f)] private float crouchSpeed = 1.25f;
        [SerializeField, Min(0.1f)] private float acceleration = 9f;
        [SerializeField, Min(0.1f)] private float braking = 12f;
        [SerializeField, Min(0.1f)] private float airAcceleration = 2.5f;
        [SerializeField, Min(0.1f)] private float gravity = 19.6f;

        [Header("Stance")]
        [SerializeField, Min(0.2f)] private float standingHeight = 1.8f;
        [SerializeField, Min(0.2f)] private float crouchingHeight = 1.15f;
        [SerializeField, Min(0.01f)] private float crouchTransition = 0.24f;
        [SerializeField] private LayerMask obstacleLayers = ~0;

        [Header("Mouse look")]
        [SerializeField, Min(0.001f)] private float degreesPerPixel = 0.085f;
        [SerializeField, Range(0.001f, 0.15f)] private float lookSmoothing = 0.035f;
        [SerializeField, Range(1f, 89f)] private float pitchLimit = 85f;

        private readonly RaycastHit[] obstructionHits = new RaycastHit[12];
        private CharacterController capsule;
        private Vector3 desiredVelocity;
        private float standingStepOffset;
        private float targetYaw;
        private float yaw;
        private float yawVelocity;
        private float targetPitch;
        private float pitchVelocity;
        private float verticalSpeed;
        private float acceptLookAt;
        private bool ownsCursor;

        public Vector3 PlanarVelocity { get; private set; }
        public float Height => capsule.height;
        public float Pitch { get; private set; }
        public float CrouchAmount { get; private set; }
        public float SprintAmount => Mathf.InverseLerp(walkSpeed, sprintSpeed, PlanarVelocity.magnitude);
        public float LeanInput { get; private set; }
        public float LandingSpeed { get; private set; }
        public bool Grounded { get; private set; }
        internal float GaitAmount => Mathf.Clamp01(PlanarVelocity.magnitude / Mathf.Lerp(walkSpeed, crouchSpeed, CrouchAmount));
        internal float TravelAmount => Mathf.Clamp01(PlanarVelocity.magnitude / sprintSpeed);

        private void Awake()
        {
            capsule = GetComponent<CharacterController>();
            standingHeight = Mathf.Max(standingHeight, 2f * capsule.radius);
            crouchingHeight = Mathf.Clamp(crouchingHeight, 2f * capsule.radius, standingHeight);
            standingStepOffset = capsule.stepOffset;
            SetHeight(standingHeight);
            targetYaw = yaw = transform.localEulerAngles.y;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            ReadInput(out Vector2 move, out Vector2 look, out bool crouch, out bool sprint);
            UpdateLook(look, dt);
            UpdateStance(crouch, dt);
            Move(move, sprint, dt);
        }

        private void ReadInput(out Vector2 move, out Vector2 look, out bool crouch, out bool sprint)
        {
            move = look = Vector2.zero;
            crouch = sprint = false;
            LeanInput = 0f;
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                ReleaseCursor();
                return;
            }

            if (Cursor.lockState != CursorLockMode.Locked)
            {
                ReleaseCursor();
                if (mouse != null && mouse.leftButton.wasPressedThisFrame)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                    ownsCursor = true;
                    // Locking the cursor can warp it to the centre and report that warp as mouse delta.
                    acceptLookAt = Time.unscaledTime + 0.12f;
                }
                return;
            }

            if (!ownsCursor)
                return;

            if (mouse != null && Time.unscaledTime >= acceptLookAt)
                look = mouse.delta.ReadValue();
            if (keyboard == null)
                return;

            move = Vector2.ClampMagnitude(new Vector2(
                (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f),
                (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f)), 1f);
            crouch = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed || keyboard.cKey.isPressed;
            sprint = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            LeanInput = (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f);
        }

        private void UpdateLook(Vector2 look, float dt)
        {
            targetYaw = Mathf.Repeat(targetYaw + look.x * degreesPerPixel, 360f);
            targetPitch = Mathf.Clamp(targetPitch - look.y * degreesPerPixel, -pitchLimit, pitchLimit);
            yaw = Mathf.SmoothDampAngle(yaw, targetYaw, ref yawVelocity, lookSmoothing, Mathf.Infinity, dt);
            yaw = Mathf.Repeat(yaw, 360f);
            Pitch = Mathf.SmoothDamp(Pitch, targetPitch, ref pitchVelocity, lookSmoothing, Mathf.Infinity, dt);
            transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private void UpdateStance(bool wantsCrouch, float dt)
        {
            float targetHeight = wantsCrouch ? crouchingHeight : standingHeight;
            if (targetHeight > capsule.height)
            {
                // Sweep the top hemisphere through the space the taller capsule would occupy.
                float clearanceRadius = Mathf.Max(0.01f, capsule.radius - capsule.skinWidth);
                Vector3 top = transform.position + Vector3.up * (capsule.height - capsule.radius);
                float rise = targetHeight - capsule.height;
                if (ClearDistance(top, clearanceRadius, Vector3.up, rise + capsule.skinWidth) < rise + capsule.skinWidth)
                    targetHeight = crouchingHeight;
            }

            float height = Mathf.MoveTowards(capsule.height, targetHeight,
                (standingHeight - crouchingHeight) / crouchTransition * dt);
            if (height != capsule.height)
                SetHeight(height);
            CrouchAmount = Mathf.InverseLerp(standingHeight, crouchingHeight, height);
        }

        private void SetHeight(float height)
        {
            // The controller origin is at the feet, so changing stance keeps contact with the floor.
            capsule.height = height;
            capsule.center = Vector3.up * (height * 0.5f);
        }

        private void Move(Vector2 input, bool wantsSprint, float dt)
        {
            bool sprinting = wantsSprint && input.y > 0.55f && CrouchAmount < 0.05f;
            float targetSpeed = sprinting ? sprintSpeed : Mathf.Lerp(walkSpeed, crouchSpeed, CrouchAmount);
            Vector3 targetVelocity = (transform.right * input.x + transform.forward * input.y) * targetSpeed;
            float rate = input.sqrMagnitude > 0f ? acceleration : braking;
            desiredVelocity = Vector3.MoveTowards(desiredVelocity, targetVelocity, (Grounded ? rate : airAcceleration) * dt);

            verticalSpeed = Grounded ? -2f : Mathf.Max(-30f, verticalSpeed - gravity * dt);
            capsule.stepOffset = Grounded ? Mathf.Lerp(standingStepOffset, 0.1f, CrouchAmount) : 0f;
            Vector3 before = transform.position;
            CollisionFlags contacts = capsule.Move((desiredVelocity + Vector3.up * verticalSpeed) * dt);
            Vector3 displacement = transform.position - before;
            PlanarVelocity = new Vector3(displacement.x, 0f, displacement.z) / dt;
            bool onFloor = (contacts & CollisionFlags.Below) != 0;
            LandingSpeed = onFloor && !Grounded ? -verticalSpeed : 0f;
            Grounded = onFloor;
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (Mathf.Abs(hit.normal.y) > 0.25f)
                return;

            Vector3 wall = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
            float intoWall = Vector3.Dot(desiredVelocity, wall);
            if (intoWall < 0f)
                desiredVelocity -= wall * intoWall;
        }

        internal float ClearDistance(Vector3 origin, float radius, Vector3 direction, float distance)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, obstructionHits, distance,
                obstacleLayers, QueryTriggerInteraction.Ignore);
            // A full buffer may have omitted a nearer hit.
            if (count == obstructionHits.Length)
                return 0f;

            float nearest = distance;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = obstructionHits[i];
                if (!hit.transform.IsChildOf(transform))
                    nearest = Mathf.Min(nearest, hit.distance);
            }
            return nearest;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
                ReleaseCursor();
        }

        private void OnDisable() => ReleaseCursor();

        private void ReleaseCursor()
        {
            if (!ownsCursor)
                return;

            ownsCursor = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
