using System.Collections.Generic;
using System.Text.Json;

namespace Entrenched.Sim;

/// <summary>
/// Thin, strict helpers over System.Text.Json.
///
/// THE RULE THAT MATTERS: fixed-point values in data are JSON *strings* (<c>"speed": "1.25"</c>).
/// Reading them as JSON numbers would route them through binary floating point — exactly the
/// leak the whole architecture exists to prevent. <see cref="GetFix"/> therefore REFUSES a
/// numeric token and records a load error instead of silently converting.
/// </summary>
public static class JsonHelp
{
    public static readonly JsonDocumentOptions Options = new JsonDocumentOptions
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 32,
    };

    public static bool TryProp(JsonElement e, string name, out JsonElement value)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value)) return true;
        value = default;
        return false;
    }

    public static int GetInt(JsonElement e, string name, int fallback = 0)
    {
        JsonElement v;
        if (!TryProp(e, name, out v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number)
        {
            int r;
            if (v.TryGetInt32(out r)) return r;
            return fallback;
        }
        if (v.ValueKind == JsonValueKind.String)
        {
            int r;
            if (int.TryParse(v.GetString(), System.Globalization.NumberStyles.Integer,
                             System.Globalization.CultureInfo.InvariantCulture, out r)) return r;
        }
        return fallback;
    }

    public static bool GetBool(JsonElement e, string name, bool fallback = false)
    {
        JsonElement v;
        if (!TryProp(e, name, out v)) return fallback;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        return fallback;
    }

    public static string GetString(JsonElement e, string name, string fallback = "")
    {
        JsonElement v;
        if (!TryProp(e, name, out v)) return fallback;
        if (v.ValueKind != JsonValueKind.String) return fallback;
        string? s = v.GetString();
        return s ?? fallback;
    }

    /// <summary>
    /// Reads a quoted fixed-point value. A bare JSON number is a hard load error: it means a
    /// content author (or a generator) let a value take the floating-point path.
    /// </summary>
    public static Fix64 GetFix(JsonElement e, string name, Fix64 fallback, List<string> errors, string context)
    {
        JsonElement v;
        if (!TryProp(e, name, out v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number)
        {
            errors.Add(context + ": field '" + name + "' must be a quoted string (fixed-point), not a JSON number.");
            return fallback;
        }
        if (v.ValueKind != JsonValueKind.String)
        {
            errors.Add(context + ": field '" + name + "' must be a quoted fixed-point string.");
            return fallback;
        }
        Fix64 parsed;
        if (!Fix64.TryParse(v.GetString(), out parsed))
        {
            errors.Add(context + ": field '" + name + "' is not a valid fixed-point literal.");
            return fallback;
        }
        return parsed;
    }

    public static List<string> GetStringList(JsonElement e, string name)
    {
        List<string> list = new();
        JsonElement v;
        if (!TryProp(e, name, out v)) return list;
        if (v.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement item in v.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? s = item.GetString();
                if (s != null) list.Add(s);
            }
        }
        return list;
    }

    /// <summary>Reads a <c>{food, wood, steel, fuel}</c> object into the canonical 4-slot array.</summary>
    public static void ReadCost(JsonElement e, string name, int[] into)
    {
        for (int i = 0; i < into.Length; i++) into[i] = 0;
        JsonElement v;
        if (!TryProp(e, name, out v)) return;
        if (v.ValueKind != JsonValueKind.Object) return;
        into[SimConstants.RES_FOOD] = GetInt(v, "food");
        into[SimConstants.RES_WOOD] = GetInt(v, "wood");
        into[SimConstants.RES_STEEL] = GetInt(v, "steel");
        into[SimConstants.RES_FUEL] = GetInt(v, "fuel");
    }

    /// <summary>Reads an armor-class keyed integer table, marking which classes were present.</summary>
    public static void ReadClassTable(JsonElement e, string name, int[] into, bool[]? present, List<string> errors, string context)
    {
        JsonElement v;
        if (!TryProp(e, name, out v)) return;
        if (v.ValueKind != JsonValueKind.Object) return;
        foreach (JsonProperty p in v.EnumerateObject())
        {
            int idx = ArmorClasses.IndexOf(p.Name);
            if (idx < 0)
            {
                errors.Add(context + ": unknown armor class '" + p.Name + "' in '" + name + "'.");
                continue;
            }
            int value = 0;
            if (p.Value.ValueKind == JsonValueKind.Number) p.Value.TryGetInt32(out value);
            into[idx] = value;
            if (present != null) present[idx] = true;
        }
    }

    /// <summary>Resource name to canonical index; -1 when unknown.</summary>
    public static int ResourceIndex(string name)
    {
        if (string.Equals(name, "food", System.StringComparison.OrdinalIgnoreCase)) return SimConstants.RES_FOOD;
        if (string.Equals(name, "wood", System.StringComparison.OrdinalIgnoreCase)) return SimConstants.RES_WOOD;
        if (string.Equals(name, "steel", System.StringComparison.OrdinalIgnoreCase)) return SimConstants.RES_STEEL;
        if (string.Equals(name, "fuel", System.StringComparison.OrdinalIgnoreCase)) return SimConstants.RES_FUEL;
        return -1;
    }
}
