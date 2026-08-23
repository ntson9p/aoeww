using System.Collections.Generic;
using System.Text;

namespace Entrenched.Sim;

/// <summary>
/// Serializes a <see cref="ScenarioDoc"/> back to the exact JSON shape
/// <see cref="ScenarioLoader"/> reads (M9-T1). The editor's Save button is this method plus a
/// file write, and the round-trip test in the suite is what keeps the two halves honest.
///
/// It writes JSON by hand rather than through a serializer for the same reason the loader
/// reads it by hand: the file is authored content that people edit in a text editor, so the
/// key order, the indentation and the one-line-per-entity layout are part of the format.
/// </summary>
public static class ScenarioWriter
{
    public static string Write(ScenarioDoc doc, GameData data)
    {
        StringBuilder sb = new StringBuilder(4096);
        sb.Append("{\n");

        Field(sb, "id", doc.Id, true);
        if (doc.NameKey.Length > 0) Field(sb, "nameKey", doc.NameKey, true);
        if (doc.Author.Length > 0) Field(sb, "author", doc.Author, true);

        WriteMap(sb, doc, data);
        WriteRules(sb, doc);
        WritePlayers(sb, doc, data);
        WriteAreas(sb, doc);
        WriteEntities(sb, doc, data);
        WriteEffectGroups(sb, doc, data);
        WriteTriggers(sb, doc, data);

        TrimTrailingComma(sb);
        sb.Append("}\n");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- sections ---

    private static void WriteMap(StringBuilder sb, ScenarioDoc doc, GameData data)
    {
        sb.Append("  \"map\": {");
        sb.Append(" \"width\": ").Append(doc.Config.MapWidth);
        sb.Append(", \"height\": ").Append(doc.Config.MapHeight);
        sb.Append(", \"seed\": ").Append((long)doc.Config.Seed);

        int script = doc.Config.MapScriptId;
        if (script >= 0 && script < data.MapScripts.Length)
            sb.Append(", \"script\": \"").Append(Escape(data.MapScripts[script].Id)).Append('"');

        ScenarioTiles? tiles = doc.Tiles;
        if (tiles != null)
        {
            sb.Append(",\n    \"tiles\": {\n");
            sb.Append("      \"terrain\": \"").Append(RleCodec.Encode(tiles.Terrain)).Append("\",\n");
            sb.Append("      \"flags\": \"").Append(RleCodec.Encode(tiles.Flags)).Append("\",\n");
            sb.Append("      \"elevation\": \"").Append(RleCodec.EncodeSigned(tiles.Elevation)).Append("\"\n");
            sb.Append("    }\n  },\n");
        }
        else
        {
            sb.Append(" },\n");
        }
    }

    private static void WriteRules(StringBuilder sb, ScenarioDoc doc)
    {
        sb.Append("  \"startingPhase\": ").Append(doc.Config.StartingPhase).Append(",\n");

        int[] stock = doc.Config.StartingStock;
        sb.Append("  \"startingStock\": { \"food\": ").Append(Res(stock, SimConstants.RES_FOOD))
          .Append(", \"wood\": ").Append(Res(stock, SimConstants.RES_WOOD))
          .Append(", \"steel\": ").Append(Res(stock, SimConstants.RES_STEEL))
          .Append(", \"fuel\": ").Append(Res(stock, SimConstants.RES_FUEL))
          .Append(" },\n");

        Bool(sb, "victoryConquest", doc.Config.VictoryConquest);
        Bool(sb, "victoryMonument", doc.Config.VictoryMonument);
        Bool(sb, "victorySupplyControl", doc.Config.VictorySupplyControl);
    }

    private static void WritePlayers(StringBuilder sb, ScenarioDoc doc, GameData data)
    {
        sb.Append("  \"players\": [\n");
        PlayerSetup[] players = doc.Config.Players;
        for (int i = 0; i < players.Length; i++)
        {
            PlayerSetup p = players[i];
            string faction = p.FactionId >= 0 && p.FactionId < data.Factions.Length
                           ? data.Factions[p.FactionId].Id : "";

            sb.Append("    { \"faction\": \"").Append(Escape(faction)).Append('"');
            sb.Append(", \"team\": ").Append(p.Team);
            sb.Append(", \"color\": ").Append(p.ColorIndex);
            sb.Append(", \"ai\": ").Append(p.IsAi ? "true" : "false");
            if (p.IsAi) sb.Append(", \"difficulty\": \"").Append(p.AiDifficulty.ToString()).Append('"');
            sb.Append(" }");
            if (i + 1 < players.Length) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  ],\n");
    }

    private static void WriteAreas(StringBuilder sb, ScenarioDoc doc)
    {
        List<ScenarioArea> areas = doc.Scenario.Areas;
        if (areas.Count == 0) return;

        sb.Append("  \"areas\": [\n");
        for (int i = 0; i < areas.Count; i++)
        {
            ScenarioArea a = areas[i];
            sb.Append("    { \"id\": ").Append(a.Id)
              .Append(", \"minX\": ").Append(a.MinX)
              .Append(", \"minY\": ").Append(a.MinY)
              .Append(", \"maxX\": ").Append(a.MaxX)
              .Append(", \"maxY\": ").Append(a.MaxY)
              .Append(" }");
            if (i + 1 < areas.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  ],\n");
    }

    private static void WriteEntities(StringBuilder sb, ScenarioDoc doc, GameData data)
    {
        List<PlacedEntity> entities = doc.Entities;
        if (entities.Count == 0) return;

        sb.Append("  \"entities\": [\n");
        for (int i = 0; i < entities.Count; i++)
        {
            PlacedEntity e = entities[i];
            string def = data.IsValidDef(e.DefId) ? data.Def(e.DefId).Id : "";

            sb.Append("    { \"def\": \"").Append(Escape(def)).Append('"');
            sb.Append(", \"player\": ").Append(e.Player);
            sb.Append(", \"tile\": [").Append(e.TileX).Append(", ").Append(e.TileY).Append(']');
            if (e.HpPercent != 100) sb.Append(", \"hpPct\": ").Append(e.HpPercent);
            if (e.Facing4 != 0) sb.Append(", \"facing4\": ").Append(e.Facing4);
            if (e.Tag != 0) sb.Append(", \"tag\": ").Append(e.Tag);
            sb.Append(" }");
            if (i + 1 < entities.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  ],\n");
    }

    private static void WriteEffectGroups(StringBuilder sb, ScenarioDoc doc, GameData data)
    {
        List<List<EffectDef>> groups = doc.Scenario.EffectGroups;
        if (groups.Count == 0) return;

        sb.Append("  \"effectGroups\": [\n");
        for (int g = 0; g < groups.Count; g++)
        {
            sb.Append("    [");
            List<EffectDef> list = groups[g];
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WriteEffect(sb, list[i], data);
            }
            sb.Append(']');
            if (g + 1 < groups.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  ],\n");
    }

    private static void WriteTriggers(StringBuilder sb, ScenarioDoc doc, GameData data)
    {
        List<TriggerDef> triggers = doc.Scenario.Triggers;
        sb.Append("  \"triggers\": [\n");
        for (int t = 0; t < triggers.Count; t++)
        {
            TriggerDef trigger = triggers[t];
            sb.Append("    {\n");
            sb.Append("      \"id\": ").Append(trigger.Id)
              .Append(", \"enabled\": ").Append(trigger.StartEnabled ? "true" : "false")
              .Append(", \"loop\": ").Append(trigger.Loop ? "true" : "false").Append(",\n");

            sb.Append("      \"conditions\": [");
            for (int i = 0; i < trigger.Conditions.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                ConditionDef c = trigger.Conditions[i];
                sb.Append("{ \"kind\": \"").Append(c.Kind.ToString()).Append('"');
                WriteParams(sb, c.P, TriggerSchema.Condition(c.Kind), data);
                sb.Append(" }");
            }
            sb.Append("],\n");

            sb.Append("      \"effects\": [");
            for (int i = 0; i < trigger.Effects.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WriteEffect(sb, trigger.Effects[i], data);
            }
            sb.Append("]\n");

            sb.Append("    }");
            if (t + 1 < triggers.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("  ]\n");
    }

    private static void WriteEffect(StringBuilder sb, EffectDef fx, GameData data)
    {
        sb.Append("{ \"kind\": \"").Append(fx.Kind.ToString()).Append('"');
        WriteParams(sb, fx.P, TriggerSchema.Effect(fx.Kind), data);
        sb.Append(" }");
    }

    /// <summary>
    /// Zero-valued parameters are omitted, which is what makes a hand-edited file and an
    /// editor-saved file look the same — the loader defaults every missing parameter to 0.
    /// </summary>
    private static void WriteParams(StringBuilder sb, TriggerParam p, TriggerSpec spec, GameData data)
    {
        WriteParam(sb, "a", spec.A, p.A, data);
        WriteParam(sb, "b", spec.B, p.B, data);
        WriteParam(sb, "c", spec.C, p.C, data);
        WriteParam(sb, "d", spec.D, p.D, data);

        // A point that was never set is exactly (0,0); TileCenter(0,0) is (0.5,0.5), so the
        // two cases are distinguishable and the round-trip stays lossless.
        if (p.Point.X.Raw != 0 || p.Point.Y.Raw != 0)
            sb.Append(", \"point\": [").Append(p.Point.TileX).Append(", ").Append(p.Point.TileY).Append(']');
    }

    /// <summary>
    /// Writes one parameter, as a NAME when the schema says it is a def or a tech. Def ids are
    /// assigned by an ordinal sort across every content file, so they move whenever content is
    /// added: a mission that stored the number would silently start spawning something else.
    /// </summary>
    private static void WriteParam(StringBuilder sb, string name, ParamSpec spec, int value, GameData data)
    {
        if (value == 0) return;

        sb.Append(", ").Append('\"').Append(name).Append('\"').Append(": ");

        if (spec.Type == ParamType.DefId && data.IsValidDef(value))
        {
            sb.Append('\"').Append(Escape(data.Def(value).Id)).Append('\"');
            return;
        }
        if (spec.Type == ParamType.TechId && value >= 0 && value < data.TechCount)
        {
            sb.Append('\"').Append(Escape(data.Techs[value].Id)).Append('\"');
            return;
        }
        sb.Append(value);
    }

    // ------------------------------------------------------------------ helpers ---

    private static int Res(int[] stock, int index) => index < stock.Length ? stock[index] : 0;

    private static void Field(StringBuilder sb, string name, string value, bool quoted)
    {
        sb.Append("  \"").Append(name).Append("\": ");
        if (quoted) sb.Append('"').Append(Escape(value)).Append('"');
        else sb.Append(value);
        sb.Append(",\n");
    }

    private static void Bool(StringBuilder sb, string name, bool value)
    {
        sb.Append("  \"").Append(name).Append("\": ").Append(value ? "true" : "false").Append(",\n");
    }

    private static void TrimTrailingComma(StringBuilder sb)
    {
        int i = sb.Length - 1;
        while (i >= 0 && (sb[i] == '\n' || sb[i] == '\r' || sb[i] == ' ')) i--;
        if (i >= 0 && sb[i] == ',') sb.Remove(i, 1);
    }

    private static string Escape(string value)
    {
        bool needs = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"' || c == '\\' || c < ' ') { needs = true; break; }
        }
        if (!needs) return value;

        StringBuilder sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
