using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Server-authoritative health shared by players and NPCs. What happens on death (dropping
    // weapons, respawning) is up to the components listening to Died.
    public class Health : NetworkBehaviour
    {
        public static readonly List<Health> All = new List<Health>();

        [SerializeField] int maxHealth = 100;

        public NetworkVariable<int> Current = new NetworkVariable<int>();
        public NetworkVariable<int> Kills = new NetworkVariable<int>();
        public NetworkVariable<int> Deaths = new NetworkVariable<int>();

        // Server only: (victim, attacker NetworkObjectId).
        public event Action<Health, ulong> Died;

        public int Max => maxHealth;
        public bool IsAlive => Current.Value > 0;
        public bool IsPlayer { get; private set; }

        SpriteRenderer[] _renderers;

        void Awake()
        {
            _renderers = GetComponentsInChildren<SpriteRenderer>(true);
            IsPlayer = GetComponent<PlayerController>() != null;
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsServer) Current.Value = maxHealth;
            Current.OnValueChanged += OnHealthChanged;
            OnHealthChanged(0, Current.Value);
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            Current.OnValueChanged -= OnHealthChanged;
        }

        void OnHealthChanged(int previous, int current)
        {
            foreach (var r in _renderers) r.enabled = current > 0;
        }

        // Server only.
        public void TakeDamage(int amount, ulong attackerObjectId)
        {
            if (!IsServer || !IsAlive) return;

            Current.Value = Mathf.Max(0, Current.Value - amount);
            if (Current.Value > 0) return;

            Deaths.Value++;
            if (attackerObjectId != NetworkObjectId
                && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(attackerObjectId, out var attacker)
                && attacker.TryGetComponent(out Health attackerHealth))
                attackerHealth.Kills.Value++;

            Died?.Invoke(this, attackerObjectId);
        }

        // Server only.
        public void Revive()
        {
            if (IsServer) Current.Value = maxHealth;
        }

        // Server only. Does not revive the dead.
        public void Heal(int amount)
        {
            if (IsServer && IsAlive) Current.Value = Mathf.Min(maxHealth, Current.Value + amount);
        }
    }
}
