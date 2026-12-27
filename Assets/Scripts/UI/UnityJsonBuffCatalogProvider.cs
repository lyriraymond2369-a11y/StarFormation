using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧永久 Buff 池桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Buffs 加载全部 Buff JSON 文本并经 <see cref="BuffDatabaseJsonLoader"/> 构造成纯 C# 只读池，
    /// 注入 <see cref="BuffCatalog.SetDefaultPool"/>；加载失败时仅打 Warning 并回退内置 18 个默认 Buff。
    /// </summary>
    public static class UnityJsonBuffCatalogProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Buffs）。</summary>
        public const string DefaultResourcesFolder = "Data/Buffs";

        /// <summary>从指定 Resources 目录加载全部 Buff JSON 文本并构建只读 Buff 池。</summary>
        public static IReadOnlyList<BuffDefinition> LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No buff JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded buff TextAssets under Resources/{folder} were null.");
            }

            return BuffDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载 Buff 池。</summary>
        public static bool TryLoadFromResources(
            out IReadOnlyList<BuffDefinition> pool,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            try
            {
                pool = LoadFromResources(resourcesFolder);
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                pool = null;
                error = ex.Message;
                return false;
            }
        }

        /// <summary>从 Resources 加载全部 Buff JSON 并注入到 <see cref="BuffCatalog.SetDefaultPool"/>。</summary>
        public static bool TryInstallFromResources(
            out IReadOnlyList<BuffDefinition> pool,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out pool, out error, resourcesFolder))
            {
                return false;
            }

            BuffCatalog.SetDefaultPool(pool);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (BuffCatalog.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out IReadOnlyList<BuffDefinition> pool, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载 Buff JSON，回退内置 18 个默认 Buff：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {pool.Count} 份 Buff 数据。");
        }
    }
}
