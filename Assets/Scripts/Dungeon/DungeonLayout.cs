using System.Collections.Generic;
using UnityEngine;

namespace JohnCross
{
    // A grid of floor tiles made of rectangular rooms joined by corridors. Generation is deterministic
    // for a given seed, so every peer builds the same dungeon from the seed the server shares.
    // Tile (x, y) covers world space [x, x+1) x [y, y+1).
    public class DungeonLayout
    {
        public class Room
        {
            public RectInt Rect;
            public int EnemyCount;
            public bool HasElite;
            public Vector2 Center => Rect.center;
        }

        public const int Width = 120;
        public const int Height = 90;
        const int TargetRooms = 8;
        const int CorridorWidth = 2;
        const int MinRoomWidth = 13, MaxRoomWidth = 19;   // exclusive max
        const int MinRoomHeight = 11, MaxRoomHeight = 16; // exclusive max
        const int RoomSpacing = 9; // minimum wall tiles between rooms, so hallways are at least this long

        public readonly int Seed;
        public readonly List<Room> Rooms = new List<Room>();
        public Room StartRoom => Rooms[0];

        readonly bool[,] _floor = new bool[Width, Height];

        public DungeonLayout(int seed)
        {
            Seed = seed;
            var rng = new System.Random(seed);
            PlaceRooms(rng);
            ConnectRooms();
            AssignEncounters(rng);
        }

        void PlaceRooms(System.Random rng)
        {
            for (int attempt = 0; attempt < 1000 && Rooms.Count < TargetRooms; attempt++)
            {
                int w = rng.Next(MinRoomWidth, MaxRoomWidth), h = rng.Next(MinRoomHeight, MaxRoomHeight);
                var rect = new RectInt(rng.Next(2, Width - w - 2), rng.Next(2, Height - h - 2), w, h);

                // Keep RoomSpacing tiles of wall between rooms.
                var padded = new RectInt(rect.x - RoomSpacing, rect.y - RoomSpacing,
                    rect.width + RoomSpacing * 2, rect.height + RoomSpacing * 2);
                bool overlaps = false;
                foreach (var room in Rooms)
                    if (padded.Overlaps(room.Rect)) { overlaps = true; break; }
                if (overlaps) continue;

                Rooms.Add(new Room { Rect = rect });
                Carve(rect);
            }
        }

        // Each room links to the nearest room placed before it, which yields a connected tree.
        void ConnectRooms()
        {
            for (int i = 1; i < Rooms.Count; i++)
            {
                int nearest = 0;
                float best = float.MaxValue;
                for (int j = 0; j < i; j++)
                {
                    float d = (Rooms[i].Center - Rooms[j].Center).sqrMagnitude;
                    if (d < best) { best = d; nearest = j; }
                }
                CarveCorridor(Vector2Int.FloorToInt(Rooms[i].Center), Vector2Int.FloorToInt(Rooms[nearest].Center));
            }
        }

        void CarveCorridor(Vector2Int from, Vector2Int to)
        {
            // Horizontal leg along from.y, then vertical leg along to.x.
            Carve(new RectInt(Mathf.Min(from.x, to.x), from.y, Mathf.Abs(to.x - from.x) + CorridorWidth, CorridorWidth));
            Carve(new RectInt(to.x, Mathf.Min(from.y, to.y), CorridorWidth, Mathf.Abs(to.y - from.y) + CorridorWidth));
        }

        // Room 0 is the safe start. The room farthest from it always has an elite; other rooms have a
        // chance of one, up to about a third of the enemy rooms.
        void AssignEncounters(System.Random rng)
        {
            if (Rooms.Count < 2) return;
            int farthest = 1;
            for (int i = 1; i < Rooms.Count; i++)
                if ((Rooms[i].Center - StartRoom.Center).sqrMagnitude > (Rooms[farthest].Center - StartRoom.Center).sqrMagnitude)
                    farthest = i;

            int maxElites = Mathf.Max(1, (Rooms.Count - 1) / 3);
            Rooms[farthest].HasElite = true;
            int elites = 1;
            for (int i = 1; i < Rooms.Count; i++)
            {
                var room = Rooms[i];
                if (i != farthest && elites < maxElites && rng.NextDouble() < 0.3)
                {
                    room.HasElite = true;
                    elites++;
                }
                room.EnemyCount = room.HasElite ? rng.Next(1, 3) : rng.Next(2, 5);
            }
        }

        void Carve(RectInt rect)
        {
            for (int x = rect.xMin; x < rect.xMax; x++)
                for (int y = rect.yMin; y < rect.yMax; y++)
                    if (x > 0 && y > 0 && x < Width - 1 && y < Height - 1)
                        _floor[x, y] = true;
        }

        // --- Queries ---

        public bool IsFloor(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _floor[x, y];

        public bool IsFloor(Vector2 p) => IsFloor(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));

        // A wall is any non-floor tile touching floor (including diagonally).
        public bool IsWall(int x, int y)
        {
            if (IsFloor(x, y)) return false;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (IsFloor(x + dx, y + dy)) return true;
            return false;
        }

        // True if a square of half-size `radius` centred on p lies entirely on floor.
        public bool IsWalkable(Vector2 p, float radius)
        {
            return IsFloor(new Vector2(p.x - radius, p.y - radius)) && IsFloor(new Vector2(p.x + radius, p.y - radius))
                && IsFloor(new Vector2(p.x - radius, p.y + radius)) && IsFloor(new Vector2(p.x + radius, p.y + radius));
        }

        // Moves with wall sliding: each axis is applied separately and dropped if it would hit a wall.
        public Vector2 Move(Vector2 from, Vector2 delta, float radius)
        {
            var pos = from;
            var tryX = new Vector2(pos.x + delta.x, pos.y);
            if (IsWalkable(tryX, radius)) pos = tryX;
            var tryY = new Vector2(pos.x, pos.y + delta.y);
            if (IsWalkable(tryY, radius)) pos = tryY;
            return pos;
        }

        public int RoomIndexAt(Vector2 p)
        {
            for (int i = 0; i < Rooms.Count; i++)
                if (Rooms[i].Rect.Contains(Vector2Int.FloorToInt(p))) return i;
            return -1;
        }

        public Vector2 RandomPointInRoom(Room room, float margin = 1f)
        {
            var r = room.Rect;
            return new Vector2(Random.Range(r.xMin + margin, r.xMax - margin), Random.Range(r.yMin + margin, r.yMax - margin));
        }
    }
}
