using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 角色头像与详情立绘索引表（存放于 Assets/Resources/CharacterPortraitCatalog.asset），
    /// 直接引用位于 Assets/Art/Portraits/ 下的 Sprite，避免将美术 PNG 移入 Resources 目录。
    /// </summary>
    [CreateAssetMenu(fileName = "CharacterPortraitCatalog", menuName = "StarFormation/Character Portrait Catalog")]
    public class CharacterPortraitCatalog : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string unitId;
            public Sprite avatarSprite;
            public Sprite portraitSprite;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        private Dictionary<string, Entry> _lookup;

        public IReadOnlyList<Entry> Entries => entries;

        private void OnEnable()
        {
            _lookup = null;
        }

        private void OnValidate()
        {
            _lookup = null;
        }

        /// <summary>
        /// 按 unitId 查找头像 Sprite（空安全，未命中或 Sprite 为空时返回 false）。
        /// </summary>
        public bool TryGetAvatar(string unitId, out Sprite sprite)
        {
            sprite = null;
            if (!TryGetEntry(unitId, out Entry entry) || entry.avatarSprite == null)
            {
                return false;
            }

            sprite = entry.avatarSprite;
            return true;
        }

        /// <summary>
        /// 按 unitId 查找详情立绘 Sprite（空安全，未命中或 Sprite 为空时返回 false）。
        /// </summary>
        public bool TryGetPortrait(string unitId, out Sprite sprite)
        {
            sprite = null;
            if (!TryGetEntry(unitId, out Entry entry) || entry.portraitSprite == null)
            {
                return false;
            }

            sprite = entry.portraitSprite;
            return true;
        }

        /// <summary>
        /// 替换全部索引项并重置内部字典缓存（供 Editor 同步工具与 EditMode 测试使用）。
        /// </summary>
        public void SetEntries(IEnumerable<Entry> newEntries)
        {
            if (entries == null)
            {
                entries = new List<Entry>();
            }
            else
            {
                entries.Clear();
            }

            if (newEntries != null)
            {
                foreach (Entry item in newEntries)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.unitId))
                    {
                        continue;
                    }

                    entries.Add(new Entry
                    {
                        unitId = item.unitId.Trim(),
                        avatarSprite = item.avatarSprite,
                        portraitSprite = item.portraitSprite
                    });
                }
            }

            InvalidateCache();
        }

        /// <summary>
        /// 清空内部查表缓存，下次查询时按当前 entries 重建。
        /// </summary>
        public void InvalidateCache()
        {
            _lookup = null;
        }

        private bool TryGetEntry(string unitId, out Entry entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            EnsureLookupBuilt();
            return _lookup.TryGetValue(unitId.Trim(), out entry) && entry != null;
        }

        private void EnsureLookupBuilt()
        {
            if (_lookup != null)
            {
                return;
            }

            _lookup = new Dictionary<string, Entry>(StringComparer.Ordinal);
            if (entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                Entry item = entries[i];
                if (item == null || string.IsNullOrWhiteSpace(item.unitId))
                {
                    continue;
                }

                string key = item.unitId.Trim();
                _lookup[key] = item;
            }
        }
    }
}
