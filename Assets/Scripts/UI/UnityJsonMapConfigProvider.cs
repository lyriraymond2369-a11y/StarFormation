using System;
using System.Collections.Generic;
using StarGrid.Core.Map;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧大地图配置目录桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Maps 加载全部地图配置 JSON 文本并经 <see cref="MapConfigDatabaseJsonLoader"/> 构造成纯 C# 只读目录，
    /// 注入 <see cref="MapConfigCatalog.SetDefault"/>；加载失败时仅打 Warning 并回退内置默认目录。
    /// </summary>
    public static class UnityJsonMapConfigProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Maps）。</summary>
        public const string DefaultResourcesFolder = "Data/Maps";

        /// <summary>从指定 Resources 目录加载全部地图配置 JSON 文本并构建只读目录。</summary>
        public static MapConfigCatalog LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No map config JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded map config TextAssets under Resources/{folder} were null.");
            }

            return MapConfigDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载地图配置目录。</summary>
        public static bool TryLoadFromResources(
            out MapConfigCatalog catalog,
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

        /// <summary>从 Resources 加载全部地图配置 JSON 并注入到 <see cref="MapConfigCatalog.SetDefault"/>。</summary>
        public static bool TryInstallFromResources(
            out MapConfigCatalog catalog,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out catalog, out error, resourcesFolder))
            {
                return false;
            }

            MapConfigCatalog.SetDefault(catalog);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (MapConfigCatalog.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out MapConfigCatalog catalog, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载地图配置 JSON，回退内置默认 12 层大地图配置：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {catalog.Count} 份大地图配置。");
        }
    }
}
