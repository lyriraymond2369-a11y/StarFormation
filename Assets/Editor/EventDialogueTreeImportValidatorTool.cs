using System;
using System.IO;
using StarGrid.Core.Relic;
using StarGrid.Core.Rooms;
using UnityEditor;
using UnityEngine;

namespace StarGrid.Editor
{
    /// <summary>
    /// T56 轻量 Unity Editor 菜单工具：一键校验并试导入 Assets/Resources/Data/Rooms/Event/ 下全部事件 JSON。
    /// 位于 Editor 程序集，不触碰 StarGrid.Core（保持 noEngineReferences: true）。
    /// </summary>
    public static class EventDialogueTreeImportValidatorTool
    {
        public const string EventRoomsFolder = "Assets/Resources/Data/Rooms/Event";
        public const string RelicsFolder = "Assets/Resources/Data/Relics";

        [MenuItem("StarFormation/Data/Validate & Import Event JSON")]
        public static void ValidateAndImportAllEventJsonMenu()
        {
            AssetDatabase.Refresh();
            ValidateAndImportAllEventJson(logToConsole: true);
        }

        /// <summary>
        /// 校验并导入 <paramref name="eventFolder"/> 下全部 Event JSON 文件，返回完整批次诊断结果。
        /// </summary>
        public static EventRoomBatchImportResult ValidateAndImportAllEventJson(
            bool logToConsole = true,
            string eventFolder = EventRoomsFolder,
            string relicsFolder = RelicsFolder)
        {
            string fullEventDir = Path.GetFullPath(eventFolder);
            if (!Directory.Exists(fullEventDir))
            {
                if (logToConsole)
                {
                    Debug.LogError($"[EventDialogueTreeImporter] 未找到事件房间目录：{fullEventDir}");
                }

                return new EventRoomBatchImportResult(
                    RoomDatabase.Empty,
                    Array.Empty<EventRoomImportResult>(),
                    new[] { $"Event directory not found: {fullEventDir}" },
                    Array.Empty<string>(),
                    passedCount: 0,
                    failedCount: 1);
            }

            RelicCatalog relicCatalog = ResolveRelicCatalog(relicsFolder, logToConsole);
            EventRoomBatchImportResult batch = RoomDatabaseJsonLoader.ImportEventRoomsFromDirectory(
                fullEventDir,
                searchPattern: "*.json",
                recursive: false,
                relicCatalog: relicCatalog);

            if (logToConsole)
            {
                if (batch.AllPassed)
                {
                    Debug.Log(batch.FormatSummary());
                }
                else
                {
                    Debug.LogError(batch.FormatSummary());
                }

                for (int i = 0; i < batch.Warnings.Count; i++)
                {
                    Debug.LogWarning($"[EventDialogueTreeImporter] {batch.Warnings[i]}");
                }
            }

            return batch;
        }

        private static RelicCatalog ResolveRelicCatalog(string relicsFolder, bool logToConsole)
        {
            try
            {
                string fullRelicsDir = Path.GetFullPath(relicsFolder);
                if (Directory.Exists(fullRelicsDir))
                {
                    RelicCatalog diskCatalog = RelicDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                        fullRelicsDir,
                        out _,
                        searchPattern: "*.json",
                        recursive: false);
                    if (diskCatalog != null && diskCatalog.Count > 0)
                    {
                        return diskCatalog;
                    }
                }
            }
            catch (Exception ex)
            {
                if (logToConsole)
                {
                    Debug.LogWarning(
                        $"[EventDialogueTreeImporter] 读取磁盘遗物目录失败，回退 RelicCatalog.Default：{ex.Message}");
                }
            }

            return RelicCatalog.Default;
        }
    }
}
