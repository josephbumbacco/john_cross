using UnityEngine;

namespace JohnCross
{
    // Gameplay-facing access to the current dungeon layout (set by DungeonManager on every peer).
    public static class Dungeon
    {
        public static DungeonLayout Current { get; set; }

        public static bool IsReady => Current != null;

        public static bool IsWalkable(Vector2 p, float radius = 0f) => Current != null && Current.IsWalkable(p, radius);

        public static Vector2 Move(Vector2 from, Vector2 delta, float radius) =>
            Current != null ? Current.Move(from, delta, radius) : from + delta;

        public static Vector2 RandomSpawnPoint() =>
            Current != null ? Current.RandomPointInRoom(Current.StartRoom, 1.5f) : Vector2.zero;

        // Returns `desired` if it is on floor, otherwise `fallback` (used to keep drops out of walls).
        public static Vector2 OnFloor(Vector2 desired, Vector2 fallback) =>
            IsWalkable(desired, 0.2f) ? desired : fallback;
    }
}
