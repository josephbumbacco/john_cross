using UnityEngine;

namespace JohnCross
{
    // Stats and visuals for one weapon. Create via Assets > Create > john_cross > Weapon, then add it
    // to the WeaponDatabase so it can be referenced over the network.
    [CreateAssetMenu(menuName = "john_cross/Weapon", fileName = "NewWeapon")]
    public class WeaponDefinition : ScriptableObject
    {
        public enum WeaponKind { Ranged, Melee }

        public string displayName = "Weapon";
        public WeaponKind kind = WeaponKind.Ranged;
        public Sprite sprite;
        public Color tint = Color.white;
        [Min(0.01f)] public float cooldown = 0.25f;
        [Min(0)] public int damage = 20;

        [Header("Ranged")]
        public float projectileSpeed = 18f;
        public float projectileLifetime = 1.5f;
        [Min(1)] public int projectilesPerShot = 1;
        [Tooltip("Total spread in degrees across all projectiles of one shot.")]
        public float spreadAngle;

        [Header("Melee")]
        public float range = 1.6f;
        [Tooltip("Width of the swing in degrees, centred on the aim direction.")]
        public float arcAngle = 110f;
        public float swingDuration = 0.15f;

        [Header("Held")]
        public Vector2 holdOffset = new Vector2(0.35f, 0.25f);
        public Vector2 holdScale = Vector2.one;

        public bool IsMelee => kind == WeaponKind.Melee;
    }
}
