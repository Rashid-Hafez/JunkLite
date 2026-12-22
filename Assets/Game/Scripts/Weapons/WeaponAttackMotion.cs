using System.Collections;
using UnityEngine;

namespace junklite
{
    /// <summary>
    /// Performs attack-specific movement through Character2D5Controller. It never
    /// accesses the player Rigidbody and only owns motion for one attack execution.
    /// </summary>
    internal sealed class WeaponAttackMotion
    {
        private readonly Character2D5Controller controller;
        private readonly float defaultPushDuration;

        private int activeExecutionId = -1;
        private int horizontalMotionOwners;
        private int verticalMotionOwners;
        private bool gravityOverrideActive;
        // Set when a swing connects: the lunge ends there so the recoil can push the player back.
        private bool lungeStopped;

        public WeaponAttackMotion(
            Character2D5Controller controller,
            float defaultPushDuration)
        {
            this.controller = controller;
            this.defaultPushDuration = Mathf.Max(0.01f, defaultPushDuration);
        }

        public void BeginExecution(int executionId)
        {
            if (activeExecutionId >= 0 && activeExecutionId != executionId)
                EndExecution(activeExecutionId);

            activeExecutionId = executionId;
            horizontalMotionOwners = 0;
            verticalMotionOwners = 0;
            gravityOverrideActive = false;
            lungeStopped = false;
        }

        public IEnumerator ApplyPush(
            int executionId,
            AttackDirection direction,
            float facing,
            float forwardImpulse,
            float verticalImpulse,
            float duration,
            AnimationCurve lungeCurve,
            System.Func<bool> stopLunge = null,
            bool ownHorizontalAtZero = false,
            float startDelay = 0f)
        {
            if (!IsCurrent(executionId) || controller == null)
                yield break;

            Vector3 right = controller.transform.right.normalized;
            Vector3 up = controller.transform.up.normalized;
            Vector3 peakVelocity = Vector3.zero;

            // The launcher steps forward like a side swing, though its hit goes up.
            if (direction == AttackDirection.Side || direction == AttackDirection.Up)
            {
                if (!Mathf.Approximately(forwardImpulse, 0f))
                    peakVelocity += right * (forwardImpulse * facing);
                if (!Mathf.Approximately(verticalImpulse, 0f))
                    peakVelocity += up * verticalImpulse;
            }
            else if (!Mathf.Approximately(verticalImpulse, 0f))
            {
                float signedVertical = direction == AttackDirection.Down
                    ? -verticalImpulse
                    : verticalImpulse;
                peakVelocity += up * signedVertical;
            }

            // A focus-warped side lunge owns the lane axis even at zero speed, so a running
            // start doesn't carry the player through a swing that should stand still.
            bool ownsHorizontal = !Mathf.Approximately(Vector3.Dot(peakVelocity, right), 0f) ||
                                  ownHorizontalAtZero;
            bool ownsVertical = !Mathf.Approximately(Vector3.Dot(peakVelocity, up), 0f);
            if (!ownsHorizontal && !ownsVertical)
                yield break;

            AcquireMotionAxes(ownsHorizontal, ownsVertical);

            // Wind-up: planted on the lane axis until the release, then the lunge fires.
            for (float waited = 0f; waited < startDelay; waited += Time.deltaTime)
            {
                if (!IsCurrent(executionId)) yield break;
                if (ownsHorizontal)
                {
                    Vector3 held = controller.Velocity;
                    controller.SetVelocity(held - right * Vector3.Dot(held, right));
                }
                yield return null;
            }
            if (!IsCurrent(executionId)) yield break;

            float resolvedDuration = duration > 0f ? duration : defaultPushDuration;
            float elapsed = 0f;

            while (elapsed < resolvedDuration && IsCurrent(executionId) && !(lungeStopped && ownsHorizontal))
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / resolvedDuration);
                float multiplier = lungeCurve != null && lungeCurve.length > 0
                    ? lungeCurve.Evaluate(t)
                    : 1f - (t * t);

                if (ownsHorizontal && stopLunge != null && stopLunge())
                {
                    // Reached the focus (or it is gone): end the forward motion here.
                    // Releasing clears the lane speed; the vertical push (if any) carries on.
                    lungeStopped = true;
                    ReleaseMotionAxes(true, false, right, up);
                    ownsHorizontal = false;
                    if (!ownsVertical) yield break;
                }

                Vector3 velocity = controller.Velocity;
                float targetRight = Vector3.Dot(velocity, right);
                float targetUp = Vector3.Dot(velocity, up);
                float peakRight = Vector3.Dot(peakVelocity, right);
                float peakUp = Vector3.Dot(peakVelocity, up);

                if (ownsHorizontal)
                    targetRight = peakRight * multiplier;
                if (ownsVertical)
                    targetUp = peakUp * multiplier;

                Vector3 forward = controller.transform.forward.normalized;
                Vector3 forwardComponent = Vector3.Project(velocity, forward);
                controller.SetVelocity(right * targetRight + up * targetUp + forwardComponent);
                yield return null;
            }

            // A stopped lunge already gave up the horizontal axis.
            if (IsCurrent(executionId))
                ReleaseMotionAxes(ownsHorizontal && !lungeStopped, ownsVertical, right, up);
        }

        /// <summary>
        /// Leaping attack: after <paramref name="startDelay"/>, flies a parabola that covers
        /// <paramref name="distance"/> along the lane and peaks <paramref name="height"/> above the
        /// start, landing back at start height after <paramref name="duration"/> (the hit).
        /// Gravity is off during the arc; it drives both axes itself.
        /// </summary>
        // The speed ramp can make the second half ~2x the average speed: the cap sits above that.
        private const float LeapCatchUp = 3f;

        public IEnumerator ApplyLeap(
            int executionId,
            float facing,
            float distance,
            float height,
            float duration,
            float startDelay = 0f,
            System.Func<float> progress = null)
        {
            if (!IsCurrent(executionId) || controller == null || duration <= 0f || height <= 0f)
                yield break;

            Vector3 right = controller.transform.right.normalized;
            Vector3 up = controller.transform.up.normalized;
            AcquireMotionAxes(true, true);

            // Wind-up: planted until the release.
            for (float waited = 0f; waited < startDelay; waited += Time.deltaTime)
            {
                if (!IsCurrent(executionId)) yield break;
                Vector3 held = controller.Velocity;
                controller.SetVelocity(held - right * Vector3.Dot(held, right));
                yield return null;
            }
            if (!IsCurrent(executionId)) yield break;

            float launchSpeed = 4f * height / duration;   // y(t) = 4h·(t/T)·(1 - t/T)
            float laneDistance = Mathf.Max(0f, distance) * facing;
            // Blocked mid-arc (wall, door, enemy): the error grows, so cap the catch-up speed or she'd tunnel.
            float maxLane = Mathf.Abs(laneDistance) / duration * LeapCatchUp;
            float maxUp = launchSpeed * LeapCatchUp;
            Vector3 origin = controller.transform.position;
            BeginGravityOverride(executionId, 0f);

            // Steer toward where the arc should be one frame from now, so physics-step lag and
            // frame hitches can't make her land late (after the hit) or short.
            // With a progress source the arc follows the clip (slow wind-up, fast strike); else it is timed.
            float elapsed = 0f, lastP = 0f, s = 0f;
            while (s < 1f && elapsed < duration * 2.5f && IsCurrent(executionId))
            {
                float dt = Time.deltaTime;
                if (dt > 0f) // hit-stop freezes the arc
                {
                    float p = progress != null ? progress() : -1f;
                    if (p >= 0f)
                    {
                        s = Mathf.Clamp01(p + Mathf.Max(0f, p - lastP)); // one frame ahead, like the timed arc
                        lastP = p;
                        if (p >= 1f) s = 1f;
                    }
                    else if (progress != null && lastP > 0f) break;   // the clip stopped: so does the arc
                    else s = Mathf.Clamp01((elapsed + dt) / duration);
                    Vector3 offset = controller.transform.position - origin;
                    float laneVelocity = Mathf.Clamp((laneDistance * s - Vector3.Dot(offset, right)) / dt, -maxLane, maxLane);
                    float upVelocity = Mathf.Clamp((4f * height * s * (1f - s) - Vector3.Dot(offset, up)) / dt, -maxUp, maxUp);
                    Vector3 depth = Vector3.Project(controller.Velocity, controller.transform.forward.normalized);
                    controller.SetVelocity(right * laneVelocity + up * upVelocity + depth);
                }
                yield return null;
                elapsed += Time.deltaTime;
            }

            // Physics applies the last steer one step late: give it a frame to land on the end point.
            if (IsCurrent(executionId)) yield return null;

            if (!IsCurrent(executionId)) yield break;
            EndGravityOverride(executionId);
            // Keep falling at the arc's landing speed; the floor stops her where she started.
            Vector3 end = controller.Velocity;
            end -= right * Vector3.Dot(end, right);
            end -= up * Vector3.Dot(end, up);
            controller.SetVelocity(end - up * launchSpeed);
            horizontalMotionOwners = Mathf.Max(0, horizontalMotionOwners - 1);
            verticalMotionOwners = Mathf.Max(0, verticalMotionOwners - 1);
        }

        public IEnumerator ApplySmoothRecoil(
            int executionId,
            AttackDirection direction,
            float facing,
            float recoilMagnitude,
            float duration)
        {
            if (!IsCurrent(executionId) || controller == null ||
                Mathf.Approximately(recoilMagnitude, 0f))
            {
                yield break;
            }

            Vector3 recoilDirection = direction switch
            {
                AttackDirection.Down => Vector3.up,
                AttackDirection.Up => Vector3.down,
                _ => controller.transform.right.normalized * -facing
            };

            bool ownsHorizontal = direction == AttackDirection.Side;
            bool ownsVertical = !ownsHorizontal;
            AcquireMotionAxes(ownsHorizontal, ownsVertical);

            float resolvedDuration = duration > 0f ? duration : 0.1f;
            Vector3 peakVelocity = recoilDirection * recoilMagnitude;
            float elapsed = 0f;

            while (elapsed < resolvedDuration && IsCurrent(executionId))
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / resolvedDuration);
                float multiplier = 1f - (t * t);

                Vector3 velocity = controller.Velocity;
                Vector3 normalizedDirection = recoilDirection.normalized;
                float currentAlong = Vector3.Dot(velocity, normalizedDirection);
                float targetAlong = peakVelocity.magnitude * multiplier;
                velocity += normalizedDirection * (targetAlong - currentAlong);
                controller.SetVelocity(velocity);
                yield return null;
            }

            if (IsCurrent(executionId))
            {
                ReleaseMotionAxes(
                    ownsHorizontal,
                    ownsVertical,
                    controller.transform.right.normalized,
                    controller.transform.up.normalized);
            }
        }

        public IEnumerator HoldAirAttackFloat(int executionId, float duration)
        {
            if (!IsCurrent(executionId) || controller == null || duration <= 0f)
                yield break;

            Vector3 velocity = controller.Velocity;
            velocity.y = 0f;
            controller.SetVelocity(velocity);
            BeginGravityOverride(executionId, 0f);

            float elapsed = 0f;
            while (elapsed < duration && IsCurrent(executionId))
            {
                elapsed += Time.deltaTime;
                yield return null;
            }

            EndGravityOverride(executionId);
        }

        public IEnumerator ApplyHitstop(int executionId, float duration)
        {
            if (!IsCurrent(executionId) || controller == null || duration <= 0f)
                yield break;

            controller.StopAllVelocity();
            float elapsed = 0f;
            while (elapsed < duration && IsCurrent(executionId))
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        public void BeginHover(int executionId, float gravityMultiplier)
        {
            if (!IsCurrent(executionId) || controller == null)
                return;

            BeginGravityOverride(executionId, gravityMultiplier);
            Vector3 velocity = controller.Velocity;
            velocity.y = 0f;
            controller.SetVelocity(velocity);
        }

        public void EndHover(int executionId)
        {
            EndGravityOverride(executionId);
        }

        public void ApplyImmediateRecoil(
            int executionId,
            AttackDirection direction,
            float facing,
            float recoilMagnitude)
        {
            if (!IsCurrent(executionId) || controller == null ||
                direction != AttackDirection.Side || Mathf.Approximately(recoilMagnitude, 0f))
            {
                return;
            }

            // End the lunge first, or it keeps driving the player forward and erases the recoil.
            lungeStopped = true;
            if (horizontalMotionOwners > 0)
            {
                horizontalMotionOwners = 0;
                ClearControlledVelocity(true, false, controller.transform.right.normalized, controller.transform.up.normalized);
            }

            controller.ApplyExternalImpulse(
                controller.transform.right.normalized * -facing * recoilMagnitude,
                ForceMode.Impulse,
                interruptSpecialMovement: false);
        }

        public void EndExecution(int executionId)
        {
            if (!IsCurrent(executionId))
                return;

            if (controller != null)
            {
                if (gravityOverrideActive)
                    controller.ClearGravityMultiplierOverride();

                if (horizontalMotionOwners > 0 || verticalMotionOwners > 0)
                {
                    ClearControlledVelocity(
                        horizontalMotionOwners > 0,
                        verticalMotionOwners > 0,
                        controller.transform.right.normalized,
                        controller.transform.up.normalized);
                }
            }

            gravityOverrideActive = false;
            horizontalMotionOwners = 0;
            verticalMotionOwners = 0;
            activeExecutionId = -1;
        }

        private bool IsCurrent(int executionId)
        {
            return activeExecutionId == executionId;
        }

        private void BeginGravityOverride(int executionId, float multiplier)
        {
            if (!IsCurrent(executionId) || controller == null)
                return;

            gravityOverrideActive = true;
            controller.SetGravityMultiplierOverride(multiplier);
        }

        private void EndGravityOverride(int executionId)
        {
            if (!IsCurrent(executionId) || controller == null || !gravityOverrideActive)
                return;

            controller.ClearGravityMultiplierOverride();
            gravityOverrideActive = false;
        }

        private void AcquireMotionAxes(bool horizontal, bool vertical)
        {
            if (horizontal)
                horizontalMotionOwners++;
            if (vertical)
                verticalMotionOwners++;
        }

        private void ReleaseMotionAxes(
            bool horizontal,
            bool vertical,
            Vector3 right,
            Vector3 up)
        {
            if (horizontal)
                horizontalMotionOwners = Mathf.Max(0, horizontalMotionOwners - 1);
            if (vertical)
                verticalMotionOwners = Mathf.Max(0, verticalMotionOwners - 1);

            ClearControlledVelocity(
                horizontal && horizontalMotionOwners == 0,
                vertical && verticalMotionOwners == 0,
                right,
                up);
        }

        private void ClearControlledVelocity(
            bool clearHorizontal,
            bool clearVertical,
            Vector3 right,
            Vector3 up)
        {
            if (controller == null || (!clearHorizontal && !clearVertical))
                return;

            Vector3 velocity = controller.Velocity;
            if (clearHorizontal)
                velocity -= right * Vector3.Dot(velocity, right);
            if (clearVertical)
                velocity -= up * Vector3.Dot(velocity, up);
            controller.SetVelocity(velocity);
        }
    }
}
