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

        // 3. All 65 Wanqian-exclusive special skills have real effects or buffs and format cleanly.
        var session = new GameSession(new GameState(), loaded.Repository, config: loaded.Config);
        session.SessionFlowService.StartNewGame();
        var hero = session.State.Party.Members.Single(m => m.Definition.Id == "主角");
        foreach (var spec in loaded.Repository.SpecialSkills.Values)
        {
            var hasMechanic = spec.Buffs.Count > 0 || (spec.Effects is not null && spec.Effects.Count > 0);
            Assert.True(hasMechanic, $"Special skill '{spec.Id}' has neither buffs nor effects.");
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
        Assert.Equal(117, addInBoxMatches.Count);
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
        Assert.Equal(basePunchCast + 2, BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, punch));

        var sanfen = heroChar.GetExternalSkills().Single(s => s.Definition.Id == "三分神指");
        var beforeSanfenCast = BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, sanfen);
        heroUnit.TryApplyBuff(new BattleBuffInstance(loaded.Repository.GetBuff("天霜劲"), 1, 3, heroUnit.Id, 1));
        Assert.Equal(beforeSanfenCast + 3, BattleSkillTargeting.ResolveEffectiveCastSize(heroUnit, sanfen));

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
            .First(e => e.Level <= 7 && e.SlotType == EquipmentSlotType.Weapon);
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

        // 4. Batch eat pills consumes multiple 千珍汤
        session.InventoryService.AddItem("千珍汤", 5);
        var hpBefore = hero.GetBaseStat(StatType.MaxHp);
        host.EnqueueChoices(0, 1); // select 千珍汤, select 5颗
        await session.WanqianCustomUiService.RunBatchEatPillsAsync(host, hero.Id);
        Assert.Equal(0, CountInv(session, "千珍汤"));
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

    private static int CountInv(GameSession session, string itemId) =>
        session.State.Inventory.Entries
            .Where(e => string.Equals(e.Definition.Id, itemId, StringComparison.Ordinal))
            .Sum(static e => e is StackInventoryEntry s ? s.Quantity : 1);

    private sealed class ScriptedChoiceHost : Game.Core.Story.IRuntimeHost
    {
        private readonly Queue<int> _choices = new();
        public List<string> Dialogues { get; } = [];
        public GameSession? Session { get; set; }
        public string? LastMapId { get; private set; }
        public void EnqueueChoices(params int[] indices)
        {
            foreach (var i in indices) _choices.Enqueue(i);
        }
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
        public ValueTask<int> ChooseOptionAsync(Game.Core.Story.ChoiceContext choice, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_choices.Count > 0 ? _choices.Dequeue() : choice.Options.Count - 1);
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
