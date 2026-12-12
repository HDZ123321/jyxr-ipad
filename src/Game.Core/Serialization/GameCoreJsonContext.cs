using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Battle;
using Game.Core.Battle.Buffs;
using Game.Core.Battle.SpecialSkills;
using Game.Core.Battle.Talents;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Persistence;

namespace Game.Core.Serialization;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(SaveGame))]
[JsonSerializable(typeof(GameProfileRecord))]
[JsonSerializable(typeof(GameConfig))]
[JsonSerializable(typeof(BattleDefinition))]
[JsonSerializable(typeof(ScopedBattleEffectDefinition))]
[JsonSerializable(typeof(CharacterDefinition))]
[JsonSerializable(typeof(ExternalSkillDefinition))]
[JsonSerializable(typeof(GameTipDefinition))]
[JsonSerializable(typeof(GrowTemplateDefinition))]
[JsonSerializable(typeof(InternalSkillDefinition))]
[JsonSerializable(typeof(LegendSkillDefinition))]
[JsonSerializable(typeof(MapDefinition))]
[JsonSerializable(typeof(MapLocationDefinition))]
[JsonSerializable(typeof(MapEventDefinition))]
[JsonSerializable(typeof(WorldTriggerDefinition))]
[JsonSerializable(typeof(ResourceDefinition))]
[JsonSerializable(typeof(SectDefinition))]
[JsonSerializable(typeof(ShopDefinition))]
[JsonSerializable(typeof(SpecialSkillDefinition))]
[JsonSerializable(typeof(ItemDefinition))]
[JsonSerializable(typeof(ItemTagDefinition))]
[JsonSerializable(typeof(EquipmentRandomAffixTableDefinition))]
[JsonSerializable(typeof(EquipmentRandomAffixRangeDefinition))]
[JsonSerializable(typeof(EquipmentRandomAffixTableDefinition[]))]
[JsonSerializable(typeof(BuffDefinition))]
[JsonSerializable(typeof(TalentDefinition))]
[JsonSerializable(typeof(TowerDefinition))]
[JsonSerializable(typeof(DrunkennessBattleEffectParameters))]
[JsonSerializable(typeof(RandomBuffBattleEffectParameters))]
[JsonSerializable(typeof(CorpsePoisonBattleEffectParameters))]
[JsonSerializable(typeof(DragonTailSweepBattleEffectParameters))]
[JsonSerializable(typeof(FirearmDamageBattleEffectParameters))]
[JsonSerializable(typeof(HeavenAndEarthSameLifespanBattleEffectParameters))]
[JsonSerializable(typeof(HuatuoRebornHealingBattleEffectParameters))]
[JsonSerializable(typeof(MutualDestructionSwordBattleEffectParameters))]
[JsonSerializable(typeof(SeverInTwoBattleEffectParameters))]
[JsonSerializable(typeof(ShoulderThrowBattleEffectParameters))]
[JsonSerializable(typeof(XiangErWishDamageBattleEffectParameters))]
[JsonSerializable(typeof(AttributeContestDebuffBattleEffectParameters))]
[JsonSerializable(typeof(BaguaFormationBattleEffectParameters))]
[JsonSerializable(typeof(BelovedCompanionDamageBattleEffectParameters))]
[JsonSerializable(typeof(BlackHeavenDeadlyFlameBattleEffectParameters))]
[JsonSerializable(typeof(BrightSacredFireFormationBattleEffectParameters))]
[JsonSerializable(typeof(CarefulDefenseBattleEffectParameters))]
[JsonSerializable(typeof(CloudClimbingDragonBattleEffectParameters))]
[JsonSerializable(typeof(CoupleUnityBattleEffectParameters))]
[JsonSerializable(typeof(EndlessFightingSpiritBattleEffectParameters))]
[JsonSerializable(typeof(EternalSpringBattleEffectParameters))]
[JsonSerializable(typeof(FiveElementsFormationDamageShareParameters))]
[JsonSerializable(typeof(FlyingSkywardBattleEffectParameters))]
[JsonSerializable(typeof(FormlessHealingBattleEffectParameters))]
[JsonSerializable(typeof(FormlessSwordQiBattleEffectParameters))]
[JsonSerializable(typeof(GrievingBreezeBattleEffectParameters))]
[JsonSerializable(typeof(HealTheWoundedBattleEffectParameters))]
[JsonSerializable(typeof(IllnessBattleEffectParameters))]
[JsonSerializable(typeof(InternalEnergyAttackBattleEffectParameters))]
[JsonSerializable(typeof(LifeAndDeathBattleEffectParameters))]
[JsonSerializable(typeof(LowHealthTargetDamageBattleEffectParameters))]
[JsonSerializable(typeof(MedicalImmortalBattleEffectParameters))]
[JsonSerializable(typeof(PoisonedTargetLevelDamageBattleEffectParameters))]
[JsonSerializable(typeof(QiShieldDefeatPreventionBattleEffectParameters))]
[JsonSerializable(typeof(RageDamageBattleEffectParameters))]
[JsonSerializable(typeof(RandomDebuffBattleEffectParameters))]
[JsonSerializable(typeof(RandomStrengthenContextBuffBattleEffectParameters))]
[JsonSerializable(typeof(ResetSkillCooldownsBattleEffectParameters))]
[JsonSerializable(typeof(ShiftingStarsReflectionBattleEffectParameters))]
[JsonSerializable(typeof(SoulChasingBattleEffectParameters))]
[JsonSerializable(typeof(SurviveAtOneHpBattleEffectParameters))]
[JsonSerializable(typeof(TeamCountAttackBonusParameters))]
[JsonSerializable(typeof(ToadMasteryAttackBattleEffectParameters))]
[JsonSerializable(typeof(VajraDemonSubduingFormationAttackSpeechParameters))]
[JsonSerializable(typeof(VajraDemonSubduingFormationDefeatTextParameters))]
[JsonSerializable(typeof(WeaponEquipmentPenaltyBattleEffectParameters))]
[JsonSerializable(typeof(ZhenwuFormationAttackBattleEffectParameters))]
[JsonSerializable(typeof(ZhenwuFormationInterceptBattleEffectParameters))]
public partial class GameCoreJsonContext : JsonSerializerContext;
