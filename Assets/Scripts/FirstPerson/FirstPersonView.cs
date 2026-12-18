using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Glimpse.FirstPerson
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class FirstPersonView : MonoBehaviour
    {
        [Header("Eye position and lean")]
        [SerializeField, Min(0.01f)] private float eyeBelowCapsuleTop = 0.16f;
        [SerializeField, Min(0f)] private float leanDistance = 0.34f;
        [SerializeField, Range(0f, 20f)] private float leanRoll = 7f;
        [SerializeField, Min(0.01f)] private float leanSmoothing = 0.12f;
        [SerializeField, Min(0.01f)] private float clearanceRadius = 0.16f;

        [Header("Camera movement")]
        [SerializeField, Range(0f, 1f)] private float motionAmount = 1f;
        [SerializeField, Min(0f)] private float breathingHeight = 0.004f;
        [SerializeField, Min(0f)] private float breathingRate = 0.22f;
        [SerializeField, Min(0f)] private float walkBob = 0.017f;
        [SerializeField, Min(0f)] private float sprintBob = 0.024f;
        [SerializeField, Range(0f, 0.5f)] private float maxMotionBlur = 0.16f;

        private FirstPersonController player;
        private MotionBlur motionBlur;
        private VolumeProfile runtimeProfile;
        private float breathPhase;
        private float stridePhase;
        private float stepWeight;
        private float sprintWeight;
        private float lean;
        private float leanVelocity;
        private float landing;
        private float landingVelocity;
        private float landingKick;
        private float blurIntensity;
        private Quaternion previousRotation;

        private void Awake()
        {
            player = GetComponentInParent<FirstPersonController>();
            if (player == null)
            {
                enabled = false;
                return;
            }

            previousRotation = transform.rotation;
            if (TryGetComponent(out Volume volume) && volume.sharedProfile != null)
            {
                runtimeProfile = volume.profile;
                runtimeProfile.TryGet(out motionBlur);
            }
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            float speed = player.PlanarVelocity.magnitude;
            float crouch = player.CrouchAmount;
            float gait = player.Grounded ? player.GaitAmount : 0f;
            stepWeight = Mathf.Lerp(stepWeight, gait, 1f - Mathf.Exp(-12f * dt));
            sprintWeight = Mathf.Lerp(sprintWeight, player.SprintAmount, 1f - Mathf.Exp(-8f * dt));

            float strideLength = Mathf.Lerp(Mathf.Lerp(1.85f, 1.35f, crouch), 3.10f, sprintWeight);
            float strideRate = player.Grounded ? speed / strideLength : 0f;
            stridePhase = Mathf.Repeat(stridePhase + strideRate * dt * (2f * Mathf.PI), 2f * Mathf.PI);
            breathPhase = Mathf.Repeat(breathPhase + breathingRate * dt * (2f * Mathf.PI), 2f * Mathf.PI);

            float breath = Mathf.Sin(breathPhase) * (1f - 0.65f * stepWeight);
            float stepSide = Mathf.Sin(stridePhase) * Mathf.Lerp(0.009f, 0.014f, sprintWeight) * stepWeight;
            float stepHeight = Mathf.Cos(2f * stridePhase) * Mathf.Lerp(walkBob, sprintBob, sprintWeight)
                * (1f - 0.48f * crouch) * stepWeight;

            if (player.LandingSpeed > 2.8f)
                landingKick = Mathf.Min(0.095f, (player.LandingSpeed - 2.8f) * 0.019f);
            landing = Mathf.SmoothDamp(landing, landingKick, ref landingVelocity, 0.065f, Mathf.Infinity, dt);
            landingKick *= Mathf.Exp(-8f * dt);

            lean = Mathf.SmoothDamp(lean, player.LeanInput, ref leanVelocity, leanSmoothing, Mathf.Infinity, dt);
            Vector3 eye = Vector3.up * (player.Height - eyeBelowCapsuleTop);
            Vector3 offset = new Vector3(lean * leanDistance + stepSide * motionAmount,
                (breath * breathingHeight + stepHeight - landing) * motionAmount,
                0.035f * sprintWeight * motionAmount);
            float clearFraction = ClampEyeOffset(eye, offset);
            transform.localPosition = eye + offset * clearFraction;

            float pitch = player.Pitch + (0.14f * breath + 2.2f * sprintWeight + 11f * landing) * motionAmount;
            float roll = -lean * leanRoll * clearFraction
                + (0.07f * breath - 32f * stepSide) * motionAmount;
            transform.localRotation = Quaternion.Euler(pitch, 0f, roll);

            UpdateMotionBlur(dt);
        }

        private float ClampEyeOffset(Vector3 eye, Vector3 offset)
        {
            float distance = offset.magnitude;
            if (distance < 0.0001f)
                return 1f;

            const float margin = 0.018f;
            Quaternion bodyRotation = player.transform.rotation;
            float clearance = player.ClearDistance(player.transform.TransformPoint(eye), clearanceRadius,
                bodyRotation * (offset / distance), distance + margin);
            return Mathf.Clamp01((clearance - margin) / distance);
        }

        private void UpdateMotionBlur(float dt)
        {
            if (motionBlur == null)
                return;

            float angularSpeed = Quaternion.Angle(previousRotation, transform.rotation) / dt;
            previousRotation = transform.rotation;
            float turn = Mathf.InverseLerp(18f, 210f, angularSpeed);
            float translation = Mathf.InverseLerp(0.11f, 1f, player.TravelAmount) * 0.42f;
            float target = Mathf.Max(turn, translation) * maxMotionBlur;
            blurIntensity = Mathf.Lerp(blurIntensity, target, 1f - Mathf.Exp(-22f * dt));
            motionBlur.intensity.value = blurIntensity < 0.002f ? 0f : blurIntensity;
        }

        private void OnDestroy()
        {
            if (runtimeProfile == null)
                return;

            foreach (VolumeComponent component in runtimeProfile.components)
                Destroy(component);
            Destroy(runtimeProfile);
        }
    }
}
