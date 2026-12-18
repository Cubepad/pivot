using System.Globalization;
using System.Text.Json;

namespace Pivot.Core.Nba;

/// <summary>One result set from an NBA.com stats response: named columns and rows of raw JSON values.</summary>
public sealed class StatsTable
{
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public string Name { get; }
    public IReadOnlyList<string> Headers { get; }
    public IReadOnlyList<JsonElement[]> Rows { get; }

    public StatsTable(string name, IReadOnlyList<string> headers, IReadOnlyList<JsonElement[]> rows)
    {
        Name = name;
        Headers = headers;
        Rows = rows;
        for (var i = 0; i < headers.Count; i++) _index.TryAdd(headers[i], i);
    }

    public T Get<T>(JsonElement[] row, string column)
    {
        if (!_index.TryGetValue(column, out var i) || i >= row.Length)
            throw new NbaApiException($"Column '{column}' not found in {Name}");

        var value = row[i];
        var target = typeof(T);
        var underlying = Nullable.GetUnderlyingType(target);
        var isNullable = underlying != null || !target.IsValueType;

        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            if (isNullable) return default!;
            throw new NbaApiException($"Column '{column}' in {Name} is null but a value was required");
        }

        try
        {
            return (T)Convert(value, underlying ?? target, column);
        }
        catch (NbaApiException) { throw; }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException)
        {
            throw new NbaApiException($"Column '{column}' in {Name} has a value that can't be read as {(underlying ?? target).Name}", null, ex);
        }
    }

    private object Convert(JsonElement v, Type t, string column)
    {
        if (t == typeof(string))
        {
            return v.ValueKind switch
            {
                JsonValueKind.String => v.GetString()!,
                JsonValueKind.Number => v.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => throw Bad(column, t),
            };
        }

        if (t == typeof(bool))
        {
            switch (v.ValueKind)
            {
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: return Number(v, column, t) != 0;
                case JsonValueKind.String:
                    var s = v.GetString();
                    if (bool.TryParse(s, out var b)) return b;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d != 0;
                    throw Bad(column, t);
                default: throw Bad(column, t);
            }
        }

        if (t == typeof(int) || t == typeof(long) || t == typeof(double))
        {
            var d = v.ValueKind switch
            {
                JsonValueKind.Number => Number(v, column, t),
                JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) => p,
                _ => throw Bad(column, t),
            };
            if (t == typeof(double)) return d;
            if (d != Math.Floor(d) || double.IsInfinity(d)) throw Bad(column, t);
            if (t == typeof(int))
                return d is >= int.MinValue and <= int.MaxValue ? (int)d : throw Bad(column, t);
            return d is >= long.MinValue and <= long.MaxValue ? (long)d : throw Bad(column, t);
        }

        throw new NbaApiException($"Column '{column}' in {Name}: unsupported target type {t.Name}");
    }

    private double Number(JsonElement v, string column, Type t) =>
        v.TryGetDouble(out var d) ? d : throw Bad(column, t);

    private NbaApiException Bad(string column, Type t) =>
        new($"Column '{column}' in {Name} can't be read as {t.Name}");
}
