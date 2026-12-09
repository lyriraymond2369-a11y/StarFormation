using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace StarFormation.Save
{
    /// <summary>
    /// Local JSON save store. Writes through a temp file plus an atomic replace (keeping a rotating
    /// backup of the last good file) and degrades corrupt or missing saves to a fresh one without throwing.
    /// </summary>
    public sealed class SaveService
    {
        public const int CurrentVersion = 1;
        public const string DefaultFileName = "save.json";

        private const string TempSuffix = ".tmp";
        private const string BackupSuffix = ".bak";

        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly string _directory;

        public SaveService(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("Save directory is required.", nameof(directory));
            _directory = directory;
        }

        public string SavePath => Path.Combine(_directory, DefaultFileName);
        public string BackupPath => SavePath + BackupSuffix;
        public string TempPath => SavePath + TempSuffix;

        /// <summary>Creates a service rooted at Unity's persistent data path (for integration).</summary>
        public static SaveService CreateDefault() => new SaveService(Application.persistentDataPath);

        /// <summary>Builds a brand-new save stamped with the current schema version.</summary>
        public static SaveData CreateNew()
        {
            return new SaveData
            {
                version = CurrentVersion,
                profileId = Guid.NewGuid().ToString("N"),
                totalStars = 0,
                highestClearedStage = 0,
                stardust = 0,
                spirits = new List<SaveSpiritEntry>(),
                stages = new List<SaveStageEntry>(),
                formationSlots = new List<SaveFormationSlotEntry>(),
                tutorials = new List<SaveTutorialEntry>()
            };
        }

        /// <summary>
        /// Loads the save, never throwing on missing/corrupt data. Returns a usable <see cref="SaveData"/>
        /// in every case, with <see cref="SaveLoadResult.Status"/> describing how it was obtained.
        /// </summary>
        public SaveLoadResult Load()
        {
            if (File.Exists(SavePath))
            {
                ReadKind mainKind = TryParse(SavePath, out SaveData main, out string mainError);
                if (mainKind == ReadKind.Ok)
                    return new SaveLoadResult(SaveLoadStatus.Loaded, main);
                if (mainKind == ReadKind.FutureVersion)
                    return new SaveLoadResult(SaveLoadStatus.FutureVersion, main, "main:" + mainError);

                if (File.Exists(BackupPath))
                {
                    ReadKind backupKind = TryParse(BackupPath, out SaveData backup, out string backupError);
                    if (backupKind == ReadKind.Ok)
                    {
                        TryRestoreBackupToMain();
                        return new SaveLoadResult(SaveLoadStatus.RecoveredFromBackup, backup, "main:" + mainError);
                    }
                    if (backupKind == ReadKind.FutureVersion)
                        return new SaveLoadResult(SaveLoadStatus.FutureVersion, backup, "backup:" + backupError);
                }

                return new SaveLoadResult(SaveLoadStatus.RecoveredCorrupt, CreateNew(), "main:" + mainError);
            }

            if (File.Exists(BackupPath))
            {
                ReadKind backupKind = TryParse(BackupPath, out SaveData orphanBackup, out string backupError);
                if (backupKind == ReadKind.Ok)
                {
                    TryRestoreBackupToMain();
                    return new SaveLoadResult(SaveLoadStatus.RecoveredFromBackup, orphanBackup, "main:missing");
                }
                if (backupKind == ReadKind.FutureVersion)
                    return new SaveLoadResult(SaveLoadStatus.FutureVersion, orphanBackup, "backup:" + backupError);
            }

            return new SaveLoadResult(SaveLoadStatus.CreatedNew, CreateNew(), "missing");
        }

        /// <summary>Serializes and atomically persists the save, stamping it with the current version.</summary>
        public void Save(SaveData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            GuardAgainstFutureVersionOnDisk();

            data.version = CurrentVersion;
            data.Normalize();

            Directory.CreateDirectory(_directory);
            string json = JsonUtility.ToJson(data, prettyPrint: true);
            WriteAtomic(SavePath, json);
        }

        private void GuardAgainstFutureVersionOnDisk()
        {
            if (!File.Exists(SavePath)) return;

            ReadKind kind = TryParse(SavePath, out SaveData existing, out _);
            if (kind == ReadKind.FutureVersion)
                throw new SaveVersionConflictException(existing.version, CurrentVersion);
        }

        /// <summary>Deletes the save, backup, and any stray temp file. Returns true if anything was removed.</summary>
        public bool TryDelete()
        {
            bool removed = false;
            removed |= DeleteIfExists(SavePath);
            removed |= DeleteIfExists(BackupPath);
            DeleteIfExists(TempPath);
            return removed;
        }

        private void WriteAtomic(string path, string content)
        {
            File.WriteAllText(TempPath, content, Utf8NoBom);

            if (File.Exists(path))
            {
                bool existingIsValid = TryParse(path, out _, out _) == ReadKind.Ok;
                if (existingIsValid)
                {
                    try
                    {
                        // Moves temp -> path and rotates the previous good file into the backup, atomically.
                        File.Replace(TempPath, path, BackupPath);
                        return;
                    }
                    catch (IOException) { }
                    catch (PlatformNotSupportedException) { }
                    catch (UnauthorizedAccessException) { }

                    if (File.Exists(BackupPath)) File.Delete(BackupPath);
                    File.Copy(path, BackupPath, true);
                }

                // Corrupt or unreadable existing file: drop it instead of rotating it into the backup.
                File.Delete(path);
            }

            File.Move(TempPath, path);
        }

        private enum ReadKind { Ok, FutureVersion, Invalid }

        private ReadKind TryParse(string path, out SaveData data, out string error)
        {
            data = null;
            error = null;
            try
            {
                string text = File.ReadAllText(path, Utf8NoBom);
                if (string.IsNullOrWhiteSpace(text)) { error = "empty"; return ReadKind.Invalid; }

                SaveData parsed = JsonUtility.FromJson<SaveData>(text);
                if (parsed == null) { error = "null"; return ReadKind.Invalid; }

                if (parsed.version > CurrentVersion)
                {
                    parsed.Normalize();
                    data = parsed;
                    error = "future:" + parsed.version;
                    return ReadKind.FutureVersion;
                }

                if (parsed.version <= 0) { error = "version:" + parsed.version; return ReadKind.Invalid; }

                parsed.Normalize();
                data = parsed;
                return ReadKind.Ok;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                return ReadKind.Invalid;
            }
        }

        private void TryRestoreBackupToMain()
        {
            try
            {
                if (File.Exists(BackupPath)) File.Copy(BackupPath, SavePath, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool DeleteIfExists(string path)
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
    }
}
