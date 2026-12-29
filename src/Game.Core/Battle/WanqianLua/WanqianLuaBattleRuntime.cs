using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle.WanqianLua;

internal sealed class WanqianUnitLuaData
{
    public Dictionary<int, double> Variables { get; } = new();
    public HashSet<string> TempTalents { get; } = new(StringComparer.Ordinal);
    public int FuhuoCount { get; set; }
    public int TempMaxHpBonus { get; set; }
    public int TempMaxMpBonus { get; set; }
    public string? OverrideAnimation { get; set; }
}

internal sealed class WanqianLuaBattleContext
{
    public WanqianLuaBattleContext(
        BattleEngine engine,
        BattleState state,
        GridPosition? skillTarget = null,
        SkillInstance? currentSkill = null)
    {
        Engine = engine;
        State = state;
        SkillTarget = skillTarget ?? state.LuaCurrentSkillTarget;
        CurrentSkill = currentSkill;
        Math = new LuaMathApi(engine.RandomService);
        Tools = new WanqianLuaToolsProxy(engine.RandomService);
        RuntimeData = new WanqianLuaRuntimeDataProxy(state);
        SystemTable = new WanqianLuaSystemTableProxy(state.Grid);
        Field = new WanqianLuaFieldProxy(this);
    }

    public BattleEngine Engine { get; }
    public BattleState State { get; }
    public GridPosition? SkillTarget { get; }
    public SkillInstance? CurrentSkill { get; }
    public LuaMathApi Math { get; }
    public WanqianLuaToolsProxy Tools { get; }
    public WanqianLuaRuntimeDataProxy RuntimeData { get; }
    public WanqianLuaSystemTableProxy SystemTable { get; }
    public WanqianLuaFieldProxy Field { get; }

    private readonly Dictionary<string, WanqianLuaSpriteProxy> _sprites = new(StringComparer.Ordinal);

    public WanqianLuaSpriteProxy Wrap(BattleUnit unit)
    {
        if (!_sprites.TryGetValue(unit.Id, out var proxy))
        {
            proxy = new WanqianLuaSpriteProxy(this, unit);
            _sprites[unit.Id] = proxy;
        }
        return proxy;
    }

    public static BattleFloatTextStyle ParseColor(LuaVal colorVal) => colorVal.AsString() switch
    {
        "red" => BattleFloatTextStyle.Harmful,
        "yellow" => BattleFloatTextStyle.Critical,
        "green" => BattleFloatTextStyle.Recovery,
        "blue" => BattleFloatTextStyle.Mana,
        "cyan" => BattleFloatTextStyle.Beneficial,
        "magenta" => BattleFloatTextStyle.Special,
        "black" => BattleFloatTextStyle.Harmful,
        _ => BattleFloatTextStyle.Normal,
    };

    public void EmitFloatText(BattleUnit unit, string text, LuaVal colorVal)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        BattleEngine.AddMessage(State, new BattleCue(
            BattleCueKind.FloatTextRequested,
            unit.Id,
            floatText: new BattleFloatTextCue(text, ParseColor(colorVal))));
    }

    public void EmitSpeech(BattleUnit unit, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        BattleEngine.AddMessage(State, new BattleCue(
            BattleCueKind.SpeechRequested,
            unit.Id,
            speech: new BattleSpeechCue(text)));
    }

    public void ApplyBuffTo(BattleUnit source, BattleUnit target, string buffName, int level, int rounds)
    {
        if (string.IsNullOrWhiteSpace(buffName) || !target.IsAlive) return;
        var def = Engine.TryResolveBuff(buffName);
        if (def is null) return;
        var lv = System.Math.Clamp(level, 1, 999);
        var dur = System.Math.Clamp(rounds, 1, 99);
        var existing = target.TryGetBuff(buffName);
        if (existing is not null)
        {
            target.RemoveBuff(existing);
        }
        var instance = new BattleBuffInstance(def, lv, dur, source.Id, State.ActionSerial);
        if (target.TryApplyBuff(instance))
        {
            BattleEngine.AddMessage(State, new BattleFact(BattleFactKind.BuffApplied, target.Id, detail: buffName));
        }
    }

    public void RemoveBuffFrom(BattleUnit target, string buffName)
    {
        if (string.IsNullOrWhiteSpace(buffName)) return;
        var removed = target.RemoveBuffs(b => string.Equals(b.Definition.Id, buffName, StringComparison.Ordinal));
        foreach (var b in removed)
        {
            BattleEngine.AddMessage(State, new BattleFact(BattleFactKind.BuffRemoved, target.Id, detail: b.Definition.Id));
        }
    }
}

internal static class WanqianLuaColors
{
    public static readonly LuaVal Red = "red";
    public static readonly LuaVal Yellow = "yellow";
    public static readonly LuaVal Green = "green";
    public static readonly LuaVal Blue = "blue";
    public static readonly LuaVal Cyan = "cyan";
    public static readonly LuaVal Magenta = "magenta";
    public static readonly LuaVal White = "white";
    public static readonly LuaVal Black = "black";
}

internal sealed class WanqianLuaToolsProxy(IRandomService random) : ILuaObject
{
    public LuaVal GetRandomInt(LuaVal min, LuaVal max)
    {
        var a = min.AsInt();
        var b = max.AsInt();
        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        return lo == hi ? lo : random.Next(lo, hi + 1);
    }

    public LuaVal ProbabilityTest(LuaVal prob)
    {
        var p = prob.AsDouble();
        if (p <= 0d) return LuaVal.False;
        if (p >= 1d) return LuaVal.True;
        return LuaVal.FromBool(random.NextDouble() < p);
    }

    public LuaVal GetProp(string name) => LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => LuaVal.Nil;
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => name switch
    {
        "GetRandomInt" when args.Length >= 2 => GetRandomInt(args[0], args[1]),
        "ProbabilityTest" when args.Length >= 1 => ProbabilityTest(args[0]),
        _ => LuaVal.Nil,
    };
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSystemTableProxy(BattleGrid grid) : ILuaObject
{
    public LuaVal GetProp(string name) => name switch
    {
        "BATTLE_MOVEBLOCK_MAX_X" => grid.Width,
        "BATTLE_MOVEBLOCK_MAX_Y" => grid.Height,
        _ => LuaVal.Nil,
    };
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaRuntimeDataProxy(BattleState state) : ILuaObject
{
    public double Money
    {
        get => state.LuaSilverDelta;
        set => state.LuaSilverDelta = Math.Max(0, (int)Math.Round(value));
    }
    public double Yuanbao { get; set; }
    public bool IsAttackAnalog { get; set; }

    public LuaVal GetProp(string name) => name switch
    {
        "Instance" => LuaVal.FromObject(this),
        "Round" => state.RuleSettings.Round,
        "GameMode" => state.RuleSettings.Difficulty switch
        {
            GameDifficulty.Crazy => "crazy",
            GameDifficulty.Hard => "hard",
            _ => "normal",
        },
        "isAttackAnalog" => IsAttackAnalog,
        "Money" => Money,
        "Yuanbao" => Yuanbao,
        "Items" => LuaVal.FromObject(new LuaTable()),
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "Money": Money = value.AsDouble(); break;
            case "Yuanbao": Yuanbao = value.AsDouble(); break;
            case "isAttackAnalog": IsAttackAnalog = value.AsBool(); break;
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaAiProxy(BattleState state) : ILuaObject
{
    public bool IsEmptyBlock(int x, int y)
    {
        var pos = new GridPosition(x, y);
        return state.Grid.IsWalkable(pos) && !state.IsOccupied(pos);
    }

    public LuaVal GetProp(string name) => LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => LuaVal.Nil;
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (string.Equals(name, "IsEmptyBlock", StringComparison.Ordinal) && args.Length >= 2)
        {
            return IsEmptyBlock(args[0].AsInt(), args[1].AsInt());
        }
        return LuaVal.Nil;
    }
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaFieldProxy(WanqianLuaBattleContext ctx) : ILuaObject
{
    private readonly WanqianLuaAiProxy _ai = new(ctx.State);

    public LuaVal GetProp(string name) => name switch
    {
        "AI" => LuaVal.FromObject(_ai),
        "SpritesTable" => LuaVal.FromObject(BuildSpritesTable()),
        "currentSprite" => ctx.State.CurrentAction is { } act && ctx.State.TryGetUnit(act.ActingUnitId) is { } acting
            ? LuaVal.FromObject(ctx.Wrap(acting))
            : LuaVal.Nil,
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) { }

    private LuaTable BuildSpritesTable()
    {
        var table = new LuaTable();
        // Snapshot living units so summons/defeats mid-loop never corrupt enumeration
        var living = ctx.State.GetLivingUnits();
        foreach (var unit in living)
        {
            table.Insert(LuaVal.FromObject(ctx.Wrap(unit)));
        }
        return table;
    }

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        switch (name)
        {
            case "GetSprite" when args.Length >= 2:
            {
                var pos = new GridPosition(args[0].AsInt(), args[1].AsInt());
                if (!ctx.State.Grid.Contains(pos)) return LuaVal.Nil;
                var u = ctx.State.GetUnitAt(pos);
                return u is null ? LuaVal.Nil : LuaVal.FromObject(ctx.Wrap(u));
            }
            case "GetSkillTarget" when args.Length >= 2:
            {
                var axis = args[1].AsInt();
                var target = ctx.SkillTarget
                    ?? args[0].AsObject<WanqianLuaSpriteProxy>()?.Unit.Position
                    ?? new GridPosition(0, 0);
                return axis == 0 ? target.X : target.Y;
            }
            case "GetTeamCount" when args.Length >= 1:
            {
                var team = args[0].AsInt();
                var count = 0;
                foreach (var u in ctx.State.Units)
                {
                    if (u.IsAlive && u.Team == team) count++;
                }
                return count;
            }
            case "Attack" when args.Length >= 4:
            {
                var attacker = args[0].AsObject<WanqianLuaSpriteProxy>();
                var skillProxy = args[1].AsObject<WanqianLuaSkillProxy>();
                var tx = args[2].AsInt();
                var ty = args[3].AsInt();
                if (attacker is not null && skillProxy is not null && attacker.Unit.IsAlive)
                {
                    ctx.Engine.ExecuteLuaExtraAttack(ctx.State, attacker.Unit, skillProxy.Skill, new GridPosition(tx, ty));
                }
                return LuaVal.Nil;
            }
            case "summoningMagic" when args.Length >= 4:
            {
                var roleKey = args[0].AsString();
                var sx = args[1].AsInt();
                var sy = args[2].AsInt();
                var team = args[3].AsInt();
                var say = args.Length >= 6 ? args[5].AsString() : string.Empty;
                var summoned = ctx.Engine.TrySummonLuaUnit(ctx.State, roleKey, new GridPosition(sx, sy), team);
                if (summoned is not null && !string.IsNullOrWhiteSpace(say))
                {
                    ctx.EmitSpeech(summoned, say);
                }
                return summoned is null ? LuaVal.Nil : LuaVal.FromObject(ctx.Wrap(summoned));
            }
            case "resurrectionRole" when args.Length >= 4:
            {
                var count = args[0].AsInt();
                var team = args[1].AsInt();
                var hpRatio = Math.Clamp(args[2].AsDouble(), 0.05d, 1d);
                var mpRatio = Math.Clamp(args[3].AsDouble(), 0d, 1d);
                var tagBuff = args.Length >= 6 ? args[5].AsString() : string.Empty;
                var revived = 0;
                foreach (var u in ctx.State.Units)
                {
                    if (u.IsAlive || u.Team != team) continue;
                    var revivePos = BattleEngine.FindNearestSummonPosition(ctx.State, u.Position, u.Id);
                    if (revivePos is null) continue;
                    u.Position = revivePos.Value;
                    var hp = Math.Max(1, (int)Math.Ceiling(u.MaxHp * hpRatio));
                    var mp = Math.Max(0, (int)Math.Ceiling(u.MaxMp * mpRatio));
                    u.ReviveWithResources(hp, mp);
                    if (!string.IsNullOrWhiteSpace(tagBuff))
                    {
                        if (ctx.Engine.TryResolveBuff(tagBuff) is not null)
                        {
                            ctx.ApplyBuffTo(u, u, tagBuff, 1, 99);
                        }
                        else
                        {
                            u.LuaData.TempTalents.Add(tagBuff);
                            u.InvalidateLocalBattleProjection();
                        }
                    }
                    ctx.EmitFloatText(u, "复活", WanqianLuaColors.Green);
                    revived++;
                    if (count > 0 && revived >= count) break;
                }
                return LuaVal.Nil;
            }
            case "Log":
                return LuaVal.Nil;
            default:
                return LuaVal.Nil;
        }
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSpriteProxy(WanqianLuaBattleContext ctx, BattleUnit unit) : ILuaObject
{
    public BattleUnit Unit { get; } = unit;
    private readonly WanqianLuaRoleProxy _role = new(unit);
    private readonly WanqianLuaBuffListProxy _buffs = new(ctx, unit);

    public LuaVal GetProp(string name) => name switch
    {
        "Role" => LuaVal.FromObject(_role),
        "Team" or "team" => Unit.Team,
        "X" or "x" => Unit.Position.X,
        "Y" or "y" => Unit.Position.Y,
        "Hp" => Unit.Hp,
        "MaxHp" => Unit.MaxHp,
        "Mp" => Unit.Mp,
        "MaxMp" => Unit.MaxMp,
        "Sp" => Unit.ActionGauge,
        "Balls" => Unit.Rage,
        "FuhuoCount" => Unit.LuaData.FuhuoCount,
        "Buffs" => LuaVal.FromObject(_buffs),
        "CurrentSkill" => ctx.CurrentSkill is null
            ? LuaVal.Nil
            : LuaVal.FromObject(new WanqianLuaSkillProxy(ctx.CurrentSkill)),
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "Hp":
            {
                var targetHp = (int)Math.Round(value.AsDouble());
                var before = Unit.Hp;
                Unit.AdjustHpDirect(targetHp);
                var delta = Unit.Hp - before;
                if (delta < 0)
                {
                    BattleEngine.AddMessage(ctx.State, new BattleFact(
                        BattleFactKind.Damaged,
                        Unit.Id,
                        detail: "lua_hp",
                        damage: new BattleDamageEvent(-delta)));
                    if (!Unit.IsAlive)
                    {
                        WanqianLuaCombatRules.TryPreventDefeatOrRevive(ctx.State, Unit, Unit, ctx.Engine.RandomService);
                        if (!Unit.IsAlive)
                        {
                            BattleEngine.AddMessage(ctx.State, new BattleFact(BattleFactKind.UnitDefeated, Unit.Id, detail: "lua_hp"));
                            ctx.State.ScopedEffects.NotifyUnitDefeated(ctx.State, Unit);
                        }
                    }
                }
                else if (delta > 0)
                {
                    BattleEngine.AddMessage(ctx.State, new BattleFact(BattleFactKind.Healed, Unit.Id, detail: delta.ToString()));
                }
                break;
            }
            case "MaxHp":
            {
                var targetMax = Math.Max(1, (int)Math.Round(value.AsDouble()));
                Unit.LuaData.TempMaxHpBonus += targetMax - Unit.MaxHp;
                Unit.ClampResourcesToLimits();
                break;
            }
            case "Mp":
                Unit.AdjustMpDirect((int)Math.Round(value.AsDouble()));
                break;
            case "MaxMp":
            {
                var targetMax = Math.Max(0, (int)Math.Round(value.AsDouble()));
                Unit.LuaData.TempMaxMpBonus += targetMax - Unit.MaxMp;
                Unit.ClampResourcesToLimits();
                break;
            }
            case "Sp":
            {
                // Original BattleSprite.cs clamps Sp to 100 after action resets Sp to 0.
                // Our engine subtracts 100 in EndActionCore, so allow up to 200 while acting to preserve +100 extra-turn skills,
                // while clamping non-acting units to 100 matching original BattleSprite.cs:360.
                var maxSp = string.Equals(ctx.State.CurrentAction?.ActingUnitId, Unit.Id, StringComparison.Ordinal)
                    ? 200d
                    : 100d;
                Unit.ActionGauge = Math.Clamp(value.AsDouble(), 0d, maxSp);
                break;
            }
            case "Balls":
                Unit.SetRage(Math.Clamp(value.AsInt(), 0, Unit.MaxRageLimit));
                break;
            case "FuhuoCount":
                Unit.LuaData.FuhuoCount = Math.Max(0, value.AsInt());
                break;
            case "X" or "x":
                TryMoveTo(value.AsInt(), Unit.Position.Y);
                break;
            case "Y" or "y":
                TryMoveTo(Unit.Position.X, value.AsInt());
                break;
        }
    }

    private void TryMoveTo(int x, int y)
    {
        var dest = new GridPosition(x, y);
        if (ctx.State.Grid.IsWalkable(dest) && !ctx.State.IsOccupied(dest, Unit.Id))
        {
            Unit.SetPositionDirect(dest);
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        switch (name)
        {
            case "HasBuff" when args.Length >= 1:
            {
                var bn = args[0].AsString();
                return !string.IsNullOrEmpty(bn) && Unit.HasBuff(bn);
            }
            case "GetBuff" when args.Length >= 1:
            {
                var bn = args[0].AsString();
                if (string.IsNullOrEmpty(bn)) return LuaVal.Nil;
                var b = Unit.TryGetBuff(bn);
                return b is null ? LuaVal.Nil : LuaVal.FromObject(new WanqianLuaBuffProxy(Unit, b));
            }
            case "Addbuff3" or "AddBuff" when args.Length >= 1:
            {
                var bn = args[0].AsString();
                var lv = args.Length >= 2 ? args[1].AsInt() : 1;
                var dur = args.Length >= 3 ? args[2].AsInt() : 3;
                ctx.ApplyBuffTo(Unit, Unit, bn, lv, dur);
                return LuaVal.Nil;
            }
            case "DeleteBuff" when args.Length >= 1:
                ctx.RemoveBuffFrom(Unit, args[0].AsString());
                return LuaVal.Nil;
            case "SetPos" when args.Length >= 2:
                TryMoveTo(args[0].AsInt(), args[1].AsInt());
                return LuaVal.Nil;
            case "AttackInfo" when args.Length >= 1:
                ctx.EmitFloatText(Unit, args[0].AsString(), args.Length >= 2 ? args[1] : WanqianLuaColors.White);
                return LuaVal.Nil;
            case "Say" when args.Length >= 1:
                ctx.EmitSpeech(Unit, args[0].AsString());
                return LuaVal.Nil;
            case "RandomSay" when args.Length >= 1:
            {
                if (args[0].AsObject<LuaTable>() is { Length: > 0 } tbl)
                {
                    var lines = tbl.ToStringArray();
                    var pick = lines[ctx.Engine.RandomService.Next(0, lines.Length)];
                    ctx.EmitSpeech(Unit, pick);
                }
                else
                {
                    ctx.EmitSpeech(Unit, args[0].AsString());
                }
                return LuaVal.Nil;
            }
            case "Refresh":
                Unit.InvalidateLocalBattleProjection();
                Unit.ClampResourcesToLimits();
                return LuaVal.Nil;
            case "GetVariable" when args.Length >= 1:
                return Unit.LuaData.Variables.TryGetValue(args[0].AsInt(), out var v) ? v : 0d;
            case "SetVariable" when args.Length >= 2:
                Unit.LuaData.Variables[args[0].AsInt()] = args[1].AsDouble();
                return LuaVal.Nil;
            case "SkillCdRecover":
            {
                foreach (var s in Unit.Character.GetExternalSkills())
                {
                    s.CurrentCooldown = 0;
                    foreach (var f in s.GetFormSkills()) f.CurrentCooldown = 0;
                }
                foreach (var s in Unit.Character.GetInternalSkills())
                {
                    s.CurrentCooldown = 0;
                    foreach (var f in s.GetFormSkills()) f.CurrentCooldown = 0;
                }
                foreach (var s in Unit.Character.GetSpecialSkills()) s.CurrentCooldown = 0;
                BattleEngine.AddMessage(ctx.State, new BattleFact(BattleFactKind.SkillCooldownsReset, Unit.Id));
                return LuaVal.Nil;
            }
            case "SetAnimation" when args.Length >= 1:
                Unit.LuaData.OverrideAnimation = args[0].AsString();
                if (args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1].AsString()))
                {
                    ctx.EmitFloatText(Unit, args[1].AsString(), WanqianLuaColors.Cyan);
                }
                return LuaVal.Nil;
            case "CloneEquipment" when args.Length >= 1:
            {
                if (args[0].AsObject<WanqianLuaSpriteProxy>() is { } dest)
                {
                    CloneEquipmentTo(dest.Unit);
                }
                return LuaVal.Nil;
            }
            case "CloneInternalSkills" when args.Length >= 1:
            {
                if (args[0].AsObject<WanqianLuaSpriteProxy>() is { } dest)
                {
                    CloneInternalSkillsTo(dest.Unit);
                }
                return LuaVal.Nil;
            }
            case "CloneSkills" when args.Length >= 1:
            {
                if (args[0].AsObject<WanqianLuaSpriteProxy>() is { } dest)
                {
                    CloneExternalSkillsTo(dest.Unit);
                }
                return LuaVal.Nil;
            }
            case "InitBind":
            case "SetRoleBattleValue":
                Unit.Character.RebuildSnapshot();
                Unit.InvalidateLocalBattleProjection();
                Unit.ClampResourcesToLimits();
                return LuaVal.Nil;
            default:
                return LuaVal.Nil;
        }
    }

    private void CloneEquipmentTo(BattleUnit dest)
    {
        if (ReferenceEquals(dest, Unit)) return;
        var srcChar = Unit.Character;
        var dstChar = dest.Character;
        dstChar.EquippedItems.Clear();
        foreach (var (slot, eq) in srcChar.EquippedItems)
        {
            var cloned = new EquipmentInstance(
                $"{eq.Id}_clone_{Guid.NewGuid():N}",
                eq.Definition,
                eq.ExtraAffixes);
            dstChar.EquippedItems[slot] = cloned;
        }
        dstChar.RebuildSnapshot();
        dest.InvalidateLocalBattleProjection();
        dest.ClampResourcesToLimits();
    }

    private void CloneInternalSkillsTo(BattleUnit dest)
    {
        if (ReferenceEquals(dest, Unit)) return;
        var srcChar = Unit.Character;
        var dstChar = dest.Character;
        dstChar.InternalSkills.Clear();
        dstChar.EquipInternalSkill(null);
        foreach (var srcSkill in srcChar.InternalSkills)
        {
            var cloned = new InternalSkillInstance(srcSkill.Definition, dstChar)
            {
                Level = srcSkill.Level,
                Exp = srcSkill.Exp,
            };
            foreach (var form in srcSkill.GetFormSkills())
            {
                cloned.SetFormSkillActive(form.Id, form.IsActive);
            }
            dstChar.InternalSkills.Add(cloned);
        }
        if (!string.IsNullOrWhiteSpace(srcChar.EquippedInternalSkillId) &&
            dstChar.InternalSkills.Any(s => string.Equals(s.Id, srcChar.EquippedInternalSkillId, StringComparison.Ordinal)))
        {
            dstChar.EquipInternalSkill(srcChar.EquippedInternalSkillId);
        }
        dstChar.RebuildSnapshot();
        dest.InvalidateLocalBattleProjection();
        dest.ClampResourcesToLimits();
    }

    private void CloneExternalSkillsTo(BattleUnit dest)
    {
        if (ReferenceEquals(dest, Unit)) return;
        var srcChar = Unit.Character;
        var dstChar = dest.Character;
        dstChar.ExternalSkills.Clear();
        foreach (var srcSkill in srcChar.ExternalSkills)
        {
            var cloned = new ExternalSkillInstance(srcSkill.Definition, dstChar, srcSkill.IsActive)
            {
                Level = srcSkill.Level,
                Exp = srcSkill.Exp,
            };
            foreach (var form in srcSkill.GetFormSkills())
            {
                cloned.SetFormSkillActive(form.Id, form.IsActive);
            }
            dstChar.ExternalSkills.Add(cloned);
        }
        dstChar.RebuildSnapshot();
        dest.InvalidateLocalBattleProjection();
        dest.ClampResourcesToLimits();
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaBuffListProxy(WanqianLuaBattleContext ctx, BattleUnit unit) : ILuaObject
{
    public int Length => unit.Buffs.Count;
    public LuaVal GetProp(string name) => name == "Count" ? unit.Buffs.Count : LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key)
    {
        var idx = key.AsInt();
        return idx >= 0 && idx < unit.Buffs.Count
            ? LuaVal.FromObject(new WanqianLuaBuffProxy(unit, unit.Buffs[idx]))
            : LuaVal.Nil;
    }
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (string.Equals(name, "Clear", StringComparison.Ordinal))
        {
            var removed = unit.RemoveBuffs(static _ => true);
            foreach (var b in removed)
            {
                BattleEngine.AddMessage(ctx.State, new BattleFact(BattleFactKind.BuffRemoved, unit.Id, detail: b.Definition.Id));
            }
        }
        return LuaVal.Nil;
    }
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs()
    {
        var snapshot = unit.Buffs.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            yield return new KeyValuePair<LuaVal, LuaVal>(i, LuaVal.FromObject(new WanqianLuaBuffProxy(unit, snapshot[i])));
        }
    }
}

internal sealed class WanqianLuaBuffProxy(BattleUnit owner, BattleBuffInstance buff) : ILuaObject
{
    public LuaVal GetProp(string name) => name switch
    {
        "name" or "Name" => buff.Definition.Id,
        "level" or "Level" => buff.Level,
        "leftround" or "LeftRound" => buff.RemainingTurns,
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "level" or "Level":
                buff.SetLevelAndTurns(Math.Max(0, value.AsInt()), buff.RemainingTurns);
                owner.InvalidateLocalBattleProjection();
                break;
            case "leftround" or "LeftRound":
                buff.SetLevelAndTurns(buff.Level, Math.Max(0, value.AsInt()));
                owner.InvalidateLocalBattleProjection();
                break;
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaRoleProxy(BattleUnit unit) : ILuaObject
{
    // Exact 61-element order from battle.lua BATTLE_BeforeInitBattle (0-based C# List<bool> indexing)
    internal static readonly string[] ModTalentNames =
    [
        "五行之火", "五行之金", "五行之土", "五行之水", "五行之木",
        "武魄", "武灵", "武圣", "武尊", "武魔", "武仙", "至尊",
        "武器精通", "奇门大师", "武器大师", "拳霸", "剑仙", "刀魔", "兵圣", "武神",
        "硬气功", "铁布衫", "霸体", "钢铁意志", "黑加硬", "乾坤大挪移真意", "格斗之神",
        "破魔之力", "怒不可挡", "战神", "坚定意志", "神灵意志", "无上意志", "独孤求败",
        "不老长春功", "精算", "精明老练", "碎脉", "剑封", "断刃", "兵印", "摇摇欲坠",
        "轮回之舞", "狂怒", "至空之境", "幻影", "幻舞", "风之斩", "百足", "真气涌动",
        "不屈", "生死轮回", "真气守护", "千机变", "无心", "斗转星移决", "风之舞",
        "天煞", "净月", "生机", "武印",
    ];

    private readonly WanqianLuaModTalentsProxy _modTalents = new(unit);
    private readonly WanqianLuaAttributesProxy _baseAttrs = new(unit, finalStats: false);
    private readonly WanqianLuaAttributesProxy _finalAttrs = new(unit, finalStats: true);
    private readonly WanqianLuaSkillListProxy _skills = new(unit);
    private readonly WanqianLuaSpecialSkillListProxy _specialSkills = new(unit);

    public bool HasTalent(string talentName) =>
        !string.IsNullOrEmpty(talentName) &&
        (unit.Character.HasEffectiveTalent(talentName) || unit.LuaData.TempTalents.Contains(talentName));

    private InternalSkillInstance? GetEquippedInternal() =>
        unit.Character.GetInternalSkills().FirstOrDefault(static s => s.IsEquipped);

    public LuaVal GetProp(string name)
    {
        var ch = unit.Character;
        return name switch
        {
            "Key" => ch.Definition.Id,
            "Name" or "name" => ch.Name,
            "Animation" => unit.LuaData.OverrideAnimation ?? ch.ResolvedModelId ?? ch.Model ?? ch.Definition.Model ?? string.Empty,
            "level" or "Level" => ch.Level,
            "leftpoint" => ch.UnspentStatPoints,
            "ModTalents" => LuaVal.FromObject(_modTalents),
            "Attributes" => LuaVal.FromObject(_baseAttrs),
            "AttributesFinal" => LuaVal.FromObject(_finalAttrs),
            "Skills" => LuaVal.FromObject(_skills),
            "SpecialSkills" => LuaVal.FromObject(_specialSkills),
            "EquippedInternalSkill" => LuaVal.FromObject(new WanqianLuaInternalSkillProxy(GetEquippedInternal())),
            "bili" => ch.GetBaseStat(StatType.Bili),
            "shenfa" => ch.GetBaseStat(StatType.Shenfa),
            "wuxing" => ch.GetBaseStat(StatType.Wuxing),
            "fuyuan" => ch.GetBaseStat(StatType.Fuyuan),
            "gengu" => ch.GetBaseStat(StatType.Gengu),
            "dingli" => ch.GetBaseStat(StatType.Dingli),
            "quanzhang" => ch.GetBaseStat(StatType.Quanzhang),
            "jianfa" => ch.GetBaseStat(StatType.Jianfa),
            "daofa" => ch.GetBaseStat(StatType.Daofa),
            "qimen" => ch.GetBaseStat(StatType.Qimen),
            "yin" => GetEquippedInternal()?.Yin ?? 0,
            "yang" => GetEquippedInternal()?.Yang ?? 0,
            "attack" => GetEquippedInternal()?.AttackRatio ?? 0d,
            "defence" => GetEquippedInternal()?.DefenceRatio ?? 0d,
            "criticalHit" => unit.GetStat(StatType.CritChance),
            "CriticalValue" => Math.Max(1.25d, 1.25d + unit.GetStat(StatType.CritMult)),
            "EquipmentCriticalpValue" => unit.GetStat(StatType.CritChance),
            "TalentValue" => string.Join("#", ch.EffectiveTalents.Select(static t => t.Id).Concat(unit.LuaData.TempTalents).Distinct(StringComparer.Ordinal)),
            "xiValue" => unit.GetStat(StatType.Lifesteal),
            "powerup_quanzhangValue" => 1d + unit.GetWeaponBonusValue(WeaponType.Quanzhang, 0d),
            "powerup_jianfaValue" => 1d + unit.GetWeaponBonusValue(WeaponType.Jianfa, 0d),
            "powerup_daofaValue" => 1d + unit.GetWeaponBonusValue(WeaponType.Daofa, 0d),
            "powerup_qimenValue" => 1d + unit.GetWeaponBonusValue(WeaponType.Qimen, 0d),
            _ => LuaVal.Nil,
        };
    }

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "Animation":
                unit.LuaData.OverrideAnimation = value.AsString();
                break;
            case "TalentValue":
                unit.LuaData.TempTalents.Clear();
                foreach (var tid in value.AsString().Split('#', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    unit.LuaData.TempTalents.Add(tid);
                }
                unit.InvalidateLocalBattleProjection();
                break;
            case "EquippedInternalSkill":
            {
                var skillId = value.AsObject<WanqianLuaInternalSkillProxy>()?.SkillId;
                if (!string.IsNullOrWhiteSpace(skillId) &&
                    unit.Character.InternalSkills.Any(s => string.Equals(s.Id, skillId, StringComparison.Ordinal)))
                {
                    unit.Character.EquipInternalSkill(skillId);
                    unit.InvalidateLocalBattleProjection();
                    unit.ClampResourcesToLimits();
                }
                break;
            }
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        switch (name)
        {
            case "HasTalent" or "HasRoleTalent" when args.Length >= 1:
                return HasTalent(args[0].AsString());
            case "AddTalent" when args.Length >= 1:
            {
                var tid = args[0].AsString();
                if (!string.IsNullOrWhiteSpace(tid) && unit.LuaData.TempTalents.Add(tid))
                {
                    unit.InvalidateLocalBattleProjection();
                }
                return LuaVal.Nil;
            }
            case "InitBind" or "SetRoleBattleValue":
                unit.Character.RebuildSnapshot();
                unit.InvalidateLocalBattleProjection();
                return LuaVal.Nil;
            case "GetEquippedInternalSkill":
                return LuaVal.FromObject(new WanqianLuaInternalSkillProxy(GetEquippedInternal()));
            case "GetEquipment" when args.Length >= 1:
            {
                var slot = args[0].AsInt() switch
                {
                    1 => EquipmentSlotType.Weapon,
                    2 => EquipmentSlotType.Armor,
                    3 => EquipmentSlotType.Accessory,
                    4 => EquipmentSlotType.Book,
                    5 => EquipmentSlotType.Title,
                    _ => EquipmentSlotType.Weapon,
                };
                return unit.Character.EquippedItems.TryGetValue(slot, out var eq)
                    ? LuaVal.FromObject(new WanqianLuaEquipmentProxy(eq))
                    : LuaVal.Nil;
            }
            case "GetTriggers":
                return LuaVal.FromObject(new LuaTable());
            default:
                return LuaVal.Nil;
        }
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaModTalentsProxy(BattleUnit unit) : ILuaObject
{
    public LuaVal GetProp(string name) => name == "Count" ? WanqianLuaRoleProxy.ModTalentNames.Length : LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key)
    {
        var idx = key.AsInt();
        if (idx < 0 || idx >= WanqianLuaRoleProxy.ModTalentNames.Length) return LuaVal.False;
        var tid = WanqianLuaRoleProxy.ModTalentNames[idx];
        return unit.Character.HasEffectiveTalent(tid) || unit.LuaData.TempTalents.Contains(tid);
    }
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaAttributesProxy(BattleUnit unit, bool finalStats) : ILuaObject
{
    private static bool TryMapStat(string key, out StatType stat)
    {
        switch (key)
        {
            case "bili": stat = StatType.Bili; return true;
            case "shenfa": stat = StatType.Shenfa; return true;
            case "wuxing": stat = StatType.Wuxing; return true;
            case "fuyuan": stat = StatType.Fuyuan; return true;
            case "gengu": stat = StatType.Gengu; return true;
            case "dingli": stat = StatType.Dingli; return true;
            case "quanzhang": stat = StatType.Quanzhang; return true;
            case "jianfa": stat = StatType.Jianfa; return true;
            case "daofa": stat = StatType.Daofa; return true;
            case "qimen": stat = StatType.Qimen; return true;
            case "maxhp": stat = StatType.MaxHp; return true;
            case "maxmp": stat = StatType.MaxMp; return true;
            default: stat = default; return false;
        }
    }

    public LuaVal GetProp(string name) => GetIndex(name);
    public void SetProp(string name, LuaVal value) => SetIndex(name, value);
    public LuaVal GetIndex(LuaVal key)
    {
        var k = key.AsString();
        if (!TryMapStat(k, out var stat)) return 0d;
        return finalStats ? unit.GetStat(stat) : unit.Character.GetBaseStat(stat);
    }
    public void SetIndex(LuaVal key, LuaVal value)
    {
        if (finalStats) return;
        var k = key.AsString();
        if (!TryMapStat(k, out var stat)) return;
        var v = Math.Max(0, (int)Math.Round(value.AsDouble()));
        unit.Character.BaseStats[stat] = v;
        unit.Character.RebuildSnapshot();
        unit.InvalidateLocalBattleProjection();
        if (stat is StatType.MaxHp or StatType.MaxMp)
        {
            unit.ClampResourcesToLimits();
        }
    }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaInternalSkillProxy(InternalSkillInstance? internalSkill) : ILuaObject
{
    internal string? SkillId => internalSkill?.Definition.Id;

    public LuaVal GetProp(string name) => name switch
    {
        "Name" or "name" => internalSkill?.Definition.Id ?? string.Empty,
        "attack" => internalSkill?.AttackRatio ?? 0d,
        "defence" => internalSkill?.DefenceRatio ?? 0d,
        "critical" => internalSkill?.CriticalRatio ?? 0d,
        "yin" => internalSkill?.Yin ?? 0,
        "yang" => internalSkill?.Yang ?? 0,
        "level" or "Level" => internalSkill?.Level ?? 0,
        _ => LuaVal.Nil,
    };
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaEquipmentProxy(EquipmentInstance eq) : ILuaObject
{
    private readonly LuaTable _triggers = new();

    public LuaVal GetProp(string name) => name switch
    {
        "Name" or "name" => eq.Definition.Id,
        "AdditionTriggers" => LuaVal.FromObject(_triggers),
        _ => LuaVal.Nil,
    };
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSkillListProxy(BattleUnit unit) : ILuaObject
{
    public int Length => unit.Character.ExternalSkills.Count;
    public LuaVal GetProp(string name) => name == "Count" ? unit.Character.ExternalSkills.Count : LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key)
    {
        var idx = key.AsInt();
        return idx >= 0 && idx < unit.Character.ExternalSkills.Count
            ? LuaVal.FromObject(new WanqianLuaSkillEntryProxy(unit.Character.ExternalSkills[idx]))
            : LuaVal.Nil;
    }
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSpecialSkillListProxy(BattleUnit unit) : ILuaObject
{
    public int Length => unit.Character.SpecialSkills.Count;
    public LuaVal GetProp(string name) => name == "Count" ? unit.Character.SpecialSkills.Count : LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key)
    {
        var idx = key.AsInt();
        return idx >= 0 && idx < unit.Character.SpecialSkills.Count
            ? LuaVal.FromObject(new WanqianLuaSkillEntryProxy(unit.Character.SpecialSkills[idx]))
            : LuaVal.Nil;
    }
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaFormListProxy(IReadOnlyList<FormSkillInstance> forms) : ILuaObject
{
    public int Length => forms.Count;
    public LuaVal GetProp(string name) => name == "Count" ? forms.Count : LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key)
    {
        var idx = key.AsInt();
        return idx >= 0 && idx < forms.Count
            ? LuaVal.FromObject(new WanqianLuaSkillEntryProxy(forms[idx]))
            : LuaVal.Nil;
    }
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSkillEntryProxy(SkillInstance skill) : ILuaObject
{
    public LuaVal GetProp(string name) => name switch
    {
        "Name" or "name" => skill.Id,
        "CurrentCd" => skill.CurrentCooldown,
        "UniqueSkills" => skill is ExternalSkillInstance ext
            ? LuaVal.FromObject(new WanqianLuaFormListProxy(ext.GetFormSkills()))
            : LuaVal.FromObject(new WanqianLuaFormListProxy([])),
        _ => LuaVal.Nil,
    };
    public void SetProp(string name, LuaVal value)
    {
        if (name == "CurrentCd")
        {
            skill.CurrentCooldown = Math.Max(0, value.AsInt());
        }
    }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaInnerSkillMetaProxy(SkillInstance skill) : ILuaObject
{
    public LuaVal GetProp(string name) => name switch
    {
        "hard" => skill switch
        {
            ExternalSkillInstance ext => ext.Definition.Hard,
            FormSkillInstance form when form.Parent is ExternalSkillInstance pext => pext.Definition.Hard,
            LegendSkillInstance leg when leg.Parent is ExternalSkillInstance lext => lext.Definition.Hard,
            InternalSkillInstance intr => intr.Definition.Hard,
            _ => 5d,
        },
        _ => LuaVal.Nil,
    };
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args) => LuaVal.Nil;
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaSkillProxy(SkillInstance skill, WanqianLuaAttackResultProxy? attackResult = null) : ILuaObject
{
    public SkillInstance Skill => skill;
    public double AttackResultHp { get; set; } = attackResult?.Hp ?? 0d;
    public double AttackResultMp { get; set; } = attackResult?.Mp ?? 0d;

    public int LuaSkillType => skill.SkillKind switch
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

    public LuaVal GetProp(string name) => name switch
    {
        "Name" or "name" => skill.Id,
        "Type" => LuaSkillType,
        "level" or "Level" => skill.Level,
        "power" => skill.Power,
        "suit" => skill.Affinity,
        "Isunique" => skill is FormSkillInstance,
        "IsAoyi" => skill is LegendSkillInstance,
        "attackResult_Hp" => attackResult is not null ? attackResult.Hp : AttackResultHp,
        "attackResult_Mp" => attackResult is not null ? attackResult.Mp : AttackResultMp,
        "CurrentCd" => skill.CurrentCooldown,
        "skill" => LuaVal.FromObject(new WanqianLuaInnerSkillMetaProxy(skill)),
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "attackResult_Hp":
                AttackResultHp = value.AsDouble();
                if (attackResult is not null) attackResult.Hp = AttackResultHp;
                break;
            case "attackResult_Mp":
                AttackResultMp = value.AsDouble();
                if (attackResult is not null) attackResult.Mp = AttackResultMp;
                break;
            case "CurrentCd":
                skill.CurrentCooldown = Math.Max(0, value.AsInt());
                break;
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (attackResult is not null && (name == "AddAttackInfo" || name == "AddCastInfo"))
        {
            return attackResult.CallMethod(name, args);
        }
        return LuaVal.Nil;
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaClearFlagProxy(Action onClear) : ILuaObject
{
    public LuaVal GetProp(string name) => LuaVal.Nil;
    public void SetProp(string name, LuaVal value) { }
    public LuaVal GetIndex(LuaVal key) => LuaVal.Nil;
    public void SetIndex(LuaVal key, LuaVal value) { }
    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (string.Equals(name, "Clear", StringComparison.Ordinal))
        {
            onClear();
        }
        return LuaVal.Nil;
    }
    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal sealed class WanqianLuaAttackResultProxy(WanqianLuaBattleContext ctx, double hp = 0d, double mp = 0d, bool critical = false) : ILuaObject
{
    public double Hp { get; set; } = hp;
    public double Mp { get; set; } = mp;
    public bool Critical { get; set; } = critical;
    public int CostBall { get; set; }
    public bool ClearBuffsRequested { get; private set; }
    public bool ClearDebuffsRequested { get; private set; }

    public LuaVal GetProp(string name) => name switch
    {
        "Hp" => Hp,
        "Mp" => Mp,
        "Critical" or "critical" => Critical,
        "costBall" => CostBall,
        "Buff" => LuaVal.FromObject(new WanqianLuaClearFlagProxy(() => ClearBuffsRequested = true)),
        "Debuff" => LuaVal.FromObject(new WanqianLuaClearFlagProxy(() => ClearDebuffsRequested = true)),
        _ => LuaVal.Nil,
    };

    public void SetProp(string name, LuaVal value)
    {
        switch (name)
        {
            case "Hp": Hp = value.AsDouble(); break;
            case "Mp": Mp = value.AsDouble(); break;
            case "Critical" or "critical": Critical = value.AsBool(); break;
            case "costBall": CostBall = value.AsInt(); break;
        }
    }

    public LuaVal GetIndex(LuaVal key) => GetProp(key.AsString());
    public void SetIndex(LuaVal key, LuaVal value) => SetProp(key.AsString(), value);

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (name == "AddAttackInfo" && args.Length >= 2)
        {
            var sp = args[0].AsObject<WanqianLuaSpriteProxy>();
            if (sp is not null)
            {
                ctx.EmitFloatText(sp.Unit, args[1].AsString(), args.Length >= 3 ? args[2] : WanqianLuaColors.White);
            }
        }
        else if (name == "AddCastInfo" && args.Length >= 2)
        {
            var sp = args[0].AsObject<WanqianLuaSpriteProxy>();
            if (sp is not null)
            {
                if (args[1].AsObject<LuaTable>() is { Length: > 0 } tbl)
                {
                    var lines = tbl.ToStringArray();
                    ctx.EmitSpeech(sp.Unit, lines[ctx.Engine.RandomService.Next(0, lines.Length)]);
                }
                else
                {
                    ctx.EmitSpeech(sp.Unit, args[1].AsString());
                }
            }
        }
        return LuaVal.Nil;
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs() => Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
}

internal static partial class WanqianLuaCombatEngine
{
    internal static LuaVal Helper_getTrigger(LuaVal role, LuaVal triggerName, LuaVal findName)
    {
        var t = new LuaTable(0d, 0d);
        for (var i = 1; i <= 3; i++)
        {
            var item = role.CallMethod("GetEquipment", i);
            if (!item.IsTruthy) continue;
            var triggers = item.GetProp("AdditionTriggers");
            var count = triggers.GetProp("Count").AsInt();
            for (var j = 0; j < count; j++)
            {
                var tr = triggers.GetIndex(j);
                if (LuaVal.LuaEq(tr.GetProp("Name"), triggerName))
                {
                    var t2 = LuaString.Split(tr.GetProp("ArgvsString"), ",");
                    if (LuaString.Find(t2.GetIndex(1), findName).IsTruthy)
                    {
                        if (t2.GetIndex(2).IsTruthy)
                            t.SetIndex(1, t.GetIndex(1) + LuaCoreFunctions.ToNumber(t2.GetIndex(2)));
                        if (t2.GetIndex(3).IsTruthy)
                            t.SetIndex(2, t.GetIndex(2) + LuaCoreFunctions.ToNumber(t2.GetIndex(3)));
                    }
                }
            }
        }
        return LuaVal.FromObject(t);
    }

    internal static LuaVal Helper_GetTriggers(LuaVal role, LuaVal triggerName, LuaVal index)
    {
        var res = 0d;
        var triggers = role.CallMethod("GetTriggers", triggerName);
        foreach (var kv in triggers.Pairs())
        {
            var t = LuaString.Split(kv.Value.GetProp("ArgvsString"), ",");
            var elem = t.GetIndex(index);
            if (elem.IsTruthy)
            {
                res += LuaCoreFunctions.ToNumber(elem).AsDouble();
            }
        }
        return res;
    }

    internal static void Helper_SetCD(LuaVal role, LuaVal name, LuaVal num, LuaVal mode, LuaVal s, LuaVal e)
    {
        var m = mode.AsInt();
        var targetName = name.AsString();
        if (m == 0)
        {
            var skills = role.GetProp("Skills");
            var c = skills.GetProp("Count").AsInt();
            for (var i = 0; i < c; i++)
            {
                var sk = skills.GetIndex(i);
                if (string.Equals(sk.GetProp("Name").CallMethod("sub", s, e).AsString(), targetName, StringComparison.Ordinal))
                {
                    sk.SetProp("CurrentCd", num);
                }
            }
        }
        else if (m == 1)
        {
            var skills = role.GetProp("Skills");
            var c = skills.GetProp("Count").AsInt();
            for (var i = 0; i < c; i++)
            {
                var sk = skills.GetIndex(i);
                if (string.Equals(sk.GetProp("Name").CallMethod("sub", s, e).AsString(), targetName, StringComparison.Ordinal))
                {
                    sk.SetProp("CurrentCd", num);
                    var uniques = sk.GetProp("UniqueSkills");
                    var cu = uniques.GetProp("Count").AsInt();
                    if (cu > 1)
                    {
                        for (var j = 0; j < cu; j++)
                        {
                            uniques.GetIndex(j).SetProp("CurrentCd", num);
                        }
                    }
                }
            }
        }
        else if (m == 2)
        {
            var skills = role.GetProp("Skills");
            var c = skills.GetProp("Count").AsInt();
            for (var i = 0; i < c; i++)
            {
                var uniques = skills.GetIndex(i).GetProp("UniqueSkills");
                var cu = uniques.GetProp("Count").AsInt();
                if (cu >= 1)
                {
                    for (var j = 0; j < cu; j++)
                    {
                        var u = uniques.GetIndex(j);
                        if (string.Equals(u.GetProp("Name").CallMethod("sub", s, e).AsString(), targetName, StringComparison.Ordinal))
                        {
                            u.SetProp("CurrentCd", num);
                            break;
                        }
                    }
                }
            }
        }
        else if (m == 3)
        {
            var specials = role.GetProp("SpecialSkills");
            var c = specials.GetProp("Count").AsInt();
            for (var i = 0; i < c; i++)
            {
                var sp = specials.GetIndex(i);
                if (string.Equals(sp.GetProp("Name").CallMethod("sub", s, e).AsString(), targetName, StringComparison.Ordinal))
                {
                    sp.SetProp("CurrentCd", num);
                    break;
                }
            }
        }
    }
}
