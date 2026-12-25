using System;
using System.Collections.Generic;
using StarGrid.Core.Character;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧角色数据库桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Characters 批量加载单角色 JSON 文本并经 <see cref="CharacterDatabaseJsonLoader"/>
    /// 构造成纯 C# <see cref="CharacterDatabase"/>，注入 <see cref="CharacterDatabase.SetDefault"/>。
    /// </summary>
    public static class UnityJsonCharacterDatabaseProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Characters）。</summary>
        public const string DefaultResourcesFolder = "Data/Characters";

        /// <summary>
        /// 从指定 Resources 目录加载全部单角色 JSON 文本并构建内存 <see cref="CharacterDatabase"/>。
        /// </summary>
        public static CharacterDatabase LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No character JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded character TextAssets under Resources/{folder} were null.");
            }

            return CharacterDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载角色数据库。</summary>
        public static bool TryLoadFromResources(
            out CharacterDatabase database,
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
        /// 从 Resources 加载全部单角色 JSON 并注入到 <see cref="CharacterDatabase.SetDefault"/>，
        /// 同步刷新 <see cref="CharacterTemplateCatalog.Default"/> 与 <see cref="CharacterProfileCatalog.Default"/>。
        /// </summary>
        public static bool TryInstallFromResources(
            out CharacterDatabase database,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out database, out error, resourcesFolder))
            {
                return false;
            }

            CharacterDatabase.SetDefault(database);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (CharacterDatabase.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out CharacterDatabase db, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载外部角色 JSON，回退内置默认目录：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {db.Count} 份角色数据（我方可用 {db.PlayerRosterCount} 名）。");
        }
    }
}
