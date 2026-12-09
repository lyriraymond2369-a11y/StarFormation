using System;
using System.Collections.Generic;

namespace StarFormation.Save
{
    [Serializable]
    public sealed class SaveSpiritEntry
    {
        public string id;
        public int level = 1;
        public bool unlocked;
    }

    [Serializable]
    public sealed class SaveStageEntry
    {
        public string stageId;
        public bool completed;
        public bool firstClearRewardClaimed;
    }

    [Serializable]
    public sealed class SaveFormationSlotEntry
    {
        public int slot;
        public string spiritId;
    }

    [Serializable]
    public sealed class SaveTutorialEntry
    {
        public string tutorialId;
        public bool completed;
    }

    [Serializable]
    public sealed class SaveData
    {
        public int version;
        public string profileId;
        public int totalStars;
        public int stardust;
        public int highestClearedStage;
        public List<SaveSpiritEntry> spirits = new List<SaveSpiritEntry>();
        public List<SaveStageEntry> stages = new List<SaveStageEntry>();
        public List<SaveFormationSlotEntry> formationSlots = new List<SaveFormationSlotEntry>();
        public List<SaveTutorialEntry> tutorials = new List<SaveTutorialEntry>();

        public void EnsureCollections()
        {
            if (spirits == null) spirits = new List<SaveSpiritEntry>();
            if (stages == null) stages = new List<SaveStageEntry>();
            if (formationSlots == null) formationSlots = new List<SaveFormationSlotEntry>();
            if (tutorials == null) tutorials = new List<SaveTutorialEntry>();
        }

        /// <summary>
        /// Ensures collections are non-null and reconciles spirit progress so it is internally consistent:
        /// a level is always at least 1, and a spirit with invested levels is marked unlocked.
        /// (profileId, totalStars and the stages list are preserved as-is.)
        /// </summary>
        public void Normalize()
        {
            EnsureCollections();
            for (int i = 0; i < spirits.Count; i++)
            {
                SaveSpiritEntry entry = spirits[i];
                if (entry == null) continue;
                if (entry.level < 1) entry.level = 1;
                if (entry.level > 1) entry.unlocked = true;
            }
        }
    }
}
