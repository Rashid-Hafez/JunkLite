using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace junklite.Tests
{
    /// <summary>The pure rules behind the player's locomotion clips, stop slide, push and wall-jump walls.</summary>
    public sealed class PlayerAnimationRulesTests
    {
        private readonly List<Object> owned = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) Object.DestroyImmediate(owned[i]);
            owned.Clear();
        }

        // ----- Turn clip guard -----

        [Test]
        public void AReversalSlidesAfterALongRunOrFromHighSpeed()
        {
            Assert.That(Character2D5Controller.ShouldTurnSlide(0.2f, 10f, 0.5f, 12f), Is.False);
            Assert.That(Character2D5Controller.ShouldTurnSlide(0.5f, 10f, 0.5f, 12f), Is.True);
            Assert.That(Character2D5Controller.ShouldTurnSlide(0.25f, 12f, 0.5f, 12f), Is.True);
            Assert.That(Character2D5Controller.ShouldTurnSlide(0.1f, 12f, 0.5f, 12f), Is.False, "spam at high speed");
        }

        [Test]
        public void TurnClipPlaysAfterARealRunAndOutsideTheCooldown()
        {
            Assert.That(SpineAnimationController.ShouldPlayTurnClip(0.15f, 0.35f, 0.15f, 0.35f), Is.True);
            Assert.That(SpineAnimationController.ShouldPlayTurnClip(1f, float.PositiveInfinity, 0.15f, 0.35f), Is.True, "first turn ever");
        }

        [Test]
        public void TurnClipStaysOffDuringDirectionSpam()
        {
            Assert.That(SpineAnimationController.ShouldPlayTurnClip(0.1f, 5f, 0.15f, 0.35f), Is.False, "barely running");
            Assert.That(SpineAnimationController.ShouldPlayTurnClip(1f, 0.2f, 0.15f, 0.35f), Is.False, "inside the cooldown");
        }

        // ----- Stop slide -----

        [Test]
        public void StopSlideEasesFromFullSpeedToZero()
        {
            Assert.That(Character2D5Controller.EaseStopSlide(5f, 5f, 1f), Is.EqualTo(5f).Within(1e-5f));
            Assert.That(Character2D5Controller.EaseStopSlide(5f, 5f, 0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(Character2D5Controller.EaseStopSlide(-5f, 5f, 1f), Is.EqualTo(-5f).Within(1e-5f), "keeps the direction");
        }

        [Test]
        public void StopSlideNeverRegainsSpeedAWallTook()
        {
            Assert.That(Character2D5Controller.EaseStopSlide(0f, 5f, 0.9f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(Character2D5Controller.EaseStopSlide(1f, 5f, 0.9f), Is.EqualTo(1f).Within(1e-5f));
        }

        // ----- Push -----

        [Test]
        public void PushOnlyReachesTheFacingSide()
        {
            Assert.That(PlayerPush.IsInFront(Vector3.zero, Vector3.right, new Vector3(1f, 0f, 0f)), Is.True);
            Assert.That(PlayerPush.IsInFront(Vector3.zero, Vector3.right, new Vector3(-1f, 0f, 0f)), Is.False);
            Assert.That(PlayerPush.IsInFront(Vector3.zero, Vector3.left, new Vector3(-1f, 0f, 0f)), Is.True);
        }

        // ----- Wall-jump walls -----

        private bool ProbeWallAtRight(bool marked, bool require)
        {
            var player = new GameObject("Probe Player");
            owned.Add(player);
            player.SetActive(false);
            var capsule = player.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.5f;
            var rb = player.AddComponent<Rigidbody>();
            rb.useGravity = false;
            var controller = player.AddComponent<Character2D5Controller>();
            player.SetActive(true);

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Character2D5Controller).GetField("rb", flags).SetValue(controller, rb);
            typeof(Character2D5Controller).GetField("col", flags).SetValue(controller, capsule);
            typeof(Character2D5Controller).GetField("requireWallJumpSurface", flags).SetValue(controller, require);

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            owned.Add(wall);
            wall.layer = 12;
            wall.transform.position = new Vector3(1f, 0f, 0f);
            wall.transform.localScale = new Vector3(1f, 4f, 4f);
            if (marked) wall.AddComponent<WallJumpSurface>();

            Physics.SyncTransforms();
            object[] args = { 1f, 0f };
            return (bool)typeof(Character2D5Controller).GetMethod("ProbeWall", flags).Invoke(controller, args);
        }

        [Test]
        public void MarkedWallCanBeSlidOn() => Assert.That(ProbeWallAtRight(marked: true, require: true), Is.True);

        [Test]
        public void PlainWallOnlyBlocks() => Assert.That(ProbeWallAtRight(marked: false, require: true), Is.False);

        [Test]
        public void TurningTheRequirementOffAcceptsAnyWallLayerWall() =>
            Assert.That(ProbeWallAtRight(marked: false, require: false), Is.True);
    }
}
