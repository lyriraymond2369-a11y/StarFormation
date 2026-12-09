# P0 技术拆分（无 UI 阶段）

依据《StarFormation 策划案 v0.1》第 13、14 节及附录 D，本阶段只建立可确定性测试的战斗内核。

## 目录与模块

- `Assets/StarFormation/Runtime/Config`：ScriptableObject 配置与共享枚举。
- `Assets/StarFormation/Runtime/Battle`：不依赖场景或 UI 的纯 C# 战斗模型、星链计算、模拟器与事件。
- `Assets/StarFormation/Tests/EditMode`：EditMode 单元测试和多阵容模拟。

## P0 任务

1. 配置：`StarSpiritConfig`、`SkillConfig`、`StageConfig`、`BattleGlobalConfig`，并提供明确校验错误。
2. 星链：2×3 格位，上下左右邻接；同属性存活单位连线；终版规则为每条边固定 +20% 攻击并加法叠加。
3. 战斗：固定种子、速度行动序、前排优先、能量/必杀、伤害/死亡、即时胜负、30 回合判负。
4. 事件：战斗、回合、行动、能量、伤害、死亡、星链变化和结算事件，供后续 UI 回放消费。
5. 测试：覆盖固定种子、前排、能量/必杀、星链与断链、回合上限，并输出多阵容摘要。

## 暂缓

完整 UI、拖拽编队、新手引导、关卡推进、奖励、存档和表现层均不在本次范围内，但战斗事件与 SO 配置已为这些模块留出边界。
