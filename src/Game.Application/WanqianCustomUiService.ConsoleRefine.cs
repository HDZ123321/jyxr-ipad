using System.Globalization;
using Game.Application.Formatters;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed partial class WanqianCustomUiService
{
    private const int ConsoleMaxAffixGroups = 6;
    private const int ConsoleSkillPageSize = 12;

    private static readonly (StatType Stat, string Label)[] ConsoleBaseAttributes =
    [
        (StatType.Quanzhang, "拳掌"),
        (StatType.Jianfa, "剑法"),
        (StatType.Daofa, "刀法"),
        (StatType.Qimen, "奇门"),
        (StatType.Bili, "臂力"),
        (StatType.Shenfa, "身法"),
        (StatType.Wuxing, "悟性"),
        (StatType.Fuyuan, "福缘"),
        (StatType.Gengu, "根骨"),
        (StatType.Dingli, "定力"),
    ];

    private static readonly (WeaponType Weapon, string Label)[] ConsoleWeaponTypes =
    [
        (WeaponType.Quanzhang, "拳掌系技能加成"),
        (WeaponType.Jianfa, "剑系技能加成"),
        (WeaponType.Daofa, "刀系技能加成"),
        (WeaponType.Qimen, "奇门系技能加成"),
    ];

    private static readonly double[] ConsoleSpeedTiers = [0.1d, 0.15d, 0.2d, 0.25d, 0.3d];

    // ------------------------------------------------------------------
    // 11. Console Custom Refinement (Interactive Free Selector + CLI Direct)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunConsoleCustomRefineAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        InventoryEntry? lockedEntry = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = State.Inventory.Entries
                .Where(static e => e.Definition is EquipmentDefinition eq && IsConsoleRefinableEquipment(eq))
                .OrderBy(static e => e.EntryNumber)
                .ToArray();
            if (candidates.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent("背包中没有可洗练的装备。"));
                return StoryCommandResult.None;
            }

            var selectedEntry = (lockedEntry is not null && candidates.Contains(lockedEntry))
                ? lockedEntry
                : await SelectInventoryEntryAsync(
                    host,
                    $"【控制台自由洗练】请选择要编辑词条的装备（免费自选，上限 {ConsoleMaxAffixGroups} 条）",
                    candidates,
                    cancellationToken);
            if (selectedEntry is null)
            {
                return StoryCommandResult.None;
            }

            var eqDef = (EquipmentDefinition)selectedEntry.Definition;
            var affixes = (selectedEntry as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes.ToList() ?? [];
            var groups = EquipmentAffixGroups.Group(affixes);
            var round = Math.Max(1, State.Adventure.Round);

            var actionLabels = new List<string>();
            var actionKinds = new List<(string Kind, int GroupIndex)>();
            for (var i = 0; i < groups.Count; i++)
            {
                var line = string.Join("，", AffixFormatter.FormatEquipmentLinesCn(groups[i].Affixes, Repo));
                actionLabels.Add($"[替换槽位{i + 1}] {line}");
                actionKinds.Add(("replace", i));
            }

            if (groups.Count < ConsoleMaxAffixGroups)
            {
                actionLabels.Add($"【新增】添加 1 条自选词条（当前 {groups.Count}/{ConsoleMaxAffixGroups}）");
                actionKinds.Add(("add", -1));
            }

            if (groups.Count > 0)
            {
                actionLabels.Add($"【满值】将当前全部词条刷新为第 {round} 周目满值");
                actionKinds.Add(("max_all", -1));
                actionLabels.Add("【删词条】移除指定 1 条词条");
                actionKinds.Add(("remove", -1));
            }

            actionLabels.Add("换一件装备");
            actionKinds.Add(("switch", -1));
            actionLabels.Add("退出自由洗练");
            actionKinds.Add(("exit", -1));

            var opIdx = await ChooseAsync(
                host,
                "主角",
                $"【控制台自由洗练】{eqDef.Name}（Lv.{eqDef.Level}，第 {round} 周目，词条 {groups.Count}/{ConsoleMaxAffixGroups}）",
                actionLabels,
                cancellationToken);
            var (opKind, groupIndex) = actionKinds[opIdx];

            if (opKind == "exit")
            {
                return StoryCommandResult.None;
            }

            if (opKind == "switch")
            {
                lockedEntry = null;
                continue;
            }

            if (opKind == "remove")
            {
                var remOpts = groups
                    .Select((g, i) => $"删除槽位{i + 1}：{string.Join("，", AffixFormatter.FormatEquipmentLinesCn(g.Affixes, Repo))}")
                    .Append("取消")
                    .ToArray();
                var remIdx = await ChooseAsync(host, "主角", $"请选择要从【{eqDef.Name}】移除的词条：", remOpts, cancellationToken);
                if (remIdx < groups.Count)
                {
                    var targetGroup = groups[remIdx];
                    affixes.RemoveRange(targetGroup.StartIndex, targetGroup.Count);
                    selectedEntry = ApplyAffixesToEntry(selectedEntry, eqDef, affixes);
                    _session.Events.Publish(new InventoryChangedEvent());
                    _session.Events.Publish(new ToastRequestedEvent($"已从【{eqDef.Name}】移除槽位 {remIdx + 1} 词条。"));
                    await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
                }

                lockedEntry = selectedEntry;
                continue;
            }

            if (opKind == "max_all")
            {
                var upgraded = new List<AffixDefinition>(affixes.Count);
                foreach (var g in groups)
                {
                    upgraded.AddRange(UpgradeAffixGroupToCurrentRoundMax(eqDef, round, g.Affixes));
                }

                selectedEntry = ApplyAffixesToEntry(selectedEntry, eqDef, upgraded);
                _session.Events.Publish(new InventoryChangedEvent());
                _session.Events.Publish(new ToastRequestedEvent(
                    $"已将【{eqDef.Name}】全部 {groups.Count} 条词条升级至第 {round} 周目满值！",
                    ToastTone.Important,
                    SuccessEffectId));
                await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
                lockedEntry = selectedEntry;
                continue;
            }

            var builtAffixes = await PromptBuildCustomAffixGroupAsync(host, eqDef, round, cancellationToken);
            if (builtAffixes is null || builtAffixes.Count == 0)
            {
                lockedEntry = selectedEntry;
                continue;
            }

            if (opKind == "replace" && groupIndex >= 0 && groupIndex < groups.Count)
            {
                var targetGroup = groups[groupIndex];
                affixes.RemoveRange(targetGroup.StartIndex, targetGroup.Count);
                affixes.InsertRange(targetGroup.StartIndex, builtAffixes);
            }
            else if (groups.Count < ConsoleMaxAffixGroups)
            {
                affixes.AddRange(builtAffixes);
            }

            selectedEntry = ApplyAffixesToEntry(selectedEntry, eqDef, affixes);
            _session.Events.Publish(new InventoryChangedEvent());
            var summary = string.Join("，", AffixFormatter.FormatEquipmentLinesCn(builtAffixes, Repo));
            _session.Events.Publish(new ToastRequestedEvent(
                $"自由洗练成功！【{eqDef.Name}】{(opKind == "replace" ? "已替换为" : "新增")}：{summary}",
                ToastTone.Important,
                SuccessEffectId));
            await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
            lockedEntry = selectedEntry;
        }
    }

    public void ConsoleAddAffix(
        string itemId,
        string affixSpec,
        string? arg3 = null,
        string? arg4 = null,
        string? arg5 = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(affixSpec);

        var entry = FindConsoleEquipmentEntry(itemId);
        var eqDef = (EquipmentDefinition)entry.Definition;
        var affixes = (entry as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes.ToList() ?? [];
        var groups = EquipmentAffixGroups.Group(affixes);
        if (groups.Count >= ConsoleMaxAffixGroups)
        {
            throw new InvalidOperationException(
                $"装备【{eqDef.Name}】已有 {groups.Count} 条词条（上限 {ConsoleMaxAffixGroups}），请先使用 clear_affix 或 custom_refine 替换。");
        }

        var round = Math.Max(1, State.Adventure.Round);
        var newGroup = BuildAffixGroupFromConsoleArgs(eqDef, round, affixSpec.Trim(), arg3, arg4, arg5);
        affixes.AddRange(newGroup);
        ApplyAffixesToEntry(entry, eqDef, affixes);
        _session.Events.Publish(new InventoryChangedEvent());
        var summary = string.Join("，", AffixFormatter.FormatEquipmentLinesCn(newGroup, Repo));
        _session.Events.Publish(new ToastRequestedEvent($"【{eqDef.Name}】新增词条：{summary}", ToastTone.Important));
    }

    public void ConsoleClearAffix(string itemId, int slotIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        var entry = FindConsoleEquipmentEntry(itemId);
        var eqDef = (EquipmentDefinition)entry.Definition;
        var affixes = (entry as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes.ToList() ?? [];
        var groups = EquipmentAffixGroups.Group(affixes);
        if (groups.Count == 0)
        {
            _session.Events.Publish(new ToastRequestedEvent($"【{eqDef.Name}】当前没有附加词条。"));
            return;
        }

        if (slotIndex <= 0)
        {
            affixes.Clear();
            ApplyAffixesToEntry(entry, eqDef, affixes);
            _session.Events.Publish(new InventoryChangedEvent());
            _session.Events.Publish(new ToastRequestedEvent($"已清空【{eqDef.Name}】全部 {groups.Count} 条附加词条。"));
            return;
        }

        if (slotIndex > groups.Count)
        {
            throw new InvalidOperationException($"装备【{eqDef.Name}】仅有 {groups.Count} 条词条，无法删除槽位 {slotIndex}。");
        }

        var group = groups[slotIndex - 1];
        affixes.RemoveRange(group.StartIndex, group.Count);
        ApplyAffixesToEntry(entry, eqDef, affixes);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ToastRequestedEvent($"已移除【{eqDef.Name}】槽位 {slotIndex} 词条。"));
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptBuildCustomAffixGroupAsync(
        IRuntimeHost host,
        EquipmentDefinition eqDef,
        int round,
        CancellationToken cancellationToken)
    {
        var weaponBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.WeaponBonus, weaponType: WeaponType.Quanzhang);
        var attrBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.RandomAttribute);
        var categories = new[]
        {
            $"系别技能加成（拳/剑/刀/奇，当前周目 {weaponBounds.Min:0}~{weaponBounds.Max:0}%）",
            "外功技能加成（全队已学 / 全库浏览）",
            "内功技能加成（全队已学 / 全库浏览）",
            "奥义威力与触发率（全队已学 / 全库浏览）",
            $"基础十维属性（当前周目 +{attrBounds.Min:0}~+{attrBounds.Max:0}）",
            "攻防复合词条（攻击+暴击 / 防御+抗暴）",
            "进阶战斗属性（暴击率 / 暴伤 / 吸血 / 集气 / 命中 / 抗异常）",
            "装备附带天赋（顶配稀有 / 基础词条天赋池）",
            "返回上一级",
        };

        var catIdx = await ChooseAsync(host, "主角", $"请选择要赋予【{eqDef.Name}】的词条类型（第 {round} 周目）：", categories, cancellationToken);
        return catIdx switch
        {
            0 => await PromptWeaponBonusAffixAsync(host, eqDef, round, cancellationToken),
            1 => await PromptExternalSkillAffixAsync(host, eqDef, round, cancellationToken),
            2 => await PromptInternalSkillAffixAsync(host, eqDef, round, cancellationToken),
            3 => await PromptLegendSkillAffixAsync(host, eqDef, round, cancellationToken),
            4 => await PromptBaseAttributeAffixAsync(host, eqDef, round, cancellationToken),
            5 => await PromptAttackDefenceComboAffixAsync(host, eqDef, round, cancellationToken),
            6 => await PromptCombatStatAffixAsync(host, eqDef, round, cancellationToken),
            7 => await PromptTalentAffixAsync(host, cancellationToken),
            _ => null,
        };
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptWeaponBonusAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var opts = ConsoleWeaponTypes.Select(w =>
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.WeaponBonus, weaponType: w.Weapon);
            return $"{w.Label}（第 {round} 周目：{b.Min:0}% ~ {b.Max:0}%）";
        }).Append("返回").ToArray();
        var idx = await ChooseAsync(host, "主角", "请选择系别技能加成：", opts, cancellationToken);
        if (idx == ConsoleWeaponTypes.Length) return null;

        var chosen = ConsoleWeaponTypes[idx];
        var bounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.WeaponBonus, weaponType: chosen.Weapon);
        var val = await PromptTieredNumericValueAsync(host, chosen.Label, bounds, "%", cancellationToken);
        return val is null ? null : [new WeaponBonusModifierAffix(chosen.Weapon, ModifierValue.Add(val.Value / 100d))];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptExternalSkillAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var partySkills = State.Party.Members
            .SelectMany(static m => m.GetExternalSkills())
            .Select(static s => s.Definition)
            .GroupBy(static s => s.Id, StringComparer.Ordinal)
            .Select(static g => g.First())
            .ToArray();
        var allSkills = Repo.GetExternalSkills()
            .OrderByDescending(static s => s.Hard)
            .ThenBy(static s => s.Name, StringComparer.Ordinal)
            .ToArray();

        var chosen = await PromptPickSkillFromPartyOrCatalogAsync(
            host, "外功", partySkills, allSkills, static s => $"{s.Name}（难度 {s.Hard:0.#}）", cancellationToken);
        if (chosen is null) return null;

        var bounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.ExternalSkillBonus, skillHard: chosen.Hard);
        var val = await PromptTieredNumericValueAsync(host, $"外功【{chosen.Name}】技能加成", bounds, "%", cancellationToken);
        return val is null ? null : [new SkillBonusModifierAffix(chosen.Id, ModifierValue.Add(val.Value / 100d))];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptInternalSkillAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var partySkills = State.Party.Members
            .SelectMany(static m => m.GetInternalSkills())
            .Select(static s => s.Definition)
            .GroupBy(static s => s.Id, StringComparer.Ordinal)
            .Select(static g => g.First())
            .ToArray();
        var allSkills = Repo.GetInternalSkills()
            .OrderByDescending(static s => s.Hard)
            .ThenBy(static s => s.Name, StringComparer.Ordinal)
            .ToArray();

        var chosen = await PromptPickSkillFromPartyOrCatalogAsync(
            host, "内功", partySkills, allSkills, static s => $"{s.Name}（难度 {s.Hard:0.#}）", cancellationToken);
        if (chosen is null) return null;

        var bounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.InternalSkillBonus, skillHard: chosen.Hard);
        var val = await PromptTieredNumericValueAsync(host, $"内功【{chosen.Name}】技能加成", bounds, "%", cancellationToken);
        return val is null ? null : [new SkillBonusModifierAffix(chosen.Id, ModifierValue.Add(val.Value / 100d))];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptLegendSkillAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var partyExternalIds = State.Party.Members
            .SelectMany(static m => m.GetExternalSkills())
            .Select(static s => s.Definition.Id)
            .ToHashSet(StringComparer.Ordinal);
        var allLegends = Repo.GetLegendSkills()
            .OrderByDescending(l => partyExternalIds.Contains(l.StartSkill))
            .ThenByDescending(l => ResolveLegendHard(l))
            .ThenBy(static l => l.Name, StringComparer.Ordinal)
            .ToArray();
        var partyLegends = allLegends.Where(l => partyExternalIds.Contains(l.StartSkill)).ToArray();

        var chosen = await PromptPickSkillFromPartyOrCatalogAsync(
            host, "奥义", partyLegends, allLegends, l => $"{l.Name}（起手：{l.StartSkill}）", cancellationToken);
        if (chosen is null) return null;

        var hard = ResolveLegendHard(chosen);
        var powerBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 0);
        var chanceBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 1);
        var power = await PromptTieredNumericValueAsync(
            host, $"奥义【{chosen.Name}】威力加成（附带触发率 +{chanceBounds.Max:0}%）", powerBounds, "%", cancellationToken);
        if (power is null) return null;

        var chance = power.Value >= powerBounds.Max
            ? chanceBounds.Max
            : Math.Round(chanceBounds.Min + (chanceBounds.Max - chanceBounds.Min) * 0.75d);
        return
        [
            new SkillBonusModifierAffix(chosen.Id, ModifierValue.Add(power.Value / 100d)),
            new LegendSkillChanceModifierAffix(chosen.Id, ModifierValue.Add(chance / 100d)),
        ];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptBaseAttributeAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var bounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.RandomAttribute);
        var opts = ConsoleBaseAttributes
            .Select(a => $"{a.Label}（第 {round} 周目：+{bounds.Min:0} ~ +{bounds.Max:0}）")
            .Append("返回")
            .ToArray();
        var idx = await ChooseAsync(host, "主角", "请选择基础属性词条：", opts, cancellationToken);
        if (idx == ConsoleBaseAttributes.Length) return null;

        var chosen = ConsoleBaseAttributes[idx];
        var val = await PromptTieredNumericValueAsync(host, chosen.Label, bounds, string.Empty, cancellationToken);
        return val is null ? null : [new StatModifierAffix(chosen.Stat, ModifierValue.Add(val.Value))];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptAttackDefenceComboAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var atk0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 0);
        var atk1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 1);
        var def0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 0);
        var def1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 1);
        var opts = new[]
        {
            $"攻击 +{atk0.Min:0}~{atk0.Max:0}、暴击 +{atk1.Min:0}~{atk1.Max:0}%",
            $"防御 +{def0.Min:0}~{def0.Max:0}、抗暴 +{def1.Min:0}~{def1.Max:0}%",
            "返回",
        };
        var idx = await ChooseAsync(host, "主角", "请选择攻防复合词条：", opts, cancellationToken);
        if (idx == 2) return null;

        if (idx == 0)
        {
            var atkVal = await PromptTieredNumericValueAsync(host, $"攻击力（附带暴击 +{atk1.Max:0}%）", atk0, string.Empty, cancellationToken);
            if (atkVal is null) return null;
            return
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(atkVal.Value)),
                new StatModifierAffix(StatType.CritChance, ModifierValue.Add(atk1.Max / 100d)),
            ];
        }

        var defVal = await PromptTieredNumericValueAsync(host, $"防御力（附带抗暴 +{def1.Max:0}%）", def0, string.Empty, cancellationToken);
        if (defVal is null) return null;
        return
        [
            new StatModifierAffix(StatType.Defence, ModifierValue.Add(defVal.Value)),
            new StatModifierAffix(StatType.AntiCritChance, ModifierValue.Add(def1.Max / 100d)),
        ];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptCombatStatAffixAsync(
        IRuntimeHost host, EquipmentDefinition eqDef, int round, CancellationToken cancellationToken)
    {
        var items = new (string Label, StatType Stat, EquipmentRandomAffixKind Kind)[]
        {
            ("暴击率", StatType.CritChance, EquipmentRandomAffixKind.CritChance),
            ("暴击伤害", StatType.CritMult, EquipmentRandomAffixKind.CritMult),
            ("吸血", StatType.Lifesteal, EquipmentRandomAffixKind.Lifesteal),
            ("命中率", StatType.Accuracy, EquipmentRandomAffixKind.Accuracy),
            ("抗异常", StatType.AntiDebuff, EquipmentRandomAffixKind.AntiDebuff),
        };
        var opts = items.Select(it =>
        {
            var b = GetPrimaryBounds(eqDef, round, it.Kind);
            return $"{it.Label}（+{b.Min:0.##}% ~ +{b.Max:0.##}%）";
        }).Append("集气速度（+0.1 ~ +0.3）").Append("返回").ToArray();

        var idx = await ChooseAsync(host, "主角", "请选择进阶战斗属性词条：", opts, cancellationToken);
        if (idx == opts.Length - 1) return null;
        if (idx == items.Length)
        {
            var speedOpts = ConsoleSpeedTiers.Select(static s => $"集气速度 +{s:0.##}").Append("返回").ToArray();
            var spIdx = await ChooseAsync(host, "主角", "请选择集气速度档位：", speedOpts, cancellationToken);
            return spIdx == ConsoleSpeedTiers.Length
                ? null
                : [new StatModifierAffix(StatType.Speed, ModifierValue.Add(ConsoleSpeedTiers[spIdx]))];
        }

        var chosen = items[idx];
        var bounds = GetPrimaryBounds(eqDef, round, chosen.Kind);
        var val = await PromptTieredNumericValueAsync(host, chosen.Label, bounds, "%", cancellationToken);
        return val is null ? null : [new StatModifierAffix(chosen.Stat, ModifierValue.Add(val.Value / 100d))];
    }

    private async ValueTask<IReadOnlyList<AffixDefinition>?> PromptTalentAffixAsync(
        IRuntimeHost host, CancellationToken cancellationToken)
    {
        var talentIds = EquipmentRandomAffixGenerator.GetAllConfiguredTalentPoolIds(Repo)
            .Where(id => Repo.TryGetTalent(id, out _))
            .ToArray();
        if (talentIds.Length == 0)
        {
            _session.Events.Publish(new ToastRequestedEvent("当前词条表未配置可选天赋。"));
            return null;
        }

        var opts = talentIds.Select(id =>
        {
            var def = Repo.GetTalent(id);
            return $"天赋【{def.Name}】";
        }).Append("返回").ToArray();
        var idx = await ChooseAsync(host, "主角", "请选择装备附带天赋：", opts, cancellationToken);
        if (idx == talentIds.Length) return null;

        var affix = new GrantTalentAffix(talentIds[idx]);
        affix.Resolve(Repo);
        return [affix];
    }

    private async ValueTask<T?> PromptPickSkillFromPartyOrCatalogAsync<T>(
        IRuntimeHost host,
        string label,
        IReadOnlyList<T> partyItems,
        IReadOnlyList<T> catalogItems,
        Func<T, string> format,
        CancellationToken cancellationToken) where T : class
    {
        if (partyItems.Count > 0)
        {
            var opts = partyItems.Select(format).Append($"浏览全库{label}（共 {catalogItems.Count} 项）").Append("返回").ToArray();
            var idx = await ChooseAsync(host, "主角", $"请选择目标{label}（优先显示全队已学）：", opts, cancellationToken);
            if (idx < partyItems.Count) return partyItems[idx];
            if (idx == partyItems.Count + 1) return null;
        }

        var page = 0;
        var totalPages = Math.Max(1, (catalogItems.Count + ConsoleSkillPageSize - 1) / ConsoleSkillPageSize);
        while (true)
        {
            var slice = catalogItems.Skip(page * ConsoleSkillPageSize).Take(ConsoleSkillPageSize).ToArray();
            var opts = slice.Select(format).ToList();
            var hasPrev = page > 0;
            var hasNext = page + 1 < totalPages;
            if (hasPrev) opts.Add($"上一页（第 {page}/{totalPages} 页）");
            if (hasNext) opts.Add($"下一页（第 {page + 2}/{totalPages} 页）");
            opts.Add("返回");

            var idx = await ChooseAsync(host, "主角", $"全库{label}列表（第 {page + 1}/{totalPages} 页）：", opts, cancellationToken);
            if (idx < slice.Length) return slice[idx];
            var picked = opts[idx];
            if (picked.StartsWith("上一页", StringComparison.Ordinal)) { page--; continue; }
            if (picked.StartsWith("下一页", StringComparison.Ordinal)) { page++; continue; }
            return null;
        }
    }

    private async ValueTask<double?> PromptTieredNumericValueAsync(
        IRuntimeHost host,
        string label,
        (double Min, double Max, EquipmentRandomAffixRangeMode Mode, int DecimalPlaces) bounds,
        string unit,
        CancellationToken cancellationToken)
    {
        double RoundByMode(double raw) =>
            bounds.Mode == EquipmentRandomAffixRangeMode.Integer
                ? Math.Round(raw, MidpointRounding.AwayFromZero)
                : Math.Round(raw, bounds.DecimalPlaces);

        var maxVal = RoundByMode(bounds.Max);
        var high90Val = RoundByMode(bounds.Min + (bounds.Max - bounds.Min) * 0.9d);
        var boost150Val = RoundByMode(Math.Max(bounds.Max + 1d, bounds.Max * 1.5d));
        var opts = new[]
        {
            $"当前周目满值：+{maxVal}{unit}（推荐）",
            $"当前周目高值（90%）：+{high90Val}{unit}",
            $"当前周目随机（{bounds.Min:0.##}~{bounds.Max:0.##}{unit}）",
            $"极限调试（1.5x）：+{boost150Val}{unit}",
            "返回",
        };
        var idx = await ChooseAsync(host, "主角", $"选择【{label}】的词条数值：", opts, cancellationToken);
        return idx switch
        {
            0 => maxVal,
            1 => high90Val,
            2 => bounds.Mode == EquipmentRandomAffixRangeMode.Integer
                ? (bounds.Min >= bounds.Max ? bounds.Min : _session.RandomService.Next((int)bounds.Min, (int)bounds.Max + 1))
                : Math.Round(bounds.Min + _session.RandomService.NextDouble() * (bounds.Max - bounds.Min), bounds.DecimalPlaces),
            3 => boost150Val,
            _ => null,
        };
    }

    private IReadOnlyList<AffixDefinition> UpgradeAffixGroupToCurrentRoundMax(
        EquipmentDefinition eqDef,
        int round,
        IReadOnlyList<AffixDefinition> group)
    {
        if (group is [WeaponBonusModifierAffix wb])
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.WeaponBonus, weaponType: wb.WeaponType);
            return [new WeaponBonusModifierAffix(wb.WeaponType, ModifierValue.Add(Math.Max(wb.Value.Delta, b.Max / 100d)))];
        }

        if (group is [SkillBonusModifierAffix legPow, LegendSkillChanceModifierAffix legCh])
        {
            var hard = Repo.GetLegendSkills().FirstOrDefault(l => string.Equals(l.Id, legPow.SkillId, StringComparison.Ordinal)) is { } leg
                ? ResolveLegendHard(leg)
                : 8d;
            var pBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 0);
            var cBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 1);
            return
            [
                new SkillBonusModifierAffix(legPow.SkillId, ModifierValue.Add(Math.Max(legPow.Value.Delta, pBounds.Max / 100d))),
                new LegendSkillChanceModifierAffix(legCh.SkillId, ModifierValue.Add(Math.Max(legCh.Value.Delta, cBounds.Max / 100d))),
            ];
        }

        if (group is [SkillBonusModifierAffix sk])
        {
            if (Repo.TryGetExternalSkill(sk.SkillId, out var ext))
            {
                var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.ExternalSkillBonus, skillHard: ext.Hard);
                return [new SkillBonusModifierAffix(sk.SkillId, ModifierValue.Add(Math.Max(sk.Value.Delta, b.Max / 100d)))];
            }

            if (Repo.TryGetInternalSkill(sk.SkillId, out var intl))
            {
                var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.InternalSkillBonus, skillHard: intl.Hard);
                return [new SkillBonusModifierAffix(sk.SkillId, ModifierValue.Add(Math.Max(sk.Value.Delta, b.Max / 100d)))];
            }

            return group;
        }

        if (group is [StatModifierAffix { Stat: StatType.Attack } atk, StatModifierAffix { Stat: StatType.CritChance } crit])
        {
            var b0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 0);
            var b1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 1);
            return
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(Math.Max(atk.Value.Delta, b0.Max))),
                new StatModifierAffix(StatType.CritChance, ModifierValue.Add(Math.Max(crit.Value.Delta, b1.Max / 100d))),
            ];
        }

        if (group is [StatModifierAffix { Stat: StatType.Defence } def, StatModifierAffix { Stat: StatType.AntiCritChance } ac])
        {
            var b0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 0);
            var b1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 1);
            return
            [
                new StatModifierAffix(StatType.Defence, ModifierValue.Add(Math.Max(def.Value.Delta, b0.Max))),
                new StatModifierAffix(StatType.AntiCritChance, ModifierValue.Add(Math.Max(ac.Value.Delta, b1.Max / 100d))),
            ];
        }

        if (group is [StatModifierAffix stat])
        {
            if (ConsoleBaseAttributes.Any(a => a.Stat == stat.Stat))
            {
                var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.RandomAttribute);
                return [new StatModifierAffix(stat.Stat, ModifierValue.Add(Math.Max(stat.Value.Delta, b.Max)))];
            }

            var statKind = stat.Stat switch
            {
                StatType.CritChance => (EquipmentRandomAffixKind?)EquipmentRandomAffixKind.CritChance,
                StatType.CritMult => EquipmentRandomAffixKind.CritMult,
                StatType.Lifesteal => EquipmentRandomAffixKind.Lifesteal,
                StatType.Accuracy => EquipmentRandomAffixKind.Accuracy,
                StatType.AntiDebuff => EquipmentRandomAffixKind.AntiDebuff,
                _ => null,
            };
            if (statKind is { } k)
            {
                var b = GetPrimaryBounds(eqDef, round, k);
                return [new StatModifierAffix(stat.Stat, ModifierValue.Add(Math.Max(stat.Value.Delta, b.Max / 100d)))];
            }
        }

        return group;
    }

    private IReadOnlyList<AffixDefinition> BuildAffixGroupFromConsoleArgs(
        EquipmentDefinition eqDef,
        int round,
        string spec,
        string? arg3,
        string? arg4,
        string? arg5)
    {
        var lower = spec.ToLowerInvariant();
        static bool HasNumber(string? v, out double number)
        {
            if (!string.IsNullOrWhiteSpace(v) && double.TryParse(v.Trim(), NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
            {
                return true;
            }
            number = 0d;
            return false;
        }
        static string? AsText(string? v) =>
            !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        // 1. Weapon family bonus
        WeaponType? weaponBonusType = lower switch
        {
            "拳掌加成" or "拳掌系" or "拳系" or "quanzhang_bonus" or "powerup_quanzhang" => WeaponType.Quanzhang,
            "剑法加成" or "剑系" or "剑法系" or "jianfa_bonus" or "powerup_jianfa" => WeaponType.Jianfa,
            "刀法加成" or "刀系" or "刀法系" or "daofa_bonus" or "powerup_daofa" => WeaponType.Daofa,
            "奇门加成" or "奇门系" or "奇系" or "qimen_bonus" or "powerup_qimen" => WeaponType.Qimen,
            _ => null,
        };
        if (weaponBonusType is { } wt)
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.WeaponBonus, weaponType: wt);
            var val = HasNumber(arg3, out var n) ? n : b.Max;
            return [new WeaponBonusModifierAffix(wt, ModifierValue.Add(val / 100d))];
        }

        // 2. Talent
        if (lower is "天赋" or "talent")
        {
            var talentId = AsText(arg3) ?? throw new InvalidOperationException("用法：add_affix <装备> 天赋 <天赋名>");
            if (!Repo.TryGetTalent(talentId, out _))
            {
                throw new InvalidOperationException($"未找到天赋【{talentId}】。");
            }
            var affix = new GrantTalentAffix(talentId);
            affix.Resolve(Repo);
            return [affix];
        }

        // 3. External / Internal / Legend skill bonus
        if (lower is "外功" or "external" or "powerup_skill")
        {
            var skillName = AsText(arg3) ?? throw new InvalidOperationException("用法：add_affix <装备> 外功 <外功名> [加成百分比]");
            var skill = Repo.TryGetExternalSkill(skillName, out var exact) ? exact
                : Repo.GetExternalSkills().FirstOrDefault(s => string.Equals(s.Name, skillName, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"未找到外功【{skillName}】。");
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.ExternalSkillBonus, skillHard: skill.Hard);
            var val = HasNumber(arg4, out var n) ? n : b.Max;
            return [new SkillBonusModifierAffix(skill.Id, ModifierValue.Add(val / 100d))];
        }

        if (lower is "内功" or "internal" or "powerup_internalskill")
        {
            var skillName = AsText(arg3) ?? throw new InvalidOperationException("用法：add_affix <装备> 内功 <内功名> [加成百分比]");
            var skill = Repo.TryGetInternalSkill(skillName, out var exact) ? exact
                : Repo.GetInternalSkills().FirstOrDefault(s => string.Equals(s.Name, skillName, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"未找到内功【{skillName}】。");
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.InternalSkillBonus, skillHard: skill.Hard);
            var val = HasNumber(arg4, out var n) ? n : b.Max;
            return [new SkillBonusModifierAffix(skill.Id, ModifierValue.Add(val / 100d))];
        }

        if (lower is "奥义" or "legend" or "powerup_aoyi")
        {
            var skillName = AsText(arg3) ?? throw new InvalidOperationException("用法：add_affix <装备> 奥义 <奥义名> [威力%] [触发率%]");
            var leg = Repo.GetLegendSkills().FirstOrDefault(l =>
                    string.Equals(l.Id, skillName, StringComparison.Ordinal) ||
                    string.Equals(l.Name, skillName, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"未找到奥义【{skillName}】。");
            var hard = ResolveLegendHard(leg);
            var pBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 0);
            var cBounds = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.LegendSkillBonus, skillHard: hard, rangeIndex: 1);
            var power = HasNumber(arg4, out var p) ? p : pBounds.Max;
            var chance = HasNumber(arg5, out var c) ? c : cBounds.Max;
            return
            [
                new SkillBonusModifierAffix(leg.Id, ModifierValue.Add(power / 100d)),
                new LegendSkillChanceModifierAffix(leg.Id, ModifierValue.Add(chance / 100d)),
            ];
        }

        if (lower is "技能" or "skill")
        {
            var skillName = AsText(arg3) ?? throw new InvalidOperationException("用法：add_affix <装备> 技能 <武学/内功/奥义名> [数值]");
            if (Repo.TryGetExternalSkill(skillName, out _) || Repo.GetExternalSkills().Any(s => string.Equals(s.Name, skillName, StringComparison.Ordinal)))
                return BuildAffixGroupFromConsoleArgs(eqDef, round, "外功", arg3, arg4, arg5);
            if (Repo.TryGetInternalSkill(skillName, out _) || Repo.GetInternalSkills().Any(s => string.Equals(s.Name, skillName, StringComparison.Ordinal)))
                return BuildAffixGroupFromConsoleArgs(eqDef, round, "内功", arg3, arg4, arg5);
            return BuildAffixGroupFromConsoleArgs(eqDef, round, "奥义", arg3, arg4, arg5);
        }

        // 4. Attack / Defence combos
        if (lower is "攻击" or "攻击力" or "attack" or "attack_combo")
        {
            var b0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 0);
            var b1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.AttackCombo, rangeIndex: 1);
            var atk = HasNumber(arg3, out var n0) ? n0 : b0.Max;
            var crit = HasNumber(arg4, out var n1) ? n1 : b1.Max;
            return
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(atk)),
                new StatModifierAffix(StatType.CritChance, ModifierValue.Add(crit / 100d)),
            ];
        }

        if (lower is "防御" or "防御力" or "defence" or "defence_combo")
        {
            var b0 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 0);
            var b1 = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 1);
            var def = HasNumber(arg3, out var n0) ? n0 : b0.Max;
            var ac = HasNumber(arg4, out var n1) ? n1 : b1.Max;
            return
            [
                new StatModifierAffix(StatType.Defence, ModifierValue.Add(def)),
                new StatModifierAffix(StatType.AntiCritChance, ModifierValue.Add(ac / 100d)),
            ];
        }

        // 5. Base 10 attributes
        StatType? baseAttr = lower switch
        {
            "拳掌" or "quanzhang" => StatType.Quanzhang,
            "剑法" or "jianfa" => StatType.Jianfa,
            "刀法" or "daofa" => StatType.Daofa,
            "奇门" or "qimen" => StatType.Qimen,
            "臂力" or "bili" => StatType.Bili,
            "身法" or "shenfa" => StatType.Shenfa,
            "悟性" or "wuxing" => StatType.Wuxing,
            "福缘" or "fuyuan" => StatType.Fuyuan,
            "根骨" or "gengu" => StatType.Gengu,
            "定力" or "dingli" => StatType.Dingli,
            _ => null,
        };
        if (baseAttr is { } ba)
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.RandomAttribute);
            var val = HasNumber(arg3, out var n) ? n : b.Max;
            return [new StatModifierAffix(ba, ModifierValue.Add(val))];
        }

        // 6. Combat stats
        if (lower is "集气速度" or "集气" or "速度" or "speed")
        {
            var val = HasNumber(arg3, out var n) ? n : 0.3d;
            return [new StatModifierAffix(StatType.Speed, ModifierValue.Add(val))];
        }

        (StatType Stat, EquipmentRandomAffixKind Kind)? combatStat = lower switch
        {
            "暴击率" or "暴击" or "crit_chance" => (StatType.CritChance, EquipmentRandomAffixKind.CritChance),
            "暴击伤害" or "暴伤" or "crit_mult" => (StatType.CritMult, EquipmentRandomAffixKind.CritMult),
            "吸血" or "lifesteal" => (StatType.Lifesteal, EquipmentRandomAffixKind.Lifesteal),
            "命中率" or "命中" or "accuracy" => (StatType.Accuracy, EquipmentRandomAffixKind.Accuracy),
            "抗异常" or "anti_debuff" => (StatType.AntiDebuff, EquipmentRandomAffixKind.AntiDebuff),
            _ => null,
        };
        if (combatStat is { } cs)
        {
            var b = GetPrimaryBounds(eqDef, round, cs.Kind);
            var val = HasNumber(arg3, out var n) ? n : b.Max;
            return [new StatModifierAffix(cs.Stat, ModifierValue.Add(val / 100d))];
        }

        // 7. Direct shorthand: if spec itself is a valid talent or skill ID!
        if (Repo.TryGetTalent(spec, out _))
        {
            var affix = new GrantTalentAffix(spec);
            affix.Resolve(Repo);
            return [affix];
        }

        if (Repo.TryGetExternalSkill(spec, out var extDirect))
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.ExternalSkillBonus, skillHard: extDirect.Hard);
            var val = HasNumber(arg3, out var n) ? n : b.Max;
            return [new SkillBonusModifierAffix(extDirect.Id, ModifierValue.Add(val / 100d))];
        }

        if (Repo.TryGetInternalSkill(spec, out var intDirect))
        {
            var b = GetPrimaryBounds(eqDef, round, EquipmentRandomAffixKind.InternalSkillBonus, skillHard: intDirect.Hard);
            var val = HasNumber(arg3, out var n) ? n : b.Max;
            return [new SkillBonusModifierAffix(intDirect.Id, ModifierValue.Add(val / 100d))];
        }

        throw new InvalidOperationException(
            $"无法识别的词条类型「{spec}」。支持：拳系/剑系/刀系/奇门系、外功/内功/奥义/天赋、拳掌/臂力等十维、攻击/防御/暴击率/暴击伤害/吸血/集气速度/命中率/抗异常。");
    }

    private InventoryEntry FindConsoleEquipmentEntry(string itemId)
    {
        var matches = State.Inventory.Entries
            .Where(e => e.Definition is EquipmentDefinition eq &&
                        IsConsoleRefinableEquipment(eq) &&
                        (string.Equals(eq.Id, itemId, StringComparison.Ordinal) ||
                         string.Equals(eq.Name, itemId, StringComparison.Ordinal)))
            .ToArray();
        if (matches.Length == 0)
        {
            throw new InvalidOperationException($"背包中未找到可洗练装备【{itemId}】。");
        }

        // Prefer an existing affixed instance with fewest affixes below cap so chained add_affix calls build the same item!
        return matches.OfType<EquipmentInstanceInventoryEntry>()
                   .OrderBy(static e => EquipmentAffixGroups.Count(e.Equipment.ExtraAffixes))
                   .ThenBy(static e => e.EntryNumber)
                   .FirstOrDefault(static e => EquipmentAffixGroups.Count(e.Equipment.ExtraAffixes) < ConsoleMaxAffixGroups)
               ?? matches[0];
    }

    private (double Min, double Max, EquipmentRandomAffixRangeMode Mode, int DecimalPlaces) GetPrimaryBounds(
        EquipmentDefinition eqDef,
        int round,
        EquipmentRandomAffixKind kind,
        double? skillHard = null,
        WeaponType? weaponType = null,
        int rangeIndex = 0)
    {
        var evaluated = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            eqDef, Repo, round, kind, skillHard, weaponType, rangeIndex);
        if (evaluated is { } b)
        {
            return b;
        }

        var lv = Math.Clamp(eqDef.Level, 1, 10);
        return kind switch
        {
            EquipmentRandomAffixKind.WeaponBonus => (
                Math.Floor(lv * 0.4d * (1d + round * 0.7d)),
                Math.Floor(lv * 0.6d * (1d + round * 0.7d)),
                EquipmentRandomAffixRangeMode.Integer, 0),
            EquipmentRandomAffixKind.RandomAttribute => (
                Math.Floor(lv * (round + 3d) / 4d) + lv * 2d,
                Math.Floor(lv * (round + 3d) / 3d) + lv * 4d,
                EquipmentRandomAffixRangeMode.Integer, 0),
            EquipmentRandomAffixKind.CritChance => (Math.Round(lv * 0.5d, 2), lv, EquipmentRandomAffixRangeMode.Decimal, 2),
            EquipmentRandomAffixKind.CritMult => (5d, 10d, EquipmentRandomAffixRangeMode.Integer, 0),
            EquipmentRandomAffixKind.Lifesteal => (2d, 6d, EquipmentRandomAffixRangeMode.Integer, 0),
            EquipmentRandomAffixKind.Accuracy => (5d, 10d, EquipmentRandomAffixRangeMode.Integer, 0),
            EquipmentRandomAffixKind.AntiDebuff => (5d, 12d, EquipmentRandomAffixRangeMode.Integer, 0),
            _ => (1d, 10d, EquipmentRandomAffixRangeMode.Integer, 0),
        };
    }

    private double ResolveLegendHard(LegendSkillDefinition legend)
    {
        if (Repo.TryGetExternalSkill(legend.StartSkill, out var ext))
        {
            return Math.Max(1d, ext.Hard);
        }

        return 8d;
    }

    private static bool IsConsoleRefinableEquipment(EquipmentDefinition eq) =>
        eq.SlotType is EquipmentSlotType.Weapon or EquipmentSlotType.Armor or EquipmentSlotType.Accessory or EquipmentSlotType.Book &&
        !string.Equals(eq.Id, "虚空背包", StringComparison.Ordinal);
}
