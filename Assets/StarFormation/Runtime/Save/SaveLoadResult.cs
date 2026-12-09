using System;

namespace StarFormation.Save
{
    public enum SaveLoadStatus
    {
        /// <summary>Main save file parsed successfully.</summary>
        Loaded,

        /// <summary>Main save file was missing or corrupt; data was recovered from the rotating backup.</summary>
        RecoveredFromBackup,

        /// <summary>No save existed yet; a brand-new save was created.</summary>
        CreatedNew,

        /// <summary>Main save file was corrupt and no valid backup existed; degraded to a brand-new save.</summary>
        RecoveredCorrupt,

        /// <summary>On-disk save was written by a newer schema. It is not downgraded or overwritten.</summary>
        FutureVersion
    }

    /// <summary>
    /// Outcome of a load attempt. <see cref="Data"/> is always non-null so callers never crash on a bad file.
    /// <see cref="Diagnostic"/> is an English technical token (never user-facing copy).
    /// </summary>
    public sealed class SaveLoadResult
    {
        public SaveLoadStatus Status { get; }
        public SaveData Data { get; }
        public string Diagnostic { get; }

        public bool IsNewOrRecovered => Status != SaveLoadStatus.Loaded && Status != SaveLoadStatus.FutureVersion;

        public bool IsFutureVersion => Status == SaveLoadStatus.FutureVersion;

        public SaveLoadResult(SaveLoadStatus status, SaveData data, string diagnostic = null)
        {
            Status = status;
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Diagnostic = diagnostic;
        }
    }

    /// <summary>Thrown when a save would overwrite an on-disk file written by a newer schema version.</summary>
    public sealed class SaveVersionConflictException : InvalidOperationException
    {
        public int OnDiskVersion { get; }
        public int SupportedVersion { get; }

        public SaveVersionConflictException(int onDiskVersion, int supportedVersion)
            : base("Refusing to overwrite a newer save (on-disk version " + onDiskVersion +
                   " > supported " + supportedVersion + ").")
        {
            OnDiskVersion = onDiskVersion;
            SupportedVersion = supportedVersion;
        }
    }
}
