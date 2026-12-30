using Game.Application.Formatters;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application;

/// <summary>
/// Dynamic interactive UI workflows faithfully ported from Wanqian 3.96 GameEngine.lua &amp; newbie.xml:
/// blood refinement (affix slot evolution), directed external/internal/legend refinement,
/// dynamic talent washing, batch pill consumption, dynamic party recall, equipment decomposition,
/// virtual bag pack/unpack, categorized full fragment crafting, battle speed menu, and newbie guide tracker.
/// </summary>
public sealed partial class WanqianCustomUiService
{
    private const string SuccessEffectId = "音效.装备";
    private const string UpgradeEffectId = "音效.升级";
    private const int StandardMaxAffixGroups = 4;
    internal const string PackedBagVarPrefix = "__wq_pack_";
    private static readonly string[] PriorityPillIds = ["千珍汤", "万珍汤", "百珍汤", "王母蟠桃", "蛇胆"];
    private static readonly int[] BattleSpeedPresetTiers = [1, 2, 3, 5, 8];

    private static readonly (string Name, string Description, string LocationHint, string FinishStoryId, string CallbackStoryId)[] NewbieTasks =
    [
        ("购买物品", "前往洛阳的商店购买五颗小还丹", "洛阳 -> 商店", "original_新手引导.买药继续", "original_新手引导.买到药了"),
        ("购买药品完成", "购买药品后，回到南贤居，和南贤对话", "南贤居 -> 南贤", "original_新手引导.买药完成", "original_新手引导.任务打人"),
        ("教训小孩", "前往洛阳，教训街上不听话的小孩", "洛阳 -> 小孩", "original_新手引导.教训小孩成功", "original_新手引导.教训小孩复命"),
        ("教训小孩完成", "教训完了小孩，回去找南贤吧", "南贤居 -> 南贤", "original_新手引导.教训小孩完成", "original_新手引导结束"),
        ("教训黑老大", "前往衡阳，教训衡阳城里的黑老大", "衡阳 -> 黑老大", "original_新手引导.教训黑老大负", "original_新手引导.教训黑老大复命"),
        ("教训黑老大完成", "衡阳黑老大的事情告一段落了，回去找南贤吧", "南贤居 -> 南贤", "original_新手引导.教训黑老大完成", "original_新手引导结束"),
    ];

    private readonly GameSession _session;

    public WanqianCustomUiService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private IContentRepository Repo => _session.ContentRepository;

    // ------------------------------------------------------------------
    // 1. Blood Refinement (GameEngine.lua OUT_TO_UPaa / xx / 1 / cs)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunBloodRefineAsync(
        IRuntimeHost host,
        string mode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var normalized = (mode ?? "aa").Trim().ToLowerInvariant();
        var (costItemId, maxLevel, minLevel, maxAffixGroups, isReduce) = normalized switch
        {
            "aa" => ("血炼石", 7, 1, 3, false),
            "xx" => ("万千之魂【2020专属】", 7, 1, 4, false),
            "1" => ("万千大宝剑之魂【2024专属】", 99, 8, 5, false),
            "cs" => ("", 99, 1, 99, true),
            _ => ("血炼石", 7, 1, 3, false),
        };

        InventoryEntry? lockedEntry = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stockCount = string.IsNullOrEmpty(costItemId) ? int.MaxValue : GetInventoryItemCount(costItemId);
            if (!string.IsNullOrEmpty(costItemId) && stockCount < 1)
            {
                _session.Events.Publish(new ToastRequestedEvent($"背包中没有【{costItemId}】！"));
                return StoryCommandResult.None;
            }

            var candidates = GetBloodRefineCandidates(minLevel, maxLevel, maxAffixGroups, isReduce);
            if (candidates.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent("背包中没有符合血炼条件的装备。"));
                return StoryCommandResult.None;
            }

            InventoryEntry? selected = null;
            if (lockedEntry is not null && candidates.Contains(lockedEntry))
            {
                selected = lockedEntry;
            }
            else
            {
                selected = await SelectInventoryEntryAsync(
                    host,
                    isReduce
                        ? "请选择要减少1条词条颜色的装备"
                        : $"请选择要血炼进化的装备（消耗【{costItemId}】，当前剩余 x{stockCount}）",
                    candidates,
                    cancellationToken);
            }

            if (selected is null)
            {
                return StoryCommandResult.None;
            }

            var eqDef = (EquipmentDefinition)selected.Definition;
            var currentAffixes = (selected as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes.ToList() ?? [];
            var groups = EquipmentAffixGroups.Group(currentAffixes);

            if (isReduce)
            {
                if (groups.Count == 0) return StoryCommandResult.None;
                var last = groups[^1];
                currentAffixes.RemoveRange(last.StartIndex, last.Count);
                selected = ApplyAffixesToEntry(selected, eqDef, currentAffixes);
                _session.Events.Publish(new InventoryChangedEvent());
                _session.Events.Publish(new ToastRequestedEvent($"【{eqDef.Name}】颜色词条减少一条（剩余 {groups.Count - 1} 条）。", ToastTone.Important));
                await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
            }
            else
            {
                var excluded = groups.Select(static g => g.Affixes).ToArray();
                var rolled = EquipmentRandomAffixGenerator.TryGenerateSingleRoll(
                    eqDef, Repo, Math.Max(1, State.Adventure.Round), _session.RandomService, excluded)
                    ?? EquipmentRandomAffixGenerator.GenerateSingleRoll(
                        eqDef, Repo, Math.Max(1, State.Adventure.Round), _session.RandomService);

                if (!string.IsNullOrEmpty(costItemId))
                {
                    _session.InventoryService.RemoveItem(costItemId, 1);
                }

                currentAffixes.AddRange(rolled.Affixes);
                selected = ApplyAffixesToEntry(selected, eqDef, currentAffixes);
                _session.Events.Publish(new InventoryChangedEvent());
                var addedDesc = string.Join("，", AffixFormatter.FormatEquipmentLinesCn(rolled.Affixes, Repo));
                _session.Events.Publish(new ToastRequestedEvent(
                    $"血炼成功！【{eqDef.Name}】词条进化（{groups.Count + 1}条）：{addedDesc}",
                    ToastTone.Important,
                    SuccessEffectId));
                await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
            }

            var remainingStock = string.IsNullOrEmpty(costItemId) ? int.MaxValue : GetInventoryItemCount(costItemId);
            var nextCandidates = GetBloodRefineCandidates(minLevel, maxLevel, maxAffixGroups, isReduce);
            if (remainingStock < 1 || nextCandidates.Length == 0)
            {
                return StoryCommandResult.None;
            }

            var currentSummary = string.Join(" / ", AffixFormatter.FormatEquipmentLinesCn(
                (selected as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes ?? [], Repo));
            var canContinueSame = nextCandidates.Contains(selected);
            var nextOptions = new List<string>();
            if (canContinueSame)
            {
                nextOptions.Add(isReduce
                    ? $"继续消除【{eqDef.Name}】1条颜色"
                    : $"继续血炼【{eqDef.Name}】（剩余【{costItemId}】x{remainingStock}）");
            }
            nextOptions.Add("换一件装备继续");
            nextOptions.Add("完成退出");

            var nextIdx = await ChooseAsync(
                host,
                "主角",
                $"【{eqDef.Name}】当前词条：{ (string.IsNullOrWhiteSpace(currentSummary) ? "无" : currentSummary) }",
                nextOptions,
                cancellationToken);
            var pickedText = nextOptions[nextIdx];
            if (pickedText == "完成退出")
            {
                return StoryCommandResult.None;
            }

            lockedEntry = canContinueSame && nextIdx == 0 ? selected : null;
        }
    }

    private InventoryEntry[] GetBloodRefineCandidates(int minLevel, int maxLevel, int maxAffixGroups, bool isReduce) =>
        State.Inventory.Entries
            .Where(entry => entry.Definition is EquipmentDefinition eq &&
                            IsWanqianEquipmentSlot(eq.SlotType) &&
                            !string.Equals(eq.Id, "虚空背包", StringComparison.Ordinal) &&
                            eq.Level >= minLevel && eq.Level <= maxLevel &&
                            (isReduce
                                ? GetAffixGroupCount(entry) > 0
                                : GetAffixGroupCount(entry) <= maxAffixGroups))
            .ToArray();

    // ------------------------------------------------------------------
    // 2. Directed External / Internal / Legend Refinement (set_skill / set_iskill / set_aoyi)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunDirectedRefineAsync(
        IRuntimeHost host,
        string slotKind,
        string characterId = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var kind = (slotKind ?? "external").Trim().ToLowerInvariant();
        var (costItemId, label) = kind switch
        {
            "internal" => ("万千铸魂石【气】", "内功"),
            "legend" => ("万千铸魂石【奥】", "奥义"),
            _ => ("万千铸魂石【武】", "外功"),
        };

        var pendingCharacterId = characterId;
        CharacterInstance? lockedRole = null;
        InventoryEntry? lockedEntry = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stockCount = GetInventoryItemCount(costItemId);
            if (stockCount < 1)
            {
                _session.Events.Publish(new ToastRequestedEvent($"背包中缺少【{costItemId}】！"));
                return StoryCommandResult.None;
            }

            var role = lockedRole ?? await ResolveOrSelectPartyMemberAsync(
                host,
                pendingCharacterId,
                $"请选择提供{label}增益的队员（持有【{costItemId}】x{stockCount}）",
                cancellationToken);
            pendingCharacterId = string.Empty;
            if (role is null) return StoryCommandResult.None;

            var equipmentCandidates = State.Inventory.Entries
                .Where(e => e.Definition is EquipmentDefinition eq &&
                            IsWanqianEquipmentSlot(eq.SlotType) &&
                            !string.Equals(eq.Id, "虚空背包", StringComparison.Ordinal))
                .OrderByDescending(e => HasMatchingDirectedAffix(e, kind))
                .ThenBy(static e => e.EntryNumber)
                .ToArray();
            if (equipmentCandidates.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent("背包中没有可洗练的装备。"));
                return StoryCommandResult.None;
            }

            var selectedEntry = (lockedEntry is not null && equipmentCandidates.Contains(lockedEntry))
                ? lockedEntry
                : await SelectInventoryEntryAsync(
                    host,
                    $"请选择要定向重置【{label}】增益的装备（消耗【{costItemId}】，剩余 x{stockCount}）",
                    equipmentCandidates,
                    cancellationToken);
            if (selectedEntry is null) return StoryCommandResult.None;

            var round = Math.Max(1, State.Adventure.Round);
            List<AffixDefinition> replacementAffixes;
            string summaryName;

            if (kind == "internal")
            {
                var equippedInternal = role.GetInternalSkills().FirstOrDefault(static s => s.IsEquipped)
                    ?? role.GetInternalSkills().FirstOrDefault();
                if (equippedInternal is null)
                {
                    _session.Events.Publish(new ToastRequestedEvent($"【{role.Name}】当前没有已学内功。"));
                    return StoryCommandResult.None;
                }

                var hard = Math.Max(1d, equippedInternal.Definition.Hard);
                var skp = (int)((_session.RandomService.Next(80, 91) * 0.1d) * ((round + 3d) / (hard / 2d + 1d)));
                skp = Math.Max(5, skp);
                replacementAffixes = [new SkillBonusModifierAffix(equippedInternal.Definition.Id, ModifierValue.Add(skp / 100d))];
                summaryName = $"内功【{equippedInternal.Definition.Name}】+{skp}%";
            }
            else if (kind == "legend")
            {
                var allLegends = role.GetExternalSkills()
                    .SelectMany(ext => Repo.GetLegendSkills()
                        .Where(leg => string.Equals(leg.StartSkill, ext.Definition.Id, StringComparison.Ordinal))
                        .Select(leg => (Legend: leg, RawHard: ext.Definition.Hard)))
                    .GroupBy(static x => x.Legend.Id, StringComparer.Ordinal)
                    .Select(static g => g.First())
                    .ToArray();
                // Align with GameEngine.lua set_aoyi: prefer Hard > 8 skills; if role only has lower-hard legends, clamp formula Hard >= 9 to prevent hyper-inflation.
                var legendCandidates = allLegends.Any(static x => x.RawHard > 8)
                    ? allLegends.Where(static x => x.RawHard > 8).ToArray()
                    : allLegends;
                if (legendCandidates.Length == 0)
                {
                    _session.Events.Publish(new ToastRequestedEvent($"【{role.Name}】当前已学外功没有对应奥义。"));
                    return StoryCommandResult.None;
                }

                var opts = legendCandidates.Select(x => $"定向重置为【{x.Legend.Name}】").Append("放弃洗练").ToArray();
                var idx = await ChooseAsync(host, role.Name, "请选择要定向赋予装备的奥义：", opts, cancellationToken);
                if (idx == legendCandidates.Length) return StoryCommandResult.None;

                var chosen = legendCandidates[idx];
                var effectiveHard = Math.Max(9d, chosen.RawHard);
                var skp = Math.Max(8, (int)((_session.RandomService.Next(140, 161) * 0.1d) * ((round + 3d) / (effectiveHard / 2d + 1d))));
                var spp = _session.RandomService.Next(16, 19);
                replacementAffixes =
                [
                    new SkillBonusModifierAffix(chosen.Legend.Id, ModifierValue.Add(skp / 100d)),
                    new LegendSkillChanceModifierAffix(chosen.Legend.Id, ModifierValue.Add(spp / 100d)),
                ];
                summaryName = $"奥义【{chosen.Legend.Name}】威力+{skp}%、触发+{spp}%";
            }
            else
            {
                var externalSkills = role.GetExternalSkills();
                if (externalSkills.Count == 0)
                {
                    _session.Events.Publish(new ToastRequestedEvent($"【{role.Name}】当前没有已学外功。"));
                    return StoryCommandResult.None;
                }

                var opts = externalSkills.Select(s => $"定向重置为【{s.Definition.Name}】").Append("放弃洗练").ToArray();
                var idx = await ChooseAsync(host, role.Name, "请选择要定向赋予装备的外功：", opts, cancellationToken);
                if (idx == externalSkills.Count) return StoryCommandResult.None;

                var chosen = externalSkills[idx];
                var hard = Math.Max(1d, chosen.Definition.Hard);
                var skp = Math.Max(8, (int)((_session.RandomService.Next(190, 211) * 0.1d) * ((round + 3d) / (hard / 2d + 1d))));
                replacementAffixes = [new SkillBonusModifierAffix(chosen.Definition.Id, ModifierValue.Add(skp / 100d))];
                summaryName = $"外功【{chosen.Definition.Name}】+{skp}%";
            }

            var eqDef = (EquipmentDefinition)selectedEntry.Definition;
            var affixes = (selectedEntry as EquipmentInstanceInventoryEntry)?.Equipment.ExtraAffixes.ToList() ?? [];
            var groups = EquipmentAffixGroups.Group(affixes);
            var replaceGroup = groups.FirstOrDefault(g => MatchesDirectedGroup(g.Affixes, kind));
            if (replaceGroup is not null)
            {
                affixes.RemoveRange(replaceGroup.StartIndex, replaceGroup.Count);
                affixes.InsertRange(replaceGroup.StartIndex, replacementAffixes);
            }
            else if (groups.Count < StandardMaxAffixGroups)
            {
                affixes.AddRange(replacementAffixes);
            }
            else
            {
                // Equipment already has >= 4 affix groups and no matching directed affix: choose which existing slot to replace instead of overflowing affix cap!
                var slotOpts = groups
                    .Select((g, i) => $"替换槽位{i + 1}：{string.Join("，", AffixFormatter.FormatEquipmentLinesCn(g.Affixes, Repo))}")
                    .Append("放弃替换（不消耗材料）")
                    .ToArray();
                var slotIdx = await ChooseAsync(
                    host,
                    role.Name,
                    $"【{eqDef.Name}】词条槽位已满（{groups.Count}条），请选择要替换为{summaryName}的词条：",
                    slotOpts,
                    cancellationToken);
                if (slotIdx == groups.Count)
                {
                    return StoryCommandResult.None;
                }

                var targetGroup = groups[slotIdx];
                affixes.RemoveRange(targetGroup.StartIndex, targetGroup.Count);
                affixes.InsertRange(targetGroup.StartIndex, replacementAffixes);
            }

            _session.InventoryService.RemoveItem(costItemId, 1);
            selectedEntry = ApplyAffixesToEntry(selectedEntry, eqDef, affixes);
            _session.Events.Publish(new InventoryChangedEvent());
            _session.Events.Publish(new ToastRequestedEvent(
                $"定向洗练成功！【{eqDef.Name}】获得了{summaryName}！",
                ToastTone.Important,
                SuccessEffectId));
            await host.PlayEffectAsync(SuccessEffectId, cancellationToken);

            var remaining = GetInventoryItemCount(costItemId);
            if (remaining < 1)
            {
                return StoryCommandResult.None;
            }

            var nextIdx = await ChooseAsync(
                host,
                role.Name,
                $"定向洗练结果：【{eqDef.Name}】获得 {summaryName}（剩余【{costItemId}】x{remaining}）",
                [
                    $"继续刷【{eqDef.Name}】的{label}数值",
                    "换一件装备或队员继续",
                    "完成退出",
                ],
                cancellationToken);
            if (nextIdx == 2)
            {
                return StoryCommandResult.None;
            }

            if (nextIdx == 0)
            {
                lockedRole = role;
                lockedEntry = selectedEntry;
            }
            else
            {
                lockedRole = null;
                lockedEntry = null;
            }
        }
    }

    // ------------------------------------------------------------------
    // 3. Dynamic Talent Wash (GameEngine.lua tianfuxilian)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunDynamicTalentWashAsync(
        IRuntimeHost host,
        string characterId = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (GetInventoryItemCount("天赋洗练书") < 1)
        {
            _session.Events.Publish(new ToastRequestedEvent("背包中缺少【天赋洗练书】！"));
            return StoryCommandResult.None;
        }

        var role = await ResolveOrSelectPartyMemberAsync(host, characterId, "请选择要洗除天赋的队员", cancellationToken);
        if (role is null) return StoryCommandResult.None;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bookCount = GetInventoryItemCount("天赋洗练书");
            if (bookCount < 1)
            {
                return StoryCommandResult.None;
            }

            var talents = role.UnlockedTalents.Select(static t => t.Id).ToArray();
            if (talents.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent($"【{role.Name}】当前没有可移除的天赋。"));
                return StoryCommandResult.None;
            }

            var options = talents.Select(t => $"移除天赋【{t}】").Append("我不洗了").ToArray();
            var idx = await ChooseAsync(
                host,
                role.Name,
                $"要移除哪个天赋呢？（消耗1本【天赋洗练书】，剩余 x{bookCount}）",
                options,
                cancellationToken);
            if (idx == talents.Length) return StoryCommandResult.None;

            var talentId = talents[idx];
            if (string.Equals(talentId, "筋脉紊乱", StringComparison.Ordinal))
            {
                _session.Events.Publish(new ToastRequestedEvent("天赋【筋脉紊乱】无法移除！"));
                return StoryCommandResult.None;
            }

            _session.CharacterService.RemoveTalent(role.Id, talentId);
            _session.InventoryService.RemoveItem("天赋洗练书", 1);
            _session.Events.Publish(new ToastRequestedEvent(
                $"【{role.Name}】的天赋【{talentId}】已成功洗除！",
                ToastTone.Important,
                UpgradeEffectId));
            await host.PlayEffectAsync(UpgradeEffectId, cancellationToken);

            var remainingBooks = GetInventoryItemCount("天赋洗练书");
            var hasMoreRemovableTalents = role.UnlockedTalents.Any(
                static t => !string.Equals(t.Id, "筋脉紊乱", StringComparison.Ordinal));
            if (remainingBooks < 1 || !hasMoreRemovableTalents)
            {
                return StoryCommandResult.None;
            }
        }
    }

    // ------------------------------------------------------------------
    // 4. Batch Eat Pills (GameEngine.lua eatmore + all permanent stat boosters)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunBatchEatPillsAsync(
        IRuntimeHost host,
        string characterId = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var role = await ResolveOrSelectPartyMemberAsync(host, characterId, "请选择要一键嗑药的队员", cancellationToken);
        if (role is null) return StoryCommandResult.None;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pillEntries = GetBatchEatPillEntries(role);
            if (pillEntries.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent("背包中没有可对当前角色继续生效的属性丹药。"));
                return StoryCommandResult.None;
            }

            var pillOptions = pillEntries.Select(e => $"【{e.Definition.Name}】库存 x{e.Quantity}").Append("暂不嗑药").ToArray();
            var pIdx = await ChooseAsync(host, role.Name, $"打算给【{role.Name}】批量服用哪种丹药？", pillOptions, cancellationToken);
            if (pIdx == pillEntries.Length) return StoryCommandResult.None;

            var chosen = pillEntries[pIdx];
            var qtyChoices = new List<(string Label, int Count)> { ("服用 1 颗", 1) };
            if (chosen.Quantity >= 5) qtyChoices.Add(("服用 5 颗", 5));
            if (chosen.Quantity >= 10) qtyChoices.Add(("服用 10 颗", 10));
            if (chosen.Quantity >= 50) qtyChoices.Add(("服用 50 颗", 50));
            if (chosen.Quantity > 1) qtyChoices.Add(($"全部服用（共 {chosen.Quantity} 颗）", chosen.Quantity));
            qtyChoices.Add(("取消", 0));

            var qIdx = await ChooseAsync(
                host,
                role.Name,
                $"选择【{chosen.Definition.Name}】的服用数量（上限溢出不会返还）：",
                qtyChoices.Select(static q => q.Label).ToArray(),
                cancellationToken);
            var count = qtyChoices[qIdx].Count;
            if (count <= 0) return StoryCommandResult.None;

            var batchResult = await _session.ItemUseService.UseBatchAsync(chosen, role.Id, count, acceptPartialEffects: true, cancellationToken);
            _session.Events.Publish(new ToastRequestedEvent(
                string.IsNullOrWhiteSpace(batchResult.Message) ? $"【{role.Name}】批量嗑药完成。" : batchResult.Message,
                batchResult.Success ? ToastTone.Important : ToastTone.Normal,
                batchResult.Success ? UpgradeEffectId : null));
            if (batchResult.Success)
            {
                await host.PlayEffectAsync(UpgradeEffectId, cancellationToken);
            }

            if (GetBatchEatPillEntries(role).Length == 0)
            {
                return StoryCommandResult.None;
            }
        }
    }

    private StackInventoryEntry[] GetBatchEatPillEntries(CharacterInstance role) =>
        State.Inventory.Entries
            .OfType<StackInventoryEntry>()
            .Where(e => e.Quantity > 0 &&
                        IsBatchConsumablePill(e.Definition) &&
                        _session.ItemUseService.AnalyzeTarget(e, role).CanUse)
            .OrderBy(e =>
            {
                var priorityIndex = Array.IndexOf(PriorityPillIds, e.Definition.Id);
                return priorityIndex >= 0 ? priorityIndex : PriorityPillIds.Length;
            })
            .ThenByDescending(static e => e.Quantity)
            .ToArray();

    private static bool IsBatchConsumablePill(ItemDefinition item) =>
        PriorityPillIds.Contains(item.Id, StringComparer.Ordinal) ||
        (item.ConsumeOnUse &&
         item.Type == ItemType.Booster &&
         item.UseEffects.Count > 0 &&
         item.UseEffects.All(static eff => eff is AddStatsItemUseEffectDefinition));

    // ------------------------------------------------------------------
    // 5. Dynamic Party Recall (item.lua 回归队友 + reserve recall)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunDynamicPartyRecallAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var activeIds = _session.PartyService.EnumerateActiveMembers()
            .Select(static m => m.Id)
            .ToHashSet(StringComparer.Ordinal);
        var reserveMembers = _session.PartyService.EnumerateAllMembers()
            .Where(m => !activeIds.Contains(m.Id))
            .ToArray();

        if (reserveMembers.Length == 0)
        {
            _session.Events.Publish(new ToastRequestedEvent("当前没有已离队待召回的队友。"));
            return StoryCommandResult.None;
        }

        var options = new List<string> { $"【一键全部召回】共 {reserveMembers.Length} 名离队队友" };
        options.AddRange(reserveMembers.Select(m => $"单独召回【{m.Name}】（Lv.{m.Level}）"));
        options.Add("暂不召回");

        var idx = await ChooseAsync(host, "旁白", "万千队友召回台——所有曾离队的队友均可在此归队：", options, cancellationToken);
        if (idx == options.Count - 1) return StoryCommandResult.None;

        if (idx == 0)
        {
            foreach (var member in reserveMembers)
            {
                _session.PartyService.Join(member.Id);
            }
            _session.Events.Publish(new ToastRequestedEvent($"已将全部 {reserveMembers.Length} 名离队队友召回队伍！", ToastTone.Important));
        }
        else
        {
            var chosen = reserveMembers[idx - 1];
            _session.PartyService.Join(chosen.Id);
            _session.Events.Publish(new ToastRequestedEvent($"【{chosen.Name}】已重新归队！", ToastTone.Important));
        }

        return StoryCommandResult.None;
    }

    private string ResolveFragmentCrystalId() =>
        Repo.TryGetItem("万千结晶", out _) ? "万千结晶" : "虚空结晶";

    // ------------------------------------------------------------------
    // 6. Equipment Decompose (GameEngine.lua 装备分解 + batch white-gear decompose)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunDecomposeEquipmentAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var crystalId = ResolveFragmentCrystalId();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = GetDecomposableCandidates();
            if (candidates.Length == 0)
            {
                _session.Events.Publish(new ToastRequestedEvent("背包中没有可分解的装备（需等级 < 7）。"));
                return StoryCommandResult.None;
            }

            var whiteBatch = candidates
                .Where(e => e.Definition.Level <= 5 && GetAffixGroupCount(e) == 0)
                .ToArray();
            if (whiteBatch.Length >= 2)
            {
                var batchUnits = whiteBatch.Sum(static e => e is StackInventoryEntry s ? s.Quantity : 1);
                var batchCrystals = whiteBatch.Sum(static e =>
                    (int)Math.Ceiling(e.Definition.Level * 1.5d) * (e is StackInventoryEntry s ? s.Quantity : 1));
                var modeIdx = await ChooseAsync(
                    host,
                    "主角",
                    $"背包中共有 {candidates.Length} 项可分解装备：",
                    [
                        $"【一键批量分解白板装】分解全部 Lv.1~5 无附加词条装备（共 {batchUnits} 件 -> 得【{crystalId}】x{batchCrystals}）",
                        "【单件选择分解】从装备面板手动挑选分解",
                        "退出分解",
                    ],
                    cancellationToken);
                if (modeIdx == 2)
                {
                    return StoryCommandResult.None;
                }

                if (modeIdx == 0)
                {
                    foreach (var entry in whiteBatch)
                    {
                        if (entry is EquipmentInstanceInventoryEntry inst)
                        {
                            State.Inventory.RemoveEquipmentInstance(inst.Equipment.Id);
                        }
                        else if (entry is StackInventoryEntry stack)
                        {
                            State.Inventory.RemoveItem(entry.Definition, stack.Quantity);
                        }
                    }

                    if (Repo.TryGetItem(crystalId, out var crystalDefBatch))
                    {
                        _session.InventoryService.AddItem(crystalDefBatch, batchCrystals);
                    }

                    _session.Events.Publish(new InventoryChangedEvent());
                    _session.Events.Publish(new ToastRequestedEvent(
                        $"批量分解 {batchUnits} 件低阶白板装备成功，获得【{crystalId}】x{batchCrystals}！",
                        ToastTone.Important,
                        SuccessEffectId));
                    await host.PlayEffectAsync(SuccessEffectId, cancellationToken);
                    if (GetDecomposableCandidates().Length == 0)
                    {
                        return StoryCommandResult.None;
                    }
                    continue;
                }
            }

            var selected = await SelectInventoryEntryAsync(host, $"请选择要分解为【{crystalId}】的装备", candidates, cancellationToken);
            if (selected is null) return StoryCommandResult.None;

            var eq = (EquipmentDefinition)selected.Definition;
            var crystalGain = (int)Math.Ceiling(eq.Level * 1.5d);
            if (selected is EquipmentInstanceInventoryEntry instEntry)
            {
                State.Inventory.RemoveEquipmentInstance(instEntry.Equipment.Id);
            }
            else
            {
                State.Inventory.RemoveItem(eq, 1);
            }

            if (Repo.TryGetItem(crystalId, out var crystalDef))
            {
                _session.InventoryService.AddItem(crystalDef, crystalGain);
            }

            _session.Events.Publish(new InventoryChangedEvent());
            _session.Events.Publish(new ToastRequestedEvent($"分解【{eq.Name}】成功，获得【{crystalId}】x{crystalGain}！", ToastTone.Important));
            await host.PlayEffectAsync(SuccessEffectId, cancellationToken);

            if (GetDecomposableCandidates().Length == 0)
            {
                return StoryCommandResult.None;
            }
        }
    }

    private InventoryEntry[] GetDecomposableCandidates() =>
        State.Inventory.Entries
            .Where(e => e.Definition is EquipmentDefinition eq &&
                        eq.Level < 7 &&
                        eq.SlotType != EquipmentSlotType.Book &&
                        eq.SlotType != EquipmentSlotType.Title &&
                        !string.Equals(eq.Id, "万千结晶", StringComparison.Ordinal))
            .ToArray();

    // ------------------------------------------------------------------
    // 7. Pack / Unpack Large Bag (GameEngine.lua packItem / unpackItem — no truncation!)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunPackBagItemAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var packables = State.Inventory.Entries
            .OfType<StackInventoryEntry>()
            .Where(e => e.Quantity > 0 &&
                        e.Definition is not EquipmentDefinition &&
                        e.Definition.Type != ItemType.QuestItem)
            .OrderByDescending(static e => e.Quantity)
            .ToArray();
        if (packables.Length == 0)
        {
            _session.Events.Publish(new ToastRequestedEvent("背包中没有可压缩打包的非装备道具。"));
            return StoryCommandResult.None;
        }

        var opts = packables.Select(e => $"打包【{e.Definition.Name}】x{e.Quantity}").Append("取消打包").ToArray();
        var idx = await ChooseAsync(host, "主角", $"请选择要压缩存入【虚空背包】的道具（共 {packables.Length} 种可打包）：", opts, cancellationToken);
        if (idx == packables.Length) return StoryCommandResult.None;

        var chosen = packables[idx];
        var qty = chosen.Quantity;
        _session.InventoryService.RemoveItem(chosen.Definition, qty);

        var varKey = PackedBagVarPrefix + chosen.Definition.Id;
        var prev = State.Story.TryGetVariable(varKey, out var existing) ? (int)existing.AsNumber(varKey) : 0;
        State.Story.SetVariable(varKey, ExpressionValue.FromNumber(prev + qty));
        _session.Events.Publish(new ToastRequestedEvent($"成功打包【{chosen.Definition.Name}】x{qty}至虚空背包（累计 {prev + qty}）。", ToastTone.Important));
        return StoryCommandResult.None;
    }

    public async ValueTask<StoryCommandResult> RunUnpackBagItemAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var packed = State.Story.Variables
            .Where(kv => kv.Key.StartsWith(PackedBagVarPrefix, StringComparison.Ordinal) &&
                         kv.Value.Kind == ExpressionValueKind.Number &&
                         kv.Value.AsNumber(kv.Key) > 0)
            .Select(kv => (VarKey: kv.Key, ItemId: kv.Key[PackedBagVarPrefix.Length..], Count: (int)kv.Value.AsNumber(kv.Key)))
            .ToArray();
        if (packed.Length == 0)
        {
            _session.Events.Publish(new ToastRequestedEvent("虚空背包中暂无已打包的道具。"));
            return StoryCommandResult.None;
        }

        var opts = packed.Select(p => $"释放【{p.ItemId}】x{p.Count}").Append("取消").ToArray();
        var idx = await ChooseAsync(host, "旁白", "请选择要从【虚空背包】释放还原的道具：", opts, cancellationToken);
        if (idx == packed.Length) return StoryCommandResult.None;

        var chosen = packed[idx];
        State.Story.RemoveVariable(chosen.VarKey);
        _session.InventoryService.AddItem(chosen.ItemId, chosen.Count);
        _session.Events.Publish(new ToastRequestedEvent($"成功释放【{chosen.ItemId}】x{chosen.Count}回背包！", ToastTone.Important));
        return StoryCommandResult.None;
    }

    // ------------------------------------------------------------------
    // 8. Newbie Guide Tracker (newbie.xml 6 tasks)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunNewbieGuideAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var lines = new List<string>();
        var actionable = new List<(string Label, string StoryId)>();

        for (var i = 0; i < NewbieTasks.Length; i++)
        {
            var t = NewbieTasks[i];
            var finished = State.Story.IsStoryCompleted(t.FinishStoryId);
            var callbackDone = State.Story.IsStoryCompleted(t.CallbackStoryId);
            var status = callbackDone ? "【已完结】" : (finished ? "【可领回调】" : "【进行中】");
            lines.Add($"{i + 1}. {status} {t.Name}（地点：{t.LocationHint}）— {t.Description}");
            if (finished && !callbackDone && Repo.TryGetStorySegment(t.CallbackStoryId, out _))
            {
                actionable.Add(($"触发【{t.Name}】完成回调剧情", t.CallbackStoryId));
            }
        }

        var options = actionable.Select(static a => a.Label).Append("关闭新手引导面板").ToArray();
        var idx = await ChooseAsync(
            host,
            "南贤（新手引导）",
            string.Join("\n", lines),
            options,
            cancellationToken);
        if (idx < actionable.Count)
        {
            return StoryCommandResult.Jump(actionable[idx].StoryId);
        }

        return StoryCommandResult.None;
    }

    // ------------------------------------------------------------------
    // 9. 碎片合成 (GameEngine.lua: 碎片合成 - full categorized catalog without 24-item truncation!)
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunCraftFragmentAsync(
        IRuntimeHost host,
        string? explicitItemId = null,
        CancellationToken cancellationToken = default)
    {
        var crystalId = ResolveFragmentCrystalId();
        var crystalCount = GetInventoryItemCount(crystalId);

        ItemDefinition? targetItem = null;
        if (!string.IsNullOrWhiteSpace(explicitItemId))
        {
            var trimmed = explicitItemId.Trim();
            if (!Repo.TryGetItem(trimmed, out targetItem))
            {
                await host.DialogueAsync(new DialogueContext("主角", $"未找到名为【{trimmed}】的物品！"), cancellationToken);
                return StoryCommandResult.None;
            }
        }
        else
        {
            var allCraftable = Repo.GetItems()
                .OfType<EquipmentDefinition>()
                .Where(static eq => eq.SlotType is not (EquipmentSlotType.Book or EquipmentSlotType.Title)
                    && eq.Level > 0 && eq.Level != 7)
                .OrderByDescending(static eq => eq.Level)
                .ThenBy(static eq => eq.Name, StringComparer.Ordinal)
                .ToArray();
            if (allCraftable.Length == 0)
            {
                await host.DialogueAsync(new DialogueContext("主角", "当前没有可碎片合成的装备。"), cancellationToken);
                return StoryCommandResult.None;
            }

            var categories = new (string Label, Func<EquipmentDefinition, bool> Filter)[]
            {
                ("高阶神兵（Lv.8+）", static eq => eq.Level >= 8),
                ("武器（Lv.1~6）", static eq => eq.Level < 7 && eq.SlotType == EquipmentSlotType.Weapon),
                ("防具（Lv.1~6）", static eq => eq.Level < 7 && eq.SlotType == EquipmentSlotType.Armor),
                ("饰品（Lv.1~6）", static eq => eq.Level < 7 && eq.SlotType == EquipmentSlotType.Accessory),
            };
            var activeCategories = categories
                .Select(c => (c.Label, Items: allCraftable.Where(c.Filter).ToArray()))
                .Where(static c => c.Items.Length > 0)
                .ToArray();

            var catOptions = activeCategories
                .Select(c => $"{c.Label}（共 {c.Items.Length} 件）")
                .Append("取消")
                .ToArray();
            var catIdx = await ChooseAsync(
                host,
                "主角",
                $"当前持有【{crystalId}】×{crystalCount}，请选择要合成的装备分类：",
                catOptions,
                cancellationToken);
            if (catIdx == activeCategories.Length)
            {
                return StoryCommandResult.None;
            }

            var selectedList = activeCategories[catIdx].Items;
            var opts = selectedList
                .Select(i => $"合成【{i.Name}】（Lv.{i.Level}，需{i.Level * 3}个{crystalId}）")
                .Append("取消")
                .ToArray();
            var idx = await ChooseAsync(
                host,
                "主角",
                $"当前持有【{crystalId}】×{crystalCount}，请选择要合成的装备：",
                opts,
                cancellationToken);
            if (idx == selectedList.Length)
            {
                return StoryCommandResult.None;
            }

            targetItem = selectedList[idx];
        }

        var isBlockedSlot = targetItem is EquipmentDefinition eqTarget
            && eqTarget.SlotType is EquipmentSlotType.Book or EquipmentSlotType.Title;
        if (targetItem.Level == 7 || targetItem.Level <= 0 || targetItem.Type == ItemType.QuestItem || isBlockedSlot)
        {
            await host.DialogueAsync(new DialogueContext("主角", "目标物品不可合成!"), cancellationToken);
            return StoryCommandResult.None;
        }

        var need = targetItem.Level * 3;
        if (crystalCount < need)
        {
            await host.DialogueAsync(new DialogueContext("主角", $"你的碎片数量不足{need}个!（当前【{crystalId}】×{crystalCount}）"), cancellationToken);
            return StoryCommandResult.None;
        }

        _session.InventoryService.RemoveItem(crystalId, need);
        _session.InventoryService.AddItem(targetItem.Id, 1);
        await host.DialogueAsync(new DialogueContext("主角", $"这次合成使用了{need}个【{crystalId}】，获得【{targetItem.Name}】×1！"), cancellationToken);
        return StoryCommandResult.None;
    }

    // ------------------------------------------------------------------
    // 10. 万千江湖状态面板 & 战斗加速器控制台
    // ------------------------------------------------------------------
    public async ValueTask<StoryCommandResult> RunJianghuSummaryAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        var hero = State.Party.TryGetCharacter(Party.HeroCharacterId, out var h) ? h : State.Party.Members.FirstOrDefault();
        var heroName = hero?.Name ?? "主角";
        var round = State.Adventure.Round;
        var maxHpMp = new CharacterResourceLimitPolicy(_session).GetMaxHpMp();
        var chestCapacity = _session.ChestService.GetCapacity();
        var chestUsed = State.Chest.GetStoredItemCount();
        var trialCount = State.SpecialBattle.TrialCompletedCharacterIds.Count;
        var profile = _session.Profile;
        var highestRound = Math.Max(round, profile.HighestRound);

        var summary = string.Join("\n",
            "【万千群侠世界 3.96】作者：方圆",
            $"主角：{heroName}  |  道德：{State.Adventure.Morality}  |  女主好感：{State.Adventure.Favorability}",
            $"外功上限：{_session.Config.MaxExternalSkillCount}  |  内功上限：{_session.Config.MaxInternalSkillCount}  |  血蓝上限：{maxHpMp}",
            $"当前周目：{round}  |  最高周目：{highestRound}  |  松鼠箱子：{chestUsed}/{chestCapacity}",
            $"霹雳堂试炼人数：{trialCount}  |  珍珑棋局通关数：{profile.ZhenlongqijuLevel}",
            $"累计统计：击杀 {profile.KillCount} | 死亡 {profile.DeathCount} | 存档 {profile.SaveCount} | 通关 {profile.CompletionCount}");

        await host.DialogueAsync(new DialogueContext("江湖档案", summary), cancellationToken);
        return StoryCommandResult.None;
    }

    public async ValueTask<StoryCommandResult> RunBattleSpeedMenuAsync(
        IRuntimeHost host,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var appHost = host as IApplicationRuntimeHost;
        var current = appHost?.GetBattleSpeedMultiplier() ?? 2;
        var options = BattleSpeedPresetTiers
            .Select(tier => tier == 1
                ? $"常速 1x（关闭战斗加速）{(current == 1 ? "【当前】" : string.Empty)}"
                : $"开启 {tier}x 极速战斗{(current == tier ? "【当前】" : string.Empty)}")
            .Append("保持不变")
            .ToArray();

        var idx = await ChooseAsync(
            host,
            "战斗加速器",
            $"当前全局战斗速度：{(current <= 1 ? "1x 常速" : $"{current}x 加速")}（战斗内也可随时点击右上角加速按钮或按 S 键循环切档）：",
            options,
            cancellationToken);
        if (idx < BattleSpeedPresetTiers.Length)
        {
            var picked = BattleSpeedPresetTiers[idx];
            appHost?.SetBattleSpeedMultiplier(picked);
            _session.Events.Publish(new ToastRequestedEvent(
                picked <= 1 ? "战斗加速已设为常速 1x。" : $"战斗加速已设定为 {picked}x！",
                ToastTone.Important,
                SuccessEffectId));
        }

        return StoryCommandResult.None;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------
    private async ValueTask<CharacterInstance?> ResolveOrSelectPartyMemberAsync(
        IRuntimeHost host,
        string characterId,
        string prompt,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(characterId) && State.Party.TryGetMember(characterId, out var explicitRole))
        {
            return explicitRole;
        }

        var members = State.Party.Members;
        if (members.Count == 0) return null;
        if (members.Count == 1) return members[0];

        var opts = members.Select(m => $"【{m.Name}】（Lv.{m.Level}）").Append("取消").ToArray();
        var idx = await ChooseAsync(host, "主角", prompt, opts, cancellationToken);
        return idx == members.Count ? null : members[idx];
    }

    private async ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
        IRuntimeHost host,
        string prompt,
        IReadOnlyList<InventoryEntry> candidates,
        CancellationToken cancellationToken)
    {
        if (host is IApplicationRuntimeHost appHost)
        {
            var picked = await appHost.SelectRefinementEquipmentAsync(candidates, cancellationToken);
            if (picked is not null && candidates.Contains(picked))
            {
                return picked;
            }
            return null;
        }

        var opts = candidates.Select(e =>
        {
            var groupCount = GetAffixGroupCount(e);
            return $"【{e.Definition.Name}】（Lv.{e.Definition.Level}，词条{groupCount}条）";
        }).Append("放弃").ToArray();
        var idx = await ChooseAsync(host, "主角", prompt, opts, cancellationToken);
        return idx == candidates.Count ? null : candidates[idx];
    }

    private InventoryEntry ApplyAffixesToEntry(InventoryEntry entry, EquipmentDefinition eqDef, IReadOnlyList<AffixDefinition> affixes)
    {
        if (entry is EquipmentInstanceInventoryEntry equipmentEntry)
        {
            equipmentEntry.Equipment.ReplaceExtraAffixes(affixes);
            if (!equipmentEntry.Equipment.HasInstanceLevelDifferences)
            {
                State.Inventory.RemoveEquipmentInstance(equipmentEntry.Equipment.Id);
                return State.Inventory.AddItem(eqDef, 1);
            }

            return equipmentEntry;
        }

        if (affixes.Count == 0)
        {
            return entry;
        }

        var instance = State.EquipmentInstanceFactory.Create(eqDef, affixes);
        State.Inventory.RemoveItem(eqDef, 1);
        return State.Inventory.AddEquipmentInstance(instance);
    }

    private bool HasMatchingDirectedAffix(InventoryEntry entry, string kind)
    {
        if (entry is not EquipmentInstanceInventoryEntry inst) return false;
        return EquipmentAffixGroups.Group(inst.Equipment.ExtraAffixes)
            .Any(g => MatchesDirectedGroup(g.Affixes, kind));
    }

    private bool MatchesDirectedGroup(IReadOnlyList<AffixDefinition> group, string kind) =>
        kind switch
        {
            "legend" => group.Any(static a => a is LegendSkillChanceModifierAffix) ||
                        group.Any(a => a is SkillBonusModifierAffix s && Repo.GetLegendSkills().Any(l => l.Id == s.SkillId)),
            "internal" => group.Any(a => a is SkillBonusModifierAffix s && Repo.TryGetInternalSkill(s.SkillId, out _)),
            _ => group.Any(a => a is SkillBonusModifierAffix s && Repo.TryGetExternalSkill(s.SkillId, out _)),
        };

    private int GetInventoryItemCount(string itemId) =>
        State.Inventory.Entries
            .Where(e => string.Equals(e.Definition.Id, itemId, StringComparison.Ordinal))
            .Sum(static e => e is StackInventoryEntry s ? s.Quantity : 1);

    private static int GetAffixGroupCount(InventoryEntry entry) =>
        entry is EquipmentInstanceInventoryEntry inst
            ? EquipmentAffixGroups.Count(inst.Equipment.ExtraAffixes)
            : 0;

    private static bool IsWanqianEquipmentSlot(EquipmentSlotType slotType) =>
        slotType is EquipmentSlotType.Weapon or EquipmentSlotType.Armor or EquipmentSlotType.Accessory;

    private static async ValueTask<int> ChooseAsync(
        IRuntimeHost host,
        string speaker,
        string prompt,
        IReadOnlyList<string> options,
        CancellationToken cancellationToken)
    {
        var index = await host.ChooseOptionAsync(
            new ChoiceContext(
                speaker,
                prompt,
                options.Select((option, optionIndex) => new ChoiceOptionView(optionIndex, option)).ToArray()),
            cancellationToken);
        if (index < 0 || index >= options.Count)
        {
            throw new InvalidOperationException($"Choice selection index {index} is out of range for {options.Count} options.");
        }
        return index;
    }
}
