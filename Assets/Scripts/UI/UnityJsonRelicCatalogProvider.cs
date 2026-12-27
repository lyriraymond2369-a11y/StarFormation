using System;
using System.Collections.Generic;
using StarGrid.Core.Relic;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧遗物目录桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Relics 加载全部遗物 JSON 文本并经 <see cref="RelicDatabaseJsonLoader"/> 构造成纯 C# <see cref="RelicCatalog"/>，
    /// 注入 <see cref="RelicCatalog.SetDefault"/>；加载失败时仅打 Warning 并回退内置 8 件默认遗物。
    /// </summary>
    public static class UnityJsonRelicCatalogProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Relics）。</summary>
        public const string DefaultResourcesFolder = "Data/Relics";

        /// <summary>从指定 Resources 目录加载全部遗物 JSON 文本并构建内存 <see cref="RelicCatalog"/>。</summary>
        public static RelicCatalog LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No relic JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded relic TextAssets under Resources/{folder} were null.");
            }

            return RelicDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载遗物目录。</summary>
        public static bool TryLoadFromResources(
            out RelicCatalog catalog,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            try
            {
                catalog = LoadFromResources(resourcesFolder);
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                catalog = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从 Resources 加载全部遗物 JSON 并注入到 <see cref="RelicCatalog.SetDefault"/>。</summary>
        public static bool TryInstallFromResources(
            out RelicCatalog catalog,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out catalog, out error, resourcesFolder))
            {
                return false;
            }

            RelicCatalog.SetDefault(catalog);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (RelicCatalog.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out RelicCatalog catalog, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载遗物 JSON，回退内置 8 件默认遗物：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {catalog.Count} 份遗物数据。");
        }
    }
}
