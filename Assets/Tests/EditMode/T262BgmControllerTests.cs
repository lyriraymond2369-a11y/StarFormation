using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core.Map;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.2 双轨 Crossfade BGM + Stinger EditMode 单元测试：
    /// 1) ResolveTrackForPage 覆盖全部 SessionPageType 与 Battle 节点区分（Boss / Elite / 普通）；
    /// 2) 缺失资源安全回退链（Shop -> Explore、BattleBoss -> BattleElite -> BattleNormal）；
    /// 3) 同曲目重复调用幂等、音量/静音同步三路 AudioSource；
    /// 4) Stinger 资源缺失静默跳过且不抛异常。
    /// </summary>
    [TestFixture]
    public class T262BgmControllerTests
    {
        private GameObject _host;
        private BgmController _controller;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("T262_BgmController_TestHost");
            _controller = _host.AddComponent<BgmController>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
            }

            _host = null;
            _controller = null;
        }

        [Test]
        public void ResolveTrackForPage_MapsAllPagesAndBattleNodeTypes()
        {
            Assert.AreEqual(BgmTrackId.MainMenu, BgmController.ResolveTrackForPage(SessionPageType.Start));
            Assert.AreEqual(BgmTrackId.MainMenu, BgmController.ResolveTrackForPage(SessionPageType.Start, MapNodeType.Boss));

            Assert.AreEqual(BgmTrackId.Explore, BgmController.ResolveTrackForPage(SessionPageType.NextNodeChoice));
            Assert.AreEqual(BgmTrackId.Explore, BgmController.ResolveTrackForPage(SessionPageType.Event));
            Assert.AreEqual(BgmTrackId.Explore, BgmController.ResolveTrackForPage(SessionPageType.Reward));
            Assert.AreEqual(BgmTrackId.Explore, BgmController.ResolveTrackForPage(SessionPageType.Rest));

            Assert.AreEqual(BgmTrackId.Shop, BgmController.ResolveTrackForPage(SessionPageType.Shop));

            Assert.AreEqual(BgmTrackId.BattleNormal, BgmController.ResolveTrackForPage(SessionPageType.Battle));
            Assert.AreEqual(BgmTrackId.BattleNormal, BgmController.ResolveTrackForPage(SessionPageType.Battle, null));
            Assert.AreEqual(BgmTrackId.BattleNormal, BgmController.ResolveTrackForPage(SessionPageType.Battle, MapNodeType.Battle));
            Assert.AreEqual(BgmTrackId.BattleNormal, BgmController.ResolveTrackForPage(SessionPageType.Battle, MapNodeType.Event));
            Assert.AreEqual(BgmTrackId.BattleElite, BgmController.ResolveTrackForPage(SessionPageType.Battle, MapNodeType.Elite));
            Assert.AreEqual(BgmTrackId.BattleBoss, BgmController.ResolveTrackForPage(SessionPageType.Battle, MapNodeType.Boss));

            Assert.IsNull(BgmController.ResolveTrackForPage(SessionPageType.Result));
            Assert.IsNull(BgmController.ResolveTrackForPage(SessionPageType.Result, MapNodeType.Boss));
            Assert.IsNull(BgmController.ResolveTrackForPage(SessionPageType.Result, MapNodeType.Elite));
        }

        [Test]
        public void AllBgmTracks_HaveResourcePathsAndLoadableClips()
        {
            BgmTrackId[] trackIds = (BgmTrackId[])Enum.GetValues(typeof(BgmTrackId));
            Assert.AreEqual(8, trackIds.Length);

            var seenPaths = new HashSet<string>();
            foreach (BgmTrackId trackId in trackIds)
            {
                string path = BgmController.GetResourcePath(trackId);
                Assert.IsFalse(string.IsNullOrEmpty(path), "曲目缺少 Resources 路径：" + trackId);
                Assert.IsTrue(seenPaths.Add(path), "曲目 Resources 路径不应重复：" + path);
                Assert.IsNotNull(Resources.Load<AudioClip>(path), "无法从 Resources 加载曲目音频：" + path);
            }

            Assert.AreEqual(string.Empty, BgmController.GetResourcePath((BgmTrackId)999));
        }

        [Test]
        public void MissingTrackFallbackChain_ResolvesToNextSafeTrack()
        {
            Assert.AreEqual(BgmTrackId.Explore, BgmController.GetFallbackTrack(BgmTrackId.Shop));
            Assert.AreEqual(BgmTrackId.BattleElite, BgmController.GetFallbackTrack(BgmTrackId.BattleBoss));
            Assert.AreEqual(BgmTrackId.BattleNormal, BgmController.GetFallbackTrack(BgmTrackId.BattleElite));

            Assert.IsNull(BgmController.GetFallbackTrack(BgmTrackId.MainMenu));
            Assert.IsNull(BgmController.GetFallbackTrack(BgmTrackId.Explore));
            Assert.IsNull(BgmController.GetFallbackTrack(BgmTrackId.BattleNormal));
            Assert.IsNull(BgmController.GetFallbackTrack(BgmTrackId.StingerVictory));
            Assert.IsNull(BgmController.GetFallbackTrack(BgmTrackId.StingerDefeat));
        }

        [Test]
        public void PlayTrack_WhenShopClipMissing_FallsBackToExplore()
        {
            MarkTrackUnavailable(BgmTrackId.Shop);

            _controller.PlayTrack(BgmTrackId.Shop, 0f);

            Assert.AreEqual(BgmTrackId.Explore, _controller.CurrentTrackId);
            Assert.AreEqual(Resources.Load<AudioClip>("Audio/BGM_Explore_Cosmic"), _controller.CurrentClip);
        }

        [Test]
        public void PlayTrack_WhenBossAndEliteClipsMissing_FallsBackToBattleNormal()
        {
            MarkTrackUnavailable(BgmTrackId.BattleBoss);
            MarkTrackUnavailable(BgmTrackId.BattleElite);

            _controller.PlayTrack(BgmTrackId.BattleBoss, 0f);

            Assert.AreEqual(BgmTrackId.BattleNormal, _controller.CurrentTrackId);
            Assert.AreEqual(Resources.Load<AudioClip>("Audio/BGM_Battle_Normal"), _controller.CurrentClip);
        }

        [Test]
        public void PlayTrack_WhenAllFallbackClipsMissing_SilentlySkips()
        {
            MarkTrackUnavailable(BgmTrackId.BattleBoss);
            MarkTrackUnavailable(BgmTrackId.BattleElite);
            MarkTrackUnavailable(BgmTrackId.BattleNormal);

            Assert.DoesNotThrow(() => _controller.PlayTrack(BgmTrackId.BattleBoss, 0f));

            Assert.IsNull(_controller.CurrentTrackId);
            Assert.IsNull(_controller.CurrentClip);
        }

        [Test]
        public void PlayTrack_SameTrackRepeated_IsIdempotent()
        {
            _controller.PlayTrack(BgmTrackId.Explore, 0f);
            AudioClip firstClip = _controller.CurrentClip;
            Assert.IsNotNull(firstClip);
            Assert.AreEqual(BgmTrackId.Explore, _controller.CurrentTrackId);
            int sourceCountAfterFirst = _host.GetComponents<AudioSource>().Length;

            Assert.DoesNotThrow(() => _controller.PlayTrack(BgmTrackId.Explore, 0f));

            Assert.AreEqual(firstClip, _controller.CurrentClip);
            Assert.AreEqual(BgmTrackId.Explore, _controller.CurrentTrackId);
            Assert.AreEqual(sourceCountAfterFirst, _host.GetComponents<AudioSource>().Length, "重复播放同曲目不应新增 AudioSource");
            Assert.AreEqual(3, sourceCountAfterFirst, "BgmController 应仅维护 3 路 AudioSource");

            AudioSource activeSource = _host.GetComponents<AudioSource>().FirstOrDefault(s => s.clip == firstClip);
            Assert.IsNotNull(activeSource, "当前主轨应仍绑定已解析曲目片段");
            Assert.AreEqual(1f, activeSource.volume, 1e-4f, "重复播放同曲目后主轨音量应保持满值");
            Assert.IsTrue(activeSource.loop, "BGM 主轨应保持循环");
            Assert.IsFalse(activeSource.playOnAwake);
        }

        [Test]
        public void PlayTrack_NullTrack_IsSilentNoOp()
        {
            Assert.DoesNotThrow(() => _controller.PlayTrack((BgmTrackId?)null, 0f));
            Assert.IsNull(_controller.CurrentTrackId);
            Assert.IsNull(_controller.CurrentClip);
        }

        [Test]
        public void SetVolumeAndSetMuted_SyncAllThreeAudioSources_WhileBgmPlaying()
        {
            _controller.PlayTrack(BgmTrackId.Explore, 0f);
            AudioSource[] sources = _host.GetComponents<AudioSource>();
            Assert.AreEqual(3, sources.Length, "BgmController 应维护主轨、淡出轨与 Stinger 轨 3 路 AudioSource");

            AudioClip activeClip = _controller.CurrentClip;
            Assert.IsNotNull(activeClip);
            AudioSource activeSource = sources.FirstOrDefault(s => s.clip == activeClip);
            Assert.IsNotNull(activeSource);

            _controller.SetVolume(0.42f);
            Assert.AreEqual(0.42f, _controller.Volume, 1e-4f);
            Assert.AreEqual(0.42f, activeSource.volume, 1e-4f, "SetVolume 应立即同步主轨音量");
            foreach (AudioSource source in sources)
            {
                Assert.LessOrEqual(source.volume, 0.42f + 1e-4f, "所有轨道音量不应超过目标基础音量");
            }

            _controller.SetMuted(true);
            Assert.IsTrue(_controller.IsMuted);
            foreach (AudioSource source in sources)
            {
                Assert.IsTrue(source.mute, "SetMuted(true) 必须同步每一路 AudioSource 的 mute");
            }

            _controller.SetVolume(0.75f);
            Assert.AreEqual(0.75f, _controller.Volume, 1e-4f);
            foreach (AudioSource source in sources)
            {
                Assert.IsTrue(source.mute, "静音状态下调整音量不应解除 mute");
            }

            _controller.SetMuted(false);
            Assert.IsFalse(_controller.IsMuted);
            foreach (AudioSource source in sources)
            {
                Assert.IsFalse(source.mute, "SetMuted(false) 必须同步解除每一路 AudioSource 的 mute");
            }
        }

        [Test]
        public void PlayStinger_SetsIndependentStingerClip_AndSyncsVolumeAndMuteOnAllSources()
        {
            _controller.PlayTrack(BgmTrackId.BattleNormal, 0f);

            Assert.DoesNotThrow(() => _controller.PlayStinger(BgmTrackId.StingerVictory, 0f));

            AudioClip expectedStinger = Resources.Load<AudioClip>("Audio/STINGER_Victory");
            Assert.IsNotNull(expectedStinger);
            Assert.AreEqual(expectedStinger, _controller.CurrentStingerClip);

            AudioSource[] sources = _host.GetComponents<AudioSource>();
            Assert.AreEqual(3, sources.Length);
            AudioSource stingerSource = sources.FirstOrDefault(s => s.clip == expectedStinger);
            Assert.IsNotNull(stingerSource, "Stinger 应绑定到独立 AudioSource");
            Assert.IsFalse(stingerSource.loop, "Stinger 轨道不得循环播放");
            Assert.IsFalse(stingerSource.playOnAwake);

            _controller.SetVolume(0.33f);
            Assert.AreEqual(0.33f, stingerSource.volume, 1e-4f, "SetVolume 应立即同步 Stinger 轨音量");

            _controller.SetMuted(true);
            foreach (AudioSource source in sources)
            {
                Assert.IsTrue(source.mute, "PlayStinger 后 SetMuted(true) 仍须同步全部三路 AudioSource");
            }
        }

        [Test]
        public void PlayStinger_WhenClipMissing_SilentlySkipsWithoutThrowing()
        {
            Assert.DoesNotThrow(() => _controller.PlayStinger((BgmTrackId)999, 0f));
            Assert.IsNull(_controller.CurrentStingerClip);
            Assert.IsFalse(_controller.IsStingerPlaying);
            Assert.IsNull(_controller.CurrentClip);
        }

        private void MarkTrackUnavailable(BgmTrackId trackId)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo field = typeof(BgmController).GetField("_attemptedTrackLoads", flags);
            Assert.IsNotNull(field, "缺少 BgmController._attemptedTrackLoads 字段");
            var attempted = (HashSet<BgmTrackId>)field.GetValue(_controller);
            Assert.IsNotNull(attempted);
            attempted.Add(trackId);
        }
    }
}
