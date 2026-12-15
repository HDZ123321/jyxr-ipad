using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

/// <summary>
/// Authentic Wanqian 3.96 Lua combat rules ported directly from decrypted
/// skill.lua, buff.lua, AttackLogic.lua (extendTalents3), and battle.lua (BATTLE_Die).
/// All rules are strictly gated on Wanqian-specific talent/buff/skill IDs so base game behavior is unchanged.
/// </summary>
public static class WanqianLuaCombatRules
{
    public const int AiPriorityDamageValue = 100_000_000;

    private static readonly HashSet<string> AiPrioritySpecialSkillIds = new(StringComparer.Ordinal)
    {
        "五毒奇功",
        "万向归一",
        "万化之术",
        "逆转轮回",
        "逆转阴阳",
        "灵魂锁链",
        "火枪术",
        "溜须拍马",
        "灰太狼的炸药",
        "召唤神雕",
        "闪电貂",
        "灵蛇术",
        "夺魂术",
    };

    private static readonly HashSet<string> AiSelfCastPrioritySpecialSkillIds = new(StringComparer.Ordinal)
    {
        "五毒奇功",
        "灵蛇术",
    };

    private static readonly HashSet<string> AiPriorityCombatSkillIds = new(StringComparer.Ordinal)
    {
        "八荒六合唯我独尊",
        "无妄",
        "无双剑气",
        "纯阳无极童子功",
        "神照护体",
        "似水流年",
        "大日如来",
        "相知",
        "断脉剑气",
        "葵花望月",
    };

    public static bool IsAiPrioritySpecialSkill(string skillId) =>
        !string.IsNullOrWhiteSpace(skillId) && AiPrioritySpecialSkillIds.Contains(skillId);

    public static bool IsAiSelfCastPrioritySpecialSkill(string skillId) =>
        !string.IsNullOrWhiteSpace(skillId) && AiSelfCastPrioritySpecialSkillIds.Contains(skillId);

    public static bool IsAiPriorityCombatSkill(string skillId) =>
        !string.IsNullOrWhiteSpace(skillId) && AiPriorityCombatSkillIds.Contains(skillId);

    private static bool HasTalent(BattleUnit unit, string talentId) =>
        unit.Character.HasEffectiveTalent(talentId) || unit.HasLuaTempTalent(talentId);

    private static int GetLuaSkillType(SkillInstance skill) => skill.SkillKind switch
    {
        SkillKind.Special => 5,
        SkillKind.Internal => 4,
        _ => skill.WeaponType switch
        {
            WeaponType.Quanzhang => 0,
            WeaponType.Jianfa => 1,
            WeaponType.Daofa => 2,
            WeaponType.Qimen => 3,
            _ => 0,
        },
    };

    private static double SafeDiv(double numerator, double denominator) =>
        Math.Abs(denominator) < 1e-6d ? 1d : numerator / denominator;

    public static int ApplyCastSizeModifiers(BattleUnit source, SkillInstance skill, int baseCastSize)
    {
        var size = baseCastSize;
        var name = skill.Id;
        var ch = source.Character;

        if (ch.HasEffectiveTalent("百步神拳") && skill.WeaponType == WeaponType.Quanzhang)
            size += 2;
        if (ch.HasEffectiveTalent("拳倾天下") && skill.WeaponType == WeaponType.Quanzhang)
            size += 1;
        if (source.TryGetBuff("青龙偃月刀") is { Level: >= 2 } && name == "青龙偃月刀")
            size += 5;

        if (source.HasBuff("罗汉伏魔之阵") && (name == "日月神鞭" || name == "罗汉伏魔圈"))
            size += 20;
        else if (ch.HasEffectiveTalent("罗汉伏魔神指") && (name == "拈花指" || name == "佛祖拈花"))
            size += 6;
        else if (ch.HasEffectiveTalent("天罡北斗") && name == "三花聚顶掌")
            size += 1;
        else if (ch.HasEffectiveTalent("虚空行者") && (name == "虚空剑术" || name == "虚空剑术.万物俱空"))
            size += 1;
        else if (ch.HasEffectiveTalent("冰之刀") && (name == "小冰他妈的飞刀" || name == "小冰飞刀"))
            size += 6;
        else if (source.HasBuff("青字九针") && name == "青字九打")
            size += 3;
        else if (source.HasBuff("一闪") && (name == "居合贯诚" || name == "居合贯诚.御剑术"))
            size += 7;
        else if (ch.HasEffectiveTalent("纵横剑气") && name == "百步飞剑")
            size += 4;
        else if (ch.HasEffectiveTalent("神威") && name == "奔雷枪术")
            size += 3;
        else if (ch.HasEffectiveTalent("神威") && name == "游龙枪术")
            size -= 1;
        else if (name == "四季剑法" && source.HasBuff("冰雪化梅") && source.HasBuff("一叶知秋") &&
                 source.HasBuff("盛夏光年") && source.HasBuff("春暖花开"))
            size += 3;
        else if (ch.HasEffectiveTalent("四季如画") && name == "四季剑法")
            size -= 1;
        else if (ch.HasEffectiveTalent("弹指神通") && (name == "弹指神通.tjjtds" || name == "弹指神通"))
            size += 6;
        else if (ch.HasEffectiveTalent("赤练仙子") && (name == "冰魄银针" || name == "冰针飞舞"))
            size += 6;
        else if (ch.HasEffectiveTalent("素心冷月") && (name == "玉蜂群" || name == "玉蜂针"))
            size += 6;
        else if (source.HasBuff("天外飞仙") && (name == "天外飞龙.一剑西来" || name == "天外飞龙.天外飞仙"))
            size += 20;
        else if (source.TryGetBuff("龙卷雨击") is { } ljyjBuff && name == "龙卷雨击")
            size += ljyjBuff.Level;
        else if (ch.HasEffectiveTalent("青龙一刀斩") && name == "青龙偃月刀")
            size -= 1;
        else if (ch.HasEffectiveTalent("龙卷雨击") && name == "龙卷雨击")
            size -= 1;
        else if (ch.HasEffectiveTalent("浪子剑意") && name == "拔刀斩")
            size -= 1;
        else if (ch.HasEffectiveTalent("金蛇真意") && name == "金蛇锥")
            size += 4;
        else if (source.HasBuff("封印之箭") && name == "封印之箭")
            size += 6;
        else if (ch.HasEffectiveTalent("百步神拳") && name == "猛男冲撞")
            size -= 2;
        else if (ch.HasEffectiveTalent("剑圣传人") && (name == "百步飞剑" || name == "百步飞剑.长虹贯日"))
            size += 6;
        else if (source.HasBuff("飞龙在天") && name == "降龙十八掌")
            size += 4;
        else if (source.HasBuff("赛亚人形态") && name == "龙拳裂破")
            size += 2;
        else if (ch.HasEffectiveTalent("三分归元") && name == "三分神指")
            size -= 1;

        if (name == "三分神指")
        {
            if (source.HasBuff("天霜劲")) size += 3;
            if (source.HasBuff("风无形")) size += 3;
            if (source.HasBuff("云无相")) size += 3;
        }

        return Math.Max(0, size);
    }

    public static void ApplyFormulaModifiers(BattleDamageCalculationContext context, IRandomService random)
    {
        var source = context.Source;
        var target = context.Target;
        var skill = context.Skill;
        var name = skill.Id;
        var srcChar = source.Character;
        var tgtChar = target.Character;

        if (srcChar.HasEffectiveTalent("不稳定的野球拳") && name == "野球拳")
        {
            context.AttackLow = context.AttackLow * 0.5d;
            if (context.AttackLow < 0d) context.AttackLow = 100000d;
            context.AttackHigh = 100000d;
        }

        if (tgtChar.HasEffectiveTalent("青城飞剑") || target.HasBuff("神照护体"))
        {
            context.AttackLow = 0d;
            context.AttackHigh = 0d;
            return;
        }

        if (source.Team == target.Team)
        {
            return;
        }

        ApplyMultiSchoolFusionFormulas(context, source, skill, name);

        if (srcChar.HasEffectiveTalent("嗜血") &&
            (name == "血刀大法奥义.血海无边" || name == "血刀大法" || name == "血刀大法.吸"))
        {
            ScaleAttack(context, 1.35d);
            context.CriticalChance += 0.1d;
        }
        else if (srcChar.HasEffectiveTalent("嗜血魔刀") &&
                 (name == "血刀大法奥义.血海无边" || name == "血刀大法" || name == "血刀大法.吸"))
        {
            ScaleAttack(context, 1.35d);
        }

        if (srcChar.HasEffectiveTalent("风之伤"))
            context.CriticalChance = (context.CriticalChance + 0.1d) * 1.1d;
        else if (tgtChar.HasEffectiveTalent("大轮"))
            context.CriticalChance *= 0.8d;

        if (target.TryGetBuff("百战") is { } bz)
            context.CriticalChance /= 1d + bz.Level * 0.02d;
        if (target.TryGetBuff("重伤") is { } zs)
            context.CriticalChance *= 1d + zs.Level * 0.025d;
        if (source.TryGetBuff("虚弱") is { } xr)
            context.CriticalChance /= 1d + xr.Level * 0.02d;

        var isSpecialFormOrLegend = skill is LegendSkillInstance or FormSkillInstance;
        var critVal = Math.Max(1.0d, context.CriticalMultiplier);
        var critOverflowFactor = (Math.Max(0d, context.CriticalChance) + critVal) / critVal;
        var biliBonus = source.GetStat(StatType.Bili) / 3200d;
        var srcKey = srcChar.Definition.Id;
        var equippedInternalId = srcChar.GetInternalSkills().FirstOrDefault(static s => s.IsEquipped)?.Definition.Id;

        if (srcChar.HasEffectiveTalent("八方藏刀") && srcKey == "胡斐" && skill.WeaponType == WeaponType.Daofa && isSpecialFormOrLegend)
        {
            ScaleAttack(context, 1.05d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("八方藏刀") && srcKey == "胡斐" && skill.WeaponType == WeaponType.Daofa)
        {
            ScaleAttack(context, 1.05d);
        }
        else if (srcChar.HasEffectiveTalent("钢铁之拳") && skill.WeaponType == WeaponType.Quanzhang && Probability.RollChance(random, 0.3d))
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("重剑无锋") is { } cjwf)
        {
            if (cjwf.Level >= 2)
            {
                ScaleAttack(context, 1.2d * (1d + biliBonus) * critOverflowFactor);
                context.CriticalChance = 1d;
            }
            else if (cjwf.Level == 1)
            {
                ScaleAttack(context, 1.2d * (1d + biliBonus));
            }
        }
        else if (srcChar.HasEffectiveTalent("重剑无锋") &&
                 (name == "玄铁剑法" || name == "重剑无锋.大巧不工" || name == "玄铁剑法.重剑无锋"))
        {
            ScaleAttack(context, 1.2d * (1d + biliBonus));
        }
        else if (source.TryGetBuff("金刚神柱") is { } jgsz)
        {
            if (jgsz.Level >= 2)
            {
                ScaleAttack(context, 1.2d * (1d + biliBonus) * critOverflowFactor);
                context.CriticalChance = 1d;
            }
            else if (jgsz.Level == 1)
            {
                ScaleAttack(context, 1.2d * (1d + biliBonus));
            }
        }
        else if (srcChar.HasEffectiveTalent("金刚神柱") &&
                 (name == "无敌风火轮" || name == "金刚神柱" || name == "金刚神柱.一柱通天"))
        {
            ScaleAttack(context, 1.2d * (1d + biliBonus));
        }
        else if (srcChar.HasEffectiveTalent("阎罗刀") && srcKey == "阎基" && skill.WeaponType == WeaponType.Daofa)
        {
            ScaleAttack(context, 1.4d * critOverflowFactor);
        }
        else if (srcChar.HasEffectiveTalent("天魔无相") &&
                 (name == "天魔刀法" || name == "天魔刀法.暗涌" || name == "天魔刀法.影拂" || name == "传说技.天魔解体"))
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("辟邪之剑") && srcKey == "林平之" &&
                 (name == "辟邪剑法" || name == "葵花望月.阴凛玄煞" || name == "辟邪剑法.剑魔乱舞"))
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("灵峰剑势") && name == "灵峰剑式.夕照雷锋")
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("藏剑") && skill.WeaponType == WeaponType.Jianfa && Probability.RollChance(random, 0.1d))
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("绝情之剑") &&
                 (name == "风陵剑法" || name == "风陵剑法.一世情伤" || name == "风陵剑法.神伤四载"))
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("三分真元气") && equippedInternalId == "三分归元气")
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("北丐") &&
                 (name == "打狗棒法" || name == "丐帮绝学.打狗棒法奥义" || name == "打狗棒法.天下无狗"))
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("超挡") is { Level: >= 4 } && skill.WeaponType == WeaponType.Quanzhang)
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if ((source.HasBuff("中岳") || source.HasBuff("盛夏光年")) && skill.WeaponType == WeaponType.Jianfa)
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.HasBuff("降龙真气") && name.StartsWith("降龙十八掌", StringComparison.Ordinal))
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("九转归一") && name.StartsWith("九转归一", StringComparison.Ordinal))
        {
            ScaleAttack(context, 1.15d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("罗汉伏魔之刃") &&
                 (name == "燃木刀法" || name == "罗汉伏魔刀" || name == "木生火") &&
                 Probability.RollChance(random, 0.3d))
        {
            ScaleAttack(context, 1.22d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("霸王花") && srcKey == "李文秀" && skill.WeaponType == WeaponType.Qimen && isSpecialFormOrLegend)
        {
            ScaleAttack(context, 1.05d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("霸王花") && srcKey == "李文秀" && skill.WeaponType == WeaponType.Qimen)
        {
            ScaleAttack(context, 1.05d);
        }
        else if (srcChar.HasEffectiveTalent("华山神剑") && skill.WeaponType == WeaponType.Jianfa && isSpecialFormOrLegend)
        {
            ScaleAttack(context, 1.05d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("华山神剑") && skill.WeaponType == WeaponType.Jianfa)
        {
            ScaleAttack(context, 1.05d);
        }
        else if (source.HasBuff("冰之刀") && (name == "小冰飞刀.例无虚发" || name == "小冰他妈的飞刀"))
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.HasBuff("重拳") && skill.WeaponType == WeaponType.Quanzhang)
        {
            ScaleAttack(context, 1.8d);
            context.CriticalChance = 1d;
        }
        else if (source.HasBuff("拔剑") && skill.WeaponType == WeaponType.Jianfa)
        {
            ScaleAttack(context, 1.8d);
            context.CriticalChance = 1d;
        }
        else if ((srcChar.HasEffectiveTalent("天地唯我独尊") && name == "天山折梅手第六式") ||
                 (srcChar.HasEffectiveTalent("音律之刀") && name == "凉风起天末.君子意如何") ||
                 (srcChar.HasEffectiveTalent("罗汉伏魔之心") && name == "伏魔无双"))
        {
            ScaleAttack(context, critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("金刚葫芦娃") is { } hlw && skill.WeaponType == WeaponType.Quanzhang)
        {
            if (hlw.Level == 8)
            {
                ScaleAttack(context, 1.5d * critOverflowFactor);
                context.CriticalChance = 1d;
            }
            else if (hlw.Level == 6)
            {
                ScaleAttack(context, critOverflowFactor);
                context.CriticalChance = 1d;
            }
        }
        else if (source.TryGetBuff("岱宗之剑") is { Level: 2 } &&
                 (name == "岱宗如何" || name == "岱宗如何.一击制敌" || name == "岱宗如何.无形剑刃"))
        {
            ScaleAttack(context, 2.0d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("天魔解体") is { RemainingTurns: > 96 })
        {
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("藏剑") is { Level: 2 } && skill.WeaponType == WeaponType.Jianfa)
        {
            ScaleAttack(context, 1.7d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (source.TryGetBuff("奇门之意") is { Level: 2 } && skill.WeaponType == WeaponType.Qimen)
        {
            ScaleAttack(context, 1.7d * critOverflowFactor);
            context.CriticalChance = 1d;
        }
        else if (srcChar.HasEffectiveTalent("紫气东来") && skill.WeaponType == WeaponType.Quanzhang && Probability.RollChance(random, 0.35d))
        {
            context.CriticalChance = 1d;
        }
        else if (source.HasBuff("断脉剑气"))
        {
            context.CriticalChance = 1d;
        }

        var tgtInternalId = tgtChar.GetInternalSkills().FirstOrDefault(static s => s.IsEquipped)?.Definition.Id;
        if (tgtChar.HasEffectiveTalent("龙象之体") && tgtInternalId == "龙象般若功")
        {
            context.CriticalChance = 0d;
        }

        if (tgtChar.HasEffectiveTalent("不屈意志"))
        {
            context.CriticalChance -= 0.1d;
        }
    }

    public static void TryApplyRoundBuffTick(
        BattleEngine engine,
        BattleState state,
        BattleUnit unit,
        BattleBuffInstance buff,
        IRandomService random)
    {
        using var _ = state.BeginCommand();
        var level = buff.Level;
        var round = buff.RemainingTurns;

        switch (buff.Definition.Id)
        {
            case "诅咒测试":
            {
                var drain = (int)Math.Ceiling(unit.Mp * 0.004d * level) + 150;
                var actual = unit.DamageMp(Math.Max(0, drain));
                BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, unit.Id, detail: $"诅咒测试:{actual}"));
                break;
            }
            case "异种真气":
                if (round == 1)
                {
                    var selfDmg = level * random.Next(3, 6);
                    ApplyNonLethalTickDamage(state, unit, selfDmg, 10, "异种真气");
                    foreach (var ally in state.GetLivingUnits())
                    {
                        if (ally.Team == unit.Team && ally.Id != unit.Id &&
                            unit.Position.ManhattanDistanceTo(ally.Position) <= 3)
                        {
                            ApplyNonLethalTickDamage(state, ally, level * random.Next(2, 6), 10, "异种真气");
                        }
                    }
                }
                break;
            case "万剑归宗":
                foreach (var enemy in state.GetLivingUnits())
                {
                    if (enemy.Team != unit.Team &&
                        Math.Abs(unit.Position.X - enemy.Position.X) <= 3 &&
                        Math.Abs(unit.Position.Y - enemy.Position.Y) <= 3)
                    {
                        ApplyNonLethalTickDamage(state, enemy, level * random.Next(400, 501), 10, "万剑归宗");
                    }
                }
                break;
            case "生命恢复":
            {
                var heal = Math.Min(80000, (int)Math.Ceiling(unit.MaxHp * 0.015d * level));
                if (heal > 0)
                {
                    engine.ApplyDirectHpRecovery(state, unit, unit, heal);
                }
                break;
            }
            case "真气涌动":
            {
                var restore = Math.Min(80000, (int)Math.Ceiling(Math.Max(0, unit.MaxMp - unit.Mp) * 0.015d * level));
                if (restore > 0)
                {
                    var actual = unit.RestoreMp(restore);
                    BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.MpRecovered, unit.Id, detail: $"真气涌动:{actual}"));
                }
                break;
            }
            case "慈悲八方":
                foreach (var ally in state.GetLivingUnits())
                {
                    if (ally.Team == unit.Team && unit.Position.ManhattanDistanceTo(ally.Position) <= 4)
                    {
                        var heal = 1000 + (int)Math.Ceiling(ally.MaxHp * random.Next(20, 26) * 0.01d);
                        engine.ApplyDirectHpRecovery(state, unit, ally, heal);
                    }
                }
                break;
            case "天魔解体":
                if (round <= 96)
                {
                    if (unit.Hp > 1) unit.TakeDamage(unit.Hp - 1);
                    if (unit.Mp > 0) unit.DamageMp(unit.Mp);
                    unit.SetActionGauge(0d);
                }
                break;
            case "青城飞剑":
            {
                var hasOtherTeammate = state.GetLivingUnits()
                    .Any(other => other.Team == unit.Team && !string.Equals(other.Id, unit.Id, StringComparison.Ordinal));
                if (!hasOtherTeammate)
                {
                    state.ForcedOutcome = ResolveOpponentVictoryOutcome(state, unit.Team);
                }
                break;
            }
            case "地煞":
            {
                var hasFreeTeammate = state.GetLivingUnits()
                    .Any(other =>
                        other.Team == unit.Team &&
                        !string.Equals(other.Id, unit.Id, StringComparison.Ordinal) &&
                        !other.HasBuff("地煞"));
                if (!hasFreeTeammate)
                {
                    state.ForcedOutcome = ResolveOpponentVictoryOutcome(state, unit.Team);
                }
                break;
            }
            case "生死符":
                ApplyNonLethalTickDamage(state, unit, (int)Math.Ceiling(random.Next(100, 201) * (double)level), 10, "生死符");
                if (round == 1)
                {
                    foreach (var ally in state.GetLivingUnits())
                    {
                        if (ally.Team == unit.Team && ally.Id != unit.Id &&
                            unit.Position.ManhattanDistanceTo(ally.Position) <= 2)
                        {
                            ApplyNonLethalTickDamage(state, ally, level * random.Next(400, 601), 10, "生死符爆");
                        }
                    }
                }
                break;
            case "阴毒":
            {
                var dmg = (int)Math.Ceiling(random.Next(400, 601) * (double)level);
                ApplyNonLethalTickDamage(state, unit, dmg, 10, "阴毒");
                var mpLoss = unit.DamageMp(dmg);
                BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, unit.Id, detail: $"阴毒:{mpLoss}"));
                break;
            }
            case "三阴奇毒":
            {
                var dmg = (int)Math.Ceiling(random.Next(300, 501) * (double)level);
                ApplyNonLethalTickDamage(state, unit, dmg, 10, "三阴奇毒");
                var mpLoss = unit.DamageMp(dmg);
                BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, unit.Id, detail: $"三阴奇毒:{mpLoss}"));
                break;
            }
            case "星罗奇毒":
                foreach (var ally in state.GetLivingUnits())
                {
                    if (ally.Team == unit.Team && ally.Id != unit.Id &&
                        unit.Position.ManhattanDistanceTo(ally.Position) <= 1)
                    {
                        ApplyNonLethalTickDamage(state, ally, level * random.Next(200, 301), 10, "星罗奇毒");
                    }
                }
                break;
            case "酒神冕":
                if (round == 1)
                {
                    foreach (var ally in state.GetLivingUnits())
                    {
                        if (ally.Team == unit.Team && ally.Id != unit.Id &&
                            unit.Position.ManhattanDistanceTo(ally.Position) <= 23)
                        {
                            var dmg = level * random.Next(200, 301);
                            ApplyNonLethalTickDamage(state, ally, dmg, 10, "酒神冕爆");
                            ally.DamageMp(dmg);
                        }
                    }
                }
                if (round <= 96)
                {
                    if (unit.Hp > 0)
                    {
                        var lethal = unit.TakeDamage(unit.Hp);
                        BattleEngine.AddMessage(state, new BattleFact(
                            BattleFactKind.Damaged,
                            unit.Id,
                            detail: "酒神冕",
                            damage: new BattleDamageEvent(lethal, false, unit.Id)));
                    }
                    unit.SetActionGauge(0d);
                    if (!unit.IsAlive)
                    {
                        TryPreventDefeatOrRevive(state, unit, unit, random);
                        if (!unit.IsAlive)
                        {
                            BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.UnitDefeated, unit.Id, detail: "酒神冕"));
                            state.ScopedEffects.NotifyUnitDefeated(state, unit);
                        }
                    }
                }
                break;
            case "冥想":
            {
                var restore = 50 * level;
                if (restore > 0)
                {
                    var actual = unit.RestoreMp(restore);
                    BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.MpRecovered, unit.Id, detail: $"冥想:{actual}"));
                }
                break;
            }
        }
    }

    public static void TryPreventDefeatOrRevive(
        BattleState state,
        BattleUnit attacker,
        BattleUnit defender,
        IRandomService random)
    {
        if (defender.IsAlive || defender.HasBuff("灵术"))
        {
            return;
        }

        using var _ = state.BeginCommand();

        var defChar = defender.Character;
        var atkChar = attacker.Character;
        var jingsuan = 1d;

        if (defender.TryGetBuff("运势") is { } ys)
            jingsuan *= 1d + ys.Level * 0.01d;
        if (attacker.TryGetBuff("劫运") is { } jy)
            jingsuan /= 1d + jy.Level * 0.016d;
        if (defChar.HasEffectiveTalent("精算"))
            jingsuan += 0.15d;
        if (defChar.HasEffectiveTalent("道心"))
            jingsuan += 0.2d;
        if (defChar.HasEffectiveTalent("返本归缘"))
            jingsuan += 0.03d;
        if (atkChar.HasEffectiveTalent("小叫花"))
            jingsuan -= 0.06d;
        if (atkChar.HasEffectiveTalent("嗜血魔刀") || atkChar.HasEffectiveTalent("岱宗如何"))
            jingsuan = 0d;

        var shengji = defChar.HasEffectiveTalent("生机") ? 0.1d : 0d;

        if (jingsuan > 0d)
        {
            if (defChar.HasEffectiveTalent("百足") && Probability.RollChance(random, 0.15d * jingsuan))
            {
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "屹立不倒");
            }
            else if (defChar.HasEffectiveTalent("佛心") && Probability.RollChance(random, 0.15d * jingsuan))
            {
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "佛祖保佑我！");
            }
            else if (defChar.HasEffectiveTalent("武神之躯") && Probability.RollChance(random, 0.33d * jingsuan))
            {
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "屹立不倒");
            }
            else if (defChar.HasEffectiveTalent("九阳真气") && defender.Mp >= (int)Math.Ceiling(defender.MaxMp * 0.2d) &&
                     Probability.RollChance(random, 0.3d * jingsuan))
            {
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "九阳护体");
            }
            else if (defChar.HasEffectiveTalent("先天真气") && Probability.RollChance(random, 0.3d * jingsuan))
            {
                defender.DamageMp((int)Math.Ceiling(defender.MaxHp * 0.1d));
                ReviveWithHp(state, defender, (int)Math.Ceiling(defender.MaxHp * (0.1d + shengji)), "先天真气，生生不息");
            }
            else if (defChar.HasEffectiveTalent("蛤蟆吐纳") && Probability.RollChance(random, 0.3d * jingsuan))
            {
                defender.DamageMp((int)Math.Ceiling(defender.MaxHp * 0.1d));
                ReviveWithHp(state, defender, (int)Math.Ceiling(defender.MaxHp * (0.1d + shengji)), "蛤蟆吐纳术");
            }
            else if (defChar.HasEffectiveTalent("真气守护") && defender.Mp >= (int)Math.Ceiling(defender.MaxMp * 0.2d) &&
                     Probability.RollChance(random, 0.4d * jingsuan))
            {
                defender.DamageMp((int)Math.Ceiling(defender.MaxMp * 0.2d));
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "真气护体");
            }
            else if (defChar.HasEffectiveTalent("北冥有鱼") && defender.Mp >= (int)Math.Ceiling(defender.MaxMp * 0.2d) &&
                     Probability.RollChance(random, 0.15d * jingsuan))
            {
                defender.DamageMp((int)Math.Ceiling(defender.MaxMp * 0.2d));
                ReviveWithHp(state, defender, (int)Math.Ceiling(1d + defender.MaxHp * shengji), "北冥护体");
            }
        }

        if (!defender.IsAlive)
        {
            if (defChar.HasEffectiveTalent("真气涌动") && defender.GetLuaVariable(8) == 0d)
            {
                defender.SetLuaVariable(8, 1d);
                defender.RecordAbilityUsage("wq_revive_zqyd");
                ReviveWithHp(state, defender, Math.Max(1, (int)Math.Ceiling(defender.MaxMp * 0.5d)), "真气涌动");
            }
            else if (defChar.HasEffectiveTalent("不屈") && defender.GetLuaVariable(9) < 2d)
            {
                // Original battle.lua L6981-6994: requires Balls >= 50, restores Balls * 0.005 (25%..50%)
                var requiredRage = defender.MaxRageLimit >= 50 ? 50 : 5;
                if (defender.Rage >= requiredRage)
                {
                    var ratio = defender.MaxRageLimit >= 50
                        ? Math.Clamp(defender.Rage * 0.005d, 0.25d, 0.5d)
                        : Math.Clamp(defender.Rage * 0.05d, 0.25d, 0.5d);
                    defender.SetRage(0);
                    defender.SetLuaVariable(9, defender.GetLuaVariable(9) + 1d);
                    defender.RecordAbilityUsage("wq_revive_buqu");
                    defender.RestoreMp((int)Math.Ceiling(defender.MaxMp * ratio));
                    ReviveWithHp(state, defender, Math.Max(1, (int)Math.Ceiling(defender.MaxHp * ratio)), "不屈意志");
                }
            }
            else if (defChar.HasEffectiveTalent("生死轮回") && defender.LuaData.FuhuoCount == 0)
            {
                defender.LuaData.FuhuoCount++;
                defender.RecordAbilityUsage("wq_revive_sslh");
                defender.RemoveBuffs(static _ => true);
                defender.RestoreMp(defender.MaxMp);
                ReviveWithHp(state, defender, defender.MaxHp, "天道轮回，生生不息");
            }
            else if (defChar.HasEffectiveTalent("神照护体") &&
                     defChar.Definition.Id == "狄云" &&
                     defChar.GetInternalSkills().Any(static s => s.IsEquipped && s.Definition.Id == "神照功") &&
                     defender.LuaData.FuhuoCount <= 1)
            {
                defender.LuaData.FuhuoCount++;
                defender.RecordAbilityUsage("wq_revive_szht");
                defender.RemoveBuffs(static _ => true);
                defender.RestoreMp(defender.MaxMp);
                ReviveWithHp(state, defender, defender.MaxHp, "劳资有神罩着，哈哈哈哈");
            }
        }

        if (!defender.IsAlive && atkChar.HasEffectiveTalent("风之斩") && attacker.IsAlive)
        {
            attacker.SetActionGauge(attacker.ActionGauge + 100d);
        }
    }

    private static void ScaleAttack(BattleDamageCalculationContext context, double factor)
    {
        context.AttackLow *= factor;
        context.AttackHigh *= factor;
    }

    /// <summary>
    /// Port of AttackLogic.lua AttackLogic_extendTalents3 (L5267-5413):
    /// 5 multi-school fusion formulas driven by AttackLogic_extendTalents SetVariable(0..3).
    /// </summary>
    private static void ApplyMultiSchoolFusionFormulas(
        BattleDamageCalculationContext context,
        BattleUnit source,
        SkillInstance skill,
        string name)
    {
        var var0 = source.GetLuaVariable(0);
        if (var0 <= 1d)
        {
            return;
        }

        var srcChar = source.Character;
        var equippedInternal = srcChar.GetInternalSkills().FirstOrDefault(static s => s.IsEquipped);
        var at = Math.Abs((equippedInternal?.AttackRatio ?? 0d) + 1d);
        var at2 = Math.Abs(((equippedInternal?.AttackRatio ?? 0d) * 0.5d) + 1d);
        var yang = Math.Abs((equippedInternal?.Yang ?? 0) / 100d);
        var yin = Math.Abs((equippedInternal?.Yin ?? 0) / 100d);
        var finalBili = source.GetStat(StatType.Bili);
        var bili = Math.Abs(finalBili / 400d + 1.5d);
        var luaSkillType = GetLuaSkillType(skill);
        var eqCritVal = source.GetStat(StatType.CritChance);
        var absSuit = Math.Abs(skill.Affinity);

        if (HasTalent(source, "金蛇真意"))
        {
            if (name is "金蛇剑法" or "金蛇游身掌" or "金蛇锥" or "金蛇出洞.群蛇乱舞")
            {
                var baseQz = srcChar.GetBaseStat(StatType.Quanzhang);
                var baseJf = srcChar.GetBaseStat(StatType.Jianfa);
                var baseQm = srcChar.GetBaseStat(StatType.Qimen);
                var finalQz = source.GetStat(StatType.Quanzhang);
                var finalJf = source.GetStat(StatType.Jianfa);
                var finalQm = source.GetStat(StatType.Qimen);
                var xx = ((baseQz + baseQm + baseJf) / 3d) * 0.001d;
                var biqix = (finalQz + finalJf + finalQm - baseQz - baseQm - baseJf) * 0.001d;
                var jsjf = var0;
                var jszf = source.GetLuaVariable(1);
                var jsz = source.GetLuaVariable(2);
                var quanz = Math.Abs((finalQz + finalJf + finalQm - baseJf - baseQm) / 800d + 2d);
                var jianf = Math.Abs((finalQz + finalJf + finalQm - baseQz - baseQm) / 800d + 2d);
                var qim = Math.Abs((finalQz + finalJf + finalQm - baseJf - baseQz) / 800d + 2d);
                var pQz = 1d + source.GetWeaponBonusValue(WeaponType.Quanzhang, 0d);
                var pJf = 1d + source.GetWeaponBonusValue(WeaponType.Jianfa, 0d);
                var pQm = 1d + source.GetWeaponBonusValue(WeaponType.Qimen, 0d);
                var pSum = pQz + pJf + pQm - 2d;
                var quanfaup = SafeDiv(pSum, pQz);
                var jianfaup = SafeDiv(pSum, pJf);
                var qimenup = SafeDiv(pSum, pQm);

                if (luaSkillType == 1 && yang >= yin)
                {
                    context.AttackLow = 10d + Math.Abs(jianfaup * jianf * bili * at2 * skill.Power * 1.35d * 8d * jsjf * 0.01d * (1d + yang));
                    context.AttackHigh = 10d + Math.Abs(jianfaup * jianf * bili * at * skill.Power * 1.35d * 8d * jsjf * 0.01d * (1d + yang));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqix + xx);
                }
                else if (luaSkillType == 1 && yang <= yin)
                {
                    context.AttackLow = 10d + Math.Abs(jianfaup * jianf * bili * at2 * skill.Power * 1.35d * 8d * jsjf * 0.01d * (1d + yin));
                    context.AttackHigh = 10d + Math.Abs(jianfaup * jianf * bili * at * skill.Power * 1.35d * 8d * jsjf * 0.01d * (1d + yin));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqix + xx);
                }
                else if (luaSkillType == 0)
                {
                    context.AttackLow = 10d + Math.Abs(quanfaup * quanz * bili * at2 * skill.Power * 1.35d * 8d * jszf * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(quanfaup * quanz * bili * at * skill.Power * 1.35d * 8d * jszf * 0.01d * (1d + yin * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqix + xx);
                }
                else if (luaSkillType == 3)
                {
                    context.AttackLow = 10d + Math.Abs(qimenup * qim * bili * at2 * skill.Power * 1.35d * 8d * jsz * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(qimenup * qim * bili * at * skill.Power * 1.35d * 8d * jsz * 0.01d * (1d + yin * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqix + xx);
                }
            }
        }
        else if (HasTalent(source, "邪眼"))
        {
            if (name is "邪王炎杀拳" or "邪王炎杀剑" or "炎杀黑龙波")
            {
                var baseQz = srcChar.GetBaseStat(StatType.Quanzhang);
                var baseJf = srcChar.GetBaseStat(StatType.Jianfa);
                var finalQz = source.GetStat(StatType.Quanzhang);
                var finalJf = source.GetStat(StatType.Jianfa);
                var xx = ((baseQz + baseJf) / 2d) * 0.001d;
                var biqic = (finalQz + finalJf - baseQz - baseJf) * 0.001d;
                var xq = var0;
                var xj = source.GetLuaVariable(1);
                var quanz = Math.Abs((finalQz + finalJf - baseJf) / 800d + 2d);
                var jianf = Math.Abs((finalQz + finalJf - baseQz) / 800d + 2d);
                var pQz = 1d + source.GetWeaponBonusValue(WeaponType.Quanzhang, 0d);
                var pJf = 1d + source.GetWeaponBonusValue(WeaponType.Jianfa, 0d);
                var pSum = pQz + pJf - 1d;
                var quanfaup = SafeDiv(pSum, pQz);
                var jianfaup = SafeDiv(pSum, pJf);

                if (luaSkillType == 1)
                {
                    context.AttackLow = 10d + Math.Abs(jianfaup * jianf * bili * at2 * skill.Power * 1.35d * 8d * xj * 0.01d * (1d + yang));
                    context.AttackHigh = 10d + Math.Abs(jianfaup * jianf * bili * at * skill.Power * 1.35d * 8d * xj * 0.01d * (1d + yang));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqic + xx);
                }
                else if (luaSkillType == 0)
                {
                    context.AttackLow = 10d + Math.Abs(quanfaup * quanz * bili * at2 * skill.Power * 1.35d * 8d * xq * 0.01d * (1d + yang * absSuit));
                    context.AttackHigh = 10d + Math.Abs(quanfaup * quanz * bili * at * skill.Power * 1.35d * 8d * xq * 0.01d * (1d + yang * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqic + xx);
                }
            }
        }
        else if (HasTalent(source, "寒冰烈火真意"))
        {
            if (name is "寒冰神掌" or "嵩山神掌" or "寒冰烈火真气" or "嵩山绝学.寒冰烈火掌")
            {
                var hb = var0;
                var lh = source.GetLuaVariable(1);
                var bh = source.GetLuaVariable(2);
                var quanz = Math.Abs(source.GetStat(StatType.Quanzhang) / 800d + 2d);
                var quanfaup = 1d + source.GetWeaponBonusValue(WeaponType.Quanzhang, 0d);

                if (skill.Affinity < 0d)
                {
                    context.AttackLow = 10d + Math.Abs(quanz * bili * at2 * skill.Power * 1.35d * 8d * hb * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(quanz * bili * at * skill.Power * 1.35d * 8d * hb * 0.01d * (1d + yin * absSuit));
                }
                else if (skill.Affinity > 0d)
                {
                    context.AttackLow = 10d + Math.Abs(quanz * bili * at2 * skill.Power * 1.35d * 8d * lh * 0.01d * (1d + yang * absSuit));
                    context.AttackHigh = 10d + Math.Abs(quanz * bili * at * skill.Power * 1.35d * 8d * lh * 0.01d * (1d + yang * absSuit));
                }
                else if (luaSkillType == 4)
                {
                    context.AttackLow = 10d + Math.Abs(quanfaup * quanz * bili * at2 * bh * 8d * 0.01d * (1d + yang));
                    context.AttackHigh = 10d + Math.Abs(quanfaup * quanz * bili * at * bh * 8d * 0.01d * (1d + yang));
                }
            }
        }
        else if (HasTalent(source, "奇门剑法"))
        {
            if (name is "烟雨剑法" or "奏乐生命旋律" or "奏乐潇湘仙雨" or "烟雨剑法.灵幻剑花")
            {
                var baseQm = srcChar.GetBaseStat(StatType.Qimen);
                var baseJf = srcChar.GetBaseStat(StatType.Jianfa);
                var finalQm = source.GetStat(StatType.Qimen);
                var finalJf = source.GetStat(StatType.Jianfa);
                var xx = ((baseQm + baseJf) / 2d) * 0.001d;
                var biqic = (finalQm + finalJf - baseQm - baseJf) * 0.001d;
                var yy = var0;
                var sm = source.GetLuaVariable(1);
                var xy = source.GetLuaVariable(2);
                var qimenz = Math.Abs((finalQm + finalJf - baseJf) / 800d + 2d);
                var jianf = Math.Abs((finalQm + finalJf - baseQm) / 800d + 2d);
                var pQm = 1d + source.GetWeaponBonusValue(WeaponType.Qimen, 0d);
                var pJf = 1d + source.GetWeaponBonusValue(WeaponType.Jianfa, 0d);
                var pSum = pQm + pJf - 1d;
                var qimenup = SafeDiv(pSum, pQm);
                var jianfaup = SafeDiv(pSum, pJf);

                if (luaSkillType == 1)
                {
                    context.AttackLow = 10d + Math.Abs(jianfaup * jianf * bili * at2 * skill.Power * 1.35d * 8d * yy * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(jianfaup * jianf * bili * at * skill.Power * 1.35d * 8d * yy * 0.01d * (1d + yin * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqic + xx);
                }
                else if (luaSkillType == 3 && Math.Abs(absSuit - 1.1d) < 1e-6d)
                {
                    context.AttackLow = 10d + Math.Abs(qimenup * qimenz * bili * at2 * skill.Power * 1.35d * 8d * sm * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(qimenup * qimenz * bili * at * skill.Power * 1.35d * 8d * sm * 0.01d * (1d + yin * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqic + xx);
                }
                else if (luaSkillType == 3 && Math.Abs(absSuit - 1.0d) < 1e-6d)
                {
                    context.AttackLow = 10d + Math.Abs(qimenup * qimenz * bili * at2 * skill.Power * 1.35d * 8d * xy * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(qimenup * qimenz * bili * at * skill.Power * 1.35d * 8d * xy * 0.01d * (1d + yin * absSuit));
                    context.CriticalChance = Math.Min(1d, eqCritVal + biqic + xx);
                }
            }
        }
        else if (HasTalent(source, "三分归元"))
        {
            if (name is "天霜拳" or "风神腿" or "排云掌" or "三神合一.天下无敌" or "三分归元气")
            {
                var ts = var0;
                var fs = source.GetLuaVariable(1);
                var py = source.GetLuaVariable(2);
                var sf = source.GetLuaVariable(3);
                var quanz = Math.Abs(source.GetStat(StatType.Quanzhang) / 800d + 2d);

                if (skill.Affinity < 0d && skill.Power > 15d)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * ts * 0.01d * (1d + yin * absSuit));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * ts * 0.01d * (1d + yin * absSuit));
                }
                else if (skill.Affinity > 0d && skill.Power > 15d)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * fs * 0.01d * (1d + yang * absSuit));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * fs * 0.01d * (1d + yang * absSuit));
                }
                else if (skill.Affinity == 0d && skill.Power > 15d && yang >= yin)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * py * 0.01d * (1d + yang));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * py * 0.01d * (1d + yang));
                }
                else if (skill.Affinity == 0d && skill.Power > 15d && yang <= yin)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * py * 0.01d * (1d + yin));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * py * 0.01d * (1d + yin));
                }
                else if (skill.Affinity == 0d && yang >= yin)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * sf * 0.01d * (1d + yang));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * sf * 0.01d * (1d + yang));
                }
                else if (skill.Affinity == 0d && yang <= yin)
                {
                    context.AttackLow = 10d + Math.Abs(1.15d * quanz * bili * at2 * skill.Power * 8d * sf * 0.01d * (1d + yin));
                    context.AttackHigh = 10d + Math.Abs(1.15d * quanz * bili * at * skill.Power * 8d * sf * 0.01d * (1d + yin));
                }
            }
        }
    }

    private static void ApplyNonLethalTickDamage(
        BattleState state,
        BattleUnit target,
        int amount,
        int minRemainingHp,
        string detail)
    {
        if (amount <= 0 || target.Hp <= minRemainingHp)
        {
            return;
        }

        var capped = Math.Min(amount, target.Hp - minRemainingHp);
        if (capped <= 0)
        {
            return;
        }

        var actual = target.TakeDamage(capped);
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.Damaged,
            target.Id,
            detail: detail,
            damage: new BattleDamageEvent(actual, false, target.Id)));
    }

    private static readonly string[][] WushenCrazyExtraTalentPools =
    [
        ["腹黑术", "百斩", "锋芒", "天煞", "风之陨"],
        ["力大无穷", "疾光迅雷", "博览群书", "返本归缘", "钢筋铁骨", "不屈意志"],
        ["真气守护", "不屈", "真气涌动", "百足", "生机"],
        ["轮回之舞", "飞天舞", "风之舞", "迷之空虚"],
    ];

    /// <summary>
    /// Port of battle.lua BATTLE_BeforeInitBattle (L79-90): in Crazy difficulty,
    /// enemies bearing 武神之躯 receive one additional random talent from each of 4 pools.
    /// </summary>
    public static IReadOnlyList<string> ApplyWushenCrazyTalents(
        Game.Core.Model.Character.CharacterInstance character,
        IContentRepository repository,
        IRandomService random)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(random);

        if (!character.HasTalent("武神之躯"))
        {
            return [];
        }

        var added = new List<string>(4);
        foreach (var pool in WushenCrazyExtraTalentPools)
        {
            var candidates = pool
                .Where(id => !character.HasTalent(id) && repository.TryGetTalent(id, out _))
                .ToArray();
            if (candidates.Length == 0)
            {
                continue;
            }

            var picked = candidates[random.Next(0, candidates.Length)];
            character.UnlockedTalents.Add(repository.GetTalent(picked));
            added.Add(picked);
        }

        return added;
    }

    public static bool IsCompiledLuaTalent(string talentId) =>
        !string.IsNullOrWhiteSpace(talentId) && WanqianLua.WanqianLuaCombatEngine.CompiledTalentIds.Contains(talentId);

    public static bool IsCompiledLuaBuff(string buffId) =>
        !string.IsNullOrWhiteSpace(buffId) && WanqianLua.WanqianLuaCombatEngine.CompiledBuffIds.Contains(buffId);

    public static bool IsCompiledLuaSpecialSkill(string skillId) =>
        !string.IsNullOrWhiteSpace(skillId) && WanqianLua.WanqianLuaCombatEngine.CompiledSpecialSkillIds.Contains(skillId);

    private static BattleOutcome ResolveOpponentVictoryOutcome(BattleState state, int losingTeam)
    {
        var opponentTeam = state.Units
            .Where(u => u.Team != losingTeam)
            .Select(static u => (int?)u.Team)
            .FirstOrDefault();
        return opponentTeam is { } winningTeam
            ? new BattleOutcome(BattleOutcomeKind.Winner, winningTeam)
            : BattleOutcome.Draw;
    }

    private static void ReviveWithHp(BattleState state, BattleUnit unit, int hpAmount, string speech)
    {
        var restored = unit.RestoreHp(Math.Max(1, hpAmount));
        BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.DefeatPrevented, unit.Id, detail: $"revive:{restored}"));
        BattleSpeechRuntime.TryEmit(state, unit, speech);
    }
}
