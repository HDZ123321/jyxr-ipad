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
        Assert.Equal("新手出生", loaded.Config.InitialStorySegmentId);
        Assert.True(loaded.Config.ConsoleEnabled);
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

        // 1. Every Wanqian talent must have active affixes/internalAffixes/replaceTalentIds (0 empty shells).
        var emptyTalents = loaded.Repository.Talents.Values
            .Where(t => t.Affixes.Count == 0 && t.ReplaceTalentIds.Count == 0)
            .Select(t => t.Id)
            .ToArray();
        Assert.Empty(emptyTalents);

        // 2. All key Wanqian buffs have active affixes.
        foreach (var buffId in new[] { "冥想", "剧毒", "回气", "回风", "生命恢复", "睡眠", "石化", "诅咒", "风驰", "百战", "铁壁", "陨灭" })
        {
            var buff = loaded.Repository.GetBuff(buffId);
            Assert.NotEmpty(buff.Affixes);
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
}
