using System.Collections.Generic;
using UnityEngine;

namespace JohnCross
{
    // Every weapon in the game. A weapon's id on the network is its index in this list, so append
    // new weapons rather than reordering. Lives at Resources/WeaponDatabase.
    [CreateAssetMenu(menuName = "john_cross/Weapon Database", fileName = "WeaponDatabase")]
    public class WeaponDatabase : ScriptableObject
    {
        public List<WeaponDefinition> weapons = new List<WeaponDefinition>();
        public WeaponPickup pickupPrefab;

        static WeaponDatabase _instance;

        public static WeaponDatabase Instance
        {
            get
            {
                if (_instance == null) _instance = Resources.Load<WeaponDatabase>("WeaponDatabase");
                return _instance;
            }
        }

        public static WeaponDefinition Get(int id) =>
            id >= 0 && id < Instance.weapons.Count ? Instance.weapons[id] : null;

        public static int IdOf(WeaponDefinition weapon) => Instance.weapons.IndexOf(weapon);
    }
}
