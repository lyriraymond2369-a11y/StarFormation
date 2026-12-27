using System;
using System.Collections.Generic;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧房间数据库桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Rooms（含 Battle/Elite/Boss/Event/Reward 子目录）递归加载房间 JSON 文本并经
    /// <see cref="RoomDatabaseJsonLoader"/> 构造成纯 C# <see cref="RoomDatabase"/>，注入 <see cref="RoomDatabase.SetDefault"/>。
    /// </summary>
    public static class UnityJsonRoomDatabaseProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Rooms）。</summary>
        public const string DefaultResourcesFolder = "Data/Rooms";

        /// <summary>
        /// 从指定 Resources 目录递归加载全部房间 JSON 文本并构建内存 <see cref="RoomDatabase"/>。
        /// </summary>
        public static RoomDatabase LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No room JSON TextAssets found under Resources/{folder}.");
            }

            Array.Sort(assets, (a, b) => StringComparer.Ordinal.Compare(
                a != null ? a.name : string.Empty,
                b != null ? b.name : string.Empty));

            var namedTexts = new List<KeyValuePair<string, string>>(assets.Length);
            for (int i = 0; i < assets.Length; i++)
            {
                TextAsset asset = assets[i];
                if (asset == null)
                {
                    continue;
                }

                namedTexts.Add(new KeyValuePair<string, string>(asset.name + ".json", asset.text));
            }

            if (namedTexts.Count == 0)
            {
                throw new InvalidOperationException(
                    $"All loaded room TextAssets under Resources/{folder} were null.");
            }

            return RoomDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载房间数据库。</summary>
        public static bool TryLoadFromResources(
            out RoomDatabase database,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            try
            {
                database = LoadFromResources(resourcesFolder);
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                database = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 从 Resources 加载全部房间 JSON 并注入到 <see cref="RoomDatabase.SetDefault"/>。
        /// </summary>
        public static bool TryInstallFromResources(
            out RoomDatabase database,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out database, out error, resourcesFolder))
            {
                return false;
            }

            RoomDatabase.SetDefault(database);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (RoomDatabase.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out RoomDatabase db, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载房间 JSON，保持默认空库：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {db.Count} 份房间数据。");
        }
    }
}
