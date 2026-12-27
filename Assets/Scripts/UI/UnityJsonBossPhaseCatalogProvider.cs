using System;
using System.Collections.Generic;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧 Boss 阶段配置档桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/BossPhases 加载全部配置档 JSON 文本并经 <see cref="BossPhaseDatabaseJsonLoader"/> 构造成纯 C# <see cref="BossPhaseProfileCatalog"/>，
    /// 注入 <see cref="BossPhaseProfileCatalog.SetDefault"/>；加载失败时仅打 Warning 并回退内置默认档。
    /// </summary>
    public static class UnityJsonBossPhaseCatalogProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/BossPhases）。</summary>
        public const string DefaultResourcesFolder = "Data/BossPhases";

        /// <summary>从指定 Resources 目录加载全部 Boss 阶段配置档 JSON 文本并构建内存 <see cref="BossPhaseProfileCatalog"/>。</summary>
        public static BossPhaseProfileCatalog LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No boss phase profile JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded boss phase profile TextAssets under Resources/{folder} were null.");
            }

            return BossPhaseDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载 Boss 阶段配置档目录。</summary>
        public static bool TryLoadFromResources(
            out BossPhaseProfileCatalog catalog,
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

        /// <summary>从 Resources 加载全部 Boss 阶段配置档 JSON 并注入到 <see cref="BossPhaseProfileCatalog.SetDefault"/>。</summary>
        public static bool TryInstallFromResources(
            out BossPhaseProfileCatalog catalog,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out catalog, out error, resourcesFolder))
            {
                return false;
            }

            BossPhaseProfileCatalog.SetDefault(catalog);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (BossPhaseProfileCatalog.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out BossPhaseProfileCatalog catalog, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载 Boss 阶段配置档 JSON，回退内置默认档：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {catalog.Count} 份 Boss 阶段配置档。");
        }
    }
}
