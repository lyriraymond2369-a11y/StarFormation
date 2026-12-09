using System;
using StarFormation.Config;
using UnityEditor;
using UnityEngine;

public static class BuildP0Configs
{
    public static string All()
    {
        EnsureFolder("Assets/StarFormation/Configs");
        EnsureFolder("Assets/StarFormation/Configs/Battle");
        EnsureFolder("Assets/StarFormation/Configs/Skills");
        EnsureFolder("Assets/StarFormation/Configs/Spirits");

        var normal = CreateOrLoad<SkillConfig>("Assets/StarFormation/Configs/Skills/Skill_Normal.asset");
        Set(normal, "id", "skill_normal"); Set(normal, "displayName", "普攻"); Set(normal, "type", SkillType.Normal);
        Set(normal, "power", 1f); Set(normal, "targetRule", TargetRule.FrontFirst); Set(normal, "description", "对前排优先目标造成伤害。"); Set(normal, "energyCost", 0);

        var ultimate = CreateOrLoad<SkillConfig>("Assets/StarFormation/Configs/Skills/Skill_Ultimate.asset");
        Set(ultimate, "id", "skill_ultimate"); Set(ultimate, "displayName", "星辉爆发"); Set(ultimate, "type", SkillType.Ultimate);
        Set(ultimate, "power", 2.0f); Set(ultimate, "targetRule", TargetRule.FrontFirst); Set(ultimate, "description", "能量满时释放的强力攻击。"); Set(ultimate, "energyCost", 100);

        CreateSpirit("spirit_solar_01", "日·煌", ElementType.Solar, 760, 130, 40, 100, "S1-1", new Color(1f, 0.55f, 0.1f), normal, ultimate);
        CreateSpirit("spirit_solar_02", "日·灼", ElementType.Solar, 830, 115, 50, 85, "S1-2", new Color(1f, 0.35f, 0.08f), normal, ultimate);
        CreateSpirit("spirit_lunar_01", "月·潮", ElementType.Lunar, 1000, 85, 80, 55, "S1-1", new Color(0.3f, 0.35f, 1f), normal, ultimate);
        CreateSpirit("spirit_lunar_02", "月·渊", ElementType.Lunar, 960, 92, 70, 65, "S1-3", new Color(0.35f, 0.15f, 0.75f), normal, ultimate);
        CreateSpirit("spirit_astral_01", "星·芒", ElementType.Astral, 870, 105, 60, 78, "S1-2", new Color(0.35f, 0.95f, 1f), normal, ultimate);
        CreateSpirit("spirit_astral_02", "星·轨", ElementType.Astral, 850, 110, 55, 90, "S1-4", new Color(0.65f, 0.95f, 1f), normal, ultimate);

        var global = CreateOrLoad<BattleGlobalConfig>("Assets/StarFormation/Configs/Battle/BattleGlobalConfig.asset");
        Set(global, "counterMultiplier", 1.5f); Set(global, "counteredMultiplier", 0.75f);
        Set(global, "energyPerAction", 25); Set(global, "energyMax", 100);
        Set(global, "defenseSoftCap", 200f); Set(global, "damageVariance", 0.05f);
        Set(global, "maxTurns", 30); Set(global, "baseLinkBonus", 0.20f);
        Set(global, "centerSlotEnergyBonus", 0.20f); Set(global, "maxDeployCount", 3);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return "Created P0 defaults: 1 global config, 2 skills, 6 spirits.";
    }

    private static void CreateSpirit(string id, string displayName, ElementType element, int hp, int attack, int defense,
        int speed, string unlockStage, Color color, SkillConfig normal, SkillConfig ultimate)
    {
        var spirit = CreateOrLoad<StarSpiritConfig>($"Assets/StarFormation/Configs/Spirits/{id}.asset");
        Set(spirit, "id", id); Set(spirit, "displayName", displayName); Set(spirit, "element", element);
        Set(spirit, "baseHp", hp); Set(spirit, "baseAttack", attack); Set(spirit, "baseDefense", defense); Set(spirit, "baseSpeed", speed);
        Set(spirit, "normalSkill", normal); Set(spirit, "ultimateSkill", ultimate); Set(spirit, "unlockStageId", unlockStage); Set(spirit, "placeholderColor", color);
    }

    private static T CreateOrLoad<T>(string path) where T : ScriptableObject
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null) return asset;
        asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    private static void Set(UnityEngine.Object target, string propertyName, object value)
    {
        var serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(propertyName) ?? throw new InvalidOperationException($"Missing property {propertyName}");
        switch (value)
        {
            case string text: property.stringValue = text; break;
            case int number: property.intValue = number; break;
            case float number: property.floatValue = number; break;
            case Enum enumValue: property.enumValueIndex = Convert.ToInt32(enumValue); break;
            case Color color: property.colorValue = color; break;
            case UnityEngine.Object reference: property.objectReferenceValue = reference; break;
            default: throw new NotSupportedException(value.GetType().Name);
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int split = path.LastIndexOf('/');
        EnsureFolder(path.Substring(0, split));
        AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
    }
}
