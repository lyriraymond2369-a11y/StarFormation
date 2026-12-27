using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 只读房间数据库接口，支持按 roomId 唯一查询、按节点类型分组读取以及按层数和种子进行加权筛选。
    /// </summary>
    public interface IRoomDatabase
    {
        int Count { get; }
        IReadOnlyList<RoomDefinition> AllRooms { get; }
        bool Contains(string roomId);
        bool TryGetRoom(string roomId, out RoomDefinition room);
        RoomDefinition GetRoom(string roomId);
        IReadOnlyList<RoomDefinition> GetRoomsByType(MapNodeType nodeType);
        RoomDefinition SelectRoom(MapNodeType nodeType, int layer, int seed);
        bool TrySelectRoom(MapNodeType nodeType, int layer, int seed, out RoomDefinition room);
    }

    /// <summary>
    /// 房间数据库内存实现（不可变、线程安全只读快照，零 UnityEngine 依赖）：
    /// 按 roomId 建唯一索引并按 <see cref="MapNodeType"/> 分组，支持外部注入默认实例与确定性加权选房。
    /// </summary>
    public sealed class RoomDatabase : IRoomDatabase
    {
        private static readonly object DefaultLock = new object();
        private static RoomDatabase _injectedDefault;

        /// <summary>空房间数据库快照。</summary>
        public static readonly RoomDatabase Empty = new RoomDatabase(Array.Empty<RoomDefinition>());

        private readonly IReadOnlyList<RoomDefinition> _allRooms;
        private readonly IReadOnlyDictionary<string, RoomDefinition> _byRoomId;
        private readonly IReadOnlyDictionary<MapNodeType, IReadOnlyList<RoomDefinition>> _byNodeType;

        /// <summary>当前生效的默认房间数据库（优先返回已注入数据库，否则返回空库）。</summary>
        public static RoomDatabase Default
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault ?? Empty;
                }
            }
        }

        /// <summary>是否存在外部注入的默认房间数据库。</summary>
        public static bool HasInjectedDefault
        {
            get
            {
                lock (DefaultLock)
                {
                    return _injectedDefault != null;
                }
            }
        }

        /// <summary>注入外部房间数据库（如 Unity Resources JSON 加载结果）。</summary>
        public static void SetDefault(RoomDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }

            lock (DefaultLock)
            {
                _injectedDefault = database;
            }
        }

        /// <summary>清除外部注入默认库（主要用于测试隔离）。</summary>
        public static void ResetDefault()
        {
            lock (DefaultLock)
            {
                _injectedDefault = null;
            }
        }

        public int Count => _allRooms.Count;
        public IReadOnlyList<RoomDefinition> AllRooms => _allRooms;

        public RoomDatabase(IEnumerable<RoomDefinition> rooms)
        {
            if (rooms == null)
            {
                throw new ArgumentNullException(nameof(rooms));
            }

            var all = new List<RoomDefinition>();
            var byId = new Dictionary<string, RoomDefinition>(StringComparer.Ordinal);
            var grouped = new Dictionary<MapNodeType, List<RoomDefinition>>();

            foreach (RoomDefinition room in rooms)
            {
                if (room == null)
                {
                    throw new RoomDataValidationException("RoomDatabase cannot contain null RoomDefinition.", "$");
                }

                if (byId.ContainsKey(room.RoomId))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate roomId '{room.RoomId}' in RoomDatabase.",
                        "roomId");
                }

                all.Add(room);
                byId.Add(room.RoomId, room);

                if (!grouped.TryGetValue(room.NodeType, out List<RoomDefinition> bucket))
                {
                    bucket = new List<RoomDefinition>();
                    grouped.Add(room.NodeType, bucket);
                }

                bucket.Add(room);
            }

            var readonlyGrouped = new Dictionary<MapNodeType, IReadOnlyList<RoomDefinition>>(grouped.Count);
            foreach (KeyValuePair<MapNodeType, List<RoomDefinition>> kv in grouped)
            {
                readonlyGrouped.Add(kv.Key, Array.AsReadOnly(kv.Value.ToArray()));
            }

            _allRooms = all.Count == 0 ? Array.Empty<RoomDefinition>() : Array.AsReadOnly(all.ToArray());
            _byRoomId = new ReadOnlyDictionary<string, RoomDefinition>(byId);
            _byNodeType = new ReadOnlyDictionary<MapNodeType, IReadOnlyList<RoomDefinition>>(readonlyGrouped);
        }

        public bool Contains(string roomId)
        {
            if (string.IsNullOrWhiteSpace(roomId))
            {
                return false;
            }

            return _byRoomId.ContainsKey(roomId.Trim());
        }

        public bool TryGetRoom(string roomId, out RoomDefinition room)
        {
            if (string.IsNullOrWhiteSpace(roomId))
            {
                room = null;
                return false;
            }

            return _byRoomId.TryGetValue(roomId.Trim(), out room);
        }

        public RoomDefinition GetRoom(string roomId)
        {
            if (!TryGetRoom(roomId, out RoomDefinition room))
            {
                throw new KeyNotFoundException($"Room '{roomId}' was not found in RoomDatabase.");
            }

            return room;
        }

        public IReadOnlyList<RoomDefinition> GetRoomsByType(MapNodeType nodeType)
        {
            if (_byNodeType.TryGetValue(nodeType, out IReadOnlyList<RoomDefinition> rooms))
            {
                return rooms;
            }

            return Array.Empty<RoomDefinition>();
        }

        public RoomDefinition SelectRoom(MapNodeType nodeType, int layer, int seed)
        {
            if (!TrySelectRoom(nodeType, layer, seed, out RoomDefinition selected))
            {
                throw new InvalidOperationException(
                    $"No eligible room found for nodeType '{nodeType}' at layer {layer} with weight > 0.");
            }

            return selected;
        }

        public bool TrySelectRoom(MapNodeType nodeType, int layer, int seed, out RoomDefinition room)
        {
            if (layer < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer, "Layer must be >= 1.");
            }

            IReadOnlyList<RoomDefinition> bucket = GetRoomsByType(nodeType);
            if (bucket.Count == 0)
            {
                room = null;
                return false;
            }

            var candidates = new List<RoomDefinition>(bucket.Count);
            long totalWeight = 0;

            for (int i = 0; i < bucket.Count; i++)
            {
                RoomDefinition candidate = bucket[i];
                if (layer >= candidate.LayerMin && layer <= candidate.LayerMax && candidate.Weight > 0)
                {
                    candidates.Add(candidate);
                    totalWeight += candidate.Weight;
                }
            }

            if (candidates.Count == 0 || totalWeight <= 0)
            {
                room = null;
                return false;
            }

            // 按 roomId 字典序固定候选排列，保证相同 seed 下与文件加载顺序无关。
            candidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.RoomId, b.RoomId));

            if (candidates.Count == 1)
            {
                room = candidates[0];
                return true;
            }

            var rng = new Random(seed);
            long roll = (long)(rng.NextDouble() * totalWeight);
            if (roll >= totalWeight)
            {
                roll = totalWeight - 1;
            }

            long cumulative = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                cumulative += candidates[i].Weight;
                if (roll < cumulative)
                {
                    room = candidates[i];
                    return true;
                }
            }

            room = candidates[candidates.Count - 1];
            return true;
        }
    }
}
