using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace junklite.Tests
{
    /// <summary>CMA rules: one fixed equipment slot with infinite durability, mod slots unlock through the tree.</summary>
    public sealed class CmaSlotTests
    {
        private readonly System.Collections.Generic.List<Object> owned = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) Object.DestroyImmediate(owned[i]);
            owned.Clear();
        }

        [Test]
        public void InfiniteEquipmentNeverLosesDurabilityOrBreaks()
        {
            var equipment = Own(ScriptableObject.CreateInstance<DontBlinkMod>());
            equipment.maxDurability = 3f;
            equipment.durabilityPerUse = 1f;
            Assert.That(equipment.infiniteDurability, Is.True, "new equipment defaults to infinite durability");
            var instance = new ModInstance(equipment);

            for (int i = 0; i < 20; i++) instance.ConsumeDurability();

            Assert.That(instance.CurrentDurability, Is.EqualTo(3f));
            Assert.That(instance.IsBroken, Is.False);
        }

        [Test]
        public void EquipmentWithTheFlagOffAndModsStillWearOut()
        {
            var equipment = Own(ScriptableObject.CreateInstance<DontBlinkMod>());
            equipment.infiniteDurability = false;
            equipment.maxDurability = 2f;
            equipment.durabilityPerUse = 1f;
            var worn = new ModInstance(equipment);
            worn.ConsumeDurability();
            worn.ConsumeDurability();
            Assert.That(worn.IsBroken, Is.True);

            var mod = Own(ScriptableObject.CreateInstance<LifestealMod>());
            mod.maxDurability = 1f;
            mod.durabilityPerUse = 1f;
            var passive = new ModInstance(mod);
            passive.ConsumeDurability();
            Assert.That(passive.IsBroken, Is.True, "mods keep durability and break");
        }

        [Test]
        public void ThereIsExactlyOneEquipmentSlotAndModSlotsCapAtFour()
        {
            var root = Own(new GameObject("CMA Slots"));
            root.SetActive(false);
            var manager = root.AddComponent<ModManager>();
            typeof(ModManager).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(manager, null);

            manager.ApplyUnlockedSlots(10);
            Assert.That(manager.UnlockedActiveSlots, Is.EqualTo(1));
            Assert.That(manager.MaxActiveSlots, Is.EqualTo(1));
            Assert.That(manager.UnlockedPassiveSlots, Is.EqualTo(4), "mod slots stop at the maximum");

            var first = new ModInstance(Own(ScriptableObject.CreateInstance<DontBlinkMod>()));
            var second = new ModInstance(Own(ScriptableObject.CreateInstance<PulseBarrierMod>()));
            Assert.That(manager.EquipModAny(first), Is.True);
            Assert.That(manager.EquipModAny(second), Is.False, "a second piece of equipment has no slot");
            Assert.That(manager.EquipModAt(second, true, 1), Is.False);
        }

        [Test]
        public void TheTreeRejectsNodesThatUnlockEquipmentSlots()
        {
            UpgradeEffect equipmentSlot = UpgradeEffect.Slot(ModSlotKind.Active);
            Assert.That(equipmentSlot.IsValid(out string error), Is.False);
            StringAssert.Contains("equipment slot", error);
            Assert.That(UpgradeEffect.Slot(ModSlotKind.Passive).IsValid(out _), Is.True);
        }

        private T Own<T>(T value) where T : Object { owned.Add(value); return value; }
    }
}
