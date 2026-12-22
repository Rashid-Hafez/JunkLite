using NUnit.Framework;
using UnityEngine;

namespace junklite.Tests
{
    public sealed class XpOrbTests
    {
        [Test]
        public void OrbSharesAlwaysSumToTheReward()
        {
            var config = ScriptableObject.CreateInstance<XpOrbConfig>();
            try
            {
                foreach (int total in new[] { 1, 2, 7, 25, 26, 99, 100, 1000 })
                {
                    int count = config.OrbCountFor(total);
                    Assert.That(count, Is.InRange(1, Mathf.Max(config.minOrbs, config.maxOrbs)));
                    Assert.That(count, Is.LessThanOrEqualTo(total), "No orb may carry 0 XP.");
                    int sum = 0;
                    for (int i = 0; i < count; i++)
                    {
                        int share = XpOrbConfig.ShareFor(total, count, i);
                        Assert.That(share, Is.GreaterThan(0));
                        sum += share;
                    }
                    Assert.That(sum, Is.EqualTo(total));
                }
                Assert.That(config.OrbCountFor(0), Is.Zero);
            }
            finally { Object.DestroyImmediate(config); }
        }
    }
}
