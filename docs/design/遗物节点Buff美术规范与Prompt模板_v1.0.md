# StarFormation（群星棋阵）遗物 / 节点 / 8 系列 Buff 美术规范与 Prompt 模板（v1.0）

> 文档状态：设计定稿（T66，基线 `T64 / 97fafc4`）
> 适用范围：25 件遗物图标、7 类大地图房间节点、8 大 Buff 系列徽章与 4 档阶位边框、8 个系列专属词条小图标，以及 `Google Flow + rembg (isnet-anime)` 统一出图与透明底验收管线。
> 代码与世界观对齐基准：`Assets/Resources/Data/Relics/`（实测 25 份 JSON）、`Assets/Scripts/UI/TacticalUiTheme.cs`、`Assets/Scripts/UI/NodeMapPageView.cs`、`Assets/Scripts/Core/Buff/BuffSeries.cs`、`docs/design/世界观与剧情Notebook_v0.1.md`、`docs/design/系列Buff_Schema与字段字典_v1.0.md`。
> 硬性规范：全文及后续所有文件名、配置、Prompt 与文案中严禁出现 `U+25B6` 字符（方向指示统一使用 ASCII `>` 或几何矢量图形）。

---

## 目录

1. [全局视觉基线与色彩系统（16:10 / 1920x1200）](#1-全局视觉基线与色彩系统1610--1920x1200)
2. [25 件遗物图标规范（1★ / 2★ / 3★ 分级与全量资产表）](#2-25-件遗物图标规范1--2--3-分级与全量资产表)
3. [7 类房间节点规范（轮廓、主色调与多态视觉反馈）](#3-7-类房间节点规范轮廓主色调与多态视觉反馈)
4. [8 大 Buff 系列徽章规范与四档阶位边框](#4-8-大-buff-系列徽章规范与四档阶位边框)
5. [8 个专属词条小尺寸图标特征规范](#5-8-个专属词条小尺寸图标特征规范)
6. [Google Flow + rembg (isnet-anime) 统一出图模板与透明底验收标准](#6-google-flow--rembg-isnet-anime-统一出图模板与透明底验收标准)

---

## 1. 全局视觉基线与色彩系统（16:10 / 1920x1200）

### 1.1 世界观美学锚点

- **核心氛围**：冷峻深空科幻 × 精密机械天文仪（恒星钟盘、断裂主轴、几何星御力场、七元以太与【虚无】侵蚀）。
- **统一笔触语言**：硬边科幻半厚涂 / 精工矢量金属质感（Crisp Sci-Fi Metallic Cel-Shaded Icon），强调**清晰的机械倒角、高对比材质反光、极简几何星轨**；严格规避奇幻木纹、羊皮纸、中世纪徽章与暖黄油画脏色。
- **分层发光原则（兼容透明底抠图）**：AI 出图主体仅保留**受控内发光与金属边缘高光（Hard-edge Rim Light）**；外溢弥散大范围霓虹光晕（Outer Bloom）统一由 Unity UI 层独立 Glow Sprite 或 Shader 叠加，避免 `rembg (isnet-anime)` 抠图产生黑边或羽化残渣。

### 1.2 项目实装 UI 色板对齐（摘自 `TacticalUiTheme.cs`）

| 视觉层级 | 代码常量 | 精确 Hex | RGBA 近似 | 用途说明 |
| --- | --- | --- | --- | --- |
| 深海蓝黑主底 | `DeepBackdrop` | `#060C18` | `(6, 12, 24, 96%)` | 全屏底色与图标透明底质检深色背景 |
| 顶栏 / 面板底 | `TopBarBg` / `PanelBg` | `#0A1223` / `#0C162A` | `(12, 22, 42, 95%)` | 顶部遗物栏、详情面板与大地图视口底 |
| 卡片 / 槽位底 | `CardBg` / `InsetBg` | `#0F1B32` / `#080F1E` | `(15, 27, 50, 97%)` | 商店货架、奖励卡、Buff 槽位内嵌底 |
| 锁定暗底 | `LockedBg` | `#0B101C` | `(11, 16, 28, 88%)` | 未探索节点与未解锁槽位 |
| 战术青蓝高亮 | `CyanGlow` / `CyanFill` | `#38BDF8` / `#114066` | `(56, 189, 248, 100%)` | 主交互高亮、可达节点、2★ 遗物、2★ Buff |
| 琥珀耀金高亮 | `AmberGlow` / `AmberBright` | `#F59E0B` / `#FBC738` | `(245, 158, 11, 100%)` | 精英节点、星尘货币、当前节点、3★ 高亮 |
| 3★ 遗物耀金 / 机制熔橙 | `RelicThreeStarAccent` / `RelicMechanismAccent` | `#FFBE2E` / `#FF8A4C` | `(255, 190, 46, 100%)` | 3★ 遗物专属框与特殊机制高亮 |
| 冷银灰描边 | `SlateBorder` / `RelicOneStarAccent` | `#3B506B` / `#CBD5E1` | `(203, 213, 225, 100%)` | 常规边框、1★ 遗物与未选中轮廓 |
| 语义辅助色 | `BossRed` / `EmeraldGlow` / `VioletGlow` | `#F43F5E` / `#34D399` / `#A78BFA` | 见代码 | Boss 警戒绯红 / 休整奖励翠绿 / 事件星云紫 |

### 1.3 PC 16:10（1920x1200 / 1440x900）显示尺度与导出分辨率对照

| 资产类别 | 1920x1200 最小显示尺寸 | 详情/卡片显示尺寸 | Google Flow 生成尺寸 | 规范化母版尺寸 | Unity 导入 `Max Size` | 建议安全留白 |
| --- | --- | --- | --- | --- | --- | --- |
| 遗物图标（25 件） | `48x48 px`（顶栏） | `96x96 ~ 128x128 px` | `1024x1024` | `512x512` PNG | `256` | 四周 `12%`（约 `60px`） |
| 房间节点图标（7 类） | `56x56 px`（缩放大地图） | `88x88 ~ 112x112 px` | `1024x1024` | `512x512` PNG | `256` | 四周 `12%`（约 `60px`） |
| Buff 系列徽章（8 系） | `48x48 px`（左侧 Buff 栏） | `96x96 ~ 120x120 px` | `1024x1024` | `512x512` PNG | `256` | 四周 `12%`（约 `60px`） |
| 专属词条小图标（8 项） | `24x24 px`（棋盘头顶） | `36x36 ~ 48x48 px` | `1024x1024` | `256x256` PNG | `128` | 四周 `10%`（约 `26px`） |

---

## 2. 25 件遗物图标规范（1★ / 2★ / 3★ 分级与全量资产表）

> 数据源扫描核实：`Assets/Resources/Data/Relics/` 当前共 **25 份**正式遗物 JSON（均已于 T58 统一为 `schemaVersion: 2` 纯词条契约），星级分布为 **1★ 12 件 + 2★ 9 件 + 3★ 4 件**。

### 2.1 三档星级视觉分级规范（边框材质 / 星轨装饰 / 辉光层级）

> **生产解耦建议**：遗物图标统一采用**“独立透明遗物主体（Sprite A）+ Unity UI 通用星级边框/星轨/辉光底板（Sprite B）”**双层合成；若需在图鉴或静态宣发中直出带框成品，则按本表参数在 Prompt 中附加边框段。

| 维度 | 1★ 基础遗物（`OneStar`，12 件） | 2★ 进阶遗物（`TwoStar`，9 件） | 3★ 特殊机制遗物（`ThreeStar`，4 件） |
| --- | --- | --- | --- |
| **定位气质** | 旧航道标准工装件、金属残片、纯功能零件 | 精密能量核心、高维残片、特化观测/防护装置 | 改写战局规则的奇点造物、带【虚无】或过载反噬 |
| **边框材质** | 拉丝冷钛钢 / 工业切角单框（边框色 `#AEC2DA`，字色 `#CBD5E1`，底色 `#1D293E`），2px 实线，哑光倒角无额外雕饰 | 阳极氧化深蓝钛合金双层框（边框色 `#38BDF8`，底色 `#114066`），2.5px 主框 + 1px 内嵌电路折线，四角 45° 精密切角 | 精锻鎏金与黑曜石复合双层悬浮框（边框色 `#FFBE2E`，底色 `#53240E`，机制高亮 `#FF8A4C`），3px 外主框 + 顶部/底部能量卡扣 |
| **星轨装饰** | 无轨道装饰；底部中央仅 1 枚冷银四角微星（`1★`） | 单圈斜向 25° 青蓝细星轨贯穿主体后方，带 2 枚青白定位星点与底部 `2★` 徽标 | 双层交叉赤道星轨环（主环耀金 `#FFBE2E` + 偏心细环熔橙 `#FF8A4C` 或虚空暗紫），附刻度游标与底部 `3★` 棱星 |
| **辉光层级** | **Level 0（无外发光）**：主体仅保留硬边冷金属反光与微弱指示灯点，整体克制沉稳 | **Level 1（克制内晕）**：主体核心透出清澈青蓝以太内光；UI 层叠加 18% 不透明度窄幅青蓝外晕 | **Level 2（双频高对比辉光）**：主体具备强对比耀金/熔橙核心发光与微粒光丝；UI 层叠加缓慢呼吸双色外晕（耀金 + 熔橙，0.6Hz） |
| **构图与视角** | 正 3/4 轴测等距视角（Isometric 3/4），居中紧凑，机械轮廓规整 | 正 3/4 轴测视角，允许局部透明玻璃/能量环外探，视觉层次更立体 | 略带微仰角悬浮感（Floating Heroic Isometric），允许晶体/星环/摆锤突破内框约 8% 制造压迫感 |

### 2.2 全量 25 件遗物清单与专属视觉设计表

#### A. 1★ 基础遗物（共 12 件）

| 序号 | `relicId` | 中文名 | 阵营 / 出身 | 核心效果标签 | 主体造型与材质特征（基于真实 `loreText`） | 英文核心视觉词（供填入 Prompt `{SUBJECT}`） |
| --- | --- | --- | --- | --- | --- | --- |
| 01 | `relic_aegis_prism` | **棱光护符** | `star_compass_accord` / `ORIGIN_AEGIS_FOUNDRY` | `【防御提升-4】` | 切割整齐的多面透明折光棱晶片，表面蚀刻极细青白拓扑线，金属卡爪托底 | `beveled translucent optical prism talisman with fine cyan geometric circuit etchings set in brushed titanium prongs` |
| 02 | `relic_alloy_plate` | **星舰蒙皮片** | `star_track_neutrals` / `ORIGIN_RIFT_WRECKAGE` | `【防御提升-3】` | 略带弧度的深灰蓝复合合金舰体装甲片，边缘有铆钉孔与两道冷银斜划痕 | `curved dark gunmetal starship composite armor plate fragment with riveted chamfered edges and subtle silver battle scratches` |
| 03 | `relic_baffle_sheet` | **阻尼衬板** | `star_track_neutrals` / `ORIGIN_AEGIS_FOUNDRY` | `【固伤降低-2】` | 双层夹心六边形蜂窝吸震金属衬板，夹层露出暗灰防震胶垫与精密凹槽 | `hexagonal layered acoustic damping baffle plate with dark shock-absorbing elastomer core and milled steel slots` |
| 04 | `relic_bearing_ring` | **低阻轴承环** | `star_track_neutrals` / `ORIGIN_STAR_TRACK_SCOUT` | `【速度提升-2】` | 双层悬浮精密磁浮金属轴承环，内外环间隙透出一线微弱冰蓝磁隙光 | `precision magnetic levitation bearing ring with concentric brushed steel races and a thin cold pale-blue magnetic gap line` |
| 05 | `relic_brass_pinion` | **校准小齿轮** | `star_track_neutrals` / `ORIGIN_OUTPOST_GARRISON` | `【攻击提升-3】` | 旧星轨哨站脱落的精密小传动齿轮，哑光冷黄铜芯 + 锋利冷银钢齿刃 | `precision astronomical brass-and-steel pinion gear with razor-sharp cold silver teeth and calibrated center bore` |
| 06 | `relic_bulkhead_brace` | **舱壁支撑栓** | `star_track_neutrals` / `ORIGIN_AEGIS_FOUNDRY` | `【生命提升-5】` | 粗壮厚重的工业六角合金承重钢栓，配加厚锁紧垫片与深色精密螺纹 | `heavy industrial hexagonal titanium bulkhead bolt with thick reinforcement washer and machined dark steel threads` |
| 07 | `relic_capacitor_fuse` | **备燃保险丝** | `star_track_neutrals` / `ORIGIN_SOLAR_FORGE` | `【伤害提升-5】` | 两侧金属电极帽夹持的透明石英短管，内部拉紧的钨丝泛着微弱暖橙余光 | `industrial cylindrical glass power fuse with brushed metal end caps and a faintly glowing amber tungsten filament inside` |
| 08 | `relic_coolant_cell` | **微型冷却管** | `star_track_neutrals` / `ORIGIN_ETHER_CONDUIT` | `【护盾-25】` | 密封短圆柱冷凝舱管，透明观察窗内可见澄澈淡蓝液态以太冷却液与气泡 | `compact sealed cylindrical coolant cell with steel ribs and clear window showing pale ice-blue liquid ether coolant` |
| 09 | `relic_focus_shard` | **碎光准星** | `star_track_neutrals` / `ORIGIN_RIFT_WRECKAGE` | `【防御降低-4】` | 金属环形光学瞄准镜片，右上镜缘缺损一角，镜面保留清晰笔直青白十字刻度 | `chipped mechanical optical reticle lens in a dark alloy ring frame with crisp glowing pale-cyan crosshair lines` |
| 10 | `relic_pulse_capacitor` | **脉冲电容** | `star_track_neutrals` / `ORIGIN_STAR_TRACK_SCOUT` | `【破击提升-10】` | 高频工业储能电容管，外绕紧凑铜银线圈，顶部双触角带微小冷青静电点 | `compact high-frequency pulse capacitor tube wrapped in precision metallic coils with twin conductive top terminals` |
| 11 | `relic_star_compass` | **星轨罗盘** | `star_track_neutrals` / `ORIGIN_STAR_TRACK_SCOUT` | `【攻击提升-4】` | 测绘艇用微型双环金属定向罗盘，深蓝表盘刻有极简星轨坐标与细长银指针 | `miniature twin-ring sci-fi navigation compass with dark navy dial, fine orbital markings, and a sharp silver needle` |
| 12 | `relic_vanguard_emblem` | **先锋徽记** | `rift_remnants` / `ORIGIN_RIFT_WRECKAGE` | `【格挡强化-10】` | 失事护航舰舰首剥落的倒三角护盾形合金铭牌，表面编号已磨损，边缘保留硬朗折角 | `weathered angular shield-shaped alloy ship-prow emblem with eroded serial markings and sharp beveled cold steel edges` |

#### B. 2★ 进阶遗物（共 9 件）

| 序号 | `relicId` | 中文名 | 阵营 / 出身 | 核心效果标签 | 主体造型与材质特征（基于真实 `loreText`） | 英文核心视觉词（供填入 Prompt `{SUBJECT}`） |
| --- | --- | --- | --- | --- | --- | --- |
| 13 | `relic_astral_siphon` | **星穹虹吸器** | `oblivion_arbiter` / `ORIGIN_CLOCKWORK_EXILE` | `【点数获取-1】` | 倒锥形微型以太虹吸井，顶口残破滤网向内旋吸青蓝以太光流与微量暗紫残响 | `inverted conical sci-fi ether siphon well with fractured intake mesh drawing a swirling cyan-blue energy vortex into its core` |
| 14 | `relic_astrolabe_shard` | **星盘·碎片** | `star_compass_accord` / `ORIGIN_CLOCKWORK_EXILE` | `【伤害提升-8】` | 关底 Boss 专属主线碎片：镜面冷钢断裂扇形残片，断口透出高亮青蓝星轨弧与校验码微纹 | `fractured curved sector shard of a high-dimensional mirror-steel astrolabe with glowing cyan orbital arcs and error-code glyphs along the break` |
| 15 | `relic_bastion_heart` | **铁穹之心** | `star_compass_accord` / `ORIGIN_AEGIS_FOUNDRY` | `【受伤降低-12】` | 剥离的八面体微型引力炉心，外覆重装暗钢护爪，核心撑开一层半透明青蓝六角几何护壁 | `octahedral miniature gravity reactor core encased in heavy gunmetal claws projecting crisp translucent cyan hexagonal shield facets` |
| 16 | `relic_drift_chronometer` | **慢行时计** | `star_compass_accord` / `ORIGIN_STAR_TRACK_SCOUT` | `【受伤降低-10】` | 停摆的精密深空机械怀表，表盖半开露出静止的微缩天文齿轮与发青光的定格表针 | `stopped astronomical mechanical pocket chronometer with half-open gunmetal casing exposing frozen gears and glowing cyan hands` |
| 17 | `relic_ether_vial` | **冷凝以太瓶** | `star_compass_accord` / `ORIGIN_ETHER_CONDUIT` | `【生命恢复-4】` | 厚壁精密金属框架包裹的圆柱试剂玻璃管，内部盛满澄澈高纯度液态青蓝以太光液 | `heavy-walled laboratory glass vial reinforced with titanium ribs containing pure luminous liquid cyan-teal ether` |
| 18 | `relic_merchant_seal` | **渡星暗印** | `star_track_neutrals` / `ORIGIN_CRYO_OBSERVATORY` | `【暴击提升-10】` | 棱角分明的深海黑曜金属多面印玺，表面无任何文字，凹槽内嵌一圈幽蓝谐振细环 | `minimalist dark obsidian-alloy octagonal transit seal with no text and a recessed glowing electric-blue resonance groove` |
| 19 | `relic_shatter_lens` | **裂星目镜** | `star_track_neutrals` / `ORIGIN_CRYO_OBSERVATORY` | `【暴击提升-15】` | 多层可调精密天文目镜筒，多棱镜片中心折射出带着高亮青色应力裂纹网的微缩星体 | `multi-faceted tactical observatory lens assembly refracting a glowing cyan geometric stress-fracture grid inside the crystal glass` |
| 20 | `relic_solar_core` | **耀星核心** | `clockwork_overmind` / `ORIGIN_SOLAR_FORGE` | `【伤害提升-12】` | 磁力约束环失控张开的微型白炽恒星核，内芯耀眼白金暖光与外层青蓝磁箍形成冷暖对撞 | `miniature white-gold miniature star seed suspended inside strained cyan-lit titanium magnetic containment rings` |
| 21 | `relic_spark_ember` | **余温燃料棒** | `star_track_neutrals` / `ORIGIN_AEGIS_FOUNDRY` | `【灵盾-12】` | 驿站反应堆抽出的圆柱散热燃料棒芯，深蓝钢鳍片缝隙间透出温润琥珀与淡青双色余晖 | `cylindrical micro-reactor fuel rod core with dark steel cooling fins emitting warm ember-amber and faint cyan residual light` |

#### C. 3★ 特殊机制遗物（共 4 件，仅 Boss / 高代价事件产出）

| 序号 | `relicId` | 中文名 | 特殊机制标签 | 阵营 / 出身 | 主体造型与材质特征（基于真实 `loreText`） | 英文核心视觉词（供填入 Prompt `{SUBJECT}`） |
| --- | --- | --- | --- | --- | --- | --- |
| 22 | `relic_astrolabe_core` | **星盘** | `【基准同频】` | `star_compass_accord` / `ORIGIN_CLOCKWORK_EXILE` | 关底 Boss 专属完整核心终端：三层同心镜面铂金与鎏金精密星盘，中心高维棱晶悬浮，外环刻满天文刻度并带一丝细微暗金误差裂纹 | `complete intricate three-ring celestial astrolabe terminal crafted from mirror-polished steel and gleaming amber gold, floating luminous crystal core with fine calibration engravings and one hairline glitch fracture` |
| 23 | `relic_cancerous_corona` | **畸变日冕** | `【异常增殖】` | `rift_remnants` / `ORIGIN_RIFT_HEART` | 失控分形增殖的天体结晶日冕冠环，主体为炽金/熔橙锐利晶棘，基部缠绕冰冷暗紫【虚无】寄生晶簇 | `asymmetrical crystalline solar corona crown proliferating like geometric cancer cells, sharp radiant amber-orange crystal spikes fused with cold dark-violet void shards` |
| 24 | `relic_echo_blackbox` | **分意识黑匣** | `【逆时校盾】` | `star_compass_accord` / `ORIGIN_AEGIS_FOUNDRY` | 边角破损的高维正方体记录黑匣子，黑曜装甲裂口中浮现耀金星图光丝与环绕箱体的弧形逆时校盾波纹 | `damaged matte-black sci-fi cubic flight-recorder blackbox with golden star-chart data filaments and translucent amber-cyan temporal shield arcs emerging from its cracks` |
| 25 | `relic_void_pendulum` | **虚无摆锤** | `【时间赊欠】` | `oblivion_arbiter` / `ORIGIN_OBSERVATORY_CORE` | 脱离垂直轴线倾斜定格的天文精密钟摆，鎏金几何摆锤左半侧正被漆黑与幽紫虚无像素侵蚀，右侧拖曳细微金色时间刻度残影 | `tilted frozen astronomical pendulum crafted of gilded bronze and dark titanium, half of the geometric bob eroding into sharp dark-violet void fragments while trailing crisp golden time-scale echoes` |

---

## 3. 7 类房间节点规范（轮廓、主色调与多态视觉反馈）

> 严格对齐 `MapNodeType`（`Battle / Elite / Boss / Event / Reward / Shop / Rest`）与 `MapNodeState`（`Locked / Available / Current / Cleared / Skipped`），确保在 `1920x1200` 大地图（含 0.5x~1.5x 视口缩放）与 2-3 选 1 选关页卡片中具备**灰度轮廓秒辨**能力。

### 3.1 7 类节点几何轮廓与主色调规格表

| 枚举名 | 中文 / 简标 | 外部几何容器轮廓 | 内部核心图形符号（无字盲辨） | 主色调 Hex（描边/高亮） | 填充深底 Hex | 语义定位 |
| --- | --- | --- | --- | --- | --- | --- |
| `Battle` | 战斗 `[战]` | **切角正菱形**（45° 等边菱框） | 双交叉光刃 + 中心战术准星点 | 战术青蓝 `#38BDF8` | `#194A72` | 常规前哨遭遇战 |
| `Elite` | 精英 `[精]` | **尖顶竖六边形盾徽**（顶部加双尖角） | 畸变裂核菱瞳 + 左右对称警戒翼刃 | 琥珀橙金 `#F59E0B` | `#603616` | 失控癌变天体 / 高危守卫 |
| `Boss` | 首领 `[首]` | **1.25x 大号双环八芒星盘**（外带断裂赤道环） | 九重齿轮核心 / 冠状星核瞳孔 | 警戒绯红 `#F43F5E` + 熔金芯 `#FBC738` | `#751D29` | 关底禁区主脑（唯一终局节点） |
| `Event` | 事件 `[奇]` | **非对称折光双菱框**（左右错位断环） | 星海观测脉冲波纹 + 几何折线问号信标 | 星云紫罗兰 `#A78BFA` | `#2F2354` | 未知异常信标与分支抉择 |
| `Reward` | 奖励 `[奖]` | **对称正八边形补给舱框** | 半开启星尘补给菱晶舱 + 向上星芒 | 翡翠青绿 `#34D399` + 亮金边 `#FBD341` | `#1C5D44` | 免战直领星尘补给舱 |
| `Shop` | 商店 `[商]` | **切角星轨圆币框**（左右带短耳翼） | 精密几何星轨天平 / 菱形星尘晶簇 | 亮琥珀金 `#FBC738` | `#462B0E` | 渡星商货船与 Buff 融合 |
| `Rest` | 休整 `[休]` | **圆润双弧保护圈**（上下双月护弧） | 稳定燃烧的几何星火火种 + 同心涟漪 | 碧翠生机绿 `#34D399` + 暖白芯 `#E2F8F0` | `#134134` | 星火休整驿站与校准 |

### 3.2 节点多态视觉反馈规范（未探索 / 当前 / 已完成）

为与 `NodeMapPageView.cs` 中 `MapNodeState` 5 态完全一一对应，节点图标统一使用**单张亮色透明矢量图形**，叠加 UI 态容器实现动态反馈（避免为每种状态重复出 5 张位图）：

| 玩家认知态 | 对应 `MapNodeState` | 容器底色 / 边框 | 主体图标处理（Tint / Alpha） | 动态与附加标志 | 交互状态 |
| --- | --- | --- | --- | --- | --- |
| **未探索（锁定）** | `Locked` | 底 `#131B2D` / 框 `#384863`（1.5px） | 去饱和冷灰蓝 `#6E819C`，Alpha `45%` | 无动效，连接线暗蓝灰 `#3E5474`（55% 透明） | 不可进入（可悬停预览） |
| **未探索（可选到达）** | `Available` | 对应节点语义深底 / 高亮青蓝 `#38BDF8`（Reward 为亮金 `#FBD341`）3px 粗框 | 原色全亮 `#FFFFFF`，Alpha `100%` | 外环 `0.8Hz` 呼吸微光（Alpha `35% -> 85%`）；Hover 时整体放大 `1.08x` 并点亮连接线 `>` 航标 | 可点击立即出发 |
| **当前所在** | `Current` | 暖金深底 `#705015` / 耀金 `#FBBF24` 3px 双层框 | 原色高光微暖 `#FFF7DB`，Alpha `100%` | 外圈虚线刻度环 `15 deg/s` 慢速顺时针旋转 + 四角战术锁定 L 型角标 | 当前激活房间（不可重复点击） |
| **已完成（已通关）** | `Cleared` | 中性冷灰 `#3A414C` / 灰蓝框 `#6E7A8B`（1.5px） | 压暗中性灰 `#8C97A6`，Alpha `45%` | 右下角叠加 `20x20` 冷青完成校准角标（几何勾形），已走连线转为稳态灰蓝 `#6B8091` | 已完成（只读复盘） |
| **已完成（跳过路线）** | `Skipped` | 极暗灰 `#181B21`（48% Alpha）/ 暗虚框（35% Alpha） | 深灰剪影 `#5A6472`，Alpha `25%` | 无角标，连线淡化至 `24%` Alpha，彻底让出主路径视觉焦点 | 已错过（不可进入） |

---

## 4. 8 大 Buff 系列徽章规范与四档阶位边框

> 严格对齐 `BuffSeries`（8 个合法枚举，展示解耦）与 `BuffTier`（`Star1 / Star2 / Star3Event / FusionEx`，T64 定案：每系列 3★ = 1 张事件独立含代价 + 2 张商店融合无代价）。

### 4.1 8 大系列 2 字徽章几何轮廓与无撞色色板

> 8 个系列点缀色在 `360°` 色相环上均匀错开 `30°–88°`，在深海蓝黑 `#060C18` 上均满足 `>= 7:1` 高对比度，确保左侧 Buff 栏与共鸣统计条一眼区分。

| 序号 | 枚举值 | 2 字徽章名 | 核心玩法语义 | 徽章外轮廓与核心几何符号（无字可辨） | 主点缀色 Hex | 深底辅色 Hex | 对应专属词条 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 01 | `Collapse` | **坍缩** | 融化 / 蒸发爆发 | **内凹四角星核**：向心挤压的锐利四尖暗菱 + 中心炽裂白热点，表现临界内爆 | 熔岩赤橙 `#FF5A36` | `#4A1812` | 【爆裂】 |
| 02 | `Resonance` | **谐振** | 扩散 / 反应连锁 | **三环同频共振波**：菱形音叉核心向外扩散三道断续几何声波弧 | 共振翠青 `#2DD4BF` | `#0F3D39` | 【余波】 |
| 03 | `Corrosion` | **蚀变** | 负面效果流 / 侵蚀 | **缺口锯齿六角核**：不规则阶梯蚀缺的六边形核心 + 浮离酸蚀碎点 | 蚀核酸绿 `#84CC16` | `#253810` | 【蚀痕】 |
| 04 | `FrostMirror` | **霜镜** | 冻结 / 时序控制 | **对称六瓣折光霜镜**：精密冷冽的六芒冰晶折面镜框 + 静止菱心 | 极寒冰蓝 `#7DD3FC` | `#11344D` | 【凝滞】 |
| 05 | `Bastion` | **壁垒** | 护盾 / 晶化反制 | **重装三棱盾塔**：厚重正立五角几何棱晶盾 + 中轴加固金脊 | 鎏金岩琥 `#EAB308` | `#42320B` | 【晶甲】 |
| 06 | `TwinStar` | **连星** | 连携 / 连击追击 | **双星互绕连弧**：一主一副两颗错位四芒菱星 + 高能 Z 轴牵引光弧 | 脉冲玫红 `#EC4899` | `#4A1331` | 【连振】 |
| 07 | `Starfall` | **星雨** | 群攻 / 多目标覆盖 | **三轨陨星阵列**：三道斜向 45° 平行锐利陨星锥矢 + 尾部光栅点阵 | 星辉钴蓝 `#60A5FA` | `#132B52` | 【齐射】 |
| 08 | `OrbitShift` | **变轨** | 回合获取 / 插队提速 | **偏心跃迁双轨环**：内外错位双椭圆轨道 + 切线折跃破轨尖箭 | 跃迁幻紫 `#A855F7` | `#32154F` | 【跃频】 |

**2 字徽章文字排版约束（可选叠加层）**：
- **纯图形模式（推荐母版）**：Google Flow 出图仅生成上述**纯几何系列纹章（严禁让 AI 渲染中文字符，避免字形畸变）**。
- **2 字徽标模式（Unity UI 叠加）**：在徽章底部安全区通过 `AlibabaPuHuiTi-3-35-Thin SDF` 叠加 `14~16pt` 居中 2 字系列标签（如 `坍缩`、`霜镜`），外加 `1.5px` 深蓝黑 `#060C18` 描边，确保高清晰度与本地化可替换。

### 4.2 `Star1 / Star2 / Star3Event / FusionEx` 四档边框区分规范

| 阶位枚举 | 渠道与规则摘要（T64） | 边框几何造型 | 主边框色 / 辅色 Hex | 星标与顶角徽记 | 辉光与动效特征 |
| --- | --- | --- | --- | --- | --- |
| `Star1` | `StandardPool` / 常规 1★（系列 +1） | **单层 45° 切角冷钢细框**（2px），线条干净平直，无外扩部件 | 冷银灰 `#94A3B8` / 暗底 `#131E30` | 底部 1 枚冷银四角星 | 无外发光，仅微弱系列点缀色内描边（25% Alpha） |
| `Star2` | `StandardPool` / 常规 2★（系列 +1） | **双层战术青蓝科技框**（外 2.5px + 内 1px 细线），左右中轴带短折翼耳饰 | 战术青蓝 `#38BDF8` / 暗底 `#0D2B45` | 底部 2 枚青蓝菱星 | 边框内侧 35% 柔和青蓝内晕；悬浮微亮 |
| `Star3Event` | `Event` / 事件独立 3★（总点 +2，**必带负面代价**） | **非对称裂隙异构警告框**（3px）：主框为暗熔金，右上/左下呈现锐利裂隙缺口与警示斜切钉，视觉一眼传达“高危高收益” | 熔琥金 `#F59E0B` + **代价绯红 `#F43F5E`** 裂纹 / 暗底 `#3B151B` | 底部 3 枚红金渐变菱星；右上角常驻 `12px` 绯红警示菱点 | 双色缓慢脉动（金/红交替，0.9Hz），提示附带 `drawbackDescription` 代价 |
| `FusionEx` | `ShopFusion` / 商店融合 EX（2 张 2★ 无损融合，**无负面代价**） | **对称精密铂金棱镜双环框**（3px）：外层完整星轨游标环 + 四角对称光棱折角，视觉传达“纯净极致高阶融合” | **铂金耀白 `#F8FAFC` + 耀星金 `#FFBE2E`** + 全息青金高光 / 暗底 `#26210E` | 顶部居中金属铭牌 **`EX`**；底部 3 枚亮金白芯菱星 | 顺滑扫光流辉（Diagonal Sheen，每 3.5 秒扫过一次）+ 恒定纯净金白微晕 |

---

## 5. 8 个专属词条小尺寸图标特征规范

> **设计硬指标**：该 8 项图标将在棋盘单位头顶状态栏以 **`24x24 px`**、在悬停浮窗/词条详情中以 **`36x36 px`** 呈现。
> 因此必须遵循**“极简几何剪影（<= 4 个基本图元）+ 粗实线条（256px 母版下最细线宽 >= 14px）+ 统一 1.5px 深蓝黑外轮廓（#060C18）+ 禁止细碎光点/文字”**原则。

| 序号 | 词条名 | 所属系列 | 主填充色 / 高光色 Hex | 极简图形特征（24x24 px 盲辨要点） | 英文核心图形词（供 Prompt `{GLYPH}`） |
| --- | --- | --- | --- | --- | --- |
| 01 | **【爆裂】** | `Collapse` 坍缩 | `#FF5A36` / `#FFE4B5` | 中心一个高亮斜放实心菱核，四条对角方向各飞出 1 枚尖锐三角形爆裂碎块（4 块分明，留白清晰） | `bold central diamond core bursting outward into four sharp triangular shards along diagonals` |
| 02 | **【余波】** | `Resonance` 谐振 | `#2DD4BF` / `#CCFBF1` | 左侧/中心 1 颗实心小菱点 + 向右侧/四周展开的 2 道粗壮断续同心圆弧波纹（仅 2 道，避免缩小时粘连） | `central glowing diamond dot emitting two thick concentric segmented energy ripple arcs` |
| 03 | **【蚀痕】** | `Corrosion` 蚀变 | `#84CC16` / `#ECFCCB` | 一道斜穿对角线的粗锯齿蚀刻裂痕（Z 字裂口），裂口旁悬浮 2 颗方形像素化剥离碎块 | `diagonal jagged corrosion crack slash with two detached square pixel-like eroding fragments` |
| 04 | **【凝滞】** | `FrostMirror` 霜镜 | `#7DD3FC` / `#F0F9FF` | 粗线条正菱形冰晶外框，内部锁住一个极简上下双三角沙漏剪影（静止停摆感） | `thick geometric diamond ice-crystal frame enclosing a minimalist frozen hourglass silhouette` |
| 05 | **【晶甲】** | `Bastion` 壁垒 | `#EAB308` / `#FEF9C3` | 宽阔厚重的三面折角棱晶护盾轮廓，盾面中间有一道锐利竖向折光高光棱线 | `bold three-faceted angular crystalline shield icon with a crisp vertical central ridge highlight` |
| 06 | **【连振】** | `TwinStar` 连星 | `#EC4899` / `#FCE7F3` | 左上与右下两颗清晰四芒菱星，中间由一道粗实 Z 字折线电弧首尾直连 | `two offset four-point diamond stars linked by a single thick sharp zig-zag energy bolt` |
| 07 | **【齐射】** | `Starfall` 星雨 | `#60A5FA` / `#DBEAFE` | 三支平行向右下 45° 俯冲的锐利粗体光束箭头（中长、两侧略短，形成紧凑箭头阵） | `three parallel bold sleek projectile arrows diving diagonally down-right in tight salvo formation` |
| 08 | **【跃频】** | `OrbitShift` 变轨 | `#A855F7` / `#F3E8FF` | 一条倾斜 30° 的粗椭圆弧轨，上方一道急转向上的双折跃箭头（`>>` 轨道拉条意象） | `tilted bold orbital arc cut across by a sharp upward double-chevron phase-jump arrow` |

---

## 6. Google Flow + `rembg (isnet-anime)` 统一出图模板与透明底验收标准

### 6.1 针对 `rembg (isnet-anime)` 的抠图友好防踩坑铁律

`rembg` 的 `isnet-anime` 模型对**高对比硬边插画/二次元科幻图标**分割极准，但极易被**大范围半透明弥散发光、地面投影、杂色星空背景**污染边缘。所有出图必须严格遵守以下 4 条底线：

1. **纯平无噪点单色背景（Flat Matte Solid Backdrop）**：Prompt 必须强制指定纯色平涂无渐变背景，严禁出现星点、网格、烟雾、水面反光或地面投影（`no drop shadow, no glow bleeding into background, no starry sky`）。
2. **背景色防冲突二选一策略**：
   - **默认首选（深色金属/青蓝/金/紫等 95% 资产）**：使用 **纯平高对比浅灰白 `#F2F4F8`**（`solid flat pure light gray #F2F4F8 background`）——因为我们的遗物/徽章外轮廓多为深蓝钢、黑曜石或深色描边，在浅灰白底上轮廓反差最大，且比纯白 `#FFFFFF` 更不易误抠金色/冰蓝高光边缘。
   - **例外（冰蓝极浅色主体如 `FrostMirror` / `【凝滞】`）**：改用 **纯平哑光深品红 `#D91E85` 或纯平中性暗灰 `#2A2F3A`**（且避免主体含同色），或直接为外缘强制指定 `crisp dark navy outline #060C18` 后继续用 `#F2F4F8` 纯平底。
3. **关闭弥散外发光**：所有外发光/呼吸脉冲统一交由 Unity UI 渲染，AI 仅绘制物体自身内部的冷暖发光与硬边金属高光（`contained internal luminescence only, crisp hard silhouette edges`）。
4. **严禁 AI 生成文字与水印**：所有 Prompt 负向约束强制加入 `no text, no letters, no numbers, no watermark, no frame border`（需要带框模板时仅去掉 `no frame border`）。

---

### 6.2 可直接复制使用的统一 Prompt 骨架（英 / 中双语）

#### 模板 A：25 件遗物图标（主体透明去背版，推荐）

**英文 Prompt 骨架（直接粘贴至 Google Flow）：**

```text
Game item icon for a cold deep-space sci-fi roguelike strategy game, centered isolated single object: {SUBJECT}.
Visual tier style: {TIER_STYLE}.
Art direction: crisp cel-shaded hard-edge sci-fi metallic illustration, clean geometric bevels, precision astronomical clockwork engineering aesthetic, deep navy-black metal shadows (#060C18) with sharp {ACCENT_COLOR} rim highlights and contained internal glow only.
Composition: isometric 3/4 view, centered with 15% clean margin on all four sides, completely intact silhouette not touching image borders.
Background: solid flat uniform light gray background (#F2F4F8), completely matte, zero texture, zero gradient, zero cast shadow, zero outer bloom bleeding into background.
Strict exclusions: no text, no letters, no numbers, no UI frame, no stars in background, no smoke, no fog, no watermark, no blurry edges.
```

**中文 Prompt 骨架（用于中文提示流或校对）：**

```text
冷峻深空科幻肉鸽策略游戏道具图标，居中孤立单物体：{主体描述}。
星级质感层级：{星级材质与装饰描述}。
美术风格：硬边科幻半厚涂金属插画，干净的几何倒角与精密机械天文钟盘美学，深海蓝黑暗部（#060C18），搭配锐利的{高亮色}边缘反光与克制的内部发光。
构图要求：标准 3/4 轴测视角，严格居中，四周保留 15% 纯净留白，物体完整不贴边、不被裁切。
背景要求：纯平哑光浅灰背景（#F2F4F8），无纹理、无渐变、无地面投影、无外溢雾状光晕。
严格禁止：禁止任何文字、字母、数字、UI 边框、星空噪点、烟雾、水印与模糊毛边。
```

**`{TIER_STYLE}` 三档星级替换块（直接复制填入）：**
- **1★**：`utilitarian weathered industrial spacefaring hardware, brushed cold steel and titanium finish, subtle pale silver edge wear (#CBD5E1), restrained low-glow functional design`
- **2★**：`refined precision sci-fi energy module, anodized dark navy titanium with intricate mechanical seams, luminous cyan-blue ether core (#38BDF8), crisp technical detailing`
- **3★**：`legendary anomalous celestial artifact, mirror-polished dark steel and gilded amber gold (#FFBE2E) accents, subtle molten-orange (#FF8A4C) or dark-violet anomaly fractures, floating heroic presence with sharp internal light filaments`

**现成范例（3★ `relic_astrolabe_core` 星盘，可直接复制测试）：**

```text
Game item icon for a cold deep-space sci-fi roguelike strategy game, centered isolated single object: complete intricate three-ring celestial astrolabe terminal crafted from mirror-polished steel and gleaming amber gold, floating luminous crystal core with fine calibration engravings and one hairline glitch fracture.
Visual tier style: legendary anomalous celestial artifact, mirror-polished dark steel and gilded amber gold (#FFBE2E) accents, subtle molten-orange (#FF8A4C) anomaly fractures, floating heroic presence with sharp internal light filaments.
Art direction: crisp cel-shaded hard-edge sci-fi metallic illustration, clean geometric bevels, precision astronomical clockwork engineering aesthetic, deep navy-black metal shadows (#060C18) with sharp amber-gold (#FFBE2E) and cyan (#38BDF8) rim highlights and contained internal glow only.
Composition: isometric 3/4 view, centered with 15% clean margin on all four sides, completely intact silhouette not touching image borders.
Background: solid flat uniform light gray background (#F2F4F8), completely matte, zero texture, zero gradient, zero cast shadow, zero outer bloom bleeding into background.
Strict exclusions: no text, no letters, no numbers, no UI frame, no stars in background, no smoke, no fog, no watermark, no blurry edges.
```

---

#### 模板 B：7 类房间节点图标

**英文 Prompt 骨架：**

```text
Tactical sci-fi star-map node emblem icon, flat front-facing symmetrical geometric UI badge: {NODE_OUTLINE_AND_SYMBOL}.
Color palette: deep ocean navy-black core fill ({NODE_FILL_HEX}) enclosed by crisp metallic dark steel rim and vivid {NODE_ACCENT_HEX} luminous geometric lines.
Art direction: minimalist sleek military-astronomy HUD iconography, razor-sharp vector-like edges, subtle metallic bevel shading, high readability when scaled down to 56x56 pixels.
Composition: centered strictly front-view 2D emblem, 15% clean margin on all sides, closed clean outer silhouette.
Background: solid flat uniform light gray background (#F2F4F8), matte, no gradient, no drop shadow, no outer halo bleed.
Strict exclusions: no text, no Chinese or English characters, no numbers, no messy background particles, no photorealistic noise, no watermark.
```

**中文 Prompt 骨架：**

```text
深空科幻战术星图房间节点徽标，正面居中对称几何 UI 图标：{节点外轮廓与内部核心图形描述}。
配色方案：深海暗色底芯（{节点深底色}），搭配锐利暗钢外描边与高饱和{节点主高亮色}发光几何线条。
美术风格：极简冷峻的军事天文 HUD 图标语言，刀锋般锐利的矢量感轮廓、轻度金属倒角体积，保证缩小至 56x56 像素仍一眼可辨。
构图要求：严格正视图 2D 徽章，居中并留足 15% 四周安全边距，外轮廓闭合干净。
背景要求：纯平哑光浅灰背景（#F2F4F8），无渐变、无投影、无外溢光晕。
严格禁止：禁止任何中英文字、数字、星空背景杂点、照片噪点与水印。
```

---

#### 模板 C：8 大 Buff 系列徽章（纯纹章 / 四档边框模块）

**英文 Prompt 骨架：**

```text
Sci-fi roguelike buff crest emblem icon, centered front-facing symmetrical geometric insignia: {SERIES_SYMBOL}.
Frame tier specification: {TIER_FRAME_STYLE}.
Color palette: deep navy-black enamel interior (#060C18) accented with vibrant {SERIES_COLOR_HEX} luminous geometric energy lines and crisp dark metallic borders.
Art direction: clean high-contrast vector-cel sci-fi crest, precision astrolabe geometry, crisp hard edges engineered for clean alpha cutout and 48x48 pixel UI readability.
Composition: perfectly centered symmetrical 2D emblem, 14% clean margin on all sides.
Background: solid flat uniform light gray background (#F2F4F8), matte, zero gradient, zero cast shadow, zero soft bloom halo.
Strict exclusions: no text, no letters, no Chinese characters, no numbers, no background scenery, no blurry glow, no watermark.
```

**中文 Prompt 骨架：**

```text
深空科幻肉鸽 Buff 系列纹章图标，严格正面居中对称几何徽章：{系列核心几何符号描述}。
阶位边框规范：{四档边框样式描述}。
配色方案：深海蓝黑珐琅内底（#060C18），搭配高对比{系列点缀色}几何能量纹路与锐利暗色金属边界。
美术风格：高对比度科幻矢量半厚涂徽章，融合精密星盘几何语言，边缘干净硬朗，适配透明底抠图与 48x48 像素缩略清晰度。
构图要求：严格居中对称 2D 徽章，四周保留 14% 安全留白。
背景要求：纯平哑光浅灰背景（#F2F4F8），无渐变、无投影、无弥散外光晕。
严格禁止：禁止任何文字、字母、中文字符、数字、背景场景、模糊光雾与水印。
```

**`{TIER_FRAME_STYLE}` 四档阶位边框替换块：**
- **`Star1`**：`simple single-line chamfered brushed slate-steel octagonal border (#94A3B8), minimal clean corner cuts, restrained non-ornate design`
- **`Star2`**：`double-layered tactical cyan-blue anodized titanium frame (#38BDF8) with crisp technical inner seam lines and small horizontal side wings`
- **`Star3Event`**：`asymmetrical fractured warning-grade amber-gold frame (#F59E0B) split by sharp crimson glitch notches (#F43F5E) and hazardous angular rivets, high-risk anomalous aesthetic`
- **`FusionEx`**：`symmetrical ornate platinum-white (#F8FAFC) and radiant amber-gold (#FFBE2E) dual-ring precision astrolabe prism frame with crisp diamond corner facets, pure apex fusion aesthetic`

---

#### 模板 D：8 个专属词条小尺寸图标（24x24 px 极简高对比版）

**英文 Prompt 骨架：**

```text
Ultra-minimalist flat vector-style sci-fi status effect micro-icon: {GLYPH}.
Color palette: bold solid {KEYWORD_COLOR_HEX} shape with crisp bright {KEYWORD_HIGHLIGHT_HEX} inner facet highlight, strictly wrapped in a thick uniform deep navy-black outer stroke (#060C18) for maximum contrast.
Art direction: bold thick geometric strokes designed specifically to remain razor-sharp at 24x24 pixels, maximum 3 to 4 clean geometric shapes, zero tiny details, zero thin lines, zero soft gradients.
Composition: centered 2D flat front-view glyph, 12% clean margin on all four sides.
Background: solid flat uniform light gray background (#F2F4F8), completely matte, zero shadow, zero glow.
Strict exclusions: no text, no letters, no numbers, no complex texture, no sparks, no dust particles, no 3D realism, no watermark.
```

**中文 Prompt 骨架：**

```text
极简扁平矢量风科幻战斗状态微图标：{词条极简核心图形描述}。
配色方案：高饱和纯色主体（{主色}）搭配少量亮色折面高光（{高光色}），整体外轮廓必须包裹一圈均匀粗实的深海蓝黑描边（#060C18）以保证强对比。
美术风格：专为 24x24 像素小尺寸设计的粗线条几何图标，不超过 4 个基础图形元素，严禁细碎纹理、极细线条与模糊渐变。
构图要求：严格正面居中 2D 扁平图形，四周留白 12%。
背景要求：纯平哑光浅灰背景（#F2F4F8），无投影、无发光雾气。
严格禁止：禁止任何文字、数字、复杂贴图、火星粒子、写实 3D 光影与水印。
```

---

### 6.3 `rembg (isnet-anime)` 批量抠图与尺寸归一化参考命令

推荐先在本地临时导出目录（不提交源图至 `Assets/`）执行批处理，再将达标透明 PNG 拷入 Unity 工程目录：

```powershell
# 1. 使用 isnet-anime 模型批量抠图（默认硬边方案，优先关闭 alpha-matting 避免浅灰毛边）
rembg p -m isnet-anime .\raw_flow_exports\relics .\cutout_png\relics

# 2. 若个别带镂空星环的 3★ 遗物/徽章内部孔洞残留背景，启用受控 Alpha Matting 二次精抠：
rembg i -m isnet-anime -a -af 245 -ab 15 -ae 6 .\raw_flow_exports\relics\relic_astrolabe_core.png .\cutout_png\relics\relic_astrolabe_core.png
```

**批处理后置规范化（Python Pillow 建议步骤）**：
1. **去杂散孤立像素**：清除 Alpha `< 18` 的极微弱半透明残渣像素，并将内部实体边缘轻微防溢色（Color Decontamination），消除 `#F2F4F8` 浅灰溢边。
2. **外接框紧裁 + 安全区居中重铺**：按非透明像素 Bounding Box 裁剪，再等比缩放入目标画布（`512x512` 占宽/高最长边 `76%`，即约 `390px`；`256x256` 占最长边 `80%`，即约 `204px`），居中贴入全透明 `RGBA` 画布（使用 `Image.Resampling.LANCZOS` 滤镜）。

---

### 6.4 命名、落盘目录与 Unity 导入参数标准

| 资产类别 | 建议 Unity 工程目录 | 文件命名规范（严禁 `U+25B6`） | Unity Texture Import 关键配置 |
| --- | --- | --- | --- |
| 25 件遗物图标 | `Assets/Art/Icons/Relics/` | `<relicId>.png`（如 `relic_astrolabe_core.png`） | `Sprite (2D and UI)`, `Single`, `Max Size: 256`, `Mip Maps: Off`, `Alpha Is Transparency: On`, `Filter: Bilinear`, `Compression: High Quality` |
| 7 类房间节点图标 | `Assets/Art/Icons/MapNodes/` | `node_<MapNodeType小写>.png`（如 `node_battle.png`、`node_boss.png`） | `Sprite (2D and UI)`, `Single`, `Max Size: 256`, `Mip Maps: Off`, `Alpha Is Transparency: On` |
| 8 大 Buff 系列徽章 | `Assets/Art/Icons/BuffSeries/` | `buff_series_<BuffSeries小写>.png`（如 `buff_series_collapse.png`、`buff_series_frostmirror.png`） | `Sprite (2D and UI)`, `Single`, `Max Size: 256`, `Mip Maps: Off`, `Alpha Is Transparency: On` |
| 4 档 Buff 阶位边框 | `Assets/Art/Icons/BuffFrames/` | `buff_frame_<BuffTier小写>.png`（如 `buff_frame_star3event.png`、`buff_frame_fusionex.png`） | `Sprite (2D and UI)`, `Single`, `Max Size: 256`, `9-Slice` 可选 |
| 8 个专属词条小图标 | `Assets/Art/Icons/Keywords/` | `kw_icon_<statusKey>.png`（如 `kw_icon_burst.png`、`kw_icon_aftershock.png`） | `Sprite (2D and UI)`, `Single`, `Max Size: 128`, `Mip Maps: Off`, `Alpha Is Transparency: On` |

---

### 6.5 透明底去抠图验收标准（Gate Checklist）

每批资产合入 `Assets/Art/Icons/` 前，必须逐项通过以下 6 条硬验收标准（任一项不达标即打回重抠或返工）：

1. **双底板边缘零脏边（Edge Cleanliness）**：
   - 将透明 PNG 分别叠加在 **深海蓝黑 `#060C18`** 与 **纯白 `#FFFFFF`** 双检视底板上，在 `100%` 与 `200%` 缩放下均不可见连续浅灰白边（Halo）、黑色脏圈或半透明毛刺。
2. **内部镂空彻底（Interior Cutout）**：
   - 星盘环隙、齿轮中心孔、怀表挂环、双星轨间隙等封闭/半封闭空洞内的背景色必须完全透明（Alpha = `0`），不允许残留浅灰填充块。
3. **有效占比与安全区合规（Safe Area & Centering）**：
   - 主体非透明区域外接框（Bounding Box）重心偏差 `<= 3%`，最长边占画布尺寸 **`72% ~ 82%`**，四周安全留白均 `>= 10%`，零像素贴边裁切。
4. **目标尺度盲辨测试（Scale Readability）**：
   - 遗物与 Buff 徽章缩小至 **`48x48 px`**、节点缩小至 **`56x56 px`**、专属词条图标缩小至 **`24x24 px`** 并置于 `#060C18` 底板上检视：轮廓无粘连、核心图形一眼可辨、同组内无混淆。
5. **通道与格式硬约束（Format Compliance）**：
   - 必须为 32-bit `RGBA` 无损 PNG（禁止索引色/JPG 重命名）；尺寸严格符合 `512x512`（主图标）或 `256x256`（词条微图标）；文件体积单张建议 `<= 180 KB`（`512px`）或 `<= 45 KB`（`256px`）。
6. **文字零畸变与字符禁令（No AI Text & No `U+25B6`）**：
   - 图标画面中**零意外伪文字/乱码字符**；所有文件名、配置引用及配套说明中严格**零 `U+25B6`** 字符。
