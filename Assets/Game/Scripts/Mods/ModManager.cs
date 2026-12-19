using UnityEngine;
using System;

namespace junklite
{
    [RequireComponent(typeof(ModExecutionRunner))]
    public class ModManager : MonoBehaviour
    {
        #region Fields

        /// <summary>CMA: the one equipment slot (the old active mods). Never more, never locked.</summary>
        public const int EquipmentSlots = 1;

        [Header("Mod Slots")]
        [Tooltip("Most mod slots the upgrade tree can unlock.")]
        [SerializeField] private int maxPassiveSlots = 4;
        [Tooltip("Mod slots unlocked from the start; Mod Slot upgrade nodes add to these.")]
        [SerializeField] private int unlockedPassiveSlots = 2;

        // Equipped mods
        private ModInstance[] activeSlots;
        private ModInstance[] passiveSlots;

        // References
        private WeaponManager weaponManager;
        private PlayerCharacter playerCharacter;
        private ModExecutionRunner executionRunner;

        private bool isActive;
        private bool developerSlotOverride;
        private int basePassiveSlots;

        #endregion

        #region Properties

        public int UnlockedActiveSlots => EquipmentSlots;
        public int UnlockedPassiveSlots => unlockedPassiveSlots;
        public int MaxActiveSlots => EquipmentSlots;
        public int MaxPassiveSlots => maxPassiveSlots;
        public bool IsActive => isActive;

        public event Action OnModSlotsChanged;
        public event Action<int> OnActiveModActivated;
        public event Action<int> OnActiveModReady;

        #endregion

        #region Unity

        private void Awake()
        {
            weaponManager = GetComponent<WeaponManager>();
            playerCharacter = GetComponent<PlayerCharacter>();
            executionRunner = GetComponent<ModExecutionRunner>();
            if (executionRunner == null)
                executionRunner = gameObject.AddComponent<ModExecutionRunner>();

            activeSlots = new ModInstance[EquipmentSlots];
            maxPassiveSlots = Mathf.Max(0, maxPassiveSlots);
            passiveSlots = new ModInstance[maxPassiveSlots];

            unlockedPassiveSlots = Mathf.Clamp(unlockedPassiveSlots, 0, maxPassiveSlots);
            // The prefab's starting count is the floor; Mod Slot upgrade nodes add to it.
            basePassiveSlots = unlockedPassiveSlots;
        }

        private void OnEnable()
        {
            if (weaponManager != null)
                weaponManager.OnEnemyHit += OnEnemyHit;

            // Mods are always live: there is no combat mode to enter. Installed mods are
            // enabled while this component is, and disabled (executions cancelled) with it.
            Activate();
        }

        private void OnDisable()
        {
            Deactivate();

            if (weaponManager != null)
                weaponManager.OnEnemyHit -= OnEnemyHit;
        }

        #endregion

        #region Enable / Disable

        private void Activate()
        {
            if (isActive) return;
            isActive = true;

            for (int i = 0; i < unlockedPassiveSlots; i++)
            {
                var mod = passiveSlots[i];
                if (mod != null && !mod.IsBroken)
                    mod.Data.OnCombatModeEntered(mod, playerCharacter);
            }

            for (int i = 0; i < EquipmentSlots; i++)
            {
                var mod = activeSlots[i];
                if (mod != null && !mod.IsBroken)
                    mod.Data.OnCombatModeEntered(mod, playerCharacter);
            }

            OnModSlotsChanged?.Invoke();
        }

        private void Deactivate()
        {
            if (!isActive) return;

            executionRunner?.CancelAll();

            for (int i = 0; i < unlockedPassiveSlots; i++)
            {
                var mod = passiveSlots[i];
                if (mod != null && !mod.IsBroken)
                    mod.Data.OnCombatModeExited(mod, playerCharacter);
            }

            for (int i = 0; i < EquipmentSlots; i++)
            {
                var mod = activeSlots[i];
                if (mod != null && !mod.IsBroken)
                    mod.Data.OnCombatModeExited(mod, playerCharacter);
            }

            isActive = false;
            OnModSlotsChanged?.Invoke();
        }

        #endregion

        #region Hit Notification

        private void OnEnemyHit(EnemyCharacter enemy, float damageDealt)
        {
            if (!isActive) return;

            for (int i = 0; i < unlockedPassiveSlots; i++)
            {
                var mod = passiveSlots[i];
                if (mod == null || mod.IsBroken) continue;
                if (mod.Data is PassiveModData passive)
                {
                    passive.OnHitRegistered(mod, playerCharacter, enemy, damageDealt);

                    if (mod.IsBroken)
                    {
                        // Stays in the slot as BROKEN until the player moves it to inventory.
                        mod.Data.OnCombatModeExited(mod, playerCharacter);
                        OnModSlotsChanged?.Invoke();
                    }
                }
            }

            for (int i = 0; i < EquipmentSlots; i++)
            {
                var mod = activeSlots[i];
                if (mod == null || mod.IsBroken) continue;
                if (mod.Data is ActiveModData active)
                {
                    bool wasReady = active.CanActivate(mod, playerCharacter);
                    active.OnHitRegistered(mod, playerCharacter, enemy, damageDealt);
                    bool nowReady = active.CanActivate(mod, playerCharacter);

                    if (!wasReady && nowReady)
                        OnActiveModReady?.Invoke(i);
                }
            }
        }

        #endregion

        #region Activation

        /// <summary>
        /// Try to activate an active mod by slot index. Called from player input.
        /// </summary>
        public bool TryActivateMod(int activeSlotIndex)
        {
            if (!isActive) return false;
            if (activeSlotIndex < 0 || activeSlotIndex >= EquipmentSlots) return false;
            var mod = activeSlots[activeSlotIndex];
            if (mod == null || mod.IsBroken) return false;
            if (mod.Data is not ActiveModData active) return false;

            bool used = active.TryActivate(mod, playerCharacter, executionRunner);
            if (used)
            {
                PlayModActivationSfx(active);
                mod.ConsumeDurability();
                OnActiveModActivated?.Invoke(activeSlotIndex);
                if (mod.IsBroken)
                {
                    // Stays in the slot as BROKEN until the player moves it to inventory.
                    // The final use still finishes: the execution runner owns its cleanup.
                    mod.Data.OnCombatModeExited(mod, playerCharacter);
                }
                OnModSlotsChanged?.Invoke();
            }
            return used;
        }

        #endregion

        #region Equip / Unequip

        /// <summary>
        /// Place a mod directly into a specific slot. Validates mod type matches slot type.
        /// </summary>
        public bool EquipModAt(ModInstance mod, bool isActiveSlot, int slotIndex)
        {
            if (mod == null || mod.IsBroken) return false;

            // Type restriction: active mods → active slots, passive mods → passive slots
            if (isActiveSlot && !mod.IsActive) return false;
            if (!isActiveSlot && !mod.IsPassive) return false;

            var slots = isActiveSlot ? activeSlots : passiveSlots;
            int max = isActiveSlot ? EquipmentSlots : unlockedPassiveSlots;

            if (slotIndex < 0 || slotIndex >= max) return false;
            if (slots[slotIndex] != null) return false; // slot occupied

            slots[slotIndex] = mod;
            mod.Data.OnInstalled(mod, playerCharacter);

            // Enable the installed mod immediately when combat mode is already active.
            if (isActive)
                mod.Data.OnCombatModeEntered(mod, playerCharacter);

            OnModSlotsChanged?.Invoke();
            return true;
        }

        public bool EquipModAny(ModInstance mod)
        {
            if (mod == null || mod.IsBroken) return false;

            if (FindEquippedMod(mod.Data, out _, out _)) return false;

            if (mod.IsActive)
            {
                for (int i = 0; i < EquipmentSlots; i++)
                {
                    if (activeSlots[i] == null)
                        return EquipModAt(mod, true, i);
                }
            }
            else if (mod.IsPassive)
            {
                for (int i = 0; i < unlockedPassiveSlots; i++)
                {
                    if (passiveSlots[i] == null)
                        return EquipModAt(mod, false, i);
                }
            }

            return false; // no compatible slot — caller should put in inventory
        }

        /// <summary>
        /// Keep old name working for any code that calls TryEquipMod.
        /// </summary>
        public bool TryEquipMod(ModInstance mod) => EquipModAny(mod);

        public ModInstance UnequipMod(bool isActiveSlot, int slotIndex)
        {
            var slots = isActiveSlot ? activeSlots : passiveSlots;
            int max = isActiveSlot ? EquipmentSlots : unlockedPassiveSlots;

            if (slotIndex < 0 || slotIndex >= max) return null;

            ModInstance mod = slots[slotIndex];
            if (mod == null) return null;

            executionRunner?.Cancel(mod);

            if (isActive && !mod.IsBroken)
                mod.Data.OnCombatModeExited(mod, playerCharacter);

            mod.Data.OnRemoved(mod, playerCharacter);

            slots[slotIndex] = null;
            OnModSlotsChanged?.Invoke();
            return mod;
        }

        public ModInstance GetActiveMod(int index)
        {
            if (index < 0 || index >= activeSlots.Length) return null;
            return activeSlots[index];
        }

        public ModInstance GetPassiveMod(int index)
        {
            if (index < 0 || index >= passiveSlots.Length) return null;
            return passiveSlots[index];
        }

        #endregion

        #region Slot Management

        public void SwapSlots(bool isActive, int indexA, int indexB)
        {
            var slots = isActive ? activeSlots : passiveSlots;
            int max = isActive ? EquipmentSlots : unlockedPassiveSlots;

            if (indexA < 0 || indexA >= max) return;
            if (indexB < 0 || indexB >= max) return;

            (slots[indexA], slots[indexB]) = (slots[indexB], slots[indexA]);
            OnModSlotsChanged?.Invoke();
        }

        /// <summary>Developer override: unlock one more mod slot regardless of upgrades.</summary>
        public void UnlockPassiveSlot()
        {
            developerSlotOverride = true;
            if (unlockedPassiveSlots < maxPassiveSlots)
                SetUnlockedPassiveCount(unlockedPassiveSlots + 1);
        }

        /// <summary>
        /// Unlocked mod slots = the prefab's starting slots plus the Mod Slot nodes bought in the upgrade tree.
        /// Called by <see cref="PlayerRuntimeStats"/> on every upgrade change. Mods in slots that become locked
        /// are retained but suspended. The equipment slot is never locked and never grows.
        /// </summary>
        public void ApplyUnlockedSlots(int extraModSlots)
        {
            if (developerSlotOverride || passiveSlots == null) return;
            SetUnlockedPassiveCount(basePassiveSlots + Mathf.Max(0, extraModSlots));
        }

        private void SetUnlockedPassiveCount(int passive)
        {
            passive = Mathf.Clamp(passive, 0, maxPassiveSlots);
            if (passive == unlockedPassiveSlots) return;
            ResizeUnlocked(passiveSlots, ref unlockedPassiveSlots, passive);
            OnModSlotsChanged?.Invoke();
        }

        private void ResizeUnlocked(ModInstance[] slots, ref int unlocked, int count)
        {
            if (count == unlocked) return;
            for (int i = count; i < unlocked; i++)
            {
                var mod = slots[i];
                if (mod == null) continue;
                executionRunner?.Cancel(mod);
                if (isActive && !mod.IsBroken) mod.Data.OnCombatModeExited(mod, playerCharacter);
            }
            if (isActive)
                for (int i = unlocked; i < count; i++)
                    if (slots[i] != null && !slots[i].IsBroken)
                        slots[i].Data.OnCombatModeEntered(slots[i], playerCharacter);
            unlocked = count;
        }

        public void ClearDeveloperSlotOverride()
        {
            developerSlotOverride = false;
            PlayerUpgrades upgrades = PlayerUpgrades.Instance;
            ApplyUnlockedSlots(upgrades != null ? upgrades.ExtraModSlots(ModSlotKind.Passive) : 0);
        }

        #endregion

        #region Helpers

        public bool HasEmptyActiveSlot()
        {
            for (int i = 0; i < EquipmentSlots; i++)
                if (activeSlots[i] == null) return true;
            return false;
        }

        public bool HasEmptyPassiveSlot()
        {
            for (int i = 0; i < unlockedPassiveSlots; i++)
                if (passiveSlots[i] == null) return true;
            return false;
        }

        private void PlayModActivationSfx(ActiveModData active)
        {
            if (AudioManager.Instance == null || active == null || active.activationSfx == null || !active.activationSfx.IsValid)
                return;

            Vector3 position = playerCharacter != null ? playerCharacter.transform.position : transform.position;
            AudioManager.Instance.PlaySpatialAtPosition(active.activationSfx, position, spatialBlend: 0f);
        }


        public bool FindEquippedMod(ModData data, out bool isActiveSlot, out int foundIndex)
        {
            isActiveSlot = false;
            foundIndex = -1;
            if (data == null) return false;

            for (int i = 0; i < EquipmentSlots; i++)
            {
                if (activeSlots[i] != null && activeSlots[i].Data == data)
                {
                    isActiveSlot = true;
                    foundIndex = i;
                    return true;
                }
            }

            for (int i = 0; i < unlockedPassiveSlots; i++)
            {
                if (passiveSlots[i] != null && passiveSlots[i].Data == data)
                {
                    isActiveSlot = false;
                    foundIndex = i;
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
