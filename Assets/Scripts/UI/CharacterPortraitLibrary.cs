using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 角色头像/立绘自动加载缓存器：按 UnitId 从 Resources/CharacterPortraitCatalog 索引表查询 Sprite 并缓存结果
    /// （所有 PNG 保留在 Assets/Art/Portraits/；未命中时同样缓存 null，避免反复查表）。
    /// </summary>
    public static class CharacterPortraitLibrary
    {
        public const string CatalogResourcePath = "CharacterPortraitCatalog";

        private static readonly Dictionary<string, Sprite> AvatarCache =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private static readonly Dictionary<string, Sprite> PortraitCache =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private static CharacterPortraitCatalog _catalogOverride;
        private static bool _hasCatalogOverride;
        private static CharacterPortraitCatalog _cachedCatalog;
        private static bool _catalogLoadAttempted;

        /// <summary>
        /// 注入测试用 CharacterPortraitCatalog（传 null 时恢复默认 Resources 加载），同时清空查表缓存。
        /// </summary>
        public static void SetCatalogOverrideForTests(CharacterPortraitCatalog catalog)
        {
            _catalogOverride = catalog;
            _hasCatalogOverride = catalog != null;
            AvatarCache.Clear();
            PortraitCache.Clear();
        }

        /// <summary>
        /// 加载角色头像：优先从 Catalog 查 avatarSprite，若缺失则回退至 portraitSprite。
        /// </summary>
        public static Sprite LoadAvatar(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            string key = unitId.Trim();
            if (AvatarCache.TryGetValue(key, out Sprite cached))
            {
                return cached;
            }

            Sprite loaded = null;
            CharacterPortraitCatalog catalog = GetCatalog();
            if (catalog != null)
            {
                if (!catalog.TryGetAvatar(key, out loaded))
                {
                    catalog.TryGetPortrait(key, out loaded);
                }
            }

            AvatarCache[key] = loaded;
            return loaded;
        }

        /// <summary>
        /// 加载角色详情立绘：优先从 Catalog 查 portraitSprite，若缺失则回退至 avatarSprite。
        /// </summary>
        public static Sprite LoadPortrait(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            string key = unitId.Trim();
            if (PortraitCache.TryGetValue(key, out Sprite cached))
            {
                return cached;
            }

            Sprite loaded = null;
            CharacterPortraitCatalog catalog = GetCatalog();
            if (catalog != null)
            {
                if (!catalog.TryGetPortrait(key, out loaded))
                {
                    catalog.TryGetAvatar(key, out loaded);
                }
            }

            PortraitCache[key] = loaded;
            return loaded;
        }

        /// <summary>
        /// 清空头像、立绘与 Catalog 实例缓存（供 EditMode 测试或编辑器同步后刷新使用；保留测试注入覆写）。
        /// </summary>
        public static void ClearCache()
        {
            AvatarCache.Clear();
            PortraitCache.Clear();
            _cachedCatalog = null;
            _catalogLoadAttempted = false;
        }

        private static CharacterPortraitCatalog GetCatalog()
        {
            if (_hasCatalogOverride)
            {
                return _catalogOverride;
            }

            if (_catalogLoadAttempted)
            {
                return _cachedCatalog;
            }

            _catalogLoadAttempted = true;
            try
            {
                _cachedCatalog = Resources.Load<CharacterPortraitCatalog>(CatalogResourcePath);
            }
            catch (Exception)
            {
                _cachedCatalog = null;
            }

            return _cachedCatalog;
        }
    }
}
