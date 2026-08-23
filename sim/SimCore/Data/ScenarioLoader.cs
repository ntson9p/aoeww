using System.Collections.Generic;
using System.Text.Json;

namespace Entrenched.Sim;

/// <summary>One entity placed by a scenario, before tick 0.</summary>
public struct PlacedEntity
{
    public int DefId;
    public int Player;
    public int TileX;
    public int TileY;
    public int HpPercent;
    public byte Facing4;
    public int Tag;
}

/// <summary>
/// Hand-painted tile layers (M9-T1). Present only for an editor map; a generator map leaves
/// this null and the map script produces the terrain instead.
/// </summary>
public sealed class ScenarioTiles
{
    public int W;
    public int H;
    public byte[] Terrain = System.Array.Empty<byte>();
    public byte[] Flags = System.Array.Empty<byte>();
    public sbyte[] Elevation = System.Array.Empty<sbyte>();

    public ScenarioTiles() { }

    public ScenarioTiles(int w, int h)
    {
        W = w; H = h;
        Terrain = new byte[w * h];
        Flags = new byte[w * h];
        Elevation = new sbyte[w * h];
    }
}

/// <summary>Everything a scenario file produces: config, triggers, and the pre-placed forces.</summary>
public sealed class ScenarioDoc
{
    public string Id = "";
    public string NameKey = "";
    public string Author = "";
    public MatchConfig Config = new();
    public Scenario Scenario = new();
    public List<PlacedEntity> Entities = new();

    /// <summary>Explicit painted terrain, or null when <see cref="MatchConfig.MapScriptId"/> generates it.</summary>
    public ScenarioTiles? Tiles;

    public List<string> Errors = new();
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Loads a scenario file (M9-T1) into a <see cref="ScenarioDoc"/>.
///
/// Triggers arrive as DATA — a closed list of conditions and effects with integer parameters —
/// which is what makes them inherently sandbox-safe and what lets the editor generate its forms
/// from a schema table instead of hand-writing a panel per trigger type.
/// </summary>
public static class ScenarioLoader
{
    public static ScenarioDoc Load(string json, GameData data)
    {
        ScenarioDoc doc = new ScenarioDoc();

        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(json, JsonHelp.Options);
        }
        catch (JsonException ex)
        {
            doc.Errors.Add("scenario JSON parse failure: " + ex.Message);
            return doc;
        }

        using (parsed)
        {
            JsonElement root = parsed.RootElement;
            doc.Id = JsonHelp.GetString(root, "id", "scenario");
            doc.NameKey = JsonHelp.GetString(root, "nameKey");
            doc.Author = JsonHelp.GetString(root, "author");
            doc.Scenario.Id = doc.Id;

            ReadMap(root, data, doc);
            ReadPlayers(root, data, doc);
            ReadAreas(root, doc);
            ReadEntities(root, data, doc);
            ReadTriggers(root, data, doc);

            doc.Config.IsScenario = true;
            doc.Scenario.Checksum = Fnv1a64Stream.HashString(json);
            doc.Config.ScenarioChecksum = doc.Scenario.Checksum;
        }
        return doc;
    }

    private static void ReadMap(JsonElement root, GameData data, ScenarioDoc doc)
    {
        JsonElement map;
        if (!JsonHelp.TryProp(root, "map", out map)) { doc.Errors.Add("scenario has no 'map' block"); return; }

        doc.Config.MapWidth = SimMath.Clamp(JsonHelp.GetInt(map, "width", 96), 32, SimConstants.MAX_MAP_SIZE);
        doc.Config.MapHeight = SimMath.Clamp(JsonHelp.GetInt(map, "height", 96), 32, SimConstants.MAX_MAP_SIZE);
        doc.Config.Seed = (ulong)JsonHelp.GetInt(map, "seed", 1);

        string script = JsonHelp.GetString(map, "script");
        doc.Config.MapScriptId = script.Length == 0 ? -1 : data.MapScriptIdOf(script);
        if (script.Length > 0 && doc.Config.MapScriptId < 0)
            doc.Errors.Add("scenario references unknown map script '" + script + "'");

        ReadTiles(map, doc);
    }

    /// <summary>
    /// Explicit tile layers, Base64 over run-length pairs. A malformed layer is a load ERROR,
    /// never a silent half-painted map: the map is part of the determinism contract, so a
    /// scenario that cannot reproduce its terrain byte-for-byte must refuse to start.
    /// </summary>
    private static void ReadTiles(JsonElement map, ScenarioDoc doc)
    {
        JsonElement tiles;
        if (!JsonHelp.TryProp(map, "tiles", out tiles) || tiles.ValueKind != JsonValueKind.Object) return;

        int w = doc.Config.MapWidth, h = doc.Config.MapHeight;
        int count = w * h;
        ScenarioTiles painted = new ScenarioTiles { W = w, H = h };

        byte[] terrain;
        if (!RleCodec.TryDecode(JsonHelp.GetString(tiles, "terrain"), count, out terrain))
        {
            doc.Errors.Add("scenario tile layer 'terrain' is malformed or is not " + count + " tiles");
            return;
        }
        painted.Terrain = terrain;

        byte[] flags;
        if (RleCodec.TryDecode(JsonHelp.GetString(tiles, "flags"), count, out flags)) painted.Flags = flags;
        else painted.Flags = new byte[count];

        sbyte[] elevation;
        if (RleCodec.TryDecodeSigned(JsonHelp.GetString(tiles, "elevation"), count, out elevation))
            painted.Elevation = elevation;
        else painted.Elevation = new sbyte[count];

        // A painted map that also names a generator would be ambiguous about which one wins.
        if (doc.Config.MapScriptId >= 0)
            doc.Errors.Add("scenario has both painted tiles and map script — pick one");

        doc.Tiles = painted;
    }

    private static void ReadPlayers(JsonElement root, GameData data, ScenarioDoc doc)
    {
        JsonElement players;
        if (!JsonHelp.TryProp(root, "players", out players) || players.ValueKind != JsonValueKind.Array)
        {
            doc.Errors.Add("scenario has no 'players' array");
            return;
        }

        List<PlayerSetup> setups = new List<PlayerSetup>();
        foreach (JsonElement p in players.EnumerateArray())
        {
            PlayerSetup setup = default;
            string faction = JsonHelp.GetString(p, "faction");
            setup.FactionId = faction.Length == 0 ? -1 : data.FactionIdOf(faction);
            if (faction.Length > 0 && setup.FactionId < 0)
                doc.Errors.Add("scenario references unknown faction '" + faction + "'");

            setup.Team = JsonHelp.GetInt(p, "team", setups.Count);
            setup.ColorIndex = JsonHelp.GetInt(p, "color", setups.Count);
            setup.IsAi = JsonHelp.GetBool(p, "ai", false);

            AiDifficulty difficulty;
            string difficultyName = JsonHelp.GetString(p, "difficulty", "Captain");
            setup.AiDifficulty = System.Enum.TryParse<AiDifficulty>(difficultyName, true, out difficulty)
                               ? difficulty : AiDifficulty.Captain;

            setups.Add(setup);
        }

        doc.Config.Players = setups.ToArray();
        doc.Config.StartingPhase = JsonHelp.GetInt(root, "startingPhase", 1);

        JsonElement stock;
        if (JsonHelp.TryProp(root, "startingStock", out stock) && stock.ValueKind == JsonValueKind.Object)
        {
            doc.Config.StartingStock = new int[SimConstants.RES_COUNT];
            doc.Config.StartingStock[SimConstants.RES_FOOD] = JsonHelp.GetInt(stock, "food");
            doc.Config.StartingStock[SimConstants.RES_WOOD] = JsonHelp.GetInt(stock, "wood");
            doc.Config.StartingStock[SimConstants.RES_STEEL] = JsonHelp.GetInt(stock, "steel");
            doc.Config.StartingStock[SimConstants.RES_FUEL] = JsonHelp.GetInt(stock, "fuel");
        }

        doc.Config.VictoryConquest = JsonHelp.GetBool(root, "victoryConquest", true);
        doc.Config.VictoryMonument = JsonHelp.GetBool(root, "victoryMonument", false);
        doc.Config.VictorySupplyControl = JsonHelp.GetBool(root, "victorySupplyControl", false);
    }

    private static void ReadAreas(JsonElement root, ScenarioDoc doc)
    {
        JsonElement areas;
        if (!JsonHelp.TryProp(root, "areas", out areas) || areas.ValueKind != JsonValueKind.Array) return;

        foreach (JsonElement a in areas.EnumerateArray())
        {
            ScenarioArea area = default;
            area.Id = JsonHelp.GetInt(a, "id");
            area.MinX = JsonHelp.GetInt(a, "minX");
            area.MinY = JsonHelp.GetInt(a, "minY");
            area.MaxX = JsonHelp.GetInt(a, "maxX");
            area.MaxY = JsonHelp.GetInt(a, "maxY");
            doc.Scenario.Areas.Add(area);
        }
    }

    private static void ReadEntities(JsonElement root, GameData data, ScenarioDoc doc)
    {
        JsonElement entities;
        if (!JsonHelp.TryProp(root, "entities", out entities) || entities.ValueKind != JsonValueKind.Array) return;

        foreach (JsonElement e in entities.EnumerateArray())
        {
            string defId = JsonHelp.GetString(e, "def");
            int def = data.DefId(defId);
            if (def < 0) { doc.Errors.Add("scenario places unknown def '" + defId + "'"); continue; }

            PlacedEntity placed = default;
            placed.DefId = def;
            placed.Player = JsonHelp.GetInt(e, "player", 0);
            placed.HpPercent = SimMath.Clamp(JsonHelp.GetInt(e, "hpPct", 100), 1, 100);
            placed.Facing4 = (byte)(JsonHelp.GetInt(e, "facing4", 0) & 3);
            placed.Tag = JsonHelp.GetInt(e, "tag", 0);

            JsonElement tile;
            if (JsonHelp.TryProp(e, "tile", out tile) && tile.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement coord in tile.EnumerateArray())
                {
                    int value = 0;
                    if (coord.ValueKind == JsonValueKind.Number) coord.TryGetInt32(out value);
                    if (index == 0) placed.TileX = value;
                    else if (index == 1) placed.TileY = value;
                    index++;
                }
            }
            doc.Entities.Add(placed);
        }
    }

    private static void ReadTriggers(JsonElement root, GameData data, ScenarioDoc doc)
    {
        JsonElement groups;
        if (JsonHelp.TryProp(root, "effectGroups", out groups) && groups.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement g in groups.EnumerateArray())
            {
                List<EffectDef> list = new List<EffectDef>();
                if (g.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement fx in g.EnumerateArray()) AddEffect(list, fx, doc, data);
                doc.Scenario.EffectGroups.Add(list);
            }
        }

        JsonElement triggers;
        if (!JsonHelp.TryProp(root, "triggers", out triggers) || triggers.ValueKind != JsonValueKind.Array) return;

        foreach (JsonElement t in triggers.EnumerateArray())
        {
            TriggerDef def = new TriggerDef();
            def.Id = JsonHelp.GetInt(t, "id");
            def.StartEnabled = JsonHelp.GetBool(t, "enabled", true);
            def.Loop = JsonHelp.GetBool(t, "loop", false);

            JsonElement conditions;
            if (JsonHelp.TryProp(t, "conditions", out conditions) && conditions.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement c in conditions.EnumerateArray())
                {
                    ConditionKind kind;
                    string kindName = JsonHelp.GetString(c, "kind");
                    if (!System.Enum.TryParse<ConditionKind>(kindName, true, out kind))
                    {
                        doc.Errors.Add("trigger " + def.Id + " has unknown condition '" + kindName + "'");
                        continue;
                    }
                    ConditionDef cd = default;
                    cd.Kind = kind;
                    cd.P = ReadParams(c, data, TriggerSchema.Condition(kind), doc,
                                      "trigger " + def.Id + " condition '" + kindName + "'");
                    def.Conditions.Add(cd);
                }
            }

            JsonElement effects;
            if (JsonHelp.TryProp(t, "effects", out effects) && effects.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement fx in effects.EnumerateArray()) AddEffect(def.Effects, fx, doc, data);
            }

            doc.Scenario.Triggers.Add(def);
        }
    }

    private static void AddEffect(List<EffectDef> into, JsonElement fx, ScenarioDoc doc, GameData data)
    {
        EffectKind kind;
        string kindName = JsonHelp.GetString(fx, "kind");
        if (!System.Enum.TryParse<EffectKind>(kindName, true, out kind))
        {
            doc.Errors.Add("unknown effect '" + kindName + "'");
            return;
        }
        EffectDef def = default;
        def.Kind = kind;
        def.P = ReadParams(fx, data, TriggerSchema.Effect(kind), doc, "effect '" + kindName + "'");
        into.Add(def);
    }

    /// <summary>
    /// Parameters are four integers plus an optional point. Numeric payloads keep the tick path
    /// free of string matching and let the editor build its forms from a schema table.
    /// </summary>
    private static TriggerParam ReadParams(JsonElement e, GameData data, TriggerSpec spec,
                                           ScenarioDoc doc, string what)
    {
        TriggerParam p = default;
        p.A = ReadParam(e, "a", spec.A, data, doc, what);
        p.B = ReadParam(e, "b", spec.B, data, doc, what);
        p.C = ReadParam(e, "c", spec.C, data, doc, what);
        p.D = ReadParam(e, "d", spec.D, data, doc, what);

        JsonElement point;
        if (JsonHelp.TryProp(e, "point", out point) && point.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            int x = 0, y = 0;
            foreach (JsonElement coord in point.EnumerateArray())
            {
                int value = 0;
                if (coord.ValueKind == JsonValueKind.Number) coord.TryGetInt32(out value);
                if (index == 0) x = value; else if (index == 1) y = value;
                index++;
            }
            p.Point = FixVec2.TileCenter(x, y);
        }
        return p;
    }

    /// <summary>
    /// One parameter. Numbers are taken as-is; a STRING is resolved through the schema, so a
    /// hand-written mission can say <c>"a": "line_infantry_1"</c> instead of a def id nobody can
    /// predict (def ids come from an ordinal sort across every content file, so they move the
    /// moment anything is added). An unresolvable name is a load error, never a silent 0 —
    /// def 0 is a real unit, and spawning the wrong one is the sort of bug that survives review.
    /// </summary>
    private static int ReadParam(JsonElement e, string name, ParamSpec spec, GameData data,
                                 ScenarioDoc doc, string what)
    {
        JsonElement value;
        if (!JsonHelp.TryProp(e, name, out value)) return 0;

        if (value.ValueKind == JsonValueKind.Number)
        {
            int number;
            return value.TryGetInt32(out number) ? number : 0;
        }

        if (value.ValueKind != JsonValueKind.String) return 0;
        string text = value.GetString() ?? "";

        if (spec.Type == ParamType.DefId)
        {
            int defId = data.DefId(text);
            if (defId < 0) doc.Errors.Add(what + ": unknown def '" + text + "'");
            return defId;
        }

        if (spec.Type == ParamType.TechId)
        {
            int techId = data.TechIdOf(text);
            if (techId < 0) doc.Errors.Add(what + ": unknown tech '" + text + "'");
            return techId;
        }

        doc.Errors.Add(what + ": parameter '" + name + "' is a " + spec.Type + ", which is not addressable by name");
        return 0;
    }

    /// <summary>
    /// Attaches a scenario to a freshly constructed Sim and places its forces. Placement uses
    /// the SAME spawn path production uses, so a trigger-spawned unit is indistinguishable from
    /// one that walked out of a barracks (M9 pitfall 5).
    /// </summary>
    public static void ApplyTo(Sim sim, GameData data, ScenarioDoc doc)
    {
        SimState s = sim.State;
        s.Scenario = doc.Scenario;

        PaintTiles(s, doc);

        for (int i = 0; i < doc.Entities.Count; i++)
        {
            PlacedEntity placed = doc.Entities[i];
            if (!data.IsValidDef(placed.DefId)) continue;

            int owner = placed.Player;
            if (owner < 0 || owner >= s.Players.Length) owner = s.GaiaPlayerIndex;

            EntityDef def = data.Def(placed.DefId);
            EntityId id;

            // A scenario file is authored content and can name any tile it likes; clamp rather
            // than trust, because an off-map entity would index the tile arrays out of range.
            int tileX = SimMath.Clamp(placed.TileX, 0, s.Map.W - 1);
            int tileY = SimMath.Clamp(placed.TileY, 0, s.Map.H - 1);

            if (def.Kind == EntityKind.Building)
            {
                id = EntitySetup.SpawnBuilding(s, data, placed.DefId, owner, tileX, tileY, false, placed.Facing4);
            }
            else if (def.Kind == EntityKind.ResourceNode)
            {
                id = EntitySetup.SpawnNode(s, data, placed.DefId, tileX, tileY);
            }
            else
            {
                id = s.SpawnEntity(placed.DefId, owner, FixVec2.TileCenter(tileX, tileY));
                if (!id.IsNone)
                {
                    EntitySetup.InitializeUnit(s, data, s.Entities[id.Slot]!, def);
                    s.Players[owner].PopUsed += def.PopCost;
                }
            }

            if (id.IsNone) continue;

            Entity e = s.Entities[id.Slot]!;
            int max = EffStats.MaxHp(s, data, e);
            e.Hp = SimMath.Clamp(max * placed.HpPercent / 100, 1, max);

            if (placed.Tag != 0) s.Tags.Add(placed.Tag, id);
        }

        // Refresh vision so a scripted opening is not blind for its first four ticks.
        for (int p = 0; p < s.Config.PlayerCount; p++) VisionSystem.StampPlayer(s, data, p);
        s.Spatial.Rebuild(s);
    }

    /// <summary>
    /// Overwrites the generated map with the authored one. Runs BEFORE placement, because a
    /// building stamps its footprint into the grid and would be wiped by a later repaint.
    /// One MapVersion bump at the end invalidates every cached flow field exactly once.
    /// </summary>
    private static void PaintTiles(SimState s, ScenarioDoc doc)
    {
        ScenarioTiles? tiles = doc.Tiles;
        if (tiles == null) return;
        if (tiles.W != s.Map.W || tiles.H != s.Map.H) return;

        int count = s.Map.TileCount;
        if (tiles.Terrain.Length != count) return;

        for (int i = 0; i < count; i++) s.Map.Terrain[i] = tiles.Terrain[i];
        if (tiles.Flags.Length == count)
            for (int i = 0; i < count; i++) s.Map.Flags[i] = tiles.Flags[i];
        if (tiles.Elevation.Length == count)
            for (int i = 0; i < count; i++) s.Map.Elevation[i] = tiles.Elevation[i];

        s.Map.MapVersion++;
    }
}
