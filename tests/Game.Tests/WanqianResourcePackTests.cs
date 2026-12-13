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
}
