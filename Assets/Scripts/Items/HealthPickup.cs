using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Health potion on the ground: a hurt player who walks over it is healed. Server-driven.
    public class HealthPickup : NetworkBehaviour
    {
        public static readonly List<HealthPickup> All = new List<HealthPickup>();

        [SerializeField] int healAmount = 40;
        [SerializeField] float pickupRadius = 0.8f;
        [SerializeField] float lifetime = 45f;

        float _despawnAt;
        Vector3 _baseScale;

        public static HealthPickup Spawn(HealthPickup prefab, Vector2 position)
        {
            var nm = NetworkManager.Singleton;
            if (prefab == null || nm == null || !nm.IsServer) return null;

            var pickup = Instantiate(prefab, position, Quaternion.identity);
            pickup.NetworkObject.Spawn(destroyWithScene: true);
            return pickup;
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _baseScale = transform.localScale;
            if (IsServer) _despawnAt = Time.time + lifetime;
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
        }

        void Update()
        {
            // Gentle pulse so potions stand out on the floor.
            transform.localScale = _baseScale * (1f + 0.1f * Mathf.Sin(Time.time * 5f));
        }

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            if (Time.time >= _despawnAt)
            {
                NetworkObject.Despawn();
                return;
            }

            foreach (var h in Health.All)
            {
                if (!h.IsPlayer || !h.IsAlive || h.Current.Value >= h.Max) continue;
                if (((Vector2)h.transform.position - (Vector2)transform.position).sqrMagnitude > pickupRadius * pickupRadius) continue;

                h.Heal(healAmount);
                NetworkObject.Despawn();
                return;
            }
        }
    }
}
