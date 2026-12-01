using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Weapon slots. The server owns the slot contents; the owning client picks which slot is equipped
    // so switching feels instant.
    public class PlayerInventory : NetworkBehaviour
    {
        public const int MaxSlots = 3;
        public const float InteractRadius = 1.2f;

        public static readonly List<PlayerInventory> All = new List<PlayerInventory>();

        [SerializeField] WeaponDefinition primaryWeapon;

        public NetworkList<int> Slots = new NetworkList<int>();
        public NetworkVariable<int> EquippedSlot = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // Raised locally on every peer when the slots or the equipped slot change.
        public event Action Changed;

        public int EquippedIndex => Slots.Count == 0 ? -1 : Mathf.Clamp(EquippedSlot.Value, 0, Slots.Count - 1);
        public WeaponDefinition Equipped => EquippedIndex < 0 ? null : WeaponDatabase.Get(Slots[EquippedIndex]);
        public bool IsFull => Slots.Count >= MaxSlots;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            Slots.OnListChanged += OnSlotsChanged;
            EquippedSlot.OnValueChanged += OnEquippedChanged;
            if (IsServer) ResetToPrimary();
            Changed?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            Slots.OnListChanged -= OnSlotsChanged;
            EquippedSlot.OnValueChanged -= OnEquippedChanged;
        }

        void OnSlotsChanged(NetworkListEvent<int> change)
        {
            if (IsOwner && Slots.Count > 0 && EquippedSlot.Value >= Slots.Count)
                EquippedSlot.Value = Slots.Count - 1;
            Changed?.Invoke();
        }

        void OnEquippedChanged(int previous, int current) => Changed?.Invoke();

        public bool Has(int weaponId) => Slots.Contains(weaponId);

        // --- Owner ---

        public void Select(int slot)
        {
            if (IsOwner && slot >= 0 && slot < Slots.Count) EquippedSlot.Value = slot;
        }

        public void Cycle(int direction)
        {
            if (Slots.Count > 0) Select((EquippedIndex + direction + Slots.Count) % Slots.Count);
        }

        // Swap the equipped weapon for the nearest one on the ground (or just take it if a slot is free).
        [Rpc(SendTo.Server)]
        public void InteractRpc()
        {
            var pickup = WeaponPickup.Nearest(transform.position, InteractRadius);
            if (pickup == null || Has(pickup.WeaponId.Value) || !GetComponent<Health>().IsAlive) return;

            if (TryAdd(pickup.WeaponId.Value))
            {
                pickup.NetworkObject.Despawn();
                return;
            }

            int index = EquippedIndex;
            int dropped = Slots[index];
            Slots[index] = pickup.WeaponId.Value;
            pickup.Become(dropped);
        }

        // --- Server ---

        public void ResetToPrimary()
        {
            Slots.Clear();
            int id = WeaponDatabase.IdOf(primaryWeapon);
            if (id >= 0) Slots.Add(id);
        }

        public bool TryAdd(int weaponId)
        {
            if (!IsServer || IsFull || Has(weaponId) || WeaponDatabase.Get(weaponId) == null) return false;
            Slots.Add(weaponId);
            return true;
        }

        public void DropAll()
        {
            var ids = new List<int>();
            foreach (var id in Slots) ids.Add(id);
            Slots.Clear();
            WeaponPickup.SpawnScattered(ids, transform.position);
        }
    }
}
