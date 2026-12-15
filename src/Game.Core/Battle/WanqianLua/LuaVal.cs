using System.Collections;
using System.Globalization;
using Game.Core.Abstractions;

namespace Game.Core.Battle.WanqianLua;

internal enum LuaKind : byte
{
    Nil = 0,
    Bool = 1,
    Number = 2,
    String = 3,
    Object = 4,
}

internal interface ILuaObject
{
    LuaVal GetProp(string name);
    void SetProp(string name, LuaVal value);
    LuaVal GetIndex(LuaVal key);
    void SetIndex(LuaVal key, LuaVal value);
    LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args);
    IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs();
    int Length => 0;
}

internal readonly struct LuaVal : IEquatable<LuaVal>
{
    public static readonly LuaVal Nil = default;
    public static readonly LuaVal True = new(true);
    public static readonly LuaVal False = new(false);

    public LuaKind Kind { get; }
    private readonly bool _bool;
    private readonly double _num;
    private readonly object? _obj;

    private LuaVal(bool value)
    {
        Kind = LuaKind.Bool;
        _bool = value;
        _num = 0;
        _obj = null;
    }

    private LuaVal(double value)
    {
        Kind = LuaKind.Number;
        _bool = false;
        _num = double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
        _obj = null;
    }

    private LuaVal(string value)
    {
        Kind = LuaKind.String;
        _bool = false;
        _num = 0;
        _obj = value;
    }

    private LuaVal(object value)
    {
        Kind = LuaKind.Object;
        _bool = false;
        _num = 0;
        _obj = value;
    }

    public bool IsNil => Kind == LuaKind.Nil;
    public bool IsTruthy => Kind != LuaKind.Nil && (Kind != LuaKind.Bool || _bool);

    public object? RawObject => _obj;

    public T? AsObject<T>() where T : class => _obj as T;

    public double AsDouble() => Kind switch
    {
        LuaKind.Number => _num,
        LuaKind.String when double.TryParse((string)_obj!, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        LuaKind.Bool => _bool ? 1d : 0d,
        _ => 0d,
    };

    public int AsInt() => (int)Math.Truncate(AsDouble());

    public bool AsBool() => IsTruthy;

    public string AsString() => Kind switch
    {
        LuaKind.String => (string)_obj!,
        LuaKind.Number => FormatNumber(_num),
        LuaKind.Bool => _bool ? "true" : "false",
        LuaKind.Nil => string.Empty,
        _ => _obj?.ToString() ?? string.Empty,
    };

    private static string FormatNumber(double d)
    {
        if (Math.Abs(d - Math.Truncate(d)) <= 1e-9 && d is >= long.MinValue and <= long.MaxValue)
        {
            return ((long)Math.Truncate(d)).ToString(CultureInfo.InvariantCulture);
        }
        return d.ToString(CultureInfo.InvariantCulture);
    }

    public static LuaVal FromBool(bool v) => v ? True : False;
    public static LuaVal FromNumber(double v) => new(v);
    public static LuaVal FromString(string? v) => v is null ? Nil : new(v);
    public static LuaVal FromObject(object? v) => v switch
    {
        null => Nil,
        LuaVal lv => lv,
        bool b => FromBool(b),
        int i => new(i),
        long l => new(l),
        float f => new(f),
        double d => new(d),
        string s => new(s),
        _ => new(v),
    };

    public static implicit operator LuaVal(bool v) => FromBool(v);
    public static implicit operator LuaVal(int v) => new((double)v);
    public static implicit operator LuaVal(double v) => new(v);
    public static implicit operator LuaVal(string? v) => FromString(v);

    public LuaVal GetProp(string name)
    {
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            return luaObj.GetProp(name);
        }
        return Nil;
    }

    public void SetProp(string name, LuaVal value)
    {
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            luaObj.SetProp(name, value);
        }
    }

    public LuaVal GetIndex(LuaVal key)
    {
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            return luaObj.GetIndex(key);
        }
        return Nil;
    }

    public void SetIndex(LuaVal key, LuaVal value)
    {
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            luaObj.SetIndex(key, value);
        }
    }

    public LuaVal CallMethod(string name, params LuaVal[] args)
    {
        if (Kind == LuaKind.String)
        {
            if (string.Equals(name, "sub", StringComparison.Ordinal))
            {
                var start = args.Length > 0 ? args[0].AsInt() : 1;
                var end = args.Length > 1 ? args[1].AsInt() : int.MaxValue;
                return LuaString.Sub((string)_obj!, start, end);
            }
            return Nil;
        }
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            return luaObj.CallMethod(name, args);
        }
        return Nil;
    }

    public int Length => Kind switch
    {
        LuaKind.String => ((string)_obj!).Length,
        LuaKind.Object when _obj is ILuaObject luaObj => luaObj.Length,
        _ => 0,
    };

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs()
    {
        if (Kind == LuaKind.Object && _obj is ILuaObject luaObj)
        {
            return luaObj.Pairs();
        }
        return Array.Empty<KeyValuePair<LuaVal, LuaVal>>();
    }

    public static LuaVal Concat(LuaVal a, LuaVal b) => FromString(a.AsString() + b.AsString());

    public static LuaVal operator +(LuaVal a, LuaVal b) => new(a.AsDouble() + b.AsDouble());
    public static LuaVal operator -(LuaVal a, LuaVal b) => new(a.AsDouble() - b.AsDouble());
    public static LuaVal operator *(LuaVal a, LuaVal b) => new(a.AsDouble() * b.AsDouble());
    public static LuaVal operator /(LuaVal a, LuaVal b)
    {
        var denom = b.AsDouble();
        return denom == 0d ? new(0d) : new(a.AsDouble() / denom);
    }
    public static LuaVal operator %(LuaVal a, LuaVal b)
    {
        var denom = b.AsDouble();
        if (denom == 0d) return new(0d);
        var x = a.AsDouble();
        return new(x - Math.Floor(x / denom) * denom);
    }
    public static LuaVal operator -(LuaVal a) => new(-a.AsDouble());

    public static bool LuaEq(LuaVal a, LuaVal b)
    {
        if (a.Kind != b.Kind) return false;
        return a.Kind switch
        {
            LuaKind.Nil => true,
            LuaKind.Bool => a._bool == b._bool,
            LuaKind.Number => Math.Abs(a._num - b._num) <= 1e-9,
            LuaKind.String => string.Equals((string)a._obj!, (string)b._obj!, StringComparison.Ordinal),
            LuaKind.Object => ReferenceEquals(a._obj, b._obj) || Equals(a._obj, b._obj),
            _ => false,
        };
    }

    public static bool LuaNeq(LuaVal a, LuaVal b) => !LuaEq(a, b);
    public static bool LuaLt(LuaVal a, LuaVal b) => a.AsDouble() < b.AsDouble();
    public static bool LuaLe(LuaVal a, LuaVal b) => a.AsDouble() <= b.AsDouble();
    public static bool LuaGt(LuaVal a, LuaVal b) => a.AsDouble() > b.AsDouble();
    public static bool LuaGe(LuaVal a, LuaVal b) => a.AsDouble() >= b.AsDouble();

    public bool Equals(LuaVal other) => LuaEq(this, other);
    public override bool Equals(object? obj) => obj is LuaVal other && LuaEq(this, other);
    public override int GetHashCode() => Kind switch
    {
        LuaKind.Nil => 0,
        LuaKind.Bool => _bool.GetHashCode(),
        LuaKind.Number => _num.GetHashCode(),
        LuaKind.String => ((string)_obj!).GetHashCode(StringComparison.Ordinal),
        LuaKind.Object => _obj?.GetHashCode() ?? 0,
        _ => 0,
    };
    public override string ToString() => AsString();
}

internal sealed class LuaTable : ILuaObject
{
    private readonly List<LuaVal> _array = [];
    private readonly Dictionary<string, LuaVal> _dict = new(StringComparer.Ordinal);

    public LuaTable() { }

    public LuaTable(params LuaVal[] items)
    {
        _array.AddRange(items);
    }

    public void Insert(LuaVal value) => _array.Add(value);

    public int Length => _array.Count;

    public LuaVal GetProp(string name)
    {
        if (string.Equals(name, "Count", StringComparison.Ordinal)) return _array.Count;
        return _dict.TryGetValue(name, out var val) ? val : LuaVal.Nil;
    }

    public void SetProp(string name, LuaVal value)
    {
        if (value.IsNil) _dict.Remove(name);
        else _dict[name] = value;
    }

    public LuaVal GetIndex(LuaVal key)
    {
        if (key.Kind == LuaKind.Number)
        {
            var idx = key.AsInt();
            if (idx >= 1 && idx <= _array.Count)
            {
                return _array[idx - 1];
            }
            return _dict.TryGetValue(idx.ToString(CultureInfo.InvariantCulture), out var nv) ? nv : LuaVal.Nil;
        }
        return _dict.TryGetValue(key.AsString(), out var v) ? v : LuaVal.Nil;
    }

    public void SetIndex(LuaVal key, LuaVal value)
    {
        if (key.Kind == LuaKind.Number)
        {
            var idx = key.AsInt();
            if (idx >= 1 && idx <= _array.Count)
            {
                _array[idx - 1] = value;
                return;
            }
            if (idx == _array.Count + 1)
            {
                _array.Add(value);
                return;
            }
            _dict[idx.ToString(CultureInfo.InvariantCulture)] = value;
            return;
        }
        SetProp(key.AsString(), value);
    }

    public LuaVal CallMethod(string name, ReadOnlySpan<LuaVal> args)
    {
        if (string.Equals(name, "Clear", StringComparison.Ordinal))
        {
            _array.Clear();
            _dict.Clear();
        }
        else if (string.Equals(name, "Add", StringComparison.Ordinal) && args.Length > 0)
        {
            _array.Add(args[0]);
        }
        return LuaVal.Nil;
    }

    public IEnumerable<KeyValuePair<LuaVal, LuaVal>> Pairs()
    {
        for (var i = 0; i < _array.Count; i++)
        {
            yield return new KeyValuePair<LuaVal, LuaVal>(i + 1, _array[i]);
        }
        foreach (var kv in _dict)
        {
            yield return new KeyValuePair<LuaVal, LuaVal>(kv.Key, kv.Value);
        }
    }

    public string[] ToStringArray() => _array.Select(static x => x.AsString()).ToArray();
}

internal static class LuaString
{
    public static LuaVal Find(LuaVal haystack, LuaVal needle)
    {
        var s = haystack.AsString();
        var pat = needle.AsString();
        if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(pat))
        {
            return LuaVal.Nil;
        }
        var idx = s.IndexOf(pat, StringComparison.Ordinal);
        return idx >= 0 ? LuaVal.FromNumber(idx + 1) : LuaVal.Nil;
    }

    public static LuaVal Sub(string s, int start, int end)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        var len = bytes.Length;
        var i = start < 0 ? Math.Max(1, len + start + 1) : Math.Max(1, start);
        var j = end == int.MaxValue ? len : (end < 0 ? len + end + 1 : Math.Min(len, end));
        if (i > j || i > len || j < 1) return string.Empty;
        return System.Text.Encoding.UTF8.GetString(bytes, i - 1, j - i + 1);
    }

    public static LuaVal Format(LuaVal fmt, params LuaVal[] args)
    {
        var s = fmt.AsString();
        var argIndex = 0;
        var sb = new System.Text.StringBuilder(s.Length + 16);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 1 < s.Length)
            {
                var next = s[i + 1];
                if (next == '%')
                {
                    sb.Append('%');
                    i++;
                    continue;
                }
                if (next is 's' or 'd' or 'i' or 'f')
                {
                    var val = argIndex < args.Length ? args[argIndex++] : LuaVal.Nil;
                    sb.Append(next is 'd' or 'i' ? val.AsInt().ToString(CultureInfo.InvariantCulture) : val.AsString());
                    i++;
                    continue;
                }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    public static LuaTable Split(LuaVal input, LuaVal sep)
    {
        var table = new LuaTable();
        var str = input.AsString();
        var delimiter = sep.AsString();
        if (string.IsNullOrEmpty(str)) return table;
        var parts = string.IsNullOrEmpty(delimiter)
            ? [str]
            : str.Split(delimiter, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            table.Insert(part);
        }
        return table;
    }
}

internal sealed class LuaMathApi(IRandomService random)
{
    // Original Wanqian Lua occasionally passes 2 args to math.abs(a, b); Lua ignores extra args.
    public LuaVal Abs(LuaVal x, params LuaVal[] _) => Math.Abs(x.AsDouble());
    public LuaVal Ceil(LuaVal x) => Math.Ceiling(x.AsDouble());
    public LuaVal Floor(LuaVal x) => Math.Floor(x.AsDouble());
    public LuaVal Pow(LuaVal x, LuaVal y) => Math.Pow(x.AsDouble(), y.AsDouble());

    public LuaVal Min(params LuaVal[] args)
    {
        if (args.Length == 0) return 0d;
        var best = args[0].AsDouble();
        for (var i = 1; i < args.Length; i++)
        {
            var cur = args[i].AsDouble();
            if (cur < best) best = cur;
        }
        return best;
    }

    public LuaVal Max(params LuaVal[] args)
    {
        if (args.Length == 0) return 0d;
        var best = args[0].AsDouble();
        for (var i = 1; i < args.Length; i++)
        {
            var cur = args[i].AsDouble();
            if (cur > best) best = cur;
        }
        return best;
    }

    public LuaVal Random(params LuaVal[] args)
    {
        if (args.Length == 0) return random.NextDouble();
        if (args.Length == 1)
        {
            var upper = Math.Max(1, args[0].AsInt());
            return random.Next(1, upper + 1);
        }
        var a = args[0].AsInt();
        var b = args[1].AsInt();
        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        return lo == hi ? lo : random.Next(lo, hi + 1);
    }
}

internal static class LuaCoreFunctions
{
    public static LuaVal ToNumber(LuaVal val)
    {
        if (val.Kind == LuaKind.Number) return val;
        if (val.Kind == LuaKind.String &&
            double.TryParse(val.AsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }
        return LuaVal.Nil;
    }

    public static LuaVal ToStringVal(LuaVal val) => val.AsString();

    public static void TableInsert(LuaVal table, LuaVal value)
    {
        if (table.AsObject<LuaTable>() is { } t)
        {
            t.Insert(value);
        }
    }

    public static LuaVal Next(LuaVal table)
    {
        foreach (var kv in table.Pairs())
        {
            return kv.Key;
        }
        return LuaVal.Nil;
    }
}
