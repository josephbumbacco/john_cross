using System.Collections;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Attacks with the equipped weapon. The owner predicts cooldowns and the melee swing animation;
    // the server validates, spawns projectiles and applies melee damage.
    [RequireComponent(typeof(PlayerInventory), typeof(Health))]
    public class PlayerCombat : NetworkBehaviour
    {
        const float TargetRadius = 0.4f;

        [SerializeField] Bullet bulletPrefab;
        [SerializeField] SpriteRenderer weaponRenderer;
        [SerializeField] SwingArcEffect swingArc;
        [SerializeField] float muzzleOffset = 0.7f;

        PlayerInventory _inventory;
        Health _health;
        float _nextAttackClient;
        float _nextAttackServer;
        Coroutine _swing;

        void Awake()
        {
            _inventory = GetComponent<PlayerInventory>();
            _health = GetComponent<Health>();
        }

        public override void OnNetworkSpawn()
        {
            _inventory.Changed += RefreshHeldWeapon;
            RefreshHeldWeapon();
        }

        public override void OnNetworkDespawn()
        {
            _inventory.Changed -= RefreshHeldWeapon;
        }

        // Owner only.
        public void TryAttack(Vector2 direction)
        {
            var weapon = _inventory.Equipped;
            if (weapon == null || !_health.IsAlive || Time.time < _nextAttackClient) return;

            _nextAttackClient = Time.time + weapon.cooldown;
            if (weapon.IsMelee) PlaySwing(weapon);
            AttackRpc(transform.position, direction);
        }

        [Rpc(SendTo.Server)]
        void AttackRpc(Vector2 origin, Vector2 direction)
        {
            var weapon = _inventory.Equipped;
            if (weapon == null || !_health.IsAlive || Time.time < _nextAttackServer) return;
            _nextAttackServer = Time.time + weapon.cooldown * 0.9f; // small slack for jitter

            direction = direction.normalized;
            if (weapon.IsMelee)
            {
                MeleeHit(weapon, origin, direction);
                SwingRpc();
            }
            else
            {
                FireProjectiles(weapon, origin, direction);
            }
        }

        void FireProjectiles(WeaponDefinition weapon, Vector2 origin, Vector2 direction)
        {
            int count = weapon.projectilesPerShot;
            for (int i = 0; i < count; i++)
            {
                float angle = count == 1 ? 0f : Mathf.Lerp(-weapon.spreadAngle / 2f, weapon.spreadAngle / 2f, i / (count - 1f));
                Vector2 dir = Quaternion.Euler(0, 0, angle) * direction;
                var bullet = Instantiate(bulletPrefab, origin + dir * muzzleOffset, Quaternion.identity);
                bullet.Init(NetworkObjectId, dir, weapon.projectileSpeed, weapon.damage, weapon.projectileLifetime);
                bullet.NetworkObject.Spawn(destroyWithScene: true);
            }
        }

        void MeleeHit(WeaponDefinition weapon, Vector2 origin, Vector2 direction)
        {
            float reach = weapon.range + TargetRadius;
            foreach (var target in Health.All.ToArray())
            {
                if (target.NetworkObjectId == NetworkObjectId || !target.IsAlive) continue;

                Vector2 toTarget = (Vector2)target.transform.position - origin;
                if (toTarget.sqrMagnitude > reach * reach) continue;
                if (toTarget.magnitude > TargetRadius && Vector2.Angle(direction, toTarget) > weapon.arcAngle / 2f) continue;

                target.TakeDamage(weapon.damage, NetworkObjectId);
            }
        }

        // The owner already played the swing locally.
        [Rpc(SendTo.NotOwner)]
        void SwingRpc()
        {
            var weapon = _inventory.Equipped;
            if (weapon != null && weapon.IsMelee) PlaySwing(weapon);
        }

        void RefreshHeldWeapon()
        {
            if (weaponRenderer == null) return;
            var weapon = _inventory.Equipped;
            if (_swing != null) StopCoroutine(_swing);
            _swing = null;

            weaponRenderer.sprite = weapon != null ? weapon.sprite : null;
            weaponRenderer.color = weapon != null ? weapon.tint : Color.white;
            var t = weaponRenderer.transform;
            t.localPosition = weapon != null ? (Vector3)weapon.holdOffset : Vector3.zero;
            t.localScale = weapon != null ? new Vector3(weapon.holdScale.x, weapon.holdScale.y, 1f) : Vector3.one;
            t.localRotation = Quaternion.identity;
        }

        void PlaySwing(WeaponDefinition weapon)
        {
            // The arc's outer edge matches MeleeHit's reach, so the effect shows exactly what can be hit.
            if (swingArc != null) swingArc.Play(weapon.arcAngle, weapon.range + TargetRadius, weapon.swingDuration);

            if (weaponRenderer == null) return;
            if (_swing != null) StopCoroutine(_swing);
            _swing = StartCoroutine(Swing(weapon));
        }

        IEnumerator Swing(WeaponDefinition weapon)
        {
            var t = weaponRenderer.transform;
            float half = weapon.arcAngle / 2f;
            for (float elapsed = 0f; elapsed < weapon.swingDuration; elapsed += Time.deltaTime)
            {
                t.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(half, -half, elapsed / weapon.swingDuration));
                yield return null;
            }
            t.localRotation = Quaternion.identity;
            _swing = null;
        }
    }
}
