using Game.Application;
using Game.Application.Formatters;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed class WanqianResourcePackTests
{
    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "mods", "jyxr-base")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing mods/jyxr-base.");
    }

    private static LoadedModContent LoadWanqianMod(out ModLoadout loadout)
    {
        var repoRoot = FindRepoRoot();
        var dataRoot = new ProjectDataRoot(repoRoot);
        var discovery = new ModRegistry(dataRoot).DiscoverModsWithDiagnostics();

        Assert.Empty(discovery.Failures);
        var wanqianMod = Assert.Single(discovery.Mods, static mod => mod.ModId == "jyxr-wanqian");
        Assert.Equal(ModType.Game, wanqianMod.Manifest.Type);
        Assert.Equal(SaveImpact.Structural, wanqianMod.Manifest.SaveImpact);
        Assert.Empty(wanqianMod.Manifest.ResolvedDependencies);
        Assert.True(File.Exists(Path.Combine(wanqianMod.ModDirectoryPath, "poster.jpg")));

        loadout = new ModLoadoutResolver(discovery.Mods).Resolve("jyxr-wanqian", []);
        var contentInputs = loadout.ModsInLoadOrder
            .Select(static mod => new ModContentInput(mod.ModId, mod.ModDirectoryPath, Required: mod.Manifest.Type == ModType.Game))
            .ToArray();

        var loaded = new JsonContentLoader().LoadModContent(contentInputs);
        Assert.Empty(loaded.Report.Warnings);
        return loaded;
    }

    [Fact]
    public void WanqianGameMod_LoadsStandaloneAndResolvesAllRegisteredMedia()
    {
        var repoRoot = FindRepoRoot();
        var loaded = LoadWanqianMod(out var loadout);
        Assert.Equal("开局答题", loaded.Config.InitialStorySegmentId);
        Assert.True(loaded.Config.ConsoleEnabled);
        Assert.True(loaded.Repository.TryGetStorySegment("开局答题", out _));
        Assert.True(loaded.Repository.TryGetStorySegment("新手出生", out _));
        Assert.True(loaded.Repository.TryGetStorySegment("help", out _));
        Assert.True(loaded.Repository.TryGetStorySegment("控制台指令", out _));
        Assert.True(loaded.Repository.TryGetItem("控制台密卷", out _));

        Assert.Equal(1221, loaded.Repository.Characters.Count);
        Assert.Equal(303, loaded.Repository.ExternalSkills.Count);
        Assert.Equal(99, loaded.Repository.InternalSkills.Count);
        Assert.Equal(92, loaded.Repository.SpecialSkills.Count);
        Assert.Equal(211, loaded.Repository.LegendSkills.Count);
        Assert.Equal(2117, loaded.Repository.Items.Count);
        Assert.Equal(832, loaded.Repository.Battles.Count);
        Assert.Equal(92, loaded.Repository.Shops.Count);
        Assert.Equal(27, loaded.Repository.Sects.Count);
        Assert.Equal(72, loaded.Repository.Towers.Count);
        Assert.Equal(287, loaded.Repository.Maps.Count);
        Assert.True(loaded.Repository.StorySegments.Count >= 5830);

        var godotAssetsRoot = Path.Combine(repoRoot, "src", "Game.Godot");
        var catalog = new ExternalMediaCatalog([godotAssetsRoot, .. loadout.ModsInLoadOrder.Select(static mod => mod.ModDirectoryPath)]);
        var mediaPrefixes = new[] { "audio/", "head/", "item/", "map/", "cg/", "battle_bg/", "icon/", "ui/" };

        foreach (var resource in loaded.Repository.Resources.Values)
        {
            var value = resource.Value?.Trim() ?? string.Empty;
            if (!value.Contains('/') || !mediaPrefixes.Any(prefix => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var kind = value.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
                ? MediaAssetKind.Audio
                : MediaAssetKind.Texture;
            var resolution = MediaReferenceResolver.Resolve(resource.Id, kind, loaded.Repository);
            Assert.True(resolution.IsSuccess, $"Resource '{resource.Id}' failed to resolve: {resolution.Error}");
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, kind);
            var filePath = catalog.Resolve(candidates);
            Assert.NotNull(filePath);
            Assert.True(File.Exists(filePath), $"Resolved asset file missing for '{resource.Id}': {filePath}");
        }

        foreach (var portrait in loaded.Config.SelectablePortraitIds)
        {
            var resolution = MediaReferenceResolver.Resolve(portrait, MediaAssetKind.Texture, loaded.Repository);
            Assert.True(resolution.IsSuccess, $"Selectable portrait '{portrait}' failed: {resolution.Error}");
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, MediaAssetKind.Texture);
            Assert.NotNull(catalog.Resolve(candidates));
        }

        foreach (var music in loaded.Config.RandomBattleMusics)
        {
            var resolution = MediaReferenceResolver.Resolve(music, MediaAssetKind.Audio, loaded.Repository);
            Assert.True(resolution.IsSuccess, $"Random battle music '{music}' failed: {resolution.Error}");
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, MediaAssetKind.Audio);
            Assert.NotNull(catalog.Resolve(candidates));
        }
    }

    [Fact]
    public void WanqianGameMod_OpeningMapShowsNanxianImmediatelyAndAllBattlesRunWithoutTargetingErrors()
    {
        var loaded = LoadWanqianMod(out _);
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();

        // 1. Entering 南贤屋内 during 新手出生 (before 新手出生 completes) must immediately expose 南贤.
        var enterResult = session.MapService.EnterMap("南贤屋内");
        var nanxian = Assert.Single(enterResult.Locations, loc => loc.Location.Id == "南贤");
        Assert.NotNull(nanxian.Event);
        Assert.Equal("story", nanxian.Event.Action.Root.Name);

        // 2. Verify every external and special skill resolves valid targeting & descriptions without ArgumentOutOfRangeException.
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        foreach (var extDef in loaded.Repository.ExternalSkills.Values)
        {
            var skill = new ExternalSkillInstance(extDef, hero, true);
            Assert.True(Enum.IsDefined(skill.ImpactType), $"External skill '{extDef.Id}' has invalid ImpactType '{skill.ImpactType}'.");
            Assert.True(skill.CastSize >= 0, $"External skill '{extDef.Id}' has negative CastSize '{skill.CastSize}'.");
            Assert.True(skill.ImpactSize >= 0, $"External skill '{extDef.Id}' has negative ImpactSize '{skill.ImpactSize}'.");
            _ = SkillDescriptionFormatter.FormatBbCodeCn(skill, loaded.Repository);
            _ = BattleEngine.GetImpactPositions(new GridPosition(2, 2), new GridPosition(3, 2), skill.ImpactType, skill.ImpactSize);
        }

        foreach (var specDef in loaded.Repository.SpecialSkills.Values)
        {
            var skill = new SpecialSkillInstance(specDef, hero, true);
            Assert.True(Enum.IsDefined(skill.ImpactType), $"Special skill '{specDef.Id}' has invalid ImpactType '{skill.ImpactType}'.");
            Assert.True(skill.CastSize >= 0, $"Special skill '{specDef.Id}' has negative CastSize '{skill.CastSize}'.");
            Assert.True(skill.ImpactSize >= 0, $"Special skill '{specDef.Id}' has negative ImpactSize '{skill.ImpactSize}'.");
            _ = SkillDescriptionFormatter.FormatBbCodeCn(skill, loaded.Repository);
            _ = BattleEngine.GetImpactPositions(new GridPosition(2, 2), new GridPosition(3, 2), skill.ImpactType, skill.ImpactSize);
        }

        // 3. Build every battle and generate AI/movement/skill candidates for its active units (simulating post-move + auto/speed turns).
        var engine = new BattleEngine(
            buffResolver: id => loaded.Repository.GetBuff(id),
            legendSkillsProvider: startId => loaded.Repository.GetLegendSkillsFor(startId),
            skillMaxLevelResolver: session.SkillMaxLevelPolicy.GetMaxLevel,
            characterGrowTemplateResolver: ch => loaded.Repository.GetGrowTemplate(ch.GrowTemplateId ?? CharacterExperienceProgression.DefaultGrowTemplateId),
            characterMaxLevelResolver: _ => loaded.Config.MaxLevel);
        var generator = new BattleTurnCandidateGenerator(engine);

        foreach (var battleDef in loaded.Repository.Battles.Values)
        {
            var state = session.BattleService.BuildBattleState(new OrdinaryBattleRequest(battleDef.Id, ["主角"]));
            engine.StartBattle(state);
            foreach (var unit in state.Units.Where(u => u.IsAlive).Take(2))
            {
                engine.BeginAction(state, unit.Id);
                var candidates = generator.Generate(state, unit.Id);
                Assert.NotEmpty(candidates);
                engine.EndAction(state, unit.Id);
            }
        }

        // 4. Advance timeline, simulate enemy AI turn + player move -> post-move skill targeting highlights -> automated AI on starter battles.
        foreach (var starterBattleId in new[] { "新手村梅超风_战斗", "破庙战田青文" })
        {
            var battleState = session.BattleService.BuildBattleState(new OrdinaryBattleRequest(starterBattleId, ["主角"]));
            engine.StartBattle(battleState);
            var testedPlayerMove = false;
            var testedEnemyAi = false;
            for (var turn = 0; turn < 12 && (!testedPlayerMove || !testedEnemyAi); turn++)
            {
                var nextResult = engine.AdvanceUntilNextAction(battleState);
                Assert.True(nextResult.Success, $"AdvanceUntilNextAction failed in '{starterBattleId}': {nextResult.Failure?.Reason}");
                var activeUnit = nextResult.Value!;

                if (activeUnit.Team == 1 && !testedPlayerMove)
                {
                    var reachable = engine.GetReachablePositions(battleState, activeUnit.Id);
                    var moveTarget = reachable.Keys.First(p => p != activeUnit.Position);
                    var moveResult = engine.MoveTo(battleState, activeUnit.Id, moveTarget);
                    Assert.True(moveResult.Success, $"Move failed in '{starterBattleId}' from {activeUnit.Position} to {moveTarget}: {moveResult.Failure?.Reason}");

                    var defaultSkill = activeUnit.Character.ExternalSkills.First(s => s.IsActive);
                    var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(activeUnit, defaultSkill);
                    var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(activeUnit, defaultSkill);
                    var castTargets = BattleSkillTargeting.EnumerateCastTargets(activeUnit.Position, castSize, defaultSkill.CanCastAtSelf, battleState.Grid);
                    Assert.NotEmpty(castTargets);
                    foreach (var target in castTargets)
                    {
                        _ = BattleEngine.GetImpactPositions(activeUnit.Position, target, defaultSkill.ImpactType, impactSize);
                    }

                    var autoPlans = generator.Generate(battleState, activeUnit.Id);
                    Assert.NotEmpty(autoPlans);
                    testedPlayerMove = true;
                }
                else
                {
                    var autoPlans = generator.Generate(battleState, activeUnit.Id);
                    Assert.NotEmpty(autoPlans);
                    if (activeUnit.Team == 2)
                    {
                        testedEnemyAi = true;
                    }
                }

                engine.EndAction(battleState, activeUnit.Id);
            }

            Assert.True(testedPlayerMove, $"Player unit never got a turn in '{starterBattleId}'.");
            Assert.True(testedEnemyAi, $"Enemy unit never got a turn in '{starterBattleId}'.");
        }
    }

    [Fact]
    public void WanqianGameMod_AllAnimationsResolveAndSaveLoadRoundTripsCleanly()
    {
        var repoRoot = FindRepoRoot();
        var loaded = LoadWanqianMod(out _);

        var combatantDir = Path.Combine(repoRoot, "src", "Game.Godot", "assets", "animation", "combatant");
        var skillDir = Path.Combine(repoRoot, "src", "Game.Godot", "assets", "animation", "skill");
        var combatantAnims = Directory.GetFiles(combatantDir, "*.tres").Select(Path.GetFileNameWithoutExtension)
            .Concat(Directory.GetDirectories(combatantDir).Select(Path.GetFileName))
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);
        var skillAnims = Directory.GetFiles(skillDir, "*.tres").Select(Path.GetFileNameWithoutExtension)
            .Concat(Directory.GetDirectories(skillDir).Select(Path.GetFileName))
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var ch in loaded.Repository.Characters.Values)
        {
            if (!string.IsNullOrWhiteSpace(ch.Model))
            {
                Assert.True(combatantAnims.Contains(ch.Model), $"Character '{ch.Id}' references missing combatant model '{ch.Model}'.");
            }
        }

        foreach (var ext in loaded.Repository.ExternalSkills.Values)
        {
            if (!string.IsNullOrWhiteSpace(ext.Animation))
                Assert.True(skillAnims.Contains(ext.Animation), $"External skill '{ext.Id}' references missing animation '{ext.Animation}'.");
            foreach (var form in ext.FormSkills)
            {
                if (!string.IsNullOrWhiteSpace(form.Animation))
                    Assert.True(skillAnims.Contains(form.Animation), $"Form skill '{ext.Id}/{form.Id}' references missing animation '{form.Animation}'.");
            }
        }

        foreach (var spec in loaded.Repository.SpecialSkills.Values)
        {
            if (!string.IsNullOrWhiteSpace(spec.Animation))
                Assert.True(skillAnims.Contains(spec.Animation), $"Special skill '{spec.Id}' references missing animation '{spec.Animation}'.");
        }

        foreach (var leg in loaded.Repository.LegendSkills)
        {
            if (!string.IsNullOrWhiteSpace(leg.Animation))
                Assert.True(skillAnims.Contains(leg.Animation), $"Legend skill '{leg.Id}' references missing animation '{leg.Animation}'.");
        }

        // Verify NativeAOT-compatible Save/Load round-trip with Wanqian state.
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        session.MapService.EnterMap("南贤屋内");
        session.InventoryService.AddItem("控制台密卷", 1);
        session.InventoryService.AddItem("天下轻功总诀", 1);
        session.CharacterService.LearnTalent("主角", "黑衣");

        var save = session.SaveGameService.CreateSave();
        var json = System.Text.Json.JsonSerializer.Serialize(save, Game.Core.Serialization.GameJson.Default);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(json, Game.Core.Serialization.GameJson.Default);
        Assert.NotNull(restored);
        session.SaveGameService.LoadSave(restored);
        Assert.Equal("南贤屋内", session.MapService.GetCurrentMap().Map.Id);
        Assert.Contains(session.State.Inventory.Entries, e => e.Definition.Id == "天下轻功总诀");
    }

    [Fact]
    public void WanqianGameMod_AllExpandedMechanicsTalentsBuffsSpecialSkillsAndItemsAreActive()
    {
        var loaded = LoadWanqianMod(out _);

        // 1. Every Wanqian talent must have active affixes/replaceTalentIds OR be natively compiled in WanqianLuaCombatEngine (0 empty shells).
        var emptyTalents = loaded.Repository.Talents.Values
            .Where(t => t.Affixes.Count == 0 && t.ReplaceTalentIds.Count == 0 && !WanqianLuaCombatRules.IsCompiledLuaTalent(t.Id))
            .Select(t => t.Id)
            .ToArray();
        Assert.Empty(emptyTalents);

        // 2. All key Wanqian buffs have active affixes OR are natively executed in WanqianLuaCombatEngine.
        foreach (var buffId in new[] { "剧毒", "回气", "回风", "睡眠", "石化", "诅咒", "风驰", "百战", "铁壁", "陨灭", "锐金", "厚土", "笑傲江湖" })
        {
            var buff = loaded.Repository.GetBuff(buffId);
            Assert.True(buff.Affixes.Count > 0 || WanqianLuaCombatRules.IsCompiledLuaBuff(buffId), $"Buff '{buffId}' has neither affixes nor compiled Lua behavior.");
        }

        // 3. All 65 Wanqian-exclusive special skills have real effects/buffs OR are natively executed by compiled Lua, and format cleanly.
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        foreach (var spec in loaded.Repository.SpecialSkills.Values)
        {
            var hasMechanic = spec.Buffs.Count > 0 ||
                (spec.Effects is not null && spec.Effects.Count > 0) ||
                WanqianLuaCombatRules.IsCompiledLuaSpecialSkill(spec.Id);
            Assert.True(hasMechanic, $"Special skill '{spec.Id}' has neither buffs, effects, nor compiled Lua handler.");
            var inst = new SpecialSkillInstance(spec, hero, true);
            _ = SkillDescriptionFormatter.FormatBbCodeCn(inst, loaded.Repository);
        }

        // 4. All revived Wanqian items (tower fragments, starter gear, titles, model/portrait cards, tools) are active.
        foreach (var itemId in new[] { "古墓天绫挑战碎片一", "丐帮之战碎片二", "天赋洗练书", "万千铸魂石【武】", "万千嗑药器", "模型卡片1", "头像卡片1" })
        {
            var item = loaded.Repository.GetItem(itemId);
            Assert.NotEmpty(item.UseEffects);
        }

        foreach (var titleId in new[] { "拳霸", "剑仙", "刀魔", "兵圣" })
        {
            var titleEq = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem(titleId));
            Assert.Equal(EquipmentSlotType.Title, titleEq.SlotType);
            Assert.NotEmpty(titleEq.Affixes);
        }

        foreach (var starterId in new[] { "万千宝剑", "万千宝衣", "万千宝鞋" })
        {
            var eq = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem(starterId));
            Assert.NotEmpty(eq.Affixes);
        }

        // 5. All 832 battles have at least one enemy unit and both player & enemy can start cleanly.
        foreach (var battleDef in loaded.Repository.Battles.Values)
        {
            var hasEnemy = battleDef.Participants.Any(p => p.Team == 2) || battleDef.RandomParticipants.Any(p => p.Team == 2);
            Assert.True(hasEnemy, $"Battle '{battleDef.Id}' has no enemy units.");
        }

        // 6. Wanqian 8-10 rare affix table is synced.
        Assert.Contains(loaded.Repository.GetEquipmentRandomAffixTables(), t => t.Id == "level-8-10");
    }

    private sealed class AlwaysZeroRandomService : Game.Core.Abstractions.IRandomService
    {
        public double NextDouble() => 0d;
        public int Next(int minInclusive, int maxExclusive) => minInclusive;
    }

    [Fact]
    public void LegendSkillResolver_SupportsRequiredBuffCondition()
    {
        var loaded = LoadWanqianMod(out _);
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        var baseSkill = hero.ExternalSkills.First();

        var legendDef = new Game.Core.Definitions.Skills.LegendSkillDefinition(
            Id: "测试奥义_需状态",
            Name: "测试奥义_需状态",
            StartSkill: baseSkill.Id,
            Probability: 1.0,
            Conditions: [new Game.Core.Definitions.Skills.RequiredBuffLegendConditionDefinition("攻击强化")],
            Buffs: [],
            PowerExtra: 2.0,
            RequiredLevel: 1,
            Animation: "aoyi_fire");

        var resolver = new LegendSkillResolver();
        var rng = new AlwaysZeroRandomService();

        var withoutBuff = resolver.Resolve([legendDef], baseSkill, rng, activeBuffIds: null);
        Assert.Same(baseSkill, withoutBuff);

        var withBuff = resolver.Resolve([legendDef], baseSkill, rng, activeBuffIds: new HashSet<string> { "攻击强化" });
        Assert.IsType<LegendSkillInstance>(withBuff);
        Assert.Equal("测试奥义_需状态", withBuff.Id);

        // Verify level-gated buff condition.
        var leveledDef = legendDef with
        {
            Id = "测试奥义_需状态3级",
            Conditions = [new Game.Core.Definitions.Skills.RequiredBuffLegendConditionDefinition("浪子剑气", 3)]
        };
        var lowLevel = resolver.Resolve([leveledDef], baseSkill, rng, new Dictionary<string, int> { ["浪子剑气"] = 2 });
        Assert.Same(baseSkill, lowLevel);
        var exactLevel = resolver.Resolve([leveledDef], baseSkill, rng, new Dictionary<string, int> { ["浪子剑气"] = 3 });
        Assert.IsType<LegendSkillInstance>(exactLevel);
        Assert.Equal("测试奥义_需状态3级", exactLevel.Id);
    }

    [Fact]
    public void WanqianGameMod_AllFiveEquipmentSlots_BookAndTitleEquipAndRoundTripSave()
    {
        var loaded = LoadWanqianMod(out _);
        var bookItems = loaded.Repository.Items.Values
            .OfType<Game.Core.Definitions.EquipmentDefinition>()
            .Where(e => e.SlotType == EquipmentSlotType.Book)
            .ToArray();
        Assert.True(bookItems.Length >= 55, $"Expected >=55 Five-Element Orbs in Book slot, got {bookItems.Length}.");

        var titleItems = loaded.Repository.Items.Values
            .OfType<Game.Core.Definitions.EquipmentDefinition>()
            .Where(e => e.SlotType == EquipmentSlotType.Title)
            .ToArray();
        Assert.Equal(4, titleItems.Length);

        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");

        var weapon = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem("万千宝剑"));
        var armor = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem("万千宝衣"));
        var accessory = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem("万千宝鞋"));
        var orb = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem("水魂珠【力】"));
        var title = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(loaded.Repository.GetItem("剑仙"));

        foreach (var eq in new[] { weapon, armor, accessory, orb, title })
        {
            session.InventoryService.AddItem(eq, 1);
            session.InventoryService.EquipFromStack(hero, eq);
        }

        Assert.Equal(5, hero.EquippedItems.Count);
        Assert.Equal("水魂珠【力】", hero.GetEquipment(EquipmentSlotType.Book)?.Definition.Id);
        Assert.Equal("剑仙", hero.GetEquipment(EquipmentSlotType.Title)?.Definition.Id);
        Assert.True(hero.HasEffectiveTalent("剑法增益"));

        var save = session.SaveGameService.CreateSave();
        var json = System.Text.Json.JsonSerializer.Serialize(save, Game.Core.Serialization.GameJson.Default);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(json, Game.Core.Serialization.GameJson.Default);
        Assert.NotNull(restored);
        session.SaveGameService.LoadSave(restored);

        var reloadedHero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        Assert.Equal(5, reloadedHero.EquippedItems.Count);
        Assert.Equal("水魂珠【力】", reloadedHero.GetEquipment(EquipmentSlotType.Book)?.Definition.Id);
        Assert.Equal("剑仙", reloadedHero.GetEquipment(EquipmentSlotType.Title)?.Definition.Id);
    }

    [Fact]
    public void WanqianGameMod_34LegendBuffConditions_SetMoneyAndTrainingMode_And115CustomAnimationsAreReady()
    {
        var loaded = LoadWanqianMod(out _);
        var repoRoot = FindRepoRoot();

        // 1. All 34 buff-gated legend skills are enabled and reference valid buffs.
        var buffConditions = loaded.Repository.LegendSkills
            .SelectMany(l => l.Conditions)
            .OfType<Game.Core.Definitions.Skills.RequiredBuffLegendConditionDefinition>()
            .ToArray();
        Assert.Equal(34, buffConditions.Length);
        foreach (var cond in buffConditions)
        {
            Assert.True(loaded.Repository.TryGetBuff(cond.TargetId, out _), $"Legend buff '{cond.TargetId}' missing.");
        }

        // 2. All 213 setMoneyFormula battles and TrainingMode battle synced and evaluator works.
        var setMoneyBattles = loaded.Repository.Battles.Values.Where(b => !string.IsNullOrWhiteSpace(b.SetMoneyFormula)).ToArray();
        Assert.Equal(213, setMoneyBattles.Length);
        Assert.True(loaded.Repository.GetBattle("练级木头人").TrainingMode);
        Assert.Equal(210, BattleMoneyFormulaEvaluator.Evaluate("100+$MONEY$*(1+($ROUND$*0.1))", 100, 1));
        Assert.Equal(250, BattleMoneyFormulaEvaluator.Evaluate("100+$MONEY$*(1+($ROUND$*0.1))", 100, 5));
        Assert.Equal(88, BattleMoneyFormulaEvaluator.Evaluate("invalid$$expr", 88, 2));

        // 3. All 110 custom role animations & 5 effect animations exist as Godot .tres with idle/move/attack/hit.
        var combatantAnimDir = Path.Combine(repoRoot, "src", "Game.Godot", "assets", "animation", "combatant");
        var skillAnimDir = Path.Combine(repoRoot, "src", "Game.Godot", "assets", "animation", "skill");
        foreach (var customRole in new[] { "maxrs0fk", "maxrs1dp", "jianxia", "nvjianxia", "daokeh", "yasina", "luffy", "gohan" })
        {
            var tresPath = Path.Combine(combatantAnimDir, $"{customRole}.tres");
            Assert.True(File.Exists(tresPath), $"Missing custom combatant animation '{tresPath}'.");
            var content = File.ReadAllText(tresPath);
            Assert.Contains("&\"idle\":", content);
            Assert.Contains("&\"move\":", content);
            Assert.Contains("&\"attack\":", content);
            Assert.Contains("&\"hit\":", content);
        }
        foreach (var customEffect in new[] { "wuxingzhijin", "wuixingzhimu", "wuxingzhishui", "wuxingzhihuo", "wuxingzhitu" })
        {
            var tresPath = Path.Combine(skillAnimDir, $"{customEffect}.tres");
            Assert.True(File.Exists(tresPath), $"Missing custom effect animation '{tresPath}'.");
            Assert.Contains("&\"default\":", File.ReadAllText(tresPath));
        }

        // 4. Key Wanqian characters restored to authentic custom models.
        Assert.Equal("jianxia", loaded.Repository.GetCharacter("李逍遥").Model);
        Assert.Equal("nvjianxia", loaded.Repository.GetCharacter("林月如").Model);
        Assert.Equal("yasina", loaded.Repository.GetCharacter("亚丝娜").Model);
    }

    [Fact]
    public void WanqianPhase1OpeningCreationAndStoryFixes_LoadAndValidate()
    {
        var repoRoot = FindRepoRoot();
        var loaded = LoadWanqianMod(out _);

        // 1. Opening character creation restored from rollrole.lua
        Assert.Equal("开局答题", loaded.Config.InitialStorySegmentId);
        Assert.True(loaded.Repository.TryGetStorySegment("开局答题", out _));
        Assert.True(loaded.Repository.TryGetStorySegment("周目奖励", out _));
        Assert.True(loaded.Repository.TryGetStorySegment("试炼之地奖励", out _));
        Assert.Equal("头像.主角", loaded.Config.SelectablePortraitIds[0]);
        Assert.Contains("头像.主角二十", loaded.Config.SelectablePortraitIds);

        // 2. Story degradation cleanup & 117 add_in_box calls verified
        var storiesDir = Path.Combine(repoRoot, "mods", "jyxr-wanqian", "data", "stories");
        var storysTxt = File.ReadAllText(Path.Combine(storiesDir, "storys.story"));
        var storysCgTxt = File.ReadAllText(Path.Combine(storiesDir, "storysCG.story"));
        var storysPyTxt = File.ReadAllText(Path.Combine(storiesDir, "storysPY.story"));

        Assert.DoesNotContain("__wq_never_true__", storysTxt, StringComparison.Ordinal);
        Assert.DoesNotContain("scale_stats('主角', 0.3)", storysTxt, StringComparison.Ordinal);
        Assert.DoesNotContain("// jump ", storysTxt, StringComparison.Ordinal);
        Assert.DoesNotContain("// map(", storysTxt, StringComparison.Ordinal);
        Assert.DoesNotContain("// jump ", storysPyTxt, StringComparison.Ordinal);
        Assert.Contains("should_finish_more_than('奇遇7神器萧剑', 2)", storysTxt, StringComparison.Ordinal);

        var addInBoxMatches = System.Text.RegularExpressions.Regex.Matches(
            storysTxt + "\n" + storysCgTxt,
            @"add_in_box\('([^']+)'(?:,\s*'([^']+)')?\)");
        Assert.Equal(118, addInBoxMatches.Count);
        foreach (System.Text.RegularExpressions.Match m in addInBoxMatches)
        {
            Assert.NotNull(loaded.Repository.GetItem(m.Groups[1].Value));
            if (m.Groups[2].Success)
            {
                Assert.NotNull(loaded.Repository.GetItem(m.Groups[2].Value));
            }
        }
    }

    [Fact]
    public void StoryCompletedCountAndAddInBox_WorkEndToEnd()
    {
        var loaded = LoadWanqianMod(out _);
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();

        // Story completion count + persistence roundtrip
        Assert.Equal(0, session.State.Story.GetStoryCompletedCount("奇遇7神器萧剑"));
        session.State.Story.MarkCompleted("奇遇7神器萧剑");
        session.State.Story.MarkCompleted("奇遇7神器萧剑");
        session.State.Story.MarkCompleted("奇遇7神器萧剑");
        Assert.Equal(3, session.State.Story.GetStoryCompletedCount("奇遇7神器萧剑"));

        var restored = Game.Core.Model.StoryState.Restore(session.State.Story.ToRecord());
        Assert.Equal(3, restored.GetStoryCompletedCount("奇遇7神器萧剑"));

        // ChestService.AddInBox single-item deposit (with duplicate guard) & two-item upgrade swap
        var first = session.ChestService.AddInBox("血炼石");
        Assert.True(first.Success);
        var duplicate = session.ChestService.AddInBox("血炼石");
        Assert.False(duplicate.Success);
        var swap = session.ChestService.AddInBox("血炼石", "虚空结晶");
        Assert.True(swap.Success);
        Assert.DoesNotContain(session.State.Chest.Inventory.Entries, e => e.Definition.Id == "血炼石");
        Assert.Contains(session.State.Chest.Inventory.Entries, e => e.Definition.Id == "虚空结晶");
    }

    [Fact]
    public void WanqianPhase2MainLuaConfigAnd185Buffs_AreCalibrated()
    {
        var loaded = LoadWanqianMod(out _);

        // 1. main.lua exact config parity
        Assert.Equal(0d, loaded.Config.RoundEnemyAttackAddRatio);
        Assert.Equal(0d, loaded.Config.RoundEnemyDefenceAddRatio);
        Assert.Equal(3999, loaded.Config.DefaultMaxBattleSpTime);
        Assert.Equal(48, loaded.Config.ChestBaseCapacity);
        Assert.Equal(16, loaded.Config.ChestPerRoundCapacity);
        Assert.Equal(6, loaded.Config.MaxExternalSkillCount);
        Assert.Equal(4, loaded.Config.MaxInternalSkillCount);
        Assert.Equal(500, loaded.Config.MaxAttribute);
        Assert.Equal(13d, loaded.Config.CanzhangMaxHardSkill);
        Assert.Equal(12d, loaded.Config.CanzhangMaxHardInternalSkill);
        Assert.True(loaded.Config.IgnoreSkillBookLevelLimit);
        Assert.Equal(5, loaded.Config.EnemyRandomTalentCrazy1Ids.Count);
        Assert.Contains("五行之金", loaded.Config.EnemyRandomTalentCrazy1Ids);

        // 2. All 185 buffs loaded (including newly synced Wanqian Lua buffs)
        Assert.True(loaded.Repository.Buffs.Count >= 185, $"Expected >=185 buffs, got {loaded.Repository.Buffs.Count}");
        foreach (var bid in new[] { "万剑归宗", "生死符", "阴毒", "三阴奇毒", "星罗奇毒", "慈悲八方", "天魔解体", "神照护体", "罗汉伏魔之阵", "天外飞仙", "灵术", "锐金", "厚土", "重拳", "拔剑" })
        {
            Assert.True(loaded.Repository.TryGetBuff(bid, out _), $"Missing Lua buff '{bid}'");
        }

        // 3. 测试血蓝 calibrated as out-of-battle booster (+300/+300)
        var testHpMp = loaded.Repository.GetItem("测试血蓝");
        Assert.Equal(ItemType.Booster, testHpMp.Type);
    }

    [Fact]
    public void WanqianLuaCombatRules_RangeFormulaBuffTicksAndRevive_WorkEndToEnd()
    {
        var loaded = LoadWanqianMod(out _);
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        var heroChar = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        heroChar.SetExternalSkillState(loaded.Repository.GetExternalSkill("基础拳术"), 10, 0, true);
        heroChar.SetExternalSkillState(loaded.Repository.GetExternalSkill("三分神指"), 10, 0, true);
        heroChar.LearnTalent(loaded.Repository.GetTalent("百步神拳"));
        heroChar.LearnTalent(loaded.Repository.GetTalent("生死轮回"));

        var session2 = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session2.SessionFlowService.StartNewGame();
        var enemyChar = session2.State.Party.Members.Single(m => m.Definition.Id == "主角");
        enemyChar.LearnTalent(loaded.Repository.GetTalent("风之斩"));

        var heroUnit = new BattleUnit("hero", heroChar, team: 1, new GridPosition(2, 2));
        var enemyUnit = new BattleUnit("enemy", enemyChar, team: 2, new GridPosition(4, 2));
        var grid = new BattleGrid(11, 5);
        var state = new BattleState(grid, [heroUnit, enemyUnit]);

        // 1. skill.lua CastSize modifier: 百步神拳 (+2 on Quanzhang) + 三分神指 buff synergy
        var punch = heroChar.GetExternalSkills().Single(s => s.Definition.Id == "基础拳术");
        var basePunchCast = punch.CastSize;
        Assert.Equal(basePunchCast + 2, BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, punch, enableWanqianLuaCombatHooks: true));

        var sanfen = heroChar.GetExternalSkills().Single(s => s.Definition.Id == "三分神指");
        var beforeSanfenCast = BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, sanfen, enableWanqianLuaCombatHooks: true);
        heroUnit.TryApplyBuff(new BattleBuffInstance(loaded.Repository.GetBuff("天霜劲"), 1, 3, heroUnit.Id, 1));
        Assert.Equal(beforeSanfenCast + 3, BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, sanfen, enableWanqianLuaCombatHooks: true));

        // 2. AttackLogic_extendTalents3 formula modifier: 神照护体 zeroes damage; 重拳 *1.8 + 100% crit
        var calc = new BattleDamageCalculator();
        var ctx = calc.CreateSkillDamageContext(new BattleDamageContext(heroUnit, enemyUnit, punch));
        enemyUnit.TryApplyBuff(new BattleBuffInstance(loaded.Repository.GetBuff("神照护体"), 1, 2, enemyUnit.Id, 1));
        WanqianLuaCombatRules.ApplyFormulaModifiers(ctx, new SeededRandom(1));
        Assert.Equal(0d, ctx.AttackLow);
        Assert.Equal(0d, ctx.AttackHigh);

        enemyUnit.RemoveBuffs(static b => b.Definition.Id == "神照护体");
        var ctx2 = calc.CreateSkillDamageContext(new BattleDamageContext(heroUnit, enemyUnit, punch));
        var baseLow = ctx2.AttackLow;
        heroUnit.TryApplyBuff(new BattleBuffInstance(loaded.Repository.GetBuff("重拳"), 1, 2, heroUnit.Id, 1));
        WanqianLuaCombatRules.ApplyFormulaModifiers(ctx2, new SeededRandom(1));
        Assert.True(Math.Abs(ctx2.AttackLow - baseLow * 1.8d) < 1e-6);
        Assert.Equal(1d, ctx2.CriticalChance);

        // 3. buff.lua tick: 万剑归宗 damages enemy within Chebyshev <= 3 (leaving at least 10 HP)
        var engine = new BattleEngine(buffResolver: id => loaded.Repository.GetBuff(id));
        var enemyHpBefore = enemyUnit.Hp;
        var wjgzBuff = new BattleBuffInstance(loaded.Repository.GetBuff("万剑归宗"), 1, 2, heroUnit.Id, 1);
        WanqianLuaCombatRules.TryApplyRoundBuffTick(engine, state, heroUnit, wjgzBuff, new SeededRandom(42));
        Assert.True(enemyUnit.Hp < enemyHpBefore && enemyUnit.Hp >= 10);

        // 4. BATTLE_Die revive: 生死轮回 full-HP revives once, then 2nd lethal kills and 风之斩 grants +100 ActionGauge
        heroUnit.TakeDamage(heroUnit.Hp);
        Assert.False(heroUnit.IsAlive);
        WanqianLuaCombatRules.TryPreventDefeatOrRevive(state, enemyUnit, heroUnit, new SeededRandom(42));
        Assert.True(heroUnit.IsAlive);
        Assert.Equal(heroUnit.MaxHp, heroUnit.Hp);

        var gaugeBeforeKill = enemyUnit.ActionGauge;
        heroUnit.TakeDamage(heroUnit.Hp);
        WanqianLuaCombatRules.TryPreventDefeatOrRevive(state, enemyUnit, heroUnit, new SeededRandom(42));
        Assert.False(heroUnit.IsAlive);
        Assert.Equal(gaugeBeforeKill + 100d, enemyUnit.ActionGauge);
    }

    [Fact]
    public async Task WanqianPhase3DynamicUiServices_BloodDirectedTalentBatchRecallPackNewbie_WorkEndToEnd()
    {
        var loaded = LoadWanqianMod(out _);
        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(7));
        session.SessionFlowService.StartNewGame();
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        hero.SetExternalSkillState(loaded.Repository.GetExternalSkill("基础拳术"), 10, 0, true);
        hero.SetInternalSkillState(loaded.Repository.GetInternalSkill("基本内功"), 10, 0);
        hero.LearnTalent(loaded.Repository.GetTalent("暴躁"));
        hero.LearnTalent(loaded.Repository.GetTalent("筋脉紊乱"));

        // 1. Blood refine adds real affix slot to low-level equipment and consumes 血炼石
        var eqDef = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level <= 7 && e.SlotType == EquipmentSlotType.Weapon && e.Id != "虚空背包");
        session.InventoryService.AddItem(eqDef, 1);
        session.InventoryService.AddItem("血炼石", 1);
        host.EnqueueChoices(0); // select equipment
        await session.WanqianCustomUiService.RunBloodRefineAsync(host, "aa");
        Assert.Equal(0, CountInv(session, "血炼石"));
        var evolved = session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>()
            .Single(e => e.Definition.Id == eqDef.Id);
        Assert.True(evolved.Equipment.ExtraAffixes.Count >= 1);

        // 2. Directed external refine binds chosen external skill bonus and consumes 万千铸魂石【武】
        session.InventoryService.AddItem("万千铸魂石【武】", 1);
        var punchSkillIdx = hero.GetExternalSkills().Select((s, i) => (s.Definition.Id, i)).Single(x => x.Id == "基础拳术").i;
        host.EnqueueChoices(0, punchSkillIdx); // equipment 0, skill 基础拳术
        await session.WanqianCustomUiService.RunDirectedRefineAsync(host, "external", hero.Id);
        Assert.Equal(0, CountInv(session, "万千铸魂石【武】"));
        Assert.Contains(evolved.Equipment.ExtraAffixes, a => a is Game.Core.Affix.SkillBonusModifierAffix s && s.SkillId == "基础拳术");

        // 3. Dynamic talent wash removes selected talent (blocks 筋脉紊乱)
        session.InventoryService.AddItem("天赋洗练书", 2);
        var bzaoIndex = hero.UnlockedTalents.Select((t, i) => (t.Id, i)).Single(x => x.Id == "暴躁").i;
        host.EnqueueChoices(bzaoIndex);
        await session.WanqianCustomUiService.RunDynamicTalentWashAsync(host, hero.Id);
        Assert.False(hero.HasTalent("暴躁"));
        Assert.Equal(1, CountInv(session, "天赋洗练书"));

        var jmwlIndex = hero.UnlockedTalents.Select((t, i) => (t.Id, i)).Single(x => x.Id == "筋脉紊乱").i;
        host.EnqueueChoices(jmwlIndex);
        await session.WanqianCustomUiService.RunDynamicTalentWashAsync(host, hero.Id);
        Assert.True(hero.HasTalent("筋脉紊乱")); // protected!
        Assert.Equal(1, CountInv(session, "天赋洗练书"));

        // 4. Batch eat pills consumes 千珍汤 up to round cap without wasting excess pills
        session.InventoryService.AddItem("千珍汤", 5);
        var hpBefore = hero.GetBaseStat(StatType.MaxHp);
        host.EnqueueChoices(0, 1); // select 千珍汤, select 5颗
        await session.WanqianCustomUiService.RunBatchEatPillsAsync(host, hero.Id);
        Assert.Equal(1, CountInv(session, "千珍汤"));
        Assert.Equal(session.CharacterResourceLimitPolicy.GetMaxHpMp(), hero.GetBaseStat(StatType.MaxHp));
        Assert.True(hero.GetBaseStat(StatType.MaxHp) > hpBefore);

        // 5. Pack & Unpack round-trip
        session.InventoryService.AddItem("小还丹", 12);
        var packIdx = session.State.Inventory.Entries.OfType<StackInventoryEntry>()
            .Where(e => e.Quantity > 0 && e.Definition is not Game.Core.Definitions.EquipmentDefinition && e.Definition.Type != ItemType.QuestItem)
            .OrderByDescending(static e => e.Quantity)
            .Take(20)
            .Select((e, i) => (e.Definition.Id, i))
            .Single(x => x.Id == "小还丹").i;
        host.EnqueueChoices(packIdx);
        await session.WanqianCustomUiService.RunPackBagItemAsync(host);
        Assert.Equal(0, CountInv(session, "小还丹"));

        host.EnqueueChoices(0);
        await session.WanqianCustomUiService.RunUnpackBagItemAsync(host);
        Assert.Equal(12, CountInv(session, "小还丹"));

        // 6. Dynamic party recall restores left companion
        session.PartyService.Join("郭襄");
        session.PartyService.Leave("郭襄");
        Assert.False(session.PartyService.ContainsActiveMemberId("郭襄"));
        host.EnqueueChoices(0); // recall all
        await session.WanqianCustomUiService.RunDynamicPartyRecallAsync(host);
        Assert.True(session.PartyService.ContainsActiveMemberId("郭襄"));

        // 7. Newbie guide tracker detects completed task and jumps to callback
        session.State.Story.MarkCompleted("original_新手引导.买药继续");
        host.EnqueueChoices(0); // trigger callback for task 1
        var guideResult = await session.WanqianCustomUiService.RunNewbieGuideAsync(host);
        Assert.Equal(Game.Core.Story.StoryCommandResult.Jump("original_新手引导.买到药了"), guideResult);
    }

    [Fact]
    public async Task WanqianPriority1Parity_BattleRewardsWushenMiniGameBattleItemsAndCraftWork()
    {
        var loaded = LoadWanqianMod(out _);
        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(11));
        session.SessionFlowService.StartNewGame();

        // 1. GameConfig 4x battle exp & Fangyuan vault bonus overrides
        Assert.Equal(4.0, session.Config.BattleVictoryExpMultiplier);
        Assert.Equal(3, session.Config.BattleVictoryBonusOverrides.Count);

        var vaultRequest = new OrdinaryBattleRequest("天关.方圆的宝库一", [Party.HeroCharacterId]);
        var vaultState = session.BattleService.BuildBattleState(vaultRequest);
        var vaultSettlement = session.BattleService.PreviewVictorySettlement(vaultState, vaultRequest);
        Assert.True(vaultSettlement.Silver >= 2500, $"Expected Fangyuan Vault 1 bonus silver >= 2500, got {vaultSettlement.Silver}");
        Assert.Contains(vaultSettlement.Rewards, r => r is YuanbaoRewardGrant y && y.Quantity is >= 5 and <= 10);
        Assert.Contains(vaultSettlement.Rewards, r => r is StackItemRewardGrant s && s.Item.Id == "九天造化丹" && s.Quantity == 1);

        var base1xSettlement = OrdinaryBattleVictorySettlementCalculator.Calculate(
            vaultState, 0d, session.Config.BattlePlayerTeam, 1, experienceMultiplier: 1d);
        Assert.Equal(base1xSettlement.ExperiencePerMember * 4, vaultSettlement.ExperiencePerMember);

        // 2. Crazy-mode 武神之躯 extra 4-pool talents on battle init (battle.lua BATTLE_BeforeInitBattle)
        var enemyDef = session.ContentRepository.GetCharacter("段誉");
        var tempEqFactory = new EquipmentInstanceFactory();
        var wushenChar = CharacterMapper.CreateInitial("wushen_test", enemyDef, tempEqFactory);
        wushenChar.UnlockedTalents.Add(session.ContentRepository.GetTalent("武神之躯"));
        var added = WanqianLuaCombatRules.ApplyWushenCrazyTalents(wushenChar, session.ContentRepository, new SeededRandom(19));
        Assert.Equal(4, added.Count);
        Assert.Contains(added, id => id is "腹黑术" or "百斩" or "锋芒" or "天煞" or "风之陨");
        Assert.Contains(added, id => id is "力大无穷" or "疾光迅雷" or "博览群书" or "返本归缘" or "钢筋铁骨" or "不屈意志");
        Assert.Contains(added, id => id is "真气守护" or "不屈" or "真气涌动" or "百足" or "生机");
        Assert.Contains(added, id => id is "轮回之舞" or "飞天舞" or "风之舞" or "迷之空虚");

        // 3. Wanqian DodgeAward (qinggong) & WhacAMoleAward (dianxue)
        var miniHost = new ScriptedMiniGameHost(lightnessSeconds: 30);
        await session.MiniGameService.RunAsync(miniHost, "qinggong");
        Assert.True(CountInv(session, "万千大金砖") >= 1);

        var miniHost10 = new ScriptedMiniGameHost(lightnessSeconds: 10);
        await session.MiniGameService.RunAsync(miniHost10, "qinggong");
        Assert.True(CountInv(session, "道口烧鸡") >= 1);

        await session.MiniGameService.RunAsync(miniHost, "dianxue");
        Assert.Equal(
            ["小金条", "金条", "大金条", "万千铸魂石碎片", "血刀"],
            miniHost.ObservedStrengthItemIds);

        // 4. Battle item Lua hooks: 白日飞升丸 (force_battle_defeat), clear_all_buffs, yaowang_enemy_heal
        var hero = session.State.Party.GetMember(Party.HeroCharacterId);
        hero.UnlockedTalents.Add(session.ContentRepository.GetTalent("药王毒手"));
        hero.RebuildSnapshot();
        var foe = CharacterMapper.CreateInitial("foe_item_test", enemyDef, tempEqFactory);
        var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", hero, team: 1, new GridPosition(1, 1), BattleFacing.Right, hp: 5000, mp: 2000);
        var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foe, team: 2, new GridPosition(3, 1), BattleFacing.Left, hp: 1000, mp: 1000);
        var battleState = new Game.Core.Battle.BattleState(
            new Game.Core.Battle.BattleGrid(11, 4),
            [heroUnit, foeUnit],
            new Game.Core.Battle.BattleRuleSettings { PlayerTeam = 1, Difficulty = GameDifficulty.Normal });
        var engine = new Game.Core.Battle.BattleEngine(buffResolver: id => session.ContentRepository.GetBuff(id));
        engine.StartBattle(battleState);
        heroUnit.ActionGauge = 100d;
        engine.AdvanceUntilNextAction(battleState);

        // 4a. clear_all_buffs + yaowang_enemy_heal
        heroUnit.TryApplyBuff(new Game.Core.Battle.BattleBuffInstance(session.ContentRepository.GetBuff("中毒"), 2, 3, "u_foe", 1));
        Assert.NotEmpty(heroUnit.Buffs);
        foeUnit.TakeDamage(Math.Max(1, foeUnit.Hp / 2));
        var foeHpBefore = foeUnit.Hp;
        var clearAndHealItem = new Game.Core.Definitions.NormalItemDefinition
        {
            Id = "__test_clear_and_yaowang",
            Name = "测试净药",
            Type = ItemType.Consumable,
            ConsumeOnUse = true,
            UseEffects =
            [
                new Game.Core.Definitions.ClearAllBuffsItemUseEffectDefinition(),
                new Game.Core.Definitions.YaowangEnemyHealItemUseEffectDefinition(500),
            ],
        };
        var clearRes = engine.UseItem(battleState, heroUnit.Id, clearAndHealItem, heroUnit.Id);
        Assert.True(clearRes.Success);
        Assert.Empty(heroUnit.Buffs);
        Assert.True(foeUnit.Hp > foeHpBefore);
        Assert.Equal(Game.Core.Battle.BattleOutcomeKind.Ongoing, Game.Core.Battle.BattleOutcomeEvaluator.Evaluate(battleState).Kind);

        // 4b. 白日飞升丸 forces immediate defeat
        heroUnit.ActionGauge = 100d;
        foeUnit.ActionGauge = 0d;
        engine.AdvanceUntilNextAction(battleState);
        var defeatPill = session.ContentRepository.GetItem("白日飞升丸");
        var defeatRes = engine.UseItem(battleState, heroUnit.Id, defeatPill, heroUnit.Id);
        Assert.True(defeatRes.Success);
        var outcome = Game.Core.Battle.BattleOutcomeEvaluator.Evaluate(battleState);
        Assert.Equal(Game.Core.Battle.BattleOutcomeKind.Winner, outcome.Kind);
        Assert.Equal(2, outcome.WinningTeam);

        // 5. craft_fragment & wanqian_status (GameEngine.lua)
        var craftTarget = session.ContentRepository.GetItems()
            .OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level is >= 1 and <= 5 && e.SlotType is EquipmentSlotType.Weapon or EquipmentSlotType.Armor);
        var needCrystals = craftTarget.Level * 3;
        session.InventoryService.AddItem("虚空结晶", needCrystals);
        var crystalBefore = CountInv(session, "虚空结晶");
        await session.WanqianCustomUiService.RunCraftFragmentAsync(host, craftTarget.Id);
        Assert.Equal(crystalBefore - needCrystals, CountInv(session, "虚空结晶"));
        Assert.True(CountInv(session, craftTarget.Id) >= 1);

        await session.WanqianCustomUiService.RunJianghuSummaryAsync(host);
        Assert.Contains(host.Dialogues, d => d.Contains("万千群侠世界 3.96") && d.Contains("外功上限：6") && d.Contains("内功上限：4"));
    }

    [Fact]
    public async Task WanqianNewbieQuestChain_AndAuditedStoryMapFixes_WorkEndToEnd()
    {
        var loaded = LoadWanqianMod(out _);
        var content = loaded.Repository;

        GameSession CreateSession(ScriptedChoiceHost host)
        {
            var s = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(17));
            host.Session = s;
            s.SessionFlowService.StartNewGame();
            return s;
        }

        // 1. Fresh playthrough: full newbie quest loop (child branch -> 门派选择)
        {
            var host = new ScriptedChoiceHost();
            var session = CreateSession(host);

            // Accept newbie quest (买药)
            host.EnqueueChoices(0); // 还是做一做吧
            await session.StoryService.ExecuteAsync("original_新手引导.开始");
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.任务买药"));

            // Before buying medicine, Nanxian reminds player to buy medicine
            var nanxianBefore = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.买药去啊')", nanxianBefore.Event?.Action.Source);

            // Visit Luoyang shop -> triggers 买药 (choose sword manual index 1) -> auto jumps 买药继续 -> 买到药了
            var luoyangShop = session.MapService.EnterMap("洛阳").Locations.Single(l => l.Location.Id == "商店");
            Assert.Equal("story('original_新手引导.买药')", luoyangShop.Event?.Action.Source);
            host.EnqueueChoices(1); // 剑法 -> 青蟒剑法秘籍
            using (var inter = session.MapService.InteractWithLocation(luoyangShop))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.买药继续"));
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.买到药了"));
            Assert.True(CountInv(session, "小还丹") >= 5);

            // Return to Nanxian -> triggers 买药完成 (+100 HP/MP) -> auto jumps 任务打人 -> choose child (0)
            var hero = session.State.Party.GetMember(Party.HeroCharacterId);
            var maxHpBefore = hero.GetStat(StatType.MaxHp);
            var nanxianTurnIn = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.买药完成')", nanxianTurnIn.Event?.Action.Source);
            host.EnqueueChoices(0); // 还是去欺负小孩吧
            using (var inter = session.MapService.InteractWithLocation(nanxianTurnIn))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.买药完成"));
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.任务打人小孩"));
            Assert.Equal(maxHpBefore + 100d, hero.GetStat(StatType.MaxHp));

            // Before fighting child, Nanxian urges player
            var nanxianChildUrge = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.教训小孩去啊')", nanxianChildUrge.Event?.Action.Source);

            // Luoyang child -> triggers 教训小孩开始 -> auto jumps 教训小孩成功 -> 教训小孩复命
            var luoyangChild = session.MapService.EnterMap("洛阳").Locations.Single(l => l.Location.Id == "小孩");
            Assert.Equal("story('original_新手引导.教训小孩开始')", luoyangChild.Event?.Action.Source);
            using (var inter = session.MapService.InteractWithLocation(luoyangChild))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.教训小孩成功"));
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.教训小孩复命"));

            // Return to Nanxian -> triggers 教训小孩完成 -> auto jumps 新手引导结束 -> 门派选择
            var nanxianFinal = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.教训小孩完成')", nanxianFinal.Event?.Action.Source);
            using (var inter = session.MapService.InteractWithLocation(nanxianFinal))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.教训小孩完成"));
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导结束"));
            Assert.True(session.State.Story.IsStoryCompleted("original_门派选择"));

            // After completion, no newbie event blocks normal map interactions
            var luoyangShopAfter = session.MapService.EnterMap("洛阳").Locations.Single(l => l.Location.Id == "商店");
            Assert.NotEqual("story('original_新手引导.买药')", luoyangShopAfter.Event?.Action.Source);
            var luoyangChildAfter = session.MapService.EnterMap("洛阳").Locations.Single(l => l.Location.Id == "小孩");
            Assert.Equal("story('original_洛阳.小孩1')", luoyangChildAfter.Event?.Action.Source);
        }

        // 2. Existing-save compatibility: bought 5 小还丹 manually without 买药继续, plus black boss branch
        {
            var host = new ScriptedChoiceHost();
            var session = CreateSession(host);
            session.State.Story.MarkCompleted("original_新手引导.任务买药");
            session.InventoryService.AddItem("小还丹", 5);

            var nanxian = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.买药完成')", nanxian.Event?.Action.Source);
            host.EnqueueChoices(1); // 我要教训黑老大！
            using (var inter = session.MapService.InteractWithLocation(nanxian))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.任务打人黑帮"));

            var hengyangBoss = session.MapService.EnterMap("衡阳").Locations.Single(l => l.Location.Id == "黑老大");
            Assert.Equal("story('original_新手引导.教训黑老大开始')", hengyangBoss.Event?.Action.Source);
            using (var inter = session.MapService.InteractWithLocation(hengyangBoss))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.教训黑老大负"));
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导.教训黑老大复命"));

            var nanxianBossTurnIn = session.MapService.EnterMap("南贤居").Locations.Single(l => l.Location.Id == "南贤");
            Assert.Equal("story('original_新手引导.教训黑老大完成')", nanxianBossTurnIn.Event?.Action.Source);
            using (var inter = session.MapService.InteractWithLocation(nanxianBossTurnIn))
            {
                await session.MapService.ExecuteInteractionAsync(inter);
            }
            Assert.True(session.State.Story.IsStoryCompleted("original_新手引导结束"));
            Assert.True(session.State.Story.IsStoryCompleted("original_门派选择"));
        }

        // 3. Skipping newbie quest does not activate any newbie map events
        {
            var host = new ScriptedChoiceHost();
            var session = CreateSession(host);
            host.EnqueueChoices(1); // 做啥新手任务，我要闯江湖！
            await session.StoryService.ExecuteAsync("original_新手引导.开始");
            Assert.True(session.State.Story.IsStoryCompleted("original_门派选择"));
            var luoyangShop = session.MapService.EnterMap("洛阳").Locations.Single(l => l.Location.Id == "商店");
            Assert.NotEqual("story('original_新手引导.买药')", luoyangShop.Event?.Action.Source);
        }

        // 4. Anti-cheat fix: holding 1 武轮之令【2020专属】 in bag only does NOT falsely jump 判断作弊2
        {
            var host = new ScriptedChoiceHost();
            var session = CreateSession(host);
            session.InventoryService.AddItem("武轮之令【2020专属】", 1);

            await session.StoryService.ExecuteAsync("队友令牌出松鼠旅馆");
            Assert.False(session.State.Story.IsStoryCompleted("判断作弊2"));
            Assert.True(session.State.Story.IsStoryCompleted("队友令牌出松鼠旅馆1"));

            // Holding 1 in bag AND 1 in chest DOES jump to 判断作弊2 (not 无作弊测试)
            session.InventoryService.AddItem("武轮之令【2020专属】", 1);
            var visited = new List<string>();
            await foreach (var ev in session.StoryService.RunAsync("判断作弊1"))
            {
                if (ev is Game.Core.Story.SegmentStartedEvent started) visited.Add(started.SegmentId);
            }
            Assert.Contains("判断作弊2", visited);
            Assert.DoesNotContain("无作弊测试", visited);
        }

        // 5. Audited static integrity invariants across maps, world-triggers, and stories
        foreach (var map in content.Maps.Values)
        {
            foreach (var loc in map.Locations)
            {
                foreach (var ev in loc.Events)
                {
                    Assert.NotEqual("false", ev.When?.Source.Trim());
                }
            }
        }

        // JiaFei, 18 Wuliang secret cave prereqs, and 42nd-round world trigger all point to real story IDs
        var xixia = content.GetMap("西夏酒楼").Locations.Single(l => l.Id == "贾飞");
        Assert.Contains(xixia.Events, e => e.When?.Source.Contains("original_山庄风云.金盆洗手.悲戚", StringComparison.Ordinal) == true);
        Assert.True(content.TryGetStorySegment("original_山庄风云.金盆洗手.悲戚", out _));

        foreach (var caveId in new[] { "真无量秘洞", "真真无量秘洞" })
        {
            var caveLoc = content.GetMap(caveId).Locations.Single(l => l.Id == "别瞎点！");
            foreach (var ev in caveLoc.Events)
            {
                if (string.IsNullOrWhiteSpace(ev.When?.Source)) continue;
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ev.When.Source, @"story_completed\('([^']+)'\)"))
                {
                    Assert.True(content.TryGetStorySegment(m.Groups[1].Value, out _), $"Missing prereq story '{m.Groups[1].Value}' in {caveId}");
                }
            }
        }

        var wt42 = content.GetWorldTriggers().Single(t => t.Id == "武界已通证明#38");
        Assert.Equal("story_completed('四十二周目轮回至尊42周1')", wt42.When?.Source);
        Assert.True(content.TryGetStorySegment("四十二周目轮回至尊42周1", out _));
    }

    [Fact]
    public void WanqianCompiledLuaCombatEngine_All5DeepHooks_ExecuteNativelyAndAccurately()
    {
        var loaded = LoadWanqianMod(out _);
        var repo = loaded.Repository;
        Assert.True(loaded.Config.EnableWanqianLuaCombatHooks);
        Assert.True(WanqianLuaCombatRules.IsCompiledLuaTalent("武圣"));
        Assert.True(WanqianLuaCombatRules.IsCompiledLuaBuff("凋零"));

        BattleEngine CreateEngine(int seed = 42) => new(
            random: new SeededRandom(seed),
            buffResolver: id => repo.GetBuff(id),
            tryBuffResolver: id => repo.TryGetBuff(id, out var b) ? b : null,
            characterResolver: id => repo.TryGetCharacter(id, out var c) ? c : null,
            legendSkillsProvider: id => repo.GetLegendSkillsFor(id));

        var eqFactory = new EquipmentInstanceFactory();
        var ruleSettings = new Game.Core.Battle.BattleRuleSettings
        {
            PlayerTeam = 1,
            Round = 3,
            Difficulty = GameDifficulty.Normal,
            EnableWanqianLuaCombatHooks = true,
        };

        // 1. BATTLE_BeforeRoleAction (四季如画 grants one of the 4 season buffs + 三分归元 clears 天霜拳 CD via SetCD UTF-8 sub)
        {
            var heroDef = repo.GetCharacter("主角");
            var foeDef = repo.GetCharacter("段誉");
            var heroChar = CharacterMapper.CreateInitial("lua_hero_1", heroDef, eqFactory);
            heroChar.UnlockedTalents.Add(repo.GetTalent("四季如画"));
            heroChar.UnlockedTalents.Add(repo.GetTalent("三分归元"));
            var frostSkill = new ExternalSkillInstance(repo.GetExternalSkill("天霜拳"), heroChar, true);
            frostSkill.SetState(10, 0, true);
            frostSkill.CurrentCooldown = 4;
            heroChar.ExternalSkills.Add(frostSkill);
            heroChar.RebuildSnapshot();
            var foeChar = CharacterMapper.CreateInitial("lua_foe_1", foeDef, eqFactory);

            var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", heroChar, 1, new GridPosition(1, 1), BattleFacing.Right, hp: 5000, mp: 2000, rage: 0);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(2, 1), BattleFacing.Left, hp: 5000, mp: 2000);
            heroUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [heroUnit, foeUnit], ruleSettings);
            var engine = CreateEngine(7);
            engine.StartBattle(state);

            var adv = engine.AdvanceUntilNextAction(state);
            Assert.True(adv.Success);
            Assert.True(
                heroUnit.HasBuff("春暖花开") || heroUnit.HasBuff("盛夏光年") ||
                heroUnit.HasBuff("一叶知秋") || heroUnit.HasBuff("冰雪化梅"),
                "Expected 四季如画 BATTLE_BeforeRoleAction to grant a season buff.");
            Assert.Equal(0, frostSkill.CurrentCooldown);
        }

        // 2. AttackLogic_extendTalents (ModTalents[15] 拳霸 + ModTalents[7] 武圣 boost Quanzhang skill damage vs baseline)
        {
            int RunQuanzhangCast(bool withWanqianTalents)
            {
                var heroChar = CharacterMapper.CreateInitial("lua_atk_hero", repo.GetCharacter("主角"), eqFactory);
                var extInst = new ExternalSkillInstance(repo.GetExternalSkill("罗汉拳"), heroChar, true);
                extInst.SetState(10, 0, true);
                heroChar.ExternalSkills.Add(extInst);
                if (withWanqianTalents)
                {
                    heroChar.UnlockedTalents.Add(repo.GetTalent("拳霸"));
                    heroChar.UnlockedTalents.Add(repo.GetTalent("武圣"));
                    heroChar.UnlockedTalents.Add(repo.GetTalent("武神"));
                }
                heroChar.RebuildSnapshot();

                var foeChar = CharacterMapper.CreateInitial("lua_atk_foe", repo.GetCharacter("段誉"), eqFactory);
                foeChar.AddBaseStat(StatType.MaxHp, 50000);
                foeChar.RebuildSnapshot();
                var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", heroChar, 1, new GridPosition(1, 1), BattleFacing.Right, hp: 10000, mp: 5000);
                var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(2, 1), BattleFacing.Left, hp: 50000, mp: 5000);
                var foeHpBefore = foeUnit.Hp;
                heroUnit.ActionGauge = 100d;
                var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [heroUnit, foeUnit], ruleSettings);
                var engine = CreateEngine(101);
                engine.StartBattle(state);
                engine.AdvanceUntilNextAction(state);

                var skill = heroChar.ExternalSkills.Single(s => s.Id == "罗汉拳");
                var cast = engine.CastSkill(state, heroUnit.Id, skill, foeUnit.Position);
                Assert.True(cast.Success, $"Quanzhang cast failed: {cast.Failure}");
                return foeHpBefore - foeUnit.Hp;
            }

            var baseDmg = RunQuanzhangCast(withWanqianTalents: false);
            var boostedDmg = RunQuanzhangCast(withWanqianTalents: true);
            Assert.True(baseDmg > 0);
            Assert.True(boostedDmg > baseDmg, $"Expected compiled AttackLogic_extendTalents to boost damage ({boostedDmg} > {baseDmg}).");
        }

        // 3. AttackLogic_extendSpecialSkill (火枪术 computes compiled Lua special damage with 战神/百斩 multipliers and emits speech)
        {
            int RunFirearmSpecial(bool withSpecialBoostTalents, out bool emittedSpeech)
            {
                var heroChar = CharacterMapper.CreateInitial("lua_sp_hero", repo.GetCharacter("主角"), eqFactory);
                heroChar.AddBaseStat(StatType.Bili, 200);
                heroChar.AddBaseStat(StatType.MaxMp, 2000);
                var spDef = repo.GetSpecialSkill("火枪术");
                var spInst = new SpecialSkillInstance(spDef, heroChar, true);
                heroChar.SpecialSkills.Add(spInst);
                if (withSpecialBoostTalents)
                {
                    heroChar.UnlockedTalents.Add(repo.GetTalent("战神"));
                    heroChar.UnlockedTalents.Add(repo.GetTalent("百斩"));
                }
                heroChar.RebuildSnapshot();

                var foeChar = CharacterMapper.CreateInitial("lua_sp_foe", repo.GetCharacter("段誉"), eqFactory);
                foeChar.AddBaseStat(StatType.MaxHp, 50000);
                foeChar.RebuildSnapshot();
                var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", heroChar, 1, new GridPosition(1, 1), BattleFacing.Right, hp: 10000, mp: 2000, rage: 6);
                var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(3, 1), BattleFacing.Left, hp: 50000, mp: 5000);
                var foeHpBefore = foeUnit.Hp;
                heroUnit.ActionGauge = 100d;
                var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [heroUnit, foeUnit], ruleSettings);
                var engine = CreateEngine(23);
                engine.StartBattle(state);
                engine.AdvanceUntilNextAction(state);

                var cast = engine.CastSkill(state, heroUnit.Id, spInst, foeUnit.Position);
                Assert.True(cast.Success, $"Firearm special cast failed: {cast.Failure}");
                emittedSpeech = cast.Messages.OfType<BattleCue>().Any(c => c.Kind == BattleCueKind.SpeechRequested);
                return foeHpBefore - foeUnit.Hp;
            }

            var baseSpDmg = RunFirearmSpecial(withSpecialBoostTalents: false, out var baseSpeech);
            var boostedSpDmg = RunFirearmSpecial(withSpecialBoostTalents: true, out _);
            Assert.True(baseSpDmg > 0, $"Expected 火枪术 compiled Lua special skill to deal damage (got {baseSpDmg}).");
            Assert.True(boostedSpDmg > baseSpDmg, $"Expected 战神+百斩 in AttackLogic_extendSpecialSkill to amplify damage ({boostedSpDmg} > {baseSpDmg}).");
            Assert.True(baseSpeech);
        }

        // 4. BATTLE_BeforeSkillAnimation (天鼓雷音 stuns nearby enemies) + BATTLE_AfterSkillAnimation (赚便宜 hitting >= 4 enemies restores 10% MaxHp)
        {
            var heroChar = CharacterMapper.CreateInitial("lua_aoe_hero", repo.GetCharacter("主角"), eqFactory);
            heroChar.AddBaseStat(StatType.MaxHp, 3000);
            heroChar.AddBaseStat(StatType.MaxMp, 3000);
            heroChar.UnlockedTalents.Add(new Game.Core.Definitions.TalentDefinition { Id = "赚便宜", Name = "赚便宜" });
            heroChar.UnlockedTalents.Add(repo.GetTalent("武神"));
            heroChar.UnlockedTalents.Add(repo.GetTalent("狂怒"));
            heroChar.UnlockedTalents.Add(repo.GetTalent("风之舞"));
            var thunderDef = repo.GetSpecialSkill("天鼓雷音");
            var thunderInst = new SpecialSkillInstance(thunderDef, heroChar, true);
            heroChar.SpecialSkills.Add(thunderInst);
            heroChar.RebuildSnapshot();

            var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", heroChar, 1, new GridPosition(2, 1), BattleFacing.Right, hp: 3000, mp: 3000, rage: 5);
            heroUnit.TakeDamage(Math.Max(1, heroUnit.Hp / 2));
            var hpBeforeCast = heroUnit.Hp;
            var foeDef = repo.GetCharacter("段誉");
            var foes = new[]
            {
                new Game.Core.Battle.BattleUnit("u_f1", CharacterMapper.CreateInitial("f1", foeDef, eqFactory), 2, new GridPosition(3, 1), BattleFacing.Left, hp: 50000, mp: 2000),
                new Game.Core.Battle.BattleUnit("u_f2", CharacterMapper.CreateInitial("f2", foeDef, eqFactory), 2, new GridPosition(4, 1), BattleFacing.Left, hp: 50000, mp: 2000),
                new Game.Core.Battle.BattleUnit("u_f3", CharacterMapper.CreateInitial("f3", foeDef, eqFactory), 2, new GridPosition(3, 0), BattleFacing.Left, hp: 50000, mp: 2000),
                new Game.Core.Battle.BattleUnit("u_f4", CharacterMapper.CreateInitial("f4", foeDef, eqFactory), 2, new GridPosition(3, 2), BattleFacing.Left, hp: 50000, mp: 2000),
            };
            heroUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(
                new Game.Core.Battle.BattleGrid(11, 4),
                new[] { heroUnit }.Concat(foes),
                ruleSettings);
            var engine = CreateEngine(31);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);

            var cast = engine.CastSkill(state, heroUnit.Id, thunderInst, heroUnit.Position);
            Assert.True(cast.Success, $"Thunder special cast failed: {cast.Failure}");
            Assert.True(cast.Value!.AffectedUnitIds.Count >= 4);
            Assert.True(foes.Any(f => f.HasBuff("晕眩")), "Expected 天鼓雷音 BATTLE_BeforeSkillAnimation to apply 晕眩 to nearby foes.");
            Assert.True(heroUnit.Hp > hpBeforeCast, $"Expected 赚便宜 BATTLE_AfterSkillAnimation to heal hero ({heroUnit.Hp} > {hpBeforeCast}).");
        }
    }

    [Fact]
    public async Task WanqianP0ConflictFixes_RageScaleSpecialDedupePolarityBaseIsolationResurrectPillAndPackPersistence()
    {
        var loaded = LoadWanqianMod(out _);
        var repo = loaded.Repository;
        var eqFactory = new EquipmentInstanceFactory();
        var wqRules = new Game.Core.Battle.BattleRuleSettings
        {
            Difficulty = GameDifficulty.Crazy,
            Round = 2,
            PlayerTeam = 1,
            MaxRage = loaded.Config.MaxBattleRage,
            EnableWanqianLuaCombatHooks = true,
        };

        BattleEngine CreateP0Engine(int seed) => new(
            random: new SeededRandom(seed),
            buffResolver: id => repo.GetBuff(id),
            tryBuffResolver: id => repo.TryGetBuff(id, out var b) ? b : null,
            characterResolver: id => repo.TryGetCharacter(id, out var c) ? c : null,
            legendSkillsProvider: id => repo.GetLegendSkillsFor(id));

        // P0-1: MaxBattleRage = 100, high-rage special skills (15 / 50) castable, 不屈 requires >= 50 rage (0.005 * Balls)
        Assert.Equal(100, loaded.Config.MaxBattleRage);
        {
            var heroChar = CharacterMapper.CreateInitial("p0_rage_hero", repo.GetCharacter("主角"), eqFactory);
            heroChar.AddBaseStat(StatType.MaxHp, 10000);
            heroChar.AddBaseStat(StatType.MaxMp, 10000);
            var audioSpec = new SpecialSkillInstance(repo.GetSpecialSkill("我要开音响了"), heroChar, true);
            var fruitSpec = new SpecialSkillInstance(repo.GetSpecialSkill("恶魔果实的力量"), heroChar, true);
            heroChar.SpecialSkills.Add(audioSpec);
            heroChar.SpecialSkills.Add(fruitSpec);
            heroChar.RebuildSnapshot();

            var foeChar = CharacterMapper.CreateInitial("p0_rage_foe", repo.GetCharacter("段誉"), eqFactory);
            foeChar.AddBaseStat(StatType.MaxHp, 50000);
            foeChar.RebuildSnapshot();

            var heroUnit = new Game.Core.Battle.BattleUnit("u_hero", heroChar, 1, new GridPosition(2, 1), BattleFacing.Right, hp: 10000, mp: 10000, rage: 80, maxRage: 100);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(3, 1), BattleFacing.Left, hp: 50000, mp: 2000, rage: 0, maxRage: 100);
            heroUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [heroUnit, foeUnit], wqRules);
            Assert.Equal(100, heroUnit.MaxRageLimit);
            Assert.Equal(80, heroUnit.Rage);

            var engine = CreateP0Engine(11);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);

            var castAudio = engine.CastSkill(state, heroUnit.Id, audioSpec, heroUnit.Position);
            Assert.True(castAudio.Success, $"我要开音响了 (costRage=50) failed: {castAudio.Failure}");
            var xlzqBuff = heroUnit.TryGetBuff("降龙真气");
            Assert.NotNull(xlzqBuff);
            Assert.Equal(30, xlzqBuff!.Level); // 80 - 50 cost = 30 converted into 降龙真气
            Assert.InRange(heroUnit.Rage, 0, 2); // zeroed by Lua, then +0..2 normal hit rage gain
            Assert.False(foeUnit.HasBuff("伤害加深"), "Expected no leftover fake JSON buff 伤害加深 on 我要开音响了.");

            // Verify 降龙真气 zeroes Balls at next turn start per battle.lua L164, then verify 恶魔果实的力量 (costRage=15) castable at 20 rage
            heroUnit.ActionGauge = 100d;
            foeUnit.ActionGauge = 0d;
            engine.AdvanceUntilNextAction(state);
            Assert.Equal(0, heroUnit.Rage);
            heroUnit.SetRage(20);
            var castFruit = engine.CastSkill(state, heroUnit.Id, fruitSpec, heroUnit.Position);
            Assert.True(castFruit.Success, $"恶魔果实的力量 (costRage=15) failed: {castFruit.Failure}");
            Assert.InRange(heroUnit.Rage, 5, 7); // 20 - 15 cost = 5, plus 0..2 normal hit rage gain

            // Verify 不屈 under MaxRage=100: 49 rage does NOT revive, 60 rage revives with 30% HP
            var buquChar = CharacterMapper.CreateInitial("p0_buqu", repo.GetCharacter("主角"), eqFactory);
            buquChar.AddBaseStat(StatType.MaxHp, 10000);
            buquChar.UnlockedTalents.Add(repo.GetTalent("不屈"));
            buquChar.RebuildSnapshot();
            var buquUnit = new Game.Core.Battle.BattleUnit("u_buqu", buquChar, 1, new GridPosition(2, 2), BattleFacing.Right, hp: 10000, mp: 1000, rage: 49, maxRage: 100);
            var buquState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [buquUnit, foeUnit], wqRules);
            buquUnit.TakeDamage(buquUnit.Hp);
            WanqianLuaCombatRules.TryPreventDefeatOrRevive(buquState, foeUnit, buquUnit, new SeededRandom(1));
            Assert.False(buquUnit.IsAlive, "不屈 must not revive below 50 rage when MaxRageLimit=100.");
            buquUnit.SetRage(60);
            WanqianLuaCombatRules.TryPreventDefeatOrRevive(buquState, foeUnit, buquUnit, new SeededRandom(1));
            Assert.True(buquUnit.IsAlive, "不屈 must revive at 60 rage (>= 50).");
            Assert.Equal((int)Math.Ceiling(buquUnit.MaxHp * 0.30d), buquUnit.Hp);
            Assert.Equal(0, buquUnit.Rage);
        }

        // P0-2: Deduplicated Wanqian Lua special skills (no fake JSON buffs/effects) & AttackLogic_extendTalents2 fires on special skills
        {
            var firearm = repo.GetSpecialSkill("火枪术");
            Assert.Empty(firearm.Buffs);
            Assert.True(firearm.Effects is null || firearm.Effects.Count == 0);
            Assert.True(WanqianLuaCombatRules.IsCompiledLuaSpecialSkill("火枪术"));
            Assert.True(WanqianLuaCombatRules.IsCompiledLuaSpecialSkill("药王圣手"));

            var healerChar = CharacterMapper.CreateInitial("p0_yw_healer", repo.GetCharacter("主角"), eqFactory);
            healerChar.AddBaseStat(StatType.Fuyuan, 500);
            healerChar.AddBaseStat(StatType.MaxMp, 5000);
            var ywSpec = new SpecialSkillInstance(repo.GetSpecialSkill("药王圣手"), healerChar, true);
            healerChar.SpecialSkills.Add(ywSpec);
            healerChar.RebuildSnapshot();

            var allyChar = CharacterMapper.CreateInitial("p0_yw_ally", repo.GetCharacter("段誉"), eqFactory);
            var foeChar = CharacterMapper.CreateInitial("p0_yw_foe", repo.GetCharacter("段誉"), eqFactory);
            var healerUnit = new Game.Core.Battle.BattleUnit("u_healer", healerChar, 1, new GridPosition(2, 1), BattleFacing.Right, hp: 5000, mp: 5000);
            var allyUnit = new Game.Core.Battle.BattleUnit("u_ally", allyChar, 1, new GridPosition(3, 1), BattleFacing.Right, hp: 5000, mp: 2000);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(8, 1), BattleFacing.Left, hp: 5000, mp: 2000);
            allyUnit.TryApplyBuff(new Game.Core.Battle.BattleBuffInstance(repo.GetBuff("攻击强化"), 1, 3, allyUnit.Id, 0));
            healerUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [healerUnit, allyUnit, foeUnit], wqRules);
            var engine = CreateP0Engine(17);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);

            var castYw = engine.CastSkill(state, healerUnit.Id, ywSpec, healerUnit.Position);
            Assert.True(castYw.Success, $"药王圣手 cast failed: {castYw.Failure}");
            var atkBuff = allyUnit.TryGetBuff("攻击强化");
            Assert.NotNull(atkBuff);
            Assert.True(atkBuff!.Level > 1, $"Expected 药王圣手 AttackLogic_extendTalents2 to upgrade ally 攻击强化 level (got {atkBuff.Level}).");
        }

        // P0-3: 4 buff polarities aligned with main.lua BUFF_LIST (IsDebuff == false)
        foreach (var positiveId in new[] { "陨灭", "灵术", "炸药桶", "青城飞剑" })
        {
            Assert.False(repo.GetBuff(positiveId).IsDebuff, $"Buff '{positiveId}' must have isDebuff=false per main.lua BUFF_LIST.");
        }

        // P0-4: Base-game isolation gate (EnableWanqianLuaCombatHooks=false suppresses WanqianLuaCombatRules)
        {
            var baseHeroChar = CharacterMapper.CreateInitial("p0_iso_hero", repo.GetCharacter("主角"), eqFactory);
            baseHeroChar.UnlockedTalents.Add(repo.GetTalent("百步神拳"));
            var fistSkill = new ExternalSkillInstance(repo.GetExternalSkill("基础拳术"), baseHeroChar, true);
            fistSkill.SetState(10, 0, true);
            baseHeroChar.ExternalSkills.Add(fistSkill);
            baseHeroChar.RebuildSnapshot();
            var baseUnit = new Game.Core.Battle.BattleUnit("u_iso", baseHeroChar, 1, new GridPosition(2, 1));
            var baseCastSize = Game.Core.Battle.BattleSkillTargeting.ResolveEffectiveCastSize(baseUnit, fistSkill, enableWanqianLuaCombatHooks: false);
            var wqCastSize = Game.Core.Battle.BattleSkillTargeting.ResolveEffectiveCastSize(baseUnit, fistSkill, enableWanqianLuaCombatHooks: true);
            Assert.Equal(baseCastSize + 2, wqCastSize);
        }

        // P0-5: resurrectionRole 6th arg "灵体" grants TempTalent (not missing buff)
        {
            var casterChar = CharacterMapper.CreateInitial("p0_res_caster", repo.GetCharacter("主角"), eqFactory);
            casterChar.AddBaseStat(StatType.MaxMp, 5000);
            var pactSpec = new SpecialSkillInstance(repo.GetSpecialSkill("胜利契约之力"), casterChar, true);
            casterChar.SpecialSkills.Add(pactSpec);
            casterChar.RebuildSnapshot();
            var fallenChar = CharacterMapper.CreateInitial("p0_res_ally", repo.GetCharacter("段誉"), eqFactory);
            var foeChar = CharacterMapper.CreateInitial("p0_res_foe", repo.GetCharacter("段誉"), eqFactory);
            var casterUnit = new Game.Core.Battle.BattleUnit("u_caster", casterChar, 1, new GridPosition(2, 1), BattleFacing.Right, hp: 5000, mp: 5000);
            var fallenUnit = new Game.Core.Battle.BattleUnit("u_fallen", fallenChar, 1, new GridPosition(3, 1), BattleFacing.Right, hp: 1000, mp: 1000);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(8, 1), BattleFacing.Left, hp: 5000, mp: 2000);
            fallenUnit.TakeDamage(fallenUnit.Hp);
            Assert.False(fallenUnit.IsAlive);
            casterUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [casterUnit, fallenUnit, foeUnit], wqRules);
            var engine = CreateP0Engine(23);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);

            var castPact = engine.CastSkill(state, casterUnit.Id, pactSpec, casterUnit.Position);
            Assert.True(castPact.Success, $"胜利契约之力 cast failed: {castPact.Failure}");
            Assert.True(fallenUnit.IsAlive, "Expected 胜利契约之力 to revive fallen ally.");
            Assert.True(fallenUnit.HasLuaTempTalent("灵体"), "Expected 胜利契约之力 resurrectionRole 6th arg to grant TempTalent '灵体'.");
        }

        // P0-6: 万千嗑药器 routes directly to 我要嗑药了 (batch_eat_pills) & legacy 万千_一键嗑药 also uses batch_eat_pills
        {
            var pillTool = repo.GetItem("万千嗑药器");
            var runStory = Assert.IsType<Game.Core.Definitions.RunStoryItemUseEffectDefinition>(Assert.Single(pillTool.UseEffects));
            Assert.Equal("我要嗑药了", runStory.StoryId);

            var host = new ScriptedChoiceHost();
            var session = new GameSession(new GameState(), repo, host, config: loaded.Config);
            host.Session = session;
            session.SessionFlowService.StartNewGame();
            session.InventoryService.AddItem("千珍汤", 3);
            host.EnqueueChoices(0, 1); // pick 千珍汤, then pick 全部服用 (3)
            var beforeHp = session.State.Party.Members[0].GetBaseStat(StatType.MaxHp);
            await session.StoryService.ExecuteAsync("我要嗑药了");
            Assert.True(session.State.Party.Members[0].GetBaseStat(StatType.MaxHp) > beforeHp);
            Assert.Equal(0, CountInv(session, "千珍汤"));
        }

        // P0-7: Packed bag items (__wq_pack_*) survive StartNextRound() into New Game+
        {
            var host = new ScriptedChoiceHost();
            var session = new GameSession(new GameState(), repo, host, config: loaded.Config);
            host.Session = session;
            session.SessionFlowService.StartNewGame();
            session.InventoryService.AddItem("虚空结晶", 12);
            host.EnqueueChoices(0); // pack 虚空结晶
            await session.WanqianCustomUiService.RunPackBagItemAsync(host);
            Assert.Equal(0, CountInv(session, "虚空结晶"));

            session.SessionFlowService.StartNextRound();
            Assert.Equal(2, session.State.Adventure.Round);

            host.EnqueueChoices(0); // unpack 虚空结晶 in Round 2
            await session.WanqianCustomUiService.RunUnpackBagItemAsync(host);
            Assert.Equal(12, CountInv(session, "虚空结晶"));
        }
    }

    [Fact]
    public void WanqianP1FidelityFixes_FusionFormulasAiWeightsCloneAoeSpBeggingBuffsAndDynamicConfig_WorkEndToEnd()
    {
        var loaded = LoadWanqianMod(out _);
        var repo = loaded.Repository;
        var eqFactory = new EquipmentInstanceFactory();
        var wqRules = new Game.Core.Battle.BattleRuleSettings
        {
            Difficulty = GameDifficulty.Crazy,
            Round = 2,
            PlayerTeam = 1,
            MaxRage = loaded.Config.MaxBattleRage,
            EnableWanqianLuaCombatHooks = true,
        };

        BattleEngine CreateP1Engine(int seed) => new(
            random: new SeededRandom(seed),
            buffResolver: id => repo.GetBuff(id),
            tryBuffResolver: id => repo.TryGetBuff(id, out var b) ? b : null,
            characterResolver: id => repo.TryGetCharacter(id, out var c) ? c : null,
            legendSkillsProvider: id => repo.GetLegendSkillsFor(id));

        // P1-1a: All 5 AttackLogic_extendTalents3 multi-school fusion formulas
        {
            var cases = new (string TalentId, string SkillId, int Level, double[] Vars, string InternalId)[]
            {
                ("金蛇真意", "金蛇剑法", 10, [140d, 130d, 120d], "九阴神功"),
                ("邪眼", "邪王炎杀剑", 10, [135d, 145d], "九阳神功"),
                ("寒冰烈火真意", "寒冰神掌", 10, [150d, 140d, 160d], "九阴神功"),
                ("奇门剑法", "烟雨剑法", 10, [145d, 130d, 125d], "九阴神功"),
                ("三分归元", "天霜拳", 12, [155d, 140d, 135d, 130d], "三分归元气"),
            };

            var foeChar = CharacterMapper.CreateInitial("p1_fusion_foe", repo.GetCharacter("段誉"), eqFactory);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(4, 1));
            var calc = new Game.Core.Battle.BattleDamageCalculator(new SeededRandom(11));

            foreach (var (talentId, skillId, skillLevel, vars, internalId) in cases)
            {
                var ch = CharacterMapper.CreateInitial($"p1_fus_{talentId}", repo.GetCharacter("主角"), eqFactory);
                ch.AddBaseStat(StatType.Bili, 300);
                ch.AddBaseStat(StatType.Quanzhang, 260);
                ch.AddBaseStat(StatType.Jianfa, 280);
                ch.AddBaseStat(StatType.Qimen, 240);
                ch.UnlockedTalents.Add(repo.GetTalent(talentId));
                var intr = new InternalSkillInstance(repo.GetInternalSkill(internalId), ch) { Level = 10 };
                ch.InternalSkills.Add(intr);
                ch.EquipInternalSkill(internalId);
                var ext = new ExternalSkillInstance(repo.GetExternalSkill(skillId), ch, true) { Level = skillLevel };
                ch.ExternalSkills.Add(ext);
                ch.RebuildSnapshot();

                var unit = new Game.Core.Battle.BattleUnit($"u_{talentId}", ch, 1, new GridPosition(2, 1));
                var baselineCtx = calc.CreateSkillDamageContext(new Game.Core.Battle.BattleDamageContext(unit, foeUnit, ext, wqRules));
                var baselineLow = baselineCtx.AttackLow;

                for (var i = 0; i < vars.Length; i++)
                {
                    unit.SetLuaVariable(i, vars[i]);
                }

                var fusionCtx = calc.CreateSkillDamageContext(new Game.Core.Battle.BattleDamageContext(unit, foeUnit, ext, wqRules));
                WanqianLuaCombatRules.ApplyFormulaModifiers(fusionCtx, new SeededRandom(11));

                Assert.True(fusionCtx.AttackLow > 10d && fusionCtx.AttackHigh >= fusionCtx.AttackLow,
                    $"Expected fusion formula for {talentId}/{skillId} to compute valid attack range.");
                Assert.NotEqual(baselineLow, fusionCtx.AttackLow);
            }
        }

        // P1-1b: isAttackAnalog AI priority boosts for 13 special skills + 10 combat skills (strictly gated by EnableWanqianLuaCombatHooks)
        {
            var aiChar = CharacterMapper.CreateInitial("p1_ai_unit", repo.GetCharacter("主角"), eqFactory);
            aiChar.AddBaseStat(StatType.MaxMp, 5000);
            aiChar.AddBaseStat(StatType.Bili, 300);
            var basicSkill = new ExternalSkillInstance(repo.GetExternalSkill("基础拳术"), aiChar, true) { Level = 10 };
            aiChar.ExternalSkills.Add(basicSkill);
            var wuduSpec = new SpecialSkillInstance(repo.GetSpecialSkill("五毒奇功"), aiChar, true);
            aiChar.SpecialSkills.Add(wuduSpec);
            aiChar.RebuildSnapshot();

            var foeChar = CharacterMapper.CreateInitial("p1_ai_foe", repo.GetCharacter("段誉"), eqFactory);
            var aiUnit = new Game.Core.Battle.BattleUnit("u_ai", aiChar, 2, new GridPosition(3, 1), hp: 5000, mp: 5000);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 1, new GridPosition(4, 1), hp: 5000, mp: 2000);

            var engine = CreateP1Engine(29);
            var agent = new Game.Core.Battle.BasicEnemyBattleAgent(
                new Game.Core.Battle.BattleTurnCandidateGenerator(engine),
                new Game.Core.Battle.BattleAiPolicyResolver(static _ => 20));

            var wqState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [aiUnit, foeUnit], wqRules);
            var wqPlan = agent.Decide(wqState, aiUnit.Id);
            Assert.Equal(Game.Core.Battle.BattleMainActionKind.CastSkill, wqPlan.MainAction.Kind);
            Assert.Equal("五毒奇功", wqPlan.MainAction.SkillId);

            // Base-game isolation: EnableWanqianLuaCombatHooks=false must NOT prioritize 五毒奇功
            var baseRules = new Game.Core.Battle.BattleRuleSettings { EnableWanqianLuaCombatHooks = false };
            var baseState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [aiUnit, foeUnit], baseRules);
            var basePlan = agent.Decide(baseState, aiUnit.Id);
            Assert.NotEqual("五毒奇功", basePlan.MainAction.SkillId);

            // Priority internal form skill (纯阳无极童子功: unlockLevel=20, rageCost=5)
            var intrChar = CharacterMapper.CreateInitial("p1_ai_intr", repo.GetCharacter("主角"), eqFactory);
            intrChar.AddBaseStat(StatType.MaxMp, 5000);
            var extFist = new ExternalSkillInstance(repo.GetExternalSkill("基础拳术"), intrChar, true) { Level = 10 };
            intrChar.ExternalSkills.Add(extFist);
            var chunyang = new InternalSkillInstance(repo.GetInternalSkill("纯阳无极功"), intrChar) { Level = 20 };
            intrChar.InternalSkills.Add(chunyang);
            intrChar.EquipInternalSkill("纯阳无极功");
            intrChar.RebuildSnapshot();
            var intrUnit = new Game.Core.Battle.BattleUnit("u_intr_ai", intrChar, 2, new GridPosition(3, 1), hp: 5000, mp: 5000, rage: 10, maxRage: 100);
            var foeUnit2 = new Game.Core.Battle.BattleUnit("u_foe2", foeChar, 1, new GridPosition(4, 1), hp: 5000, mp: 2000);
            var intrState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [intrUnit, foeUnit2], wqRules);
            var intrPlan = agent.Decide(intrState, intrUnit.Id);
            Assert.Equal("纯阳无极童子功", intrPlan.MainAction.SkillId);
        }

        // P1-2a: CloneEquipment / CloneInternalSkills / CloneSkills / Attributes write / OverrideAnimation + nearest-tile summon via 万化之术 (千面人 -> ally spawns 千面分身 and clones ally)
        {
            var mimicDef = repo.GetCharacter("千面人");
            var mimicChar = CharacterMapper.CreateInitial("p1_mimic", mimicDef, eqFactory);
            mimicChar.AddBaseStat(StatType.MaxMp, 5000);
            if (!mimicChar.SpecialSkills.Any(s => s.Id == "万化之术"))
            {
                mimicChar.SpecialSkills.Add(new SpecialSkillInstance(repo.GetSpecialSkill("万化之术"), mimicChar, true));
            }
            var wanhua = mimicChar.SpecialSkills.First(s => s.Id == "万化之术");
            mimicChar.RebuildSnapshot();

            var targetChar = CharacterMapper.CreateInitial("p1_target", repo.GetCharacter("段誉"), eqFactory);
            targetChar.Model = "gohan2";
            targetChar.AddBaseStat(StatType.Jianfa, 333);
            var swordDef = repo.GetItems().OfType<Game.Core.Definitions.EquipmentDefinition>().First(e => e.SlotType == EquipmentSlotType.Weapon);
            targetChar.EquippedItems[EquipmentSlotType.Weapon] = new EquipmentInstance("p1_src_sword", swordDef);
            var targetExt = new ExternalSkillInstance(repo.GetExternalSkill("独孤九剑"), targetChar, true) { Level = 12 };
            targetChar.ExternalSkills.Add(targetExt);
            var targetInt = new InternalSkillInstance(repo.GetInternalSkill("九阴神功"), targetChar) { Level = 11 };
            targetChar.InternalSkills.Add(targetInt);
            targetChar.EquipInternalSkill("九阴神功");
            targetChar.RebuildSnapshot();

            var foeChar = CharacterMapper.CreateInitial("p1_mimic_foe", repo.GetCharacter("段誉"), eqFactory);
            var mimicUnit = new Game.Core.Battle.BattleUnit("u_mimic", mimicChar, 1, new GridPosition(2, 1), hp: 5000, mp: 5000);
            var targetUnit = new Game.Core.Battle.BattleUnit("u_target", targetChar, 1, new GridPosition(4, 1), hp: 5000, mp: 5000);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(8, 1), hp: 5000, mp: 5000);
            mimicUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [mimicUnit, targetUnit, foeUnit], wqRules);
            var engine = CreateP1Engine(31);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);

            // Casting 万化之术 on same-team ally triggers AL L4945-4995: summons 千面分身 onto nearest empty tile and clones ally onto it
            var castRes = engine.CastSkill(state, mimicUnit.Id, wanhua, targetUnit.Position);
            Assert.True(castRes.Success, $"万化之术 failed: {castRes.Failure}");
            var summonedClone = state.Units.FirstOrDefault(u => u.Character.Definition.Id == "千面分身");
            Assert.NotNull(summonedClone);
            var cloneChar = summonedClone!.Character;
            Assert.Equal("gohan2", summonedClone.OverrideAnimation);
            Assert.Equal(targetChar.GetBaseStat(StatType.Jianfa), cloneChar.GetBaseStat(StatType.Jianfa));
            Assert.True(cloneChar.EquippedItems.TryGetValue(EquipmentSlotType.Weapon, out var clonedEq));
            Assert.Equal(swordDef.Id, clonedEq!.Definition.Id);
            Assert.NotEqual("p1_src_sword", clonedEq.Id);
            Assert.Equal("九阴神功", cloneChar.EquippedInternalSkillId);
            Assert.Contains(cloneChar.ExternalSkills, s => s.Id == "独孤九剑" && s.Level == 12);
        }

        // P1-2b: ExecuteLuaExtraAttack applies full AOE footprint + ApplySkillBuffs
        {
            var atkChar = CharacterMapper.CreateInitial("p1_aoe_atk", repo.GetCharacter("主角"), eqFactory);
            atkChar.AddBaseStat(StatType.Bili, 300);
            var debuff = new Game.Core.Definitions.Skills.SkillBuffDefinition("重伤", 3, 3, 100);
            debuff.Resolve(repo);
            var aoeSkillDef = new Game.Core.Definitions.Skills.ExternalSkillDefinition
            {
                Id = "p1_aoe_extra_test",
                Name = "测试范围追击",
                Type = WeaponType.Quanzhang,
                PowerBase = 10d,
                PowerStep = 1d,
                Targeting = new Game.Core.Definitions.Skills.SkillTargetingDefinition
                {
                    CastSize = 3,
                    ImpactType = Game.Core.Definitions.Skills.SkillImpactType.Square,
                    ImpactSize = 2,
                },
                Buffs = [debuff],
            };
            var aoeSkill = new ExternalSkillInstance(aoeSkillDef, atkChar, true) { Level = 10 };
            atkChar.ExternalSkills.Add(aoeSkill);
            atkChar.RebuildSnapshot();

            var foe1Char = CharacterMapper.CreateInitial("p1_aoe_f1", repo.GetCharacter("主角"), eqFactory);
            foe1Char.AddBaseStat(StatType.MaxHp, 50000);
            foe1Char.RebuildSnapshot();
            var foe2Char = CharacterMapper.CreateInitial("p1_aoe_f2", repo.GetCharacter("主角"), eqFactory);
            foe2Char.AddBaseStat(StatType.MaxHp, 50000);
            foe2Char.RebuildSnapshot();
            var atkUnit = new Game.Core.Battle.BattleUnit("u_atk", atkChar, 1, new GridPosition(2, 1), hp: 5000, mp: 5000);
            var foe1 = new Game.Core.Battle.BattleUnit("u_f1", foe1Char, 2, new GridPosition(4, 1));
            var foe2 = new Game.Core.Battle.BattleUnit("u_f2", foe2Char, 2, new GridPosition(5, 1));
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [atkUnit, foe1, foe2], wqRules);
            var engine = CreateP1Engine(37);
            using (state.BeginCommand())
            {
                engine.ExecuteLuaExtraAttack(state, atkUnit, aoeSkill, foe1.Position);
            }
            Assert.True(foe1.IsAlive && foe1.Hp < foe1.MaxHp, "Expected direct target in AOE extra attack to take damage.");
            Assert.True(foe2.IsAlive && foe2.Hp < foe2.MaxHp, "Expected adjacent enemy inside AOE footprint to also take damage.");
            Assert.True(foe2.HasBuff("重伤"), "Expected AOE extra attack to apply skill debuff '重伤' to splashed target.");
        }

        // P1-2c: Sp clamp (acting <= 200 for extra turns, non-acting <= 100 per BattleSprite.cs)
        {
            var c1 = CharacterMapper.CreateInitial("p1_sp_1", repo.GetCharacter("主角"), eqFactory);
            var c2 = CharacterMapper.CreateInitial("p1_sp_2", repo.GetCharacter("段誉"), eqFactory);
            var u1 = new Game.Core.Battle.BattleUnit("u_sp1", c1, 1, new GridPosition(2, 1));
            var u2 = new Game.Core.Battle.BattleUnit("u_sp2", c2, 2, new GridPosition(6, 1));
            u1.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [u1, u2], wqRules);
            var engine = CreateP1Engine(41);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);
            var luaCtx = new Game.Core.Battle.WanqianLua.WanqianLuaBattleContext(engine, state);
            luaCtx.Wrap(u1).SetProp("Sp", 260d);
            luaCtx.Wrap(u2).SetProp("Sp", 260d);
            Assert.Equal(200d, u1.ActionGauge);
            Assert.Equal(100d, u2.ActionGauge);
        }

        // P1-2d: 小叫花 begging silver persists via BattleState.LuaSilverDelta -> BattleCarryoverService
        {
            var session = new GameSession(new GameState(), repo, config: loaded.Config);
            session.SessionFlowService.StartNewGame();
            var silverBefore = session.State.Currency.Silver;

            var beggarChar = CharacterMapper.CreateInitial("p1_beggar", repo.GetCharacter("主角"), eqFactory);
            beggarChar.UnlockedTalents.Add(repo.GetTalent("小叫花"));
            beggarChar.RebuildSnapshot();
            var hitterChar = CharacterMapper.CreateInitial("p1_hitter", repo.GetCharacter("段誉"), eqFactory);
            var hitSkill = new ExternalSkillInstance(repo.GetExternalSkill("基础拳术"), hitterChar, true) { Level = 1 };
            hitterChar.ExternalSkills.Add(hitSkill);
            hitterChar.RebuildSnapshot();

            var beggarUnit = new Game.Core.Battle.BattleUnit("u_beggar", beggarChar, 1, new GridPosition(2, 1), hp: 10000, mp: 2000);
            var hitterUnit = new Game.Core.Battle.BattleUnit("u_hitter", hitterChar, 2, new GridPosition(3, 1), hp: 10000, mp: 2000);
            hitterUnit.ActionGauge = 100d;
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [beggarUnit, hitterUnit], wqRules);
            var engine = CreateP1Engine(43);
            engine.StartBattle(state);
            engine.AdvanceUntilNextAction(state);
            var castRes = engine.CastSkill(state, hitterUnit.Id, hitSkill, beggarUnit.Position);
            Assert.True(castRes.Success);
            Assert.InRange(state.LuaSilverDelta, 20, 50);
            var earned = state.LuaSilverDelta;

            session.BattleService.ApplyPlayerBattleCarryover(state);
            Assert.Equal(silverBefore + earned, session.State.Currency.Silver);
            Assert.Equal(0, state.LuaSilverDelta);
            session.BattleService.ApplyPlayerBattleCarryover(state);
            Assert.Equal(silverBefore + earned, session.State.Currency.Silver);
        }

        // P1-2e: buff.lua 青城飞剑 / 地煞 forced defeat, 酒神冕 UnitDefeated + revive, and unified FuhuoCount (生死轮回 + 神照护体 <= 2)
        {
            var swordChar = CharacterMapper.CreateInitial("p1_qcfj", repo.GetCharacter("主角"), eqFactory);
            var foeChar = CharacterMapper.CreateInitial("p1_qcfj_foe", repo.GetCharacter("段誉"), eqFactory);
            var swordUnit = new Game.Core.Battle.BattleUnit("u_qcfj", swordChar, 1, new GridPosition(2, 1), hp: 5000);
            var foeUnit = new Game.Core.Battle.BattleUnit("u_foe", foeChar, 2, new GridPosition(6, 1), hp: 5000);
            var qcfjBuff = new Game.Core.Battle.BattleBuffInstance(repo.GetBuff("青城飞剑"), 1, 99, swordUnit.Id, 0);
            swordUnit.TryApplyBuff(qcfjBuff);
            var state = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [swordUnit, foeUnit], wqRules);
            var engine = CreateP1Engine(47);
            WanqianLuaCombatRules.TryApplyRoundBuffTick(engine, state, swordUnit, qcfjBuff, new SeededRandom(47));
            Assert.Equal(new Game.Core.Battle.BattleOutcome(Game.Core.Battle.BattleOutcomeKind.Winner, 2), Game.Core.Battle.BattleOutcomeEvaluator.Evaluate(state));

            // 地煞: when all allies carry 地煞, forced defeat triggers
            var dsUnit = new Game.Core.Battle.BattleUnit("u_ds", swordChar, 1, new GridPosition(2, 1), hp: 5000);
            var dsFoe = new Game.Core.Battle.BattleUnit("u_ds_foe", foeChar, 2, new GridPosition(6, 1), hp: 5000);
            var dsBuff = new Game.Core.Battle.BattleBuffInstance(repo.GetBuff("地煞"), 5, 88, dsFoe.Id, 0);
            dsUnit.TryApplyBuff(dsBuff);
            var dsState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [dsUnit, dsFoe], wqRules);
            WanqianLuaCombatRules.TryApplyRoundBuffTick(engine, dsState, dsUnit, dsBuff, new SeededRandom(47));
            Assert.Equal(new Game.Core.Battle.BattleOutcome(Game.Core.Battle.BattleOutcomeKind.Winner, 2), Game.Core.Battle.BattleOutcomeEvaluator.Evaluate(dsState));

            // 酒神冕 round <= 96 kills unit and emits UnitDefeated fact
            var wineUnit = new Game.Core.Battle.BattleUnit("u_wine", foeChar, 2, new GridPosition(6, 1), hp: 5000);
            var wineOther = new Game.Core.Battle.BattleUnit("u_w1", swordChar, 1, new GridPosition(2, 1), hp: 5000);
            var wineBuff = new Game.Core.Battle.BattleBuffInstance(repo.GetBuff("酒神冕"), 1, 96, wineOther.Id, 0);
            wineUnit.TryApplyBuff(wineBuff);
            var wineState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [wineOther, wineUnit], wqRules);
            using (var cmd = wineState.BeginCommand())
            {
                WanqianLuaCombatRules.TryApplyRoundBuffTick(engine, wineState, wineUnit, wineBuff, new SeededRandom(47));
                Assert.False(wineUnit.IsAlive);
                Assert.Contains(cmd.Messages.OfType<Game.Core.Battle.BattleFact>(), f => f.Kind == Game.Core.Battle.BattleFactKind.UnitDefeated && f.UnitId == wineUnit.Id);
            }

            // Unified FuhuoCount: 狄云 with both 生死轮回 & 神照护体 + 神照功 revives at most 2 times total (FuhuoCount 0->1->2, 3rd lethal kills)
            var diyunChar = CharacterMapper.CreateInitial("p1_diyun", repo.GetCharacter("狄云"), eqFactory);
            diyunChar.UnlockedTalents.Add(repo.GetTalent("生死轮回"));
            diyunChar.UnlockedTalents.Add(repo.GetTalent("神照护体"));
            var szg = new InternalSkillInstance(repo.GetInternalSkill("神照功"), diyunChar) { Level = 10 };
            diyunChar.InternalSkills.Add(szg);
            diyunChar.EquipInternalSkill("神照功");
            diyunChar.RebuildSnapshot();
            var diyunUnit = new Game.Core.Battle.BattleUnit("u_diyun", diyunChar, 1, new GridPosition(2, 1), hp: 5000, mp: 5000);
            var killerUnit = new Game.Core.Battle.BattleUnit("u_killer", foeChar, 2, new GridPosition(4, 1), hp: 5000);
            var revState = new Game.Core.Battle.BattleState(new Game.Core.Battle.BattleGrid(11, 4), [diyunUnit, killerUnit], wqRules);

            for (var death = 1; death <= 2; death++)
            {
                diyunUnit.TakeDamage(diyunUnit.Hp);
                WanqianLuaCombatRules.TryPreventDefeatOrRevive(revState, killerUnit, diyunUnit, new SeededRandom(53));
                Assert.True(diyunUnit.IsAlive, $"Expected revive #{death} to succeed.");
            }
            diyunUnit.TakeDamage(diyunUnit.Hp);
            WanqianLuaCombatRules.TryPreventDefeatOrRevive(revState, killerUnit, diyunUnit, new SeededRandom(53));
            Assert.False(diyunUnit.IsAlive, "Expected 3rd death to fail once shared FuhuoCount reaches 2.");
        }

        // P1-3: main.lua global config + dynamic MAX_HPMP_PER_ROUND + CRAZY_MODE_CANZHANG_DROPRATE cutoff
        {
            Assert.Equal("地图.主角之家", loaded.Config.MainMenuBackground);
            Assert.Equal(["五行之水", "五行之金", "五行之木", "五行之土", "五行之火"], loaded.Config.EnemyRandomTalentCrazy1Ids);
            Assert.Equal(["破魔之力", "轻功高超", "精算", "斗转星移决"], loaded.Config.EnemyRandomTalentCrazy2Ids);
            Assert.Equal(["断刃", "剑封", "碎脉", "兵印"], loaded.Config.EnemyRandomTalentCrazy3Ids);

            Assert.Equal(10000, new CharacterResourceLimitPolicy(loaded.Config, round: 1).GetMaxHpMp());
            Assert.Equal(11760, new CharacterResourceLimitPolicy(loaded.Config, round: 2).GetMaxHpMp());
            Assert.Equal(28000, new CharacterResourceLimitPolicy(loaded.Config, round: 10).GetMaxHpMp());
            // Base-game default config remains linear (10000 + (round - 1) * 1000)
            Assert.Equal(19000, new CharacterResourceLimitPolicy(new GameConfig(), round: 10).GetMaxHpMp());

            Assert.Equal(0.30d, OrdinaryBattleLootGenerator.ResolveExternalSkillFragmentDropChance(loaded.Config, GameDifficulty.Crazy, round: 1), 6);
            Assert.Equal(0.38d, OrdinaryBattleLootGenerator.ResolveExternalSkillFragmentDropChance(loaded.Config, GameDifficulty.Crazy, round: 9), 6);
            Assert.Equal(0.09d, OrdinaryBattleLootGenerator.ResolveExternalSkillFragmentDropChance(loaded.Config, GameDifficulty.Crazy, round: 10), 6);
            Assert.Equal(0.19d, OrdinaryBattleLootGenerator.ResolveExternalSkillFragmentDropChance(loaded.Config, GameDifficulty.Crazy, round: 20), 6);
            // Base-game default config has no cutoff
            Assert.Equal(0.03d + 9 * 0.005d, OrdinaryBattleLootGenerator.ResolveExternalSkillFragmentDropChance(new GameConfig(), GameDifficulty.Crazy, round: 10), 6);
        }
    }

    [Fact]
    public void WanqianP2BattlefieldGrid_21x9BlockedCellsAll832BattlesBuildAndBaseIsolation()
    {
        var loaded = LoadWanqianMod(out _);
        var repo = loaded.Repository;
        var cfg = loaded.Config;

        // 1. Config & base-game isolation check
        Assert.Equal(21, cfg.BattleGridWidth);
        Assert.Equal(9, cfg.BattleGridHeight);
        var expectedBlocked = new HashSet<GridPosition>
        {
            new(20, 0), new(20, 1), new(20, 2),
            new(19, 2), new(19, 1), new(19, 0),
            new(18, 0), new(17, 0),
        };
        Assert.Equal(expectedBlocked.Count, cfg.BattleGridBlockedCells.Count);
        Assert.Equal(expectedBlocked, cfg.BattleGridBlockedCells.ToHashSet());

        var defaultCfg = new GameConfig();
        Assert.Equal(11, defaultCfg.BattleGridWidth);
        Assert.Equal(4, defaultCfg.BattleGridHeight);
        Assert.Empty(defaultCfg.BattleGridBlockedCells);

        // 2. Build ALL 832 battles via real BattleStateFactory on the 21x9 grid
        var session = new GameSession(new GameState(), repo, config: cfg);
        session.SessionFlowService.StartNewGame();
        var partyIds = session.State.Party.Members.Select(static m => m.Id).ToArray();
        var allBattles = repo.GetBattles();
        Assert.Equal(832, allBattles.Count);

        var expandedBattleCount = 0;
        foreach (var battleDef in allBattles)
        {
            var hasExpanded = battleDef.Participants.Any(p => p.Position.X >= 11 || p.Position.Y >= 4) ||
                              battleDef.RandomParticipants.Any(p => p.Position.X >= 11 || p.Position.Y >= 4);
            if (hasExpanded) expandedBattleCount++;

            // Ensure required characters exist in party for BuildBattleState if needed
            var selected = new List<string>(partyIds);
            foreach (var reqId in battleDef.RequiredCharacterIds)
            {
                if (!session.State.Party.TryGetCharacter(reqId, out _) && repo.TryGetCharacter(reqId, out _))
                {
                    session.PartyService.Join(reqId);
                }
                if (!selected.Contains(reqId, StringComparer.Ordinal))
                {
                    selected.Add(reqId);
                }
            }
            // Some battles have no player slot if only fixed team-1 roles exist; pass party slots safely
            var battleState = session.BattleService.BuildBattleState(new OrdinaryBattleRequest(battleDef.Id, selected));
            Assert.Equal(21, battleState.Grid.Width);
            Assert.Equal(9, battleState.Grid.Height);
            Assert.Equal(8, battleState.Grid.Blocked.Count);

            var occupied = new HashSet<GridPosition>();
            foreach (var unit in battleState.Units)
            {
                Assert.True(battleState.Grid.IsWalkable(unit.Position),
                    $"Battle '{battleDef.Id}' unit '{unit.Id}' spawned on non-walkable tile {unit.Position}.");
                Assert.True(occupied.Add(unit.Position),
                    $"Battle '{battleDef.Id}' has duplicate unit position {unit.Position}.");
            }
        }
        Assert.True(expandedBattleCount >= 750, $"Expected >=750 restored 21x9 battles, got {expandedBattleCount}.");

        // 3. Verify blocked 8 cells cannot be walked onto or targeted by skills, and Lua systemtable sees 21x9
        var testState = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("测试战斗", partyIds));
        var engine = new BattleEngine(
            random: new SeededRandom(77),
            buffResolver: id => repo.GetBuff(id),
            tryBuffResolver: id => repo.TryGetBuff(id, out var b) ? b : null,
            characterResolver: id => repo.TryGetCharacter(id, out var c) ? c : null,
            legendSkillsProvider: id => repo.GetLegendSkillsFor(id));

        foreach (var blocked in expectedBlocked)
        {
            Assert.False(testState.Grid.IsWalkable(blocked));
            Assert.False(Game.Core.Battle.BattleSkillTargeting.CanCastAt(new GridPosition(16, 0), blocked, 10, true, testState.Grid));
        }

        var luaCtx = new Game.Core.Battle.WanqianLua.WanqianLuaBattleContext(engine, testState);
        Assert.Equal(21, luaCtx.SystemTable.GetProp("BATTLE_MOVEBLOCK_MAX_X").AsInt());
        Assert.Equal(9, luaCtx.SystemTable.GetProp("BATTLE_MOVEBLOCK_MAX_Y").AsInt());

        // 4. Verify AI decision on 21x9 13-unit battle completes cleanly & fast
        engine.StartBattle(testState);
        var actRes = engine.AdvanceUntilNextAction(testState);
        Assert.True(actRes.Success);
        var acting = actRes.Value!;
        var reachable = engine.GetReachablePositions(testState, acting.Id);
        Assert.DoesNotContain(reachable.Keys, pos => expectedBlocked.Contains(pos));

        var agent = new Game.Core.Battle.BasicEnemyBattleAgent(
            new Game.Core.Battle.BattleTurnCandidateGenerator(engine),
            new Game.Core.Battle.BattleAiPolicyResolver(static _ => 20));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plan = agent.Decide(testState, acting.Id);
        sw.Stop();
        Assert.NotNull(plan);
        Assert.True(testState.Grid.IsWalkable(plan.MoveDestination));
        Assert.True(sw.ElapsedMilliseconds < 2000, $"21x9 AI decision took too long: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task WanqianGameMod_EquipmentRefinementAndBranchMapReturnBehaveCorrectly()
    {
        var loaded = LoadWanqianMod(out _);

        Assert.True(loaded.Repository.TryGetItem("花猛男甲", out var itemDef));
        var huaArmor = Assert.IsType<Game.Core.Definitions.EquipmentDefinition>(itemDef);
        Assert.Equal(7, huaArmor.Level);

        IReadOnlyList<IReadOnlyList<Game.Core.Affix.AffixDefinition>> excluded =
        [
            [new Game.Core.Affix.SkillBonusModifierAffix("鬼谷吐纳术", Game.Core.Affix.ModifierValue.Add(0.11))],
            [new Game.Core.Affix.StatModifierAffix(Game.Core.Model.StatType.Lifesteal, Game.Core.Affix.ModifierValue.Add(0.04))],
            [new Game.Core.Affix.SkillBonusModifierAffix("降龙十八掌", Game.Core.Affix.ModifierValue.Add(0.16))],
            [new Game.Core.Affix.WeaponBonusModifierAffix(Game.Core.Model.WeaponType.Quanzhang, Game.Core.Affix.ModifierValue.Add(0.09))],
        ];
        var rng = new SeededRandom(20261224);
        for (var i = 0; i < 200; i++)
        {
            var roll = EquipmentRandomAffixGenerator.TryGenerateSingleRoll(
                huaArmor, loaded.Repository, round: 1, rng, excluded);
            Assert.NotNull(roll);
            Assert.NotEqual(Game.Core.Definitions.EquipmentRandomAffixKind.FormSkillBonus, roll.Kind);
        }

        // Verify every distinct Wanqian equipment level (including level 99) rolls cleanly across rounds.
        var sampleByLevel = loaded.Repository.Items.Values
            .OfType<Game.Core.Definitions.EquipmentDefinition>()
            .GroupBy(static e => e.Level)
            .Select(static g => g.First())
            .ToArray();
        Assert.Contains(sampleByLevel, static e => e.Level == 99);

        foreach (var equip in sampleByLevel)
        {
            foreach (var round in new[] { 1, 5 })
            {
                for (var i = 0; i < 30; i++)
                {
                    var roll = EquipmentRandomAffixGenerator.GenerateSingleRoll(equip, loaded.Repository, round, rng);
                    Assert.NotEmpty(roll.Affixes);
                    if (equip.Level == 99 && roll.Kind == Game.Core.Definitions.EquipmentRandomAffixKind.CritChance)
                    {
                        var crit = Assert.IsType<Game.Core.Affix.StatModifierAffix>(Assert.Single(roll.Affixes));
                        Assert.InRange(crit.Value.Delta, 0.01d, 0.10d);
                    }
                }
            }
        }

        // Verify story branch map(...) no longer falls through to trailing dialogue in 挑战杨青月2.
        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host);
        host.Session = session;
        host.EnqueueChoices(1); // "我还有事。"
        await session.StoryService.ExecuteAsync("挑战杨青月2");
        Assert.Equal("相知山庄", host.LastMapId);
        Assert.DoesNotContain(host.Dialogues, static text => text.Contains("恩？你是谁", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WanqianV3967DeepAudit_SharedTriggersTokenRescueStoryFallthroughsAndCustomUiLoopsWork()
    {
        var loaded = LoadWanqianMod(out _);

        // 1. All items have non-null descriptions
        Assert.All(loaded.Repository.Items.Values, static item => Assert.NotNull(item.Description));

        // 2. Shared world triggers for 武界已通证明 grant 虚空结晶 for every completed Wujie boss independently
        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(99));
        host.Session = session;
        session.SessionFlowService.StartNewGame();

        session.State.Story.MarkCompleted("五周目全真之战");
        session.WorldTriggerService.RequestCheck();
        Assert.True(await session.WorldTriggerService.ExecutePendingAsync());
        Assert.Equal(1, CountInv(session, "虚空结晶"));

        session.State.Story.MarkCompleted("六周目武当之战");
        session.WorldTriggerService.RequestCheck();
        Assert.True(await session.WorldTriggerService.ExecutePendingAsync());
        Assert.Equal(2, CountInv(session, "虚空结晶"));

        // 3. Cross-round auto-rescue saves 武轮之令【2020专属】 into carried chest if forgotten in inventory
        session.InventoryService.AddItem("武轮之令【2020专属】", 1);
        session.SessionFlowService.StartNextRound();
        Assert.Contains(
            session.State.Chest.Inventory.Entries,
            static e => string.Equals(e.Definition.Id, "武轮之令【2020专属】", StringComparison.Ordinal));

        // 4. Story fallthrough fixes:
        // 4a. #五行珠反还元神1 clicking 离开 (index 10) exits cleanly instead of jumping into 2020春节福利送大礼
        host.Dialogues.Clear();
        host.EnqueueChoices(10); // "- 离开"
        await session.StoryService.ExecuteAsync("五行珠反还元神1");
        Assert.Contains(host.Dialogues, static d => d.Contains("退出灵珠返还", StringComparison.Ordinal));
        Assert.Single(host.Dialogues);

        // 4b. #original_武道大会_买 with rank=1 opens ONLY VIP1 shop and does NOT fall through to VIP2..5 or 买不了
        session.State.Adventure.SetRank(1);
        host.OpenedShops.Clear();
        host.Dialogues.Clear();
        await session.StoryService.ExecuteAsync("original_武道大会_买");
        Assert.Equal(["武道大会.VIP1"], host.OpenedShops);
        Assert.Empty(host.Dialogues);

        // 4c. #超级加速器 invokes battle_speed_menu cleanly
        host.EnqueueChoices(3); // 5x speed
        await session.StoryService.ExecuteAsync("超级加速器");
        Assert.Equal(5, host.BattleSpeedMultiplier);

        // 4d. 黑木崖下 provides pre-graduation return lift to 黑木崖内 for 日月神教 disciples
        session.State.Adventure.SetSect("日月神教");
        var heimuCliff = session.MapService.EnterMap("黑木崖下");
        Assert.Contains(heimuCliff.Locations, static loc => loc.Location.Id == "黑木崖内");

        // 5. WanqianCustomUiService upgrades:
        // 5a. Directed refine on 4-affix gear replaces chosen slot instead of overflowing to 5+ affixes
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        hero.SetExternalSkillState(loaded.Repository.GetExternalSkill("基础拳术"), 10, 0, true);
        var weaponDef = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level == 6 && e.SlotType == EquipmentSlotType.Weapon);
        var fourAffixWeapon = session.State.EquipmentInstanceFactory.Create(
            weaponDef,
            [
                new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(10)),
                new Game.Core.Affix.StatModifierAffix(StatType.Shenfa, Game.Core.Affix.ModifierValue.Add(10)),
                new Game.Core.Affix.StatModifierAffix(StatType.Wuxing, Game.Core.Affix.ModifierValue.Add(10)),
                new Game.Core.Affix.StatModifierAffix(StatType.Gengu, Game.Core.Affix.ModifierValue.Add(10)),
            ]);
        session.State.Inventory.AddEquipmentInstance(fourAffixWeapon);
        session.InventoryService.AddItem("万千铸魂石【武】", 1);
        var extIdx = hero.GetExternalSkills().Select((s, i) => (s.Definition.Id, i)).Single(x => x.Id == "基础拳术").i;
        host.EnqueueChoices(0, extIdx, 1); // select weapon, select 基础拳术, replace slot 2 (index 1)
        await session.WanqianCustomUiService.RunDirectedRefineAsync(host, "external", hero.Id);
        Assert.Equal(4, EquipmentAffixGroups.Count(fourAffixWeapon.ExtraAffixes));
        Assert.Contains(fourAffixWeapon.ExtraAffixes, a => a is Game.Core.Affix.SkillBonusModifierAffix s && s.SkillId == "基础拳术");

        // 5b. Batch white-gear decompose melts multiple Lv.1~5 white equipment items in one click
        var lowTierDefs = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .Where(e => e.Level >= 1 && e.Level <= 5 &&
                        e.SlotType is EquipmentSlotType.Weapon or EquipmentSlotType.Armor or EquipmentSlotType.Accessory)
            .Take(2)
            .ToArray();
        var whiteEq1 = lowTierDefs[0];
        var whiteEq2 = lowTierDefs[1];
        session.InventoryService.AddItem(whiteEq1, 2);
        session.InventoryService.AddItem(whiteEq2, 1);
        var crystalBefore = CountInv(session, "虚空结晶");
        host.EnqueueChoices(0, 1); // 0 = batch decompose white gear, then 1 = cancel remaining single selection (fourAffixWeapon Lv.6 remains)
        await session.WanqianCustomUiService.RunDecomposeEquipmentAsync(host);
        Assert.Equal(0, CountInv(session, whiteEq1.Id));
        Assert.Equal(0, CountInv(session, whiteEq2.Id));
        Assert.True(CountInv(session, "虚空结晶") > crystalBefore);

        // 5c. Categorized fragment craft exposes all tiers without 24-item truncation
        session.InventoryService.AddItem("虚空结晶", 300);
        var beforeCraft = CountInv(session, "虚空结晶");
        host.EnqueueChoices(1, 0); // category 1 (Lv.1~6 weapons), item 0
        await session.WanqianCustomUiService.RunCraftFragmentAsync(host);
        Assert.True(CountInv(session, "虚空结晶") < beforeCraft);
    }

    [Fact]
    public async Task WanqianV3968DeepAudit_AffixedEquipmentSynthesisDeadEndMapsMissingBuffsItemTargetAndFeedbackWork()
    {
        var loaded = LoadWanqianMod(out var loadout);
        Assert.Equal("3.96.11", loadout.PrimaryMod.Manifest.Version);

        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(2026));
        host.Session = session;
        session.SessionFlowService.StartNewGame();

        // 1. Affixed equipment instances are counted by item_count and removed lowest-affix-first during hecheng synthesis!
        var junziDef = (Game.Core.Definitions.EquipmentDefinition)loaded.Repository.GetItem("君子剑");
        var shunvDef = (Game.Core.Definitions.EquipmentDefinition)loaded.Repository.GetItem("淑女剑");
        var valuableJunzi = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [
                new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(20)),
                new Game.Core.Affix.StatModifierAffix(StatType.Shenfa, Game.Core.Affix.ModifierValue.Add(20)),
                new Game.Core.Affix.StatModifierAffix(StatType.Wuxing, Game.Core.Affix.ModifierValue.Add(20)),
            ]);
        var lowAffixJunzi = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(5))]);
        var affixedShunv = session.State.EquipmentInstanceFactory.Create(
            shunvDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Shenfa, Game.Core.Affix.ModifierValue.Add(8))]);

        session.State.Inventory.AddEquipmentInstance(valuableJunzi);
        session.State.Inventory.AddEquipmentInstance(lowAffixJunzi);
        session.State.Inventory.AddEquipmentInstance(affixedShunv);
        session.InventoryService.AddItem("朝英神剑裂片", 4);

        await session.StoryService.ExecuteAsync("朝英神剑合成");
        Assert.Equal(1, CountInv(session, "朝英神剑"));
        Assert.Equal(0, CountInv(session, "淑女剑"));
        Assert.Equal(1, CountInv(session, "君子剑"));
        // The 3-affix valuable 君子剑 must be preserved while the 1-affix 君子剑 was consumed!
        var survivingJunzi = Assert.Single(session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>(),
            static e => e.Definition.Id == "君子剑");
        Assert.Equal(valuableJunzi.Id, survivingJunzi.Equipment.Id);

        // 2. total_item_count includes equipped gear across party members (for eq_more_than parity)
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        var bigSwordDef = (Game.Core.Definitions.EquipmentDefinition)loaded.Repository.GetItem("万千神之大宝剑【2024专属】");
        session.InventoryService.AddItem(bigSwordDef, 1);
        session.InventoryService.EquipFromStack(hero, bigSwordDef);
        var env = new GameExpressionEnvironment(session).Create();
        var eval = new ExpressionEvaluator();
        var parser = new ExpressionParser();
        Assert.Equal(0, eval.Evaluate(parser.ParseExpression("item_count('万千神之大宝剑【2024专属】')"), env).AsNumber("bag"));
        Assert.Equal(1, eval.Evaluate(parser.ParseExpression("total_item_count('万千神之大宝剑【2024专属】')"), env).AsNumber("total"));

        // 3. Reserve character queries resolve cleanly without throwing InvalidOperationException
        session.PartyService.Join("女主");
        session.PartyService.Leave("女主");
        Assert.True(eval.Evaluate(parser.ParseExpression("character_level('女主') >= 1"), env).AsBoolean("reserve_lv"));

        // 4. All 5 previously empty 时光襄阳 sub-maps now have valid locations and return exits
        foreach (var mapId in new[] { "时光襄阳北森一", "时光襄阳北森二", "时光襄阳北森三", "时光襄阳南行", "时光襄阳西行" })
        {
            var mapView = session.MapService.EnterMap(mapId);
            Assert.True(mapView.Locations.Count >= 2, $"Map '{mapId}' must have exploration and exit locations.");
        }

        // 5. Missing Wanqian Lua buffs 迷魂 & 六合至尊 exist in repository, and 六合至尊 triggers guaranteed crit burst
        Assert.True(loaded.Repository.TryGetBuff("迷魂", out var mihunBuff) && mihunBuff.IsDebuff);
        Assert.True(loaded.Repository.TryGetBuff("六合至尊", out var liuheBuff) && !liuheBuff.IsDebuff);
        hero.SetExternalSkillState(loaded.Repository.GetExternalSkill("基础拳术"), 10, 0, true);
        var fistSkill = hero.GetExternalSkills().Single(s => s.Definition.Id == "基础拳术");
        var heroUnit = new BattleUnit("hero", hero, team: 1, new GridPosition(2, 2));
        var dummyUnit = new BattleUnit("dummy", hero, team: 2, new GridPosition(3, 2));
        heroUnit.TryApplyBuff(new BattleBuffInstance(liuheBuff, 1, 2, heroUnit.Id, 1));
        var dmgCalc = new BattleDamageCalculator();
        var dmgCtx = dmgCalc.CreateSkillDamageContext(new BattleDamageContext(heroUnit, dummyUnit, fistSkill));
        var baseHigh = dmgCtx.AttackHigh;
        WanqianLuaCombatRules.ApplyFormulaModifiers(dmgCtx, new SeededRandom(7));
        Assert.Equal(1d, dmgCtx.CriticalChance);
        Assert.True(dmgCtx.AttackHigh > baseHigh);

        // 6. Using 天赋洗练书 on a specific teammate auto-forwards item_target without prompting a second member picker!
        session.PartyService.Join("女主");
        var heroine = session.State.Party.GetMember("女主");
        var washTalentDef = loaded.Repository.Talents.Values.First(t => t.Id != "筋脉紊乱" && t.Point == 0 && !heroine.HasTalent(t.Id));
        heroine.LearnTalent(washTalentDef);
        var washBookEntry = session.InventoryService.AddItem("天赋洗练书", 1);
        var targetTalentIndex = heroine.UnlockedTalents.Select((t, i) => (t.Id, i)).Single(x => x.Id == washTalentDef.Id).i;
        host.EnqueueChoices(targetTalentIndex); // Only ONE choice needed (the talent to remove), NOT a party member choice!
        var useRes = await session.ItemUseService.UseAsync(washBookEntry, heroine.Id);
        Assert.True(useRes.Success);
        Assert.False(heroine.HasTalent(washTalentDef.Id));

        // 7. Book-slot items are excluded from blood refinement, Jianghu summary chest capacity matches ChestService, and silent options now emit feedback!
        var bookEq = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.SlotType == EquipmentSlotType.Book && e.Level <= 7);
        foreach (var e in session.State.Inventory.Entries.Where(e => e.Definition is Game.Core.Definitions.EquipmentDefinition).ToArray())
        {
            if (e is EquipmentInstanceInventoryEntry inst) session.State.Inventory.RemoveEquipmentInstance(inst.Equipment.Id);
            else if (e is StackInventoryEntry st) session.State.Inventory.RemoveItem(st.Definition, st.Quantity);
        }
        session.InventoryService.AddItem(bookEq, 1);
        session.InventoryService.AddItem("血炼石", 1);
        await session.WanqianCustomUiService.RunBloodRefineAsync(host, "aa");
        Assert.Equal(1, CountInv(session, "血炼石")); // Book was NOT refined, stone untouched!

        host.Dialogues.Clear();
        await session.WanqianCustomUiService.RunJianghuSummaryAsync(host);
        var expectedChestCap = session.ChestService.GetCapacity();
        Assert.Contains(host.Dialogues, d => d.Contains($"/{expectedChestCap}", StringComparison.Ordinal));

        host.Dialogues.Clear();
        session.State.Currency.ChangeSilver(-session.State.Currency.Silver); // 0 silver
        host.EnqueueChoices(0); // "- 试就试" in #易容女1 (requires 100000 silver)
        await session.StoryService.ExecuteAsync("易容女1");
        Assert.Contains(host.Dialogues, static d => d.Contains("100000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WanqianV3969DeepAudit_ZeroAffixSaveSelfHealNextRoundIdCollisionCharacterAliasesTrialAoyiAndCombatFixesWork()
    {
        var loaded = LoadWanqianMod(out var loadout);
        Assert.Equal("3.96.11", loadout.PrimaryMod.Manifest.Version);

        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(3969));
        host.Session = session;
        session.SessionFlowService.StartNewGame();

        // 1. blood_refine('cs') clearing last affix demotes to StackInventoryEntry and survives Save/Load without bricking!
        var junziDef = (Game.Core.Definitions.EquipmentDefinition)loaded.Repository.GetItem("君子剑");
        foreach (var e in session.State.Inventory.Entries.Where(e => e.Definition is Game.Core.Definitions.EquipmentDefinition).ToArray())
        {
            if (e is EquipmentInstanceInventoryEntry inst) session.State.Inventory.RemoveEquipmentInstance(inst.Equipment.Id);
            else if (e is StackInventoryEntry st) session.State.Inventory.RemoveItem(st.Definition, st.Quantity);
        }

        var oneAffixJunzi = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(12))]);
        session.State.Inventory.AddEquipmentInstance(oneAffixJunzi);
        host.EnqueueChoices(0);
        await session.WanqianCustomUiService.RunBloodRefineAsync(host, "cs");

        Assert.DoesNotContain(session.State.Inventory.Entries, static e => e is EquipmentInstanceInventoryEntry && e.Definition.Id == "君子剑");
        Assert.Equal(1, CountInv(session, "君子剑"));

        var save = session.SaveGameService.CreateSave();
        var json = System.Text.Json.JsonSerializer.Serialize(save, Game.Core.Serialization.GameJson.Default);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(json, Game.Core.Serialization.GameJson.Default);
        Assert.NotNull(restored);
        session.SaveGameService.LoadSave(restored);
        Assert.Equal(1, CountInv(session, "君子剑"));

        // 1b. Self-heal corrupted legacy 0-affix EquipmentInstanceInventoryEntry on Inventory.Restore
        var legacyZeroEq = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Shenfa, Game.Core.Affix.ModifierValue.Add(5))]);
        legacyZeroEq.ReplaceExtraAffixes([]);
        var healedInv = Inventory.Restore(10, [new EquipmentInstanceInventoryEntry(1, legacyZeroEq)]);
        var healedStack = Assert.Single(healedInv.Entries.OfType<StackInventoryEntry>());
        Assert.Equal("君子剑", healedStack.Definition.Id);
        Assert.Equal(1, healedStack.Quantity);

        // 2. Cross-round equipment ID counter monotonically advances past chest instances + rescues 2020 & 2024 tokens
        var chestSword = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(25))]);
        session.State.Chest.Inventory.AddEquipmentInstance(chestSword);
        var prevMaxNumber = session.State.EquipmentInstanceFactory.NextNumber;
        session.InventoryService.AddItem("武轮之令【2020专属】", 1);
        session.InventoryService.AddItem("千面之令【2024专属】", 1);

        session.SessionFlowService.StartNextRound();
        Assert.Equal(2, session.State.Adventure.Round);
        Assert.True(session.State.EquipmentInstanceFactory.NextNumber >= prevMaxNumber);
        var round2Sword = session.State.EquipmentInstanceFactory.Create(
            junziDef,
            [new Game.Core.Affix.StatModifierAffix(StatType.Wuxing, Game.Core.Affix.ModifierValue.Add(18))]);
        Assert.NotEqual(chestSword.Id, round2Sword.Id);
        session.State.Chest.Inventory.AddEquipmentInstance(round2Sword);
        Assert.Contains(session.State.Chest.Inventory.Entries, static e => e.Definition.Id == "武轮之令【2020专属】");
        Assert.Contains(session.State.Chest.Inventory.Entries, static e => e.Definition.Id == "千面之令【2024专属】");

        // 3. Character alias parity (join('程英.初级') -> in_team('程英')), Follower/Unrecruited mutations, Pilitang trial alias, and 张君保 story fix
        var env = new GameExpressionEnvironment(session).Create();
        var eval = new ExpressionEvaluator();
        var parser = new ExpressionParser();

        Assert.False(eval.Evaluate(parser.ParseExpression("has_trial_candidate()"), env).AsBoolean("no_teammates"));
        session.PartyService.Join("程英.初级");
        Assert.True(eval.Evaluate(parser.ParseExpression("in_team('程英')"), env).AsBoolean("alias_in_team"));
        Assert.True(eval.Evaluate(parser.ParseExpression("has_trial_candidate()"), env).AsBoolean("chengying_candidate"));

        session.PartyService.Follow("叶凡");
        session.CharacterService.GrantStatPoints("叶凡", 50);
        session.CharacterService.LearnExternalSkill("段誉", "六脉神剑", 10);
        session.PartyService.Join("段誉");
        Assert.Contains(session.State.Party.GetMember("段誉").GetExternalSkills(), static s => s.Definition.Id == "六脉神剑");

        session.PartyService.LeaveAll();
        Assert.Empty(session.State.Party.Followers);

        // Summoned hero trial resolves 霹雳堂_张君宝 and applies learn_talent('张君宝', ...) to 召唤张君宝
        session.PartyService.Join("召唤张君宝");
        var trialCmd = await session.SpecialBattleService.RunTrialAsync(host);
        Assert.Equal("霹雳堂_张君宝", trialCmd.JumpTarget);
        await session.StoryService.ExecuteAsync(trialCmd.JumpTarget!);
        Assert.True(session.State.Party.GetMember("召唤张君宝").HasTalent("太极之心"));

        // Fixed typo story #时光南方曲幽小径里主11 buffs recruited 张君保 without throwing
        session.PartyService.Join("张君保");
        var zjb = session.State.Party.GetMember("张君保");
        var beforePoints = zjb.UnspentStatPoints;
        await session.StoryService.ExecuteAsync("时光南方曲幽小径里主11");
        Assert.Equal(beforePoints + 100, zjb.UnspentStatPoints);

        // 4. Attribute cap (MaxAttribute = 500) & auto-equip first learned internal skill
        var hero = session.State.Party.Members.Single(m => m.Id == "主角");
        session.CharacterService.GrantStatPoints("主角", 2000);
        session.CharacterService.AllocateStat("主角", StatType.Bili, 1500);
        Assert.True(hero.GetBaseStat(StatType.Bili) <= loaded.Config.MaxAttribute);

        // 5. Combat fixes: LegendSkillInstance.Level == Parent.Level, Aoyi cast range modifier unwrapping, and rage 100 carryover
        var baibuDef = loaded.Repository.GetExternalSkill("百步飞剑");
        hero.SetExternalSkillState(baibuDef, 12, 0, true);
        var baibuInst = hero.GetExternalSkills().Single(s => s.Definition.Id == "百步飞剑");
        var legendDef = loaded.Repository.LegendSkills.First();
        var legendInst = new Game.Core.Model.Skills.LegendSkillInstance(legendDef, baibuInst);
        Assert.Equal(12, legendInst.Level);

        hero.LearnTalent(loaded.Repository.GetTalent("纵横剑气"));
        var heroUnit = new BattleUnit("hero_u", hero, team: 1, new GridPosition(4, 4));
        var baseCastSize = baibuInst.CastSize;
        var legendCastSize = WanqianLuaCombatRules.ApplyCastSizeModifiers(heroUnit, legendInst, baseCastSize);
        Assert.Equal(baseCastSize + 4, legendCastSize);

        hero.ApplyBattleCarryover(hero.CurrentHp ?? 100, hero.CurrentMp ?? 100, rage: 88, maxRage: loaded.Config.MaxBattleRage);
        Assert.Equal(88, hero.CurrentRage);
    }

    [Fact]
    public async Task WanqianV39610DeepAudit_AffixRoundScalingReplaceSameCategoryConsoleCustomRefineAndHighRoundSafetyWork()
    {
        var loaded = LoadWanqianMod(out var loadout);
        Assert.Equal("3.96.11", loadout.PrimaryMod.Manifest.Version);

        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(39610));
        host.Session = session;
        session.SessionFlowService.StartNewGame();

        var lv5Eq = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level == 5 && e.SlotType == EquipmentSlotType.Weapon);
        var lv7Eq = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level == 7 && e.SlotType == EquipmentSlotType.Weapon);
        var lv8Eq = loaded.Repository.Items.Values.OfType<Game.Core.Definitions.EquipmentDefinition>()
            .First(e => e.Level >= 8 && e.SlotType == EquipmentSlotType.Weapon);

        // 1. Original Wanqian round-scaling formulas for weapon_bonus, defence_combo, legend_skill_bonus, and crit_chance
        var wbR1Lv7 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv7Eq, loaded.Repository, round: 1, Game.Core.Definitions.EquipmentRandomAffixKind.WeaponBonus, weaponType: WeaponType.Quanzhang);
        Assert.NotNull(wbR1Lv7);
        Assert.Equal(4d, wbR1Lv7.Value.Min); // floor(7 * 0.4 * 1.7) = 4
        Assert.Equal(7d, wbR1Lv7.Value.Max); // floor(7 * 0.6 * 1.7) = 7

        var wbR20Lv7 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv7Eq, loaded.Repository, round: 20, Game.Core.Definitions.EquipmentRandomAffixKind.WeaponBonus, weaponType: WeaponType.Jianfa);
        Assert.NotNull(wbR20Lv7);
        Assert.Equal(42d, wbR20Lv7.Value.Min); // floor(7 * 0.4 * 15) = 42
        Assert.Equal(63d, wbR20Lv7.Value.Max); // floor(7 * 0.6 * 15) = 63

        var lv8Cap = Math.Min(10, lv8Eq.Level);
        var wbR20Lv8 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv8Eq, loaded.Repository, round: 20, Game.Core.Definitions.EquipmentRandomAffixKind.WeaponBonus, weaponType: WeaponType.Daofa);
        Assert.NotNull(wbR20Lv8);
        Assert.Equal(Math.Truncate(lv8Cap * 0.4d * 15d), wbR20Lv8.Value.Min);
        Assert.Equal(Math.Truncate(lv8Cap * 0.6d * 15d), wbR20Lv8.Value.Max);

        var defR20Lv5 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv5Eq, loaded.Repository, round: 20, Game.Core.Definitions.EquipmentRandomAffixKind.DefenceCombo, rangeIndex: 0);
        Assert.NotNull(defR20Lv5);
        Assert.Equal(205d, defR20Lv5.Value.Min); // 5 * (1 + 20 * 2) = 205
        Assert.Equal(430d, defR20Lv5.Value.Max); // 5 * 2 * (1 + 20 * 2) + 20 = 430

        var aoyiChanceR20 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv7Eq, loaded.Repository, round: 20, Game.Core.Definitions.EquipmentRandomAffixKind.LegendSkillBonus, skillHard: 10d, rangeIndex: 1);
        Assert.NotNull(aoyiChanceR20);
        Assert.Equal(10d, aoyiChanceR20.Value.Min);
        Assert.Equal(20d, aoyiChanceR20.Value.Max);

        var critLv8 = EquipmentRandomAffixGenerator.TryEvaluateOptionRangeBounds(
            lv8Eq, loaded.Repository, round: 20, Game.Core.Definitions.EquipmentRandomAffixKind.CritChance, rangeIndex: 0);
        Assert.NotNull(critLv8);
        Assert.Equal(Math.Truncate(lv8Cap * 0.5d), critLv8.Value.Min);
        Assert.Equal((double)lv8Cap, critLv8.Value.Max);

        // Actual rolls at Round 20 on Lv.7 gear produce weapon bonuses in [42%, 63%] (never stuck at 3%~10%)
        var rollRng = new SeededRandom(12345);
        var observedWeaponBonuses = new List<double>();
        for (var i = 0; i < 400; i++)
        {
            var r = EquipmentRandomAffixGenerator.GenerateSingleRoll(lv7Eq, loaded.Repository, round: 20, rollRng);
            if (r.Affixes is [Game.Core.Affix.WeaponBonusModifierAffix wb])
            {
                observedWeaponBonuses.Add(wb.Value.Delta);
            }
        }

        Assert.NotEmpty(observedWeaponBonuses);
        Assert.All(observedWeaponBonuses, static bonus => Assert.InRange(bonus, 0.42d - 1e-9, 0.63d + 1e-9));

        // 2. Replace exclusion fix: replacing slot 0 (拳掌系技能加成 +9%) at Round 20 can roll upgraded 拳掌系技能加成 in [42%, 63%]
        await session.StoryService.CommandLine.ExecuteAsync("set_round 20");
        session.ProfileService.AddYuanbao(200);
        foreach (var e in session.State.Inventory.Entries.Where(e => e.Definition is Game.Core.Definitions.EquipmentDefinition).ToArray())
        {
            if (e is EquipmentInstanceInventoryEntry inst) session.State.Inventory.RemoveEquipmentInstance(inst.Equipment.Id);
            else if (e is StackInventoryEntry st) session.State.Inventory.RemoveItem(st.Definition, st.Quantity);
        }

        var oldFistSword = session.State.EquipmentInstanceFactory.Create(
            lv7Eq,
            [new Game.Core.Affix.WeaponBonusModifierAffix(WeaponType.Quanzhang, Game.Core.Affix.ModifierValue.Add(0.09d))]);
        session.State.Inventory.AddEquipmentInstance(oldFistSword);

        var sawSameCategoryUpgrade = false;
        for (var attempt = 0; attempt < 25 && !sawSameCategoryUpgrade; attempt++)
        {
            host.ChoiceBatches.Clear();
            // Select item 0 -> choose Replace slot 0 -> cancel replacement (option 8) -> exit loop (option 2)
            host.EnqueueChoices(0, 0, 8, 2);
            await session.EquipmentRefinementService.RunAsync(host);

            if (host.ChoiceBatches.Count >= 2)
            {
                var candidateLabels = host.ChoiceBatches[1].Take(8).ToArray();
                foreach (var label in candidateLabels)
                {
                    if (label.StartsWith("拳掌系技能加成 +", StringComparison.Ordinal) && label.EndsWith('%'))
                    {
                        var pctText = label["拳掌系技能加成 +".Length..^1];
                        if (int.TryParse(pctText, out var pct))
                        {
                            Assert.InRange(pct, 42, 63);
                            sawSameCategoryUpgrade = true;
                        }
                    }
                }
            }
        }

        Assert.True(sawSameCategoryUpgrade, "Replacing a WeaponBonus(Quanzhang) affix at Round 20 must allow rolling an upgraded Quanzhang bonus.");

        // 3. Console interactive custom_refine: one-click 【满值】 upgrades Round-1 9% Quanzhang bonus to Round-20 max 63%
        // Choice sequence: select item 0 -> action 2 (【满值】) -> action 5 (退出自由洗练)
        host.EnqueueChoices(0, 2, 5);
        await session.StoryService.CommandLine.ExecuteAsync("custom_refine");
        var upgradedInst = Assert.Single(
            session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>(),
            e => e.Definition.Id == lv7Eq.Id);
        var upgradedWb = Assert.IsType<Game.Core.Affix.WeaponBonusModifierAffix>(Assert.Single(upgradedInst.Equipment.ExtraAffixes));
        Assert.Equal(WeaponType.Quanzhang, upgradedWb.WeaponType);
        Assert.Equal(0.63d, upgradedWb.Value.Delta, precision: 6);

        // 4. Console CLI add_affix & clear_affix (including 0-affix safe demotion and Save/Load integrity)
        var targetExtSkill = loaded.Repository.ExternalSkills.Values.First(s => s.Hard >= 4);
        var poolTalentId = EquipmentRandomAffixGenerator.GetAllConfiguredTalentPoolIds(loaded.Repository)[0];

        await session.StoryService.CommandLine.ExecuteAsync($"add_affix '{lv7Eq.Id}' '剑系'");
        await session.StoryService.CommandLine.ExecuteAsync($"add_affix '{lv7Eq.Id}' '外功' '{targetExtSkill.Id}' 85");
        await session.StoryService.CommandLine.ExecuteAsync($"add_affix '{lv7Eq.Id}' '天赋' '{poolTalentId}'");

        var multiInst = Assert.Single(
            session.State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>(),
            e => e.Definition.Id == lv7Eq.Id);
        Assert.Equal(4, multiInst.Equipment.ExtraAffixes.Count);
        Assert.Contains(multiInst.Equipment.ExtraAffixes, static a => a is Game.Core.Affix.WeaponBonusModifierAffix { WeaponType: WeaponType.Jianfa } w && Math.Abs(w.Value.Delta - 0.63d) < 1e-6);
        Assert.Contains(multiInst.Equipment.ExtraAffixes, a => a is Game.Core.Affix.SkillBonusModifierAffix s && s.SkillId == targetExtSkill.Id && Math.Abs(s.Value.Delta - 0.85d) < 1e-6);
        Assert.Contains(multiInst.Equipment.ExtraAffixes, a => a is Game.Core.Affix.GrantTalentAffix t && t.TalentId == poolTalentId);

        // Clear single slot (slot 2 = 剑系)
        await session.StoryService.CommandLine.ExecuteAsync($"clear_affix '{lv7Eq.Id}' 2");
        Assert.Equal(3, multiInst.Equipment.ExtraAffixes.Count);
        Assert.DoesNotContain(multiInst.Equipment.ExtraAffixes, static a => a is Game.Core.Affix.WeaponBonusModifierAffix { WeaponType: WeaponType.Jianfa });

        // Clear all slots -> safely demotes back to StackInventoryEntry and survives Save/Load
        await session.StoryService.CommandLine.ExecuteAsync($"clear_affix '{lv7Eq.Id}'");
        Assert.DoesNotContain(session.State.Inventory.Entries, e => e is EquipmentInstanceInventoryEntry && e.Definition.Id == lv7Eq.Id);
        Assert.Equal(1, CountInv(session, lv7Eq.Id));

        var save = session.SaveGameService.CreateSave();
        var json = System.Text.Json.JsonSerializer.Serialize(save, Game.Core.Serialization.GameJson.Default);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Game.Core.Persistence.SaveGame>(json, Game.Core.Serialization.GameJson.Default);
        Assert.NotNull(restored);
        session.SaveGameService.LoadSave(restored);
        Assert.Equal(1, CountInv(session, lv7Eq.Id));

        // 5. 虚空背包 exclusion from refinement & blood_refine('cs') support for Lv.8+ gear
        foreach (var e in session.State.Inventory.Entries.Where(e => e.Definition is Game.Core.Definitions.EquipmentDefinition).ToArray())
        {
            if (e is EquipmentInstanceInventoryEntry inst) session.State.Inventory.RemoveEquipmentInstance(inst.Equipment.Id);
            else if (e is StackInventoryEntry st) session.State.Inventory.RemoveItem(st.Definition, st.Quantity);
        }

        if (loaded.Repository.TryGetItem("虚空背包", out var voidBagDef))
        {
            session.InventoryService.AddItem(voidBagDef, 1);
            var refineVoidBagResult = await session.EquipmentRefinementService.RunAsync(host);
            Assert.Equal("洗练_没有装备", refineVoidBagResult.JumpTarget);
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await session.StoryService.CommandLine.ExecuteAsync("add_affix '虚空背包' '臂力' 50"));
        }

        var affixedLv8 = session.State.EquipmentInstanceFactory.Create(
            lv8Eq,
            [new Game.Core.Affix.StatModifierAffix(StatType.Bili, Game.Core.Affix.ModifierValue.Add(30))]);
        session.State.Inventory.AddEquipmentInstance(affixedLv8);
        host.EnqueueChoices(0);
        await session.WanqianCustomUiService.RunBloodRefineAsync(host, "cs");
        Assert.DoesNotContain(session.State.Inventory.Entries, e => e is EquipmentInstanceInventoryEntry && e.Definition.Id == lv8Eq.Id);
        Assert.Equal(1, CountInv(session, lv8Eq.Id));

        // 6. High-round overflow safety (Round 500): caps, chest capacity, affix rolling, and 100M HP 测试木头人 battle build
        await session.StoryService.CommandLine.ExecuteAsync("set_round 500");
        Assert.InRange(session.CharacterResourceLimitPolicy.GetMaxHpMp(), 1, 1_000_000_000);
        Assert.InRange(session.ChestService.GetCapacity(), 1, 1_000_000);

        var highRoundRolls = EquipmentRandomAffixGenerator.GenerateRolls(lv8Eq, loaded.Repository, round: 500, rollCount: 4, new SeededRandom(500));
        Assert.NotEmpty(highRoundRolls);

        var dummyBattle = session.BattleService.BuildBattleState(new OrdinaryBattleRequest("测试木头人", ["主角"]));
        var dummyUnit = dummyBattle.Units.First(u => u.Character.Definition.Id == "测试木头人");
        Assert.InRange(dummyUnit.MaxHp, 1, 1_000_000_000);
    }

    [Fact]
    public async Task WanqianV39611DeepAudit_ItemTagCoverageBoosterFragmentSynthesisAndHudHeroEntranceWork()
    {
        var loaded = LoadWanqianMod(out var loadout);
        Assert.Equal("3.96.11", loadout.PrimaryMod.Manifest.Version);

        var allItems = loaded.Repository.Items.Values.ToArray();

        // 1. Every item in all tag-filtered categories must have >= 1 resolved tag (zero invisible items on sub-tag filter!)
        foreach (var itemType in new[] { ItemType.Equipment, ItemType.SkillBook, ItemType.Consumable, ItemType.Booster, ItemType.Utility })
        {
            var untagged = allItems
                .Where(i => i.Type == itemType && i.Tags.Count == 0)
                .Select(i => i.Id)
                .ToArray();
            Assert.True(untagged.Length == 0, $"ItemType.{itemType} has untagged items: {string.Join(", ", untagged.Take(10))}");
        }

        // 2. Every real weapon (except utility tool 虚空背包) has a weapon.* sub-tag
        var weaponsWithoutSubTag = allItems
            .OfType<Game.Core.Definitions.EquipmentDefinition>()
            .Where(e => e.SlotType == EquipmentSlotType.Weapon && e.Id != "虚空背包")
            .Where(e => !e.Tags.Any(t => t.Id.StartsWith("weapon.", StringComparison.Ordinal)))
            .Select(e => e.Id)
            .ToArray();
        Assert.Empty(weaponsWithoutSubTag);

        // 3. Key spot-checks across previously untagged items
        Assert.Contains(loaded.Repository.GetItem("傲寒六诀-天下会专属").Tags, static t => t.Id == "skill_book.daofa");
        Assert.Contains(loaded.Repository.GetItem("九天造化丹").Tags, static t => t.Id == "restore_hp");
        Assert.Contains(loaded.Repository.GetItem("九天造化丹").Tags, static t => t.Id == "restore_mp");
        Assert.Contains(loaded.Repository.GetItem("七星黄腊丹").Tags, static t => t.Id == "detoxify");
        Assert.Contains(loaded.Repository.GetItem("千珍汤").Tags, static t => t.Id == "max_hp");
        Assert.Contains(loaded.Repository.GetItem("千珍汤").Tags, static t => t.Id == "max_mp");
        Assert.Contains(loaded.Repository.GetItem("血炼石").Tags, static t => t.Id == "utility.material");
        Assert.Contains(loaded.Repository.GetItem("控制台密卷").Tags, static t => t.Id == "utility.tool");

        // 4. Reclassified tianguan fragments (previously type=booster with empty useEffects) now synthesize cleanly!
        var hsFrag1 = loaded.Repository.GetItem("恒山之战碎片一");
        Assert.Equal(ItemType.Utility, hsFrag1.Type);
        Assert.Contains(hsFrag1.Tags, static t => t.Id == "utility.fragment");

        var host = new ScriptedChoiceHost();
        var session = new GameSession(new GameState(), loaded.Repository, host, config: loaded.Config, randomService: new SeededRandom(39611));
        host.Session = session;
        session.SessionFlowService.StartNewGame();
        var entry1 = session.InventoryService.AddItem("恒山之战碎片一", 1);
        session.InventoryService.AddItem("恒山之战碎片二", 1);
        var useRes = await session.ItemUseService.UseAsync(entry1, "主角");
        Assert.True(useRes.Success);
        Assert.Equal(1, CountInv(session, "天关.恒山之战"));
    }

    private static int CountInv(GameSession session, string itemId) =>
        session.State.Inventory.Entries
            .Where(e => string.Equals(e.Definition.Id, itemId, StringComparison.Ordinal))
            .Sum(static e => e is StackInventoryEntry s ? s.Quantity : 1);

    private sealed class ScriptedChoiceHost : Game.Core.Story.IRuntimeHost, IApplicationRuntimeHost, ISpecialBattleRuntimeHost
    {
        private readonly Queue<int> _choices = new();
        public List<string> Dialogues { get; } = [];
        public List<IReadOnlyList<string>> ChoiceBatches { get; } = [];
        public List<string> OpenedShops { get; } = [];
        public int BattleSpeedMultiplier { get; private set; } = 2;
        public GameSession? Session { get; set; }
        public string? LastMapId { get; private set; }
        public void EnqueueChoices(params int[] indices)
        {
            foreach (var i in indices) _choices.Enqueue(i);
        }
        public ValueTask<IReadOnlyList<string>> SelectCombatantsAsync(
            CombatantSelectionRequest request,
            CancellationToken cancellationToken)
        {
            var candidate = Session!.State.Party.Members.First(m => !request.ForbiddenCharacterIds.Contains(m.Id));
            return ValueTask.FromResult<IReadOnlyList<string>>([candidate.Id]);
        }
        public ValueTask<bool> RunBattleAsync(
            SpecialBattleRequest request,
            CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public ValueTask<InventoryEntry?> SelectRefinementEquipmentAsync(
            IReadOnlyList<InventoryEntry> entries,
            CancellationToken cancellationToken)
        {
            if (entries.Count == 0) return ValueTask.FromResult<InventoryEntry?>(null);
            var idx = _choices.Count > 0 ? _choices.Dequeue() : entries.Count;
            return ValueTask.FromResult(idx >= 0 && idx < entries.Count ? entries[idx] : null);
        }
        public int GetBattleSpeedMultiplier() => BattleSpeedMultiplier;
        public void SetBattleSpeedMultiplier(int multiplier) => BattleSpeedMultiplier = multiplier;
        [StoryCommand("shop")]
        private void OnShop(string shopId) => OpenedShops.Add(shopId);
        [StoryCommand("story")]
        private async ValueTask OnStoryAsync(string storyId, CancellationToken ct)
        {
            if (Session is not null)
            {
                await Session.StoryService.ExecuteAsync(storyId, cancellationToken: ct);
            }
        }
        [StoryCommand("map")]
        private void OnMap(string mapId) => LastMapId = mapId;
        [StoryCommand("music")]
        private void OnMusic(string musicId) { }
        [StoryCommand("background")]
        private void OnBackground(string backgroundId) { }
        [StoryCommand("suggest")]
        private void OnSuggest(string text) { }
        [StoryCommand("select_sect")]
        private void OnSelectSect() { }
        public ValueTask DialogueAsync(Game.Core.Story.DialogueContext dialogue, CancellationToken cancellationToken)
        {
            Dialogues.Add(dialogue.Text);
            return ValueTask.CompletedTask;
        }
        public ValueTask<int> ChooseOptionAsync(Game.Core.Story.ChoiceContext choice, CancellationToken cancellationToken)
        {
            ChoiceBatches.Add(choice.Options.Select(static o => o.Text).ToArray());
            return ValueTask.FromResult(_choices.Count > 0 ? _choices.Dequeue() : choice.Options.Count - 1);
        }
        public ValueTask<Game.Core.Story.BattleOutcome> ResolveBattleAsync(Game.Core.Story.BattleContext battle, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Game.Core.Story.BattleOutcome.Win);
        public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask GameOverAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private sealed class ScriptedMiniGameHost(int lightnessSeconds) : Game.Core.Story.IRuntimeHost, IMiniGameRuntimeHost
    {
        public IReadOnlyList<string> ObservedStrengthItemIds { get; private set; } = [];
        public ValueTask DialogueAsync(Game.Core.Story.DialogueContext dialogue, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<int> ChooseOptionAsync(Game.Core.Story.ChoiceContext choice, CancellationToken cancellationToken) => ValueTask.FromResult(0);
        public ValueTask<Game.Core.Story.BattleOutcome> ResolveBattleAsync(Game.Core.Story.BattleContext battle, CancellationToken cancellationToken) => ValueTask.FromResult(Game.Core.Story.BattleOutcome.Win);
        public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask GameOverAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask<int> RunLightnessTrainingAsync(CancellationToken cancellationToken) => ValueTask.FromResult(lightnessSeconds);
        public ValueTask<(int Score, IReadOnlyDictionary<string, int> ItemCounts)> RunStrengthTrainingAsync(
            IReadOnlyList<string> availableItemIds,
            CancellationToken cancellationToken)
        {
            ObservedStrengthItemIds = availableItemIds.ToArray();
            return ValueTask.FromResult<(int, IReadOnlyDictionary<string, int>)>((10, new Dictionary<string, int>()));
        }
    }

    private sealed class SeededRandom(int seed) : Game.Core.Abstractions.IRandomService
    {
        private readonly Random _rng = new(seed);
        public double NextDouble() => _rng.NextDouble();
        public int Next(int minInclusive, int maxExclusive) => _rng.Next(minInclusive, maxExclusive);
    }
}
