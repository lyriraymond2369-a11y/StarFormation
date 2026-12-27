using System;
using System.Collections.Generic;
using System.IO;
using StarGrid.UI;
using UnityEditor;
using UnityEngine;

namespace StarGrid.Editor
{
    /// <summary>
    /// 扫描 Assets/Art/Portraits/ 下的 *_avatar.png 与 *_portrait.png，自动生成/更新
    /// Assets/Resources/CharacterPortraitCatalog.asset 索引表（所有 PNG 保留在原美术目录）。
    /// </summary>
    public static class CharacterPortraitCatalogSyncTool
    {
        public const string PortraitsFolder = "Assets/Art/Portraits";
        public const string ResourcesFolder = "Assets/Resources";
        public const string CatalogAssetPath = "Assets/Resources/CharacterPortraitCatalog.asset";

        private const string AvatarSuffix = "_avatar";
        private const string PortraitSuffix = "_portrait";

        private static bool _isSyncing;
        private static bool _pendingAutoSync;

        [MenuItem("Tools/StarFormation/Sync Portrait Catalog")]
        public static void SyncPortraitCatalogMenu()
        {
            SyncPortraitCatalog(logResult: true);
        }

        public static void ScheduleAutoSync()
        {
            if (_isSyncing || _pendingAutoSync)
            {
                return;
            }

            _pendingAutoSync = true;
            EditorApplication.delayCall += RunPendingAutoSync;
        }

        private static void RunPendingAutoSync()
        {
            _pendingAutoSync = false;
            SyncPortraitCatalog(logResult: true);
        }

        public static CharacterPortraitCatalog SyncPortraitCatalog(bool logResult = true)
        {
            if (_isSyncing)
            {
                return AssetDatabase.LoadAssetAtPath<CharacterPortraitCatalog>(CatalogAssetPath);
            }

            _isSyncing = true;
            try
            {
                EnsureResourcesFolderExists();

                var entryMap = new Dictionary<string, CharacterPortraitCatalog.Entry>(StringComparer.Ordinal);
                int reimportedCount = 0;

                if (AssetDatabase.IsValidFolder(PortraitsFolder))
                {
                    string[] textureGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { PortraitsFolder });
                    Array.Sort(textureGuids, StringComparer.Ordinal);

                    for (int i = 0; i < textureGuids.Length; i++)
                    {
                        string assetPath = AssetDatabase.GUIDToAssetPath(textureGuids[i]);
                        if (string.IsNullOrEmpty(assetPath) ||
                            !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string fileNameWithoutExt = Path.GetFileNameWithoutExtension(assetPath);
                        if (!TryParsePortraitFileName(fileNameWithoutExt, out string unitId, out bool isAvatar))
                        {
                            continue;
                        }

                        if (EnsureSingleSpriteImport(assetPath))
                        {
                            reimportedCount++;
                        }

                        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
                        if (sprite == null)
                        {
                            Debug.LogWarning(
                                $"[CharacterPortraitCatalogSync] 未能从 '{assetPath}' 加载 Sprite，请检查纹理导入设置。");
                            continue;
                        }

                        if (!entryMap.TryGetValue(unitId, out CharacterPortraitCatalog.Entry entry))
                        {
                            entry = new CharacterPortraitCatalog.Entry { unitId = unitId };
                            entryMap[unitId] = entry;
                        }

                        if (isAvatar)
                        {
                            entry.avatarSprite = sprite;
                        }
                        else
                        {
                            entry.portraitSprite = sprite;
                        }
                    }
                }
                else if (logResult)
                {
                    Debug.LogWarning($"[CharacterPortraitCatalogSync] 目录不存在：{PortraitsFolder}");
                }

                var sortedEntries = new List<CharacterPortraitCatalog.Entry>(entryMap.Values);
                sortedEntries.Sort((a, b) => string.CompareOrdinal(a.unitId, b.unitId));

                CharacterPortraitCatalog catalog = AssetDatabase.LoadAssetAtPath<CharacterPortraitCatalog>(CatalogAssetPath);
                if (catalog == null)
                {
                    catalog = ScriptableObject.CreateInstance<CharacterPortraitCatalog>();
                    catalog.SetEntries(sortedEntries);
                    AssetDatabase.CreateAsset(catalog, CatalogAssetPath);
                }
                else
                {
                    catalog.SetEntries(sortedEntries);
                    EditorUtility.SetDirty(catalog);
                }

                AssetDatabase.SaveAssets();
                CharacterPortraitLibrary.ClearCache();

                if (logResult)
                {
                    Debug.Log(
                        $"[CharacterPortraitCatalogSync] 同步完成：{sortedEntries.Count} 个角色索引已写入 {CatalogAssetPath}" +
                        (reimportedCount > 0 ? $"（自动切换 {reimportedCount} 张纹理为 Single Sprite）" : string.Empty));
                }

                return catalog;
            }
            finally
            {
                _isSyncing = false;
            }
        }

        private static bool TryParsePortraitFileName(string fileNameWithoutExt, out string unitId, out bool isAvatar)
        {
            unitId = null;
            isAvatar = false;

            if (string.IsNullOrWhiteSpace(fileNameWithoutExt))
            {
                return false;
            }

            if (fileNameWithoutExt.EndsWith(AvatarSuffix, StringComparison.OrdinalIgnoreCase))
            {
                unitId = fileNameWithoutExt.Substring(0, fileNameWithoutExt.Length - AvatarSuffix.Length).Trim();
                isAvatar = true;
                return !string.IsNullOrEmpty(unitId);
            }

            if (fileNameWithoutExt.EndsWith(PortraitSuffix, StringComparison.OrdinalIgnoreCase))
            {
                unitId = fileNameWithoutExt.Substring(0, fileNameWithoutExt.Length - PortraitSuffix.Length).Trim();
                isAvatar = false;
                return !string.IsNullOrEmpty(unitId);
            }

            return false;
        }

        private static bool EnsureSingleSpriteImport(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                return false;
            }

            bool needsReimport = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                needsReimport = true;
            }

            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                needsReimport = true;
            }

            if (needsReimport)
            {
                importer.SaveAndReimport();
            }

            return needsReimport;
        }

        private static void EnsureResourcesFolderExists()
        {
            if (AssetDatabase.IsValidFolder(ResourcesFolder))
            {
                return;
            }

            AssetDatabase.CreateFolder("Assets", "Resources");
        }
    }

    /// <summary>
    /// 当 Assets/Art/Portraits/ 内的 PNG 发生新增、修改、删除或移动时，延迟自动更新索引表。
    /// </summary>
    internal sealed class CharacterPortraitCatalogAutoSyncPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (ContainsPortraitPng(importedAssets) ||
                ContainsPortraitPng(deletedAssets) ||
                ContainsPortraitPng(movedAssets) ||
                ContainsPortraitPng(movedFromAssetPaths))
            {
                CharacterPortraitCatalogSyncTool.ScheduleAutoSync();
            }
        }

        private static bool ContainsPortraitPng(string[] paths)
        {
            if (paths == null || paths.Length == 0)
            {
                return false;
            }

            const string prefix = CharacterPortraitCatalogSyncTool.PortraitsFolder + "/";
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
