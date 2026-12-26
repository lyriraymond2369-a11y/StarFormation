using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.4 SfxController 对象池 + 14 音效 EditMode 单元测试：
    /// 1) 14 个 SfxId 与 Assets/Resources/Audio/ 下 14 个 SFX_*.wav 一一对应且均可加载；
    /// 2) PlayHitSfx 优先级 Crit &gt; Pierce &gt; Block &gt; Normal（静态解析与实际选曲）；
    /// 3) 对象池音量/静音同步、音高微扰边界与音高保持；
    /// 4) 缺失资源静默跳过返回 false，不抛异常。
    /// </summary>
    [TestFixture]
    public class T264SfxControllerTests
    {
        private static readonly (SfxId Id, string ResourcePath)[] ExpectedSfxMappings =
        {
            (SfxId.AttackCast, "Audio/SFX_Attack_Cast"),
            (SfxId.HitNormal, "Audio/SFX_Hit_Normal"),
            (SfxId.HitCrit, "Audio/SFX_Hit_Crit"),
            (SfxId.HitPierce, "Audio/SFX_Hit_Pierce"),
            (SfxId.HitBlock, "Audio/SFX_Hit_Block"),
            (SfxId.ShieldGain, "Audio/SFX_Shield_Gain"),
            (SfxId.ShieldBreak, "Audio/SFX_Shield_Break"),
            (SfxId.UltimateCast, "Audio/SFX_Ultimate_Cast"),
            (SfxId.FreqGain, "Audio/SFX_Freq_Gain"),
            (SfxId.UnitDefeat, "Audio/SFX_Unit_Defeat"),
            (SfxId.UiClick, "Audio/SFX_UI_Click"),
            (SfxId.UiHover, "Audio/SFX_UI_Hover"),
            (SfxId.AssistTrigger, "Audio/SFX_Assist_Trigger"),
            (SfxId.ElementReaction, "Audio/SFX_Element_Reaction")
        };

        private GameObject _host;
        private SfxController _controller;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("T264_SfxController_TestHost");
            _controller = _host.AddComponent<SfxController>();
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
        public void SfxIds_MapOneToOneToResourcePaths_AndAllClipsLoadable()
        {
            SfxId[] ids = (SfxId[])Enum.GetValues(typeof(SfxId));
            Assert.AreEqual(14, ids.Length, "SfxId 应固定为 14 项");
            Assert.AreEqual(ExpectedSfxMappings.Length, ids.Length);

            var paths = new HashSet<string>();
            foreach ((SfxId id, string expectedPath) in ExpectedSfxMappings)
            {
                string actualPath = SfxController.GetResourcePath(id);
                Assert.AreEqual(expectedPath, actualPath, "SfxId 资源路径映射不正确：" + id);
                Assert.IsTrue(paths.Add(actualPath), "SfxId 资源路径不应重复：" + actualPath);
                Assert.IsNotNull(Resources.Load<AudioClip>(actualPath), "无法从 Resources 加载音效：" + actualPath);
            }

            Assert.AreEqual(14, paths.Count);
            Assert.AreEqual(string.Empty, SfxController.GetResourcePath((SfxId)999));
        }

        [Test]
        public void ResourceAudioDirectory_ContainsExactlyThe14MappedSfxWavFiles()
        {
            string audioDirectory = Path.Combine(Application.dataPath, "Resources", "Audio");
            Assert.IsTrue(Directory.Exists(audioDirectory), "缺少音频资源目录：" + audioDirectory);

            string[] wavFiles = Directory.GetFiles(audioDirectory, "SFX_*.wav");
            Assert.AreEqual(14, wavFiles.Length, "Resources/Audio 下应恰好有 14 个 SFX_*.wav");

            var actualNames = new HashSet<string>(wavFiles.Select(Path.GetFileNameWithoutExtension));
            var expectedNames = new HashSet<string>(ExpectedSfxMappings.Select(m => Path.GetFileName(m.ResourcePath)));
            Assert.AreEqual(14, expectedNames.Count);
            Assert.IsTrue(actualNames.SetEquals(expectedNames),
                "Resources/Audio 下 SFX 文件集合应与 14 个 SfxId 映射完全一致");
        }

        [Test]
        public void ResolveHitSfxId_RespectsCritPierceBlockNormalPriority()
        {
            Assert.AreEqual(SfxId.HitCrit, SfxController.ResolveHitSfxId(true, true, true));
            Assert.AreEqual(SfxId.HitCrit, SfxController.ResolveHitSfxId(true, false, false));
            Assert.AreEqual(SfxId.HitCrit, SfxController.ResolveHitSfxId(true, true, false));
            Assert.AreEqual(SfxId.HitCrit, SfxController.ResolveHitSfxId(true, false, true));

            Assert.AreEqual(SfxId.HitPierce, SfxController.ResolveHitSfxId(false, true, true));
            Assert.AreEqual(SfxId.HitPierce, SfxController.ResolveHitSfxId(false, true, false));

            Assert.AreEqual(SfxId.HitBlock, SfxController.ResolveHitSfxId(false, false, true));

            Assert.AreEqual(SfxId.HitNormal, SfxController.ResolveHitSfxId(false, false, false));
        }

        [Test]
        public void PlayHitSfx_SelectsClipByPriorityOrder_CritPierceBlockNormal()
        {
            AssertHitSfxClip(true, true, true, SfxId.HitCrit);
            AssertHitSfxClip(true, false, false, SfxId.HitCrit);
            AssertHitSfxClip(false, true, true, SfxId.HitPierce);
            AssertHitSfxClip(false, true, false, SfxId.HitPierce);
            AssertHitSfxClip(false, false, true, SfxId.HitBlock);
            AssertHitSfxClip(false, false, false, SfxId.HitNormal);
        }

        [Test]
        public void Pool_InitializesEightNonLoopingSources_AndSyncsVolumeAndMute()
        {
            Assert.AreEqual(SfxController.DefaultPoolSize, _controller.PoolSize);
            Assert.AreEqual(8, _controller.PoolSources.Count);

            foreach (AudioSource source in _controller.PoolSources)
            {
                Assert.IsNotNull(source);
                Assert.IsFalse(source.loop, "对象池音效通道不得循环");
                Assert.IsFalse(source.playOnAwake);
                Assert.IsFalse(source.mute);
            }

            _controller.SetVolume(0.35f);
            Assert.AreEqual(0.35f, _controller.Volume, 1e-4f);
            foreach (AudioSource source in _controller.PoolSources)
            {
                Assert.AreEqual(0.35f, source.volume, 1e-4f);
            }

            _controller.SetMuted(true);
            Assert.IsTrue(_controller.IsMuted);
            foreach (AudioSource source in _controller.PoolSources)
            {
                Assert.IsTrue(source.mute, "SetMuted(true) 必须同步池内全部 AudioSource");
            }

            _controller.SetMuted(false);
            Assert.IsFalse(_controller.IsMuted);
            foreach (AudioSource source in _controller.PoolSources)
            {
                Assert.IsFalse(source.mute, "SetMuted(false) 必须同步池内全部 AudioSource");
            }

            _controller.SetVolume(1f);
            foreach (AudioSource source in _controller.PoolSources)
            {
                Assert.AreEqual(1f, source.volume, 1e-4f);
            }
        }

        [Test]
        public void Play_AppliesVolumeScale_AndPoolVolumeChangeReappliesScale()
        {
            AudioClip clip = Resources.Load<AudioClip>("Audio/SFX_Attack_Cast");
            Assert.IsNotNull(clip);
            _controller.RegisterClipOverride(SfxId.AttackCast, clip);
            _controller.SetVolume(0.8f);

            bool played = false;
            Assert.DoesNotThrow(() => played = _controller.Play(SfxId.AttackCast, volumeScale: 0.5f, pitchJitter: 0f));
            Assert.IsTrue(played);

            AudioSource source = _controller.PoolSources.FirstOrDefault(s => s.clip == clip);
            Assert.IsNotNull(source, "对象池应有通道承载刚播放的 AudioClip");
            Assert.AreEqual(0.4f, source.volume, 1e-4f, "播放音量应为基础音量 * volumeScale");
            Assert.IsFalse(source.loop);
            Assert.IsFalse(source.playOnAwake);
            Assert.AreEqual(1f, source.pitch, 1e-4f, "pitchJitter=0 时音高应严格保持 1.0");

            _controller.SetVolume(0.6f);
            Assert.AreEqual(0.3f, source.volume, 1e-4f, "基础音量变化应保留各通道 volumeScale");

            _controller.SetMuted(true);
            foreach (AudioSource poolSource in _controller.PoolSources)
            {
                Assert.IsTrue(poolSource.mute);
            }
        }

        [Test]
        public void Play_PitchJitter_StaysWithinConfiguredBounds()
        {
            AudioClip clip = Resources.Load<AudioClip>("Audio/SFX_Hit_Normal");
            Assert.IsNotNull(clip);
            _controller.RegisterClipOverride(SfxId.HitNormal, clip);

            for (int i = 0; i < 24; i++)
            {
                Assert.IsTrue(_controller.PlayClip(clip, 1f, pitchJitter: 0.05f));
                AudioSource source = _controller.PoolSources.FirstOrDefault(s => s.clip == clip);
                Assert.IsNotNull(source);
                Assert.GreaterOrEqual(source.pitch, 0.95f - 1e-4f);
                Assert.LessOrEqual(source.pitch, 1.05f + 1e-4f);
            }
        }

        [Test]
        public void Play_WhenClipMissing_SilentlySkipsAndReturnsFalse()
        {
            _controller.RegisterClipOverride(SfxId.AttackCast, null);
            bool result = true;
            Assert.DoesNotThrow(() => result = _controller.Play(SfxId.AttackCast));
            Assert.IsFalse(result, "缺失音效片段时应静默跳过并返回 false");

            Assert.DoesNotThrow(() => Assert.IsFalse(_controller.Play((SfxId)999)));
            Assert.DoesNotThrow(() => Assert.IsFalse(_controller.PlayClip(null)));

            Assert.IsFalse(_controller.PoolSources.Any(s => s.clip != null), "缺失资源不应向任何池通道写入片段");
        }

        private static void AssertHitSfxClip(bool isCrit, bool isPierce, bool isBlocked, SfxId expectedId)
        {
            var host = new GameObject("T264_HitSfx_TestHost");
            try
            {
                SfxController controller = host.AddComponent<SfxController>();
                bool played = false;
                Assert.DoesNotThrow(() => played = controller.PlayHitSfx(isCrit, isPierce, isBlocked));
                Assert.IsTrue(played, "PlayHitSfx 应成功播放已存在的受击音效");

                AudioClip expectedClip = Resources.Load<AudioClip>(SfxController.GetResourcePath(expectedId));
                Assert.IsNotNull(expectedClip, "无法加载期望受击音效：" + expectedId);

                List<AudioSource> bound = controller.PoolSources.Where(s => s.clip != null).ToList();
                Assert.AreEqual(1, bound.Count, "单次 PlayHitSfx 应仅占用 1 路对象池通道");
                Assert.AreEqual(expectedClip, bound[0].clip,
                    $"PlayHitSfx(crit={isCrit}, pierce={isPierce}, blocked={isBlocked}) 应选择 {expectedId}");
                Assert.AreEqual(SfxController.GetResourcePath(expectedId),
                    SfxController.GetResourcePath(SfxController.ResolveHitSfxId(isCrit, isPierce, isBlocked)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
