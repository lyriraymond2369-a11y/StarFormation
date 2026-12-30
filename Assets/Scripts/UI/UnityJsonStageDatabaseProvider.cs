using System;
using System.Collections.Generic;
using StarGrid.Core.Stage;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// Unity 运行时侧模块化关卡/波段数据库桥接提供器（位于 StarGrid.UI 程序集，不污染 StarGrid.Core）：
    /// 从 Resources/Data/Stages 加载全部关卡/波段 JSON 文本并经 <see cref="StageDatabaseJsonLoader"/> 构造成纯 C# 只读库，
    /// 注入 <see cref="StageDatabase.SetDefault"/>；加载失败时仅打 Warning 并保持默认空库。
    /// </summary>
    public static class UnityJsonStageDatabaseProvider
    {
        /// <summary>默认 Resources 相对路径（对应 Assets/Resources/Data/Stages）。</summary>
        public const string DefaultResourcesFolder = "Data/Stages";

        /// <summary>从指定 Resources 目录加载全部关卡/波段 JSON 文本并构建只读数据库。</summary>
        public static StageDatabase LoadFromResources(string resourcesFolder = DefaultResourcesFolder)
        {
            string folder = string.IsNullOrWhiteSpace(resourcesFolder)
                ? DefaultResourcesFolder
                : resourcesFolder.Trim();

            TextAsset[] assets = Resources.LoadAll<TextAsset>(folder);
            if (assets == null || assets.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No stage JSON TextAssets found under Resources/{folder}.");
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
                    $"All loaded stage TextAssets under Resources/{folder} were null.");
            }

            return StageDatabaseJsonLoader.LoadFromNamedJsonTexts(namedTexts);
        }

        /// <summary>非抛异常版本：尝试从 Resources 目录加载关卡/波段数据库。</summary>
        public static bool TryLoadFromResources(
            out StageDatabase database,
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

        /// <summary>从 Resources 加载全部关卡/波段 JSON 并注入到 <see cref="StageDatabase.SetDefault"/>。</summary>
        public static bool TryInstallFromResources(
            out StageDatabase database,
            out string error,
            string resourcesFolder = DefaultResourcesFolder)
        {
            if (!TryLoadFromResources(out database, out error, resourcesFolder))
            {
                return false;
            }

            StageDatabase.SetDefault(database);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInstallOnRuntimeLoad()
        {
            if (StageDatabase.HasInjectedDefault)
            {
                return;
            }

            if (!TryInstallFromResources(out StageDatabase db, out string error))
            {
                Debug.LogWarning(
                    $"[StarGrid] 未能从 Resources/{DefaultResourcesFolder} 加载关卡波段 JSON，保持默认空库：{error}");
                return;
            }

            Debug.Log(
                $"[StarGrid] 已从 Resources/{DefaultResourcesFolder} 加载 {db.Count} 份关卡波段配置。");
        }
    }
}
