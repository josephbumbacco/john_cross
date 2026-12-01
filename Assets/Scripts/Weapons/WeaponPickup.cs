using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // A weapon lying on the ground. Players walk over it to take it when they have a free slot,
    // or press interact to swap it for their equipped weapon. Server-driven.
    public class WeaponPickup : NetworkBehaviour
    {
        public static readonly List<WeaponPickup> All = new List<WeaponPickup>();

        [SerializeField] float pickupRadius = 0.8f;
        [SerializeField] float lifetime = 30f;
        [SerializeField] float graceTime = 0.75f;
        [SerializeField] float spinSpeed = 90f;

        public NetworkVariable<int> WeaponId = new NetworkVariable<int>(-1);

        SpriteRenderer _sprite;
        int _initialWeaponId = -1; // server: applied in OnNetworkSpawn so it ships with the spawn
        float _despawnAt;
        float _pickupAfter;

        public WeaponDefinition Weapon => WeaponDatabase.Get(WeaponId.Value);

        void Awake()
        {
            _sprite = GetComponent<SpriteRenderer>();
        }

        // --- Server helpers ---

        public static WeaponPickup Spawn(int weaponId, Vector2 position)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || WeaponDatabase.Get(weaponId) == null) return null;

            var pickup = Instantiate(WeaponDatabase.Instance.pickupPrefab, position, Quaternion.identity);
            pickup._initialWeaponId = weaponId;
            pickup.NetworkObject.Spawn(destroyWithScene: true);
            return pickup;
        }

        public static void SpawnScattered(IReadOnlyList<int> weaponIds, Vector2 center, float radius = 0.9f)
        {
            for (int i = 0; i < weaponIds.Count; i++)
            {
                float angle = (i / (float)Mathf.Max(1, weaponIds.Count)) * Mathf.PI * 2f + Random.value;
                var offset = weaponIds.Count == 1 ? Vector2.zero : new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                Spawn(weaponIds[i], Dungeon.OnFloor(center + offset, center));
            }
        }

        public static WeaponPickup Nearest(Vector2 position, float maxDistance)
        {
            WeaponPickup best = null;
            float bestSqr = maxDistance * maxDistance;
            foreach (var pickup in All)
            {
                float sqr = ((Vector2)pickup.transform.position - position).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    best = pickup;
                    bestSqr = sqr;
                }
            }
            return best;
        }

        // Server: turn this pickup into a different weapon (used when a player swaps).
        public void Become(int weaponId)
        {
            WeaponId.Value = weaponId;
            ResetTimers();
        }

        // --- Lifecycle ---

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsServer)
            {
                if (_initialWeaponId >= 0) WeaponId.Value = _initialWeaponId;
                ResetTimers();
            }
            WeaponId.OnValueChanged += OnWeaponChanged;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            WeaponId.OnValueChanged -= OnWeaponChanged;
        }

        void OnWeaponChanged(int previous, int current) => Refresh();

        void Refresh()
        {
            var weapon = Weapon;
            _sprite.sprite = weapon != null ? weapon.sprite : null;
            _sprite.color = weapon != null ? weapon.tint : Color.white;
        }

        void ResetTimers()
        {
            _pickupAfter = Time.time + graceTime;
            _despawnAt = Time.time + lifetime;
        }

        void Update()
        {
            transform.Rotate(0, 0, spinSpeed * Time.deltaTime);
        }

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            if (Time.time >= _despawnAt)
            {
                NetworkObject.Despawn();
                return;
            }
            if (Time.time < _pickupAfter) return;

            foreach (var inventory in PlayerInventory.All)
            {
                if (!inventory.GetComponent<Health>().IsAlive) continue;
                if (((Vector2)inventory.transform.position - (Vector2)transform.position).sqrMagnitude > pickupRadius * pickupRadius) continue;
                if (!inventory.TryAdd(WeaponId.Value)) continue;

                NetworkObject.Despawn();
                return;
            }
        }
    }
}
