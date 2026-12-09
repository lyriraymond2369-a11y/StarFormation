using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StarFormation.Save;

namespace StarFormation.Tests
{
    public sealed class SaveServiceTests
    {
        private string _directory;
        private SaveService _service;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "StarFormationSaveTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _service = new SaveService(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        private static SaveData Sample(int totalStars = 42)
        {
            SaveData data = SaveService.CreateNew();
            data.profileId = "tester";
            data.totalStars = totalStars;
            data.highestClearedStage = 3;
            data.spirits = new List<SaveSpiritEntry>
            {
                new SaveSpiritEntry { id = "spirit_solar_01", level = 5, unlocked = true },
                new SaveSpiritEntry { id = "spirit_lunar_02", level = 1, unlocked = false }
            };
            return data;
        }

        [Test]
        public void Save_ThenLoad_RoundTripsExtendedProgressFields()
        {
            SaveData data = Sample();
            data.stardust = 1250;
            data.stages.Add(new SaveStageEntry { stageId = "stage_01", completed = true, firstClearRewardClaimed = false });
            data.stages.Add(new SaveStageEntry { stageId = "stage_02", completed = true, firstClearRewardClaimed = true });
            data.formationSlots.Add(new SaveFormationSlotEntry { slot = 1, spiritId = "spirit_solar_01" });
            data.formationSlots.Add(new SaveFormationSlotEntry { slot = 3, spiritId = "spirit_lunar_02" });
            data.tutorials.Add(new SaveTutorialEntry { tutorialId = "formation_intro", completed = true });
            data.tutorials.Add(new SaveTutorialEntry { tutorialId = "chain_intro", completed = false });

            _service.Save(data);
            SaveData loaded = _service.Load().Data;

            Assert.That(loaded.stardust, Is.EqualTo(1250));
            Assert.That(loaded.stages, Has.Count.EqualTo(2));
            Assert.That(loaded.stages[0].stageId, Is.EqualTo("stage_01"));
            Assert.That(loaded.stages[0].completed, Is.True);
            Assert.That(loaded.stages[0].firstClearRewardClaimed, Is.False);
            Assert.That(loaded.stages[1].firstClearRewardClaimed, Is.True);
            Assert.That(loaded.formationSlots, Has.Count.EqualTo(2));
            Assert.That(loaded.formationSlots[0].slot, Is.EqualTo(1));
            Assert.That(loaded.formationSlots[0].spiritId, Is.EqualTo("spirit_solar_01"));
            Assert.That(loaded.formationSlots[1].slot, Is.EqualTo(3));
            Assert.That(loaded.formationSlots[1].spiritId, Is.EqualTo("spirit_lunar_02"));
            Assert.That(loaded.tutorials, Has.Count.EqualTo(2));
            Assert.That(loaded.tutorials[0].tutorialId, Is.EqualTo("formation_intro"));
            Assert.That(loaded.tutorials[0].completed, Is.True);
            Assert.That(loaded.tutorials[1].completed, Is.False);
        }

        [Test]
        public void Load_LegacyJsonMissingExtendedFields_InitializesCollectionsAndScalarDefaults()
        {
            File.WriteAllText(_service.SavePath,
                "{\"version\":1,\"profileId\":\"legacy\",\"totalStars\":7,\"highestClearedStage\":2,\"spirits\":[]}");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.Loaded));
            Assert.That(result.Data.stardust, Is.Zero);
            Assert.That(result.Data.stages, Is.Not.Null);
            Assert.That(result.Data.stages, Is.Empty);
            Assert.That(result.Data.formationSlots, Is.Not.Null);
            Assert.That(result.Data.formationSlots, Is.Empty);
            Assert.That(result.Data.tutorials, Is.Not.Null);
            Assert.That(result.Data.tutorials, Is.Empty);
        }

        [Test]
        public void Load_MissingFile_ReturnsNewSaveWithExtendedDefaults()
        {
            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.CreatedNew));
            Assert.That(result.Data.stardust, Is.Zero);
            Assert.That(result.Data.stages, Is.Not.Null);
            Assert.That(result.Data.stages, Is.Empty);
            Assert.That(result.Data.formationSlots, Is.Not.Null);
            Assert.That(result.Data.formationSlots, Is.Empty);
            Assert.That(result.Data.tutorials, Is.Not.Null);
            Assert.That(result.Data.tutorials, Is.Empty);
        }

        [Test]
        public void Load_CorruptJsonWithoutBackup_ReturnsNewSaveWithAllCollectionsInitialized()
        {
            File.WriteAllText(_service.SavePath, "not-json");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredCorrupt));
            Assert.That(result.Data.stardust, Is.Zero);
            Assert.That(result.Data.spirits, Is.Not.Null);
            Assert.That(result.Data.spirits, Is.Empty);
            Assert.That(result.Data.stages, Is.Not.Null);
            Assert.That(result.Data.stages, Is.Empty);
            Assert.That(result.Data.formationSlots, Is.Not.Null);
            Assert.That(result.Data.formationSlots, Is.Empty);
            Assert.That(result.Data.tutorials, Is.Not.Null);
            Assert.That(result.Data.tutorials, Is.Empty);
        }

        [Test]
        public void Save_ThenLoad_RoundTripsStructuredDataAndVersion()
        {
            _service.Save(Sample());
            Assert.That(File.Exists(_service.SavePath), Is.True);

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.Loaded));
            Assert.That(result.IsNewOrRecovered, Is.False);
            Assert.That(result.Data.version, Is.EqualTo(SaveService.CurrentVersion));
            Assert.That(result.Data.profileId, Is.EqualTo("tester"));
            Assert.That(result.Data.totalStars, Is.EqualTo(42));
            Assert.That(result.Data.highestClearedStage, Is.EqualTo(3));
            Assert.That(result.Data.spirits, Has.Count.EqualTo(2));
            Assert.That(result.Data.spirits[0].id, Is.EqualTo("spirit_solar_01"));
            Assert.That(result.Data.spirits[0].level, Is.EqualTo(5));
            Assert.That(result.Data.spirits[1].id, Is.EqualTo("spirit_lunar_02"));
            Assert.That(result.Data.spirits[1].unlocked, Is.False);
        }

        [Test]
        public void Load_MissingFile_ReturnsNewSaveWithoutThrowing()
        {
            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.CreatedNew));
            Assert.That(result.Data, Is.Not.Null);
            Assert.That(result.Data.version, Is.EqualTo(SaveService.CurrentVersion));
            Assert.That(result.Data.spirits, Is.Not.Null);
            Assert.That(result.Data.spirits, Is.Empty);
        }

        [Test]
        public void Load_CorruptJsonWithoutBackup_DegradesToNewSave()
        {
            File.WriteAllText(_service.SavePath, "{ this is not valid json ");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredCorrupt));
            Assert.That(result.Data, Is.Not.Null);
            Assert.That(result.Data.version, Is.EqualTo(SaveService.CurrentVersion));
        }

        [Test]
        public void Load_EmptyFile_DegradesToNewSave()
        {
            File.WriteAllText(_service.SavePath, "   ");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredCorrupt));
            Assert.That(result.Data.version, Is.EqualTo(SaveService.CurrentVersion));
        }

        [Test]
        public void Load_InvalidVersion_DegradesToNewSave()
        {
            File.WriteAllText(_service.SavePath, "{\"version\":0,\"profileId\":\"broken\",\"spirits\":[]}");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredCorrupt));
            Assert.That(result.Data.version, Is.EqualTo(SaveService.CurrentVersion));
        }

        [Test]
        public void Load_NormalizesSpiritUnlockAndLevel_AndPreservesCoreFields()
        {
            File.WriteAllText(_service.SavePath,
                "{\"version\":1,\"profileId\":\"p\",\"totalStars\":5,\"spirits\":[" +
                "{\"id\":\"leveled_locked\",\"level\":5,\"unlocked\":false}," +
                "{\"id\":\"zero_level\",\"level\":0,\"unlocked\":true}," +
                "{\"id\":\"locked_base\",\"level\":1,\"unlocked\":false}]}");

            SaveData data = _service.Load().Data;

            Assert.That(data.profileId, Is.EqualTo("p"));
            Assert.That(data.totalStars, Is.EqualTo(5));
            Assert.That(data.spirits[0].unlocked, Is.True, "A leveled spirit must be normalized to unlocked.");
            Assert.That(data.spirits[0].level, Is.EqualTo(5));
            Assert.That(data.spirits[1].level, Is.EqualTo(1), "Level is clamped to at least 1.");
            Assert.That(data.spirits[2].level, Is.EqualTo(1));
            Assert.That(data.spirits[2].unlocked, Is.False);
        }

        [Test]
        public void Load_FutureVersion_ReturnsFutureStatusWithoutOverwrite()
        {
            File.WriteAllText(_service.SavePath, "{\"version\":999,\"profileId\":\"future\",\"totalStars\":9,\"spirits\":[]}");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.FutureVersion));
            Assert.That(result.IsFutureVersion, Is.True);
            Assert.That(result.IsNewOrRecovered, Is.False);
            Assert.That(result.Data.version, Is.EqualTo(999));
            Assert.That(File.ReadAllText(_service.SavePath), Does.Contain("\"version\":999"));
            Assert.That(File.Exists(_service.BackupPath), Is.False);
        }

        [Test]
        public void Load_FutureVersion_DoesNotFallBackToBackup()
        {
            _service.Save(Sample(42));
            _service.Save(Sample(999));
            Assert.That(File.Exists(_service.BackupPath), Is.True);

            File.WriteAllText(_service.SavePath, "{\"version\":999,\"profileId\":\"future\",\"spirits\":[]}");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.FutureVersion));
            Assert.That(File.ReadAllText(_service.SavePath), Does.Contain("\"version\":999"),
                "A newer save must not be replaced by an older backup.");
        }

        [Test]
        public void Save_RefusesToOverwriteFutureVersionSave()
        {
            File.WriteAllText(_service.SavePath, "{\"version\":999,\"profileId\":\"future\",\"spirits\":[]}");

            var ex = Assert.Throws<SaveVersionConflictException>(() => _service.Save(Sample()));
            Assert.That(ex.OnDiskVersion, Is.EqualTo(999));
            Assert.That(ex.SupportedVersion, Is.EqualTo(SaveService.CurrentVersion));
            Assert.That(File.ReadAllText(_service.SavePath), Does.Contain("\"version\":999"),
                "The newer on-disk save must be left untouched.");
        }

        [Test]
        public void Load_CorruptMainWithValidBackup_RecoversFromBackup()
        {
            _service.Save(Sample(42));
            _service.Save(Sample(999));
            Assert.That(File.Exists(_service.BackupPath), Is.True, "Second save should rotate the first into the backup.");

            File.WriteAllText(_service.SavePath, "corrupted!!");

            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredFromBackup));
            Assert.That(result.Data.totalStars, Is.EqualTo(42));
        }

        [Test]
        public void Save_LeavesNoTempFileAndRotatesBackup()
        {
            _service.Save(Sample());
            Assert.That(File.Exists(_service.TempPath), Is.False);
            Assert.That(File.Exists(_service.BackupPath), Is.False);

            _service.Save(Sample());
            Assert.That(File.Exists(_service.TempPath), Is.False);
            Assert.That(File.Exists(_service.BackupPath), Is.True);
        }

        [Test]
        public void Save_StampsCurrentVersion()
        {
            SaveData data = Sample();
            data.version = 0;

            _service.Save(data);

            Assert.That(_service.Load().Data.version, Is.EqualTo(SaveService.CurrentVersion));
        }

        [Test]
        public void Save_Null_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _service.Save(null));
        }

        [Test]
        public void TryDelete_RemovesSaveAndBackup_ThenLoadCreatesNew()
        {
            _service.Save(Sample());
            _service.Save(Sample());

            Assert.That(_service.TryDelete(), Is.True);
            Assert.That(File.Exists(_service.SavePath), Is.False);
            Assert.That(File.Exists(_service.BackupPath), Is.False);

            Assert.That(_service.Load().Status, Is.EqualTo(SaveLoadStatus.CreatedNew));
        }

        [Test]
        public void Save_DoesNotRotateCorruptMainIntoBackup()
        {
            _service.Save(Sample(42));
            _service.Save(Sample(999));
            Assert.That(File.Exists(_service.BackupPath), Is.True);

            File.WriteAllText(_service.SavePath, "garbage");
            _service.Save(Sample(7));

            File.WriteAllText(_service.SavePath, "garbage2");
            SaveLoadResult result = _service.Load();

            Assert.That(result.Status, Is.EqualTo(SaveLoadStatus.RecoveredFromBackup),
                "The corrupt file must not overwrite the last good backup.");
            Assert.That(result.Data.totalStars, Is.EqualTo(42));
        }
    }
}
