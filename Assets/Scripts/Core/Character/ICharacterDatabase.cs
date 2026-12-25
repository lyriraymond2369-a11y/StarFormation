using System.Collections.Generic;
using StarGrid.Core.Draft;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 只读角色数据库抽象契约（纯 C#，零 UnityEngine 依赖）：
    /// 屏蔽硬编码目录与外部 JSON 数据源差异，向 Core 与 UI 提供统一的角色查询接口。
    /// </summary>
    public interface ICharacterDatabase
    {
        /// <summary>数据库内已登记的全部角色总数（含我方可用角色与敌方/Boss 档案）。</summary>
        int Count { get; }

        /// <summary>检查是否存在指定 UnitId 的角色定义。</summary>
        bool Contains(string unitId);

        /// <summary>按 UnitId 精确查询角色定义；未找到时返回 null。</summary>
        CharacterDefinition GetById(string unitId);

        /// <summary>返回数据库内全部已登记角色定义（只读，保持注册顺序）。</summary>
        IReadOnlyList<CharacterDefinition> GetAll();

        /// <summary>返回我方可用角色池的全部 <see cref="UnitTemplate"/> 快照（只读）。</summary>
        IReadOnlyList<UnitTemplate> GetTemplates();

        /// <summary>按星级筛选我方可用角色池的 <see cref="UnitTemplate"/> 快照（只读）。</summary>
        IReadOnlyList<UnitTemplate> GetByRarity(RarityTier tier);
    }
}
