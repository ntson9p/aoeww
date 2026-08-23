using System.Collections.Generic;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The editor's document: a <see cref="ScenarioDoc"/> plus undo/redo (M9-T2).
///
/// Undo is SNAPSHOT-based — each step stores the document as scenario JSON and undo reloads it.
/// The obvious alternative, an inverse operation per edit, needs a correct inverse for every
/// tool forever, and a single wrong one corrupts a mission silently. Snapshots cost a few
/// kilobytes a step (terrain is run-length encoded, and painted terrain is nothing but runs)
/// and they exercise the save path on every single edit, so a file the editor cannot reload is
/// caught immediately instead of at save time.
///
/// Nothing here touches a live Sim: Playtest always builds a fresh one from the document
/// (M9 pitfall 3).
/// </summary>
public sealed class EditorDoc
{
    public const int MaxUndoSteps = 100;

    public ScenarioDoc Doc;
    public readonly GameData Data;

    /// <summary>Set when a snapshot failed to reload — surfaced in the status bar, never swallowed.</summary>
    public string LastError = "";

    public bool Dirty;

    private readonly List<string> _undo = new();
    private readonly List<string> _redo = new();
    private string _lastKey = "";

    public EditorDoc(GameData data, ScenarioDoc doc)
    {
        Data = data;
        Doc = doc;
    }

    public int UndoDepth => _undo.Count;
    public int RedoDepth => _redo.Count;

    // ------------------------------------------------------------------ history ---

    /// <summary>
    /// Call ONCE per user-visible action, before mutating. A brush stroke is one action, not one
    /// per painted tile, or a drag across a map would blow the whole history in a second.
    /// </summary>
    /// <param name="coalesceKey">
    /// Consecutive edits sharing a key collapse into ONE undo step. Dragging a spin box emits a
    /// value change per pixel; without this, one nudge of a trigger parameter would consume the
    /// entire hundred-step history and bury the edit the author actually wants to undo.
    /// </param>
    public void BeginEdit(string coalesceKey = "")
    {
        if (coalesceKey.Length > 0 && coalesceKey == _lastKey)
        {
            Dirty = true;
            return;
        }

        _undo.Add(ScenarioWriter.Write(Doc, Data));
        if (_undo.Count > MaxUndoSteps) _undo.RemoveAt(0);
        _redo.Clear();
        _lastKey = coalesceKey;
        Dirty = true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        string current = ScenarioWriter.Write(Doc, Data);
        string previous = _undo[_undo.Count - 1];
        _undo.RemoveAt(_undo.Count - 1);
        if (!Restore(previous)) return false;
        _redo.Add(current);
        _lastKey = "";
        Dirty = true;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        string current = ScenarioWriter.Write(Doc, Data);
        string next = _redo[_redo.Count - 1];
        _redo.RemoveAt(_redo.Count - 1);
        if (!Restore(next)) return false;
        _undo.Add(current);
        _lastKey = "";
        Dirty = true;
        return true;
    }

    private bool Restore(string json)
    {
        ScenarioDoc restored = ScenarioLoader.Load(json, Data);
        if (!restored.Ok)
        {
            LastError = "undo failed: " + (restored.Errors.Count > 0 ? restored.Errors[0] : "unknown");
            return false;
        }
        Doc = restored;
        LastError = "";
        return true;
    }

    // ----------------------------------------------------------------- creation ---

    public static EditorDoc NewBlank(GameData data, int size, int playerCount)
    {
        ScenarioDoc doc = new ScenarioDoc();
        doc.Id = "untitled";
        doc.Config.MapWidth = size;
        doc.Config.MapHeight = size;
        doc.Config.MapScriptId = -1;      // painted maps and generators are mutually exclusive
        doc.Config.IsScenario = true;
        doc.Config.Seed = 1;
        doc.Config.VictoryConquest = true;
        doc.Config.VictoryMonument = false;
        doc.Config.VictorySupplyControl = false;

        doc.Config.Players = new PlayerSetup[playerCount];
        for (int i = 0; i < playerCount; i++)
        {
            PlayerSetup p = default;
            p.FactionId = data.Factions.Length > 0 ? i % data.Factions.Length : -1;
            p.Team = i;
            p.ColorIndex = i;
            p.IsAi = i != 0;
            p.AiDifficulty = AiDifficulty.Captain;
            doc.Config.Players[i] = p;
        }

        doc.Tiles = new ScenarioTiles(size, size);
        return new EditorDoc(data, doc);
    }

    // -------------------------------------------------------------- map painting ---

    public bool InBounds(int x, int y)
        => x >= 0 && y >= 0 && x < Doc.Config.MapWidth && y < Doc.Config.MapHeight;

    private ScenarioTiles Tiles
    {
        get
        {
            if (Doc.Tiles == null) Doc.Tiles = new ScenarioTiles(Doc.Config.MapWidth, Doc.Config.MapHeight);
            return Doc.Tiles;
        }
    }

    public byte TerrainAt(int x, int y) => InBounds(x, y) ? Tiles.Terrain[y * Doc.Config.MapWidth + x] : (byte)0;
    public byte FlagsAt(int x, int y) => InBounds(x, y) ? Tiles.Flags[y * Doc.Config.MapWidth + x] : (byte)0;
    public sbyte ElevationAt(int x, int y) => InBounds(x, y) ? Tiles.Elevation[y * Doc.Config.MapWidth + x] : (sbyte)0;

    public void PaintTerrain(int cx, int cy, int brush, TerrainType terrain)
    {
        ScenarioTiles tiles = Tiles;
        ForBrush(cx, cy, brush, (x, y) => tiles.Terrain[y * Doc.Config.MapWidth + x] = (byte)terrain);
    }

    public void PaintFlag(int cx, int cy, int brush, byte flag, bool add)
    {
        ScenarioTiles tiles = Tiles;
        int w = Doc.Config.MapWidth;
        ForBrush(cx, cy, brush, (x, y) =>
        {
            int i = y * w + x;
            if (add) tiles.Flags[i] |= flag;
            else tiles.Flags[i] &= (byte)~flag;
        });
    }

    public void PaintElevation(int cx, int cy, int brush, int delta)
    {
        ScenarioTiles tiles = Tiles;
        int w = Doc.Config.MapWidth;
        ForBrush(cx, cy, brush, (x, y) =>
        {
            int i = y * w + x;
            int value = tiles.Elevation[i] + delta;
            if (value < -8) value = -8;
            if (value > 8) value = 8;
            tiles.Elevation[i] = (sbyte)value;
        });
    }

    /// <summary>Square brush, sizes 1-8, clipped to the map (plan M9-T2).</summary>
    private void ForBrush(int cx, int cy, int brush, System.Action<int, int> action)
    {
        if (brush < 1) brush = 1;
        if (brush > 8) brush = 8;
        int half = brush / 2;
        for (int y = cy - half; y <= cy - half + brush - 1; y++)
        {
            for (int x = cx - half; x <= cx - half + brush - 1; x++)
            {
                if (!InBounds(x, y)) continue;
                action(x, y);
            }
        }
    }

    // ------------------------------------------------------------------ entities ---

    public void Place(int defId, int player, int x, int y, byte facing4)
    {
        if (!Data.IsValidDef(defId) || !InBounds(x, y)) return;

        PlacedEntity placed = default;
        placed.DefId = defId;
        placed.Player = player;
        placed.TileX = x;
        placed.TileY = y;
        placed.HpPercent = 100;
        placed.Facing4 = facing4;
        Doc.Entities.Add(placed);
    }

    /// <summary>Index of the last entity placed on a tile, or -1. Last wins: it is the one on top.</summary>
    public int EntityAt(int x, int y)
    {
        for (int i = Doc.Entities.Count - 1; i >= 0; i--)
            if (Doc.Entities[i].TileX == x && Doc.Entities[i].TileY == y) return i;
        return -1;
    }

    public void RemoveEntity(int index)
    {
        if (index < 0 || index >= Doc.Entities.Count) return;
        Doc.Entities.RemoveAt(index);
    }

    // --------------------------------------------------------------------- areas ---

    public int NextAreaId()
    {
        int max = 0;
        for (int i = 0; i < Doc.Scenario.Areas.Count; i++)
            if (Doc.Scenario.Areas[i].Id > max) max = Doc.Scenario.Areas[i].Id;
        return max + 1;
    }

    public int AddArea(int minX, int minY, int maxX, int maxY)
    {
        // A drag can start or end off the map; an area outside it would silently never contain
        // anything, which is the hardest kind of broken trigger to spot.
        int w = Doc.Config.MapWidth - 1, h = Doc.Config.MapHeight - 1;
        ScenarioArea area = default;
        area.Id = NextAreaId();
        area.MinX = Clamp(System.Math.Min(minX, maxX), 0, w);
        area.MinY = Clamp(System.Math.Min(minY, maxY), 0, h);
        area.MaxX = Clamp(System.Math.Max(minX, maxX), 0, w);
        area.MaxY = Clamp(System.Math.Max(minY, maxY), 0, h);
        Doc.Scenario.Areas.Add(area);
        return area.Id;
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);

    public void RemoveArea(int index)
    {
        if (index < 0 || index >= Doc.Scenario.Areas.Count) return;
        Doc.Scenario.Areas.RemoveAt(index);
    }

    // ------------------------------------------------------------------ triggers ---

    public int NextTriggerId()
    {
        int max = 0;
        for (int i = 0; i < Doc.Scenario.Triggers.Count; i++)
            if (Doc.Scenario.Triggers[i].Id > max) max = Doc.Scenario.Triggers[i].Id;
        return max + 1;
    }

    public TriggerDef AddTrigger()
    {
        TriggerDef trigger = new TriggerDef();
        trigger.Id = NextTriggerId();
        trigger.StartEnabled = true;
        Doc.Scenario.Triggers.Add(trigger);
        return trigger;
    }

    public void RemoveTrigger(int index)
    {
        if (index < 0 || index >= Doc.Scenario.Triggers.Count) return;
        Doc.Scenario.Triggers.RemoveAt(index);
    }

    // ---------------------------------------------------------------- validation ---

    /// <summary>
    /// Author-facing problems, not load errors: things that will make the mission behave oddly
    /// rather than fail to parse. Shown in the editor's status panel, never blocking a save —
    /// half-finished work must always be savable.
    /// </summary>
    public List<string> Validate()
    {
        List<string> problems = new List<string>();
        ScenarioDoc doc = Doc;

        if (doc.Config.Players.Length < 2) problems.Add("fewer than two players");
        if (doc.Entities.Count == 0) problems.Add("no entities placed");

        bool[] hasEntities = new bool[doc.Config.Players.Length];
        for (int i = 0; i < doc.Entities.Count; i++)
        {
            int player = doc.Entities[i].Player;
            if (player >= 0 && player < hasEntities.Length) hasEntities[player] = true;
        }
        for (int p = 0; p < hasEntities.Length; p++)
            if (!hasEntities[p]) problems.Add("player " + p + " starts with nothing");

        for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
        {
            TriggerDef trigger = doc.Scenario.Triggers[t];
            if (trigger.Conditions.Count == 0)
                problems.Add("trigger " + trigger.Id + " has no conditions (it fires on tick 0)");
            if (trigger.Effects.Count == 0)
                problems.Add("trigger " + trigger.Id + " has no effects");

            for (int c = 0; c < trigger.Conditions.Count; c++)
                CheckParams(problems, "trigger " + trigger.Id,
                            TriggerSchema.Condition(trigger.Conditions[c].Kind), trigger.Conditions[c].P);
            for (int e = 0; e < trigger.Effects.Count; e++)
                CheckParams(problems, "trigger " + trigger.Id,
                            TriggerSchema.Effect(trigger.Effects[e].Kind), trigger.Effects[e].P);
        }

        bool anyVictory = doc.Config.VictoryConquest || doc.Config.VictoryMonument || doc.Config.VictorySupplyControl;
        if (!anyVictory && !HasVictoryEffect(doc))
            problems.Add("no victory condition and no Victory/Defeat effect — the mission cannot end");

        return problems;
    }

    private static bool HasVictoryEffect(ScenarioDoc doc)
    {
        for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
            for (int e = 0; e < doc.Scenario.Triggers[t].Effects.Count; e++)
            {
                EffectKind kind = doc.Scenario.Triggers[t].Effects[e].Kind;
                if (kind == EffectKind.Victory || kind == EffectKind.Defeat || kind == EffectKind.EndMatchToSlide)
                    return true;
            }
        return false;
    }

    /// <summary>Cross-checks the ids a trigger parameter names against what the document contains.</summary>
    private void CheckParams(List<string> problems, string what, TriggerSpec spec, TriggerParam p)
    {
        if (spec.Unsupported) problems.Add(what + " uses '" + spec.Name + "', which the runtime does not implement");
        CheckParam(problems, what, spec.A, p.A);
        CheckParam(problems, what, spec.B, p.B);
        CheckParam(problems, what, spec.C, p.C);
        CheckParam(problems, what, spec.D, p.D);
    }

    private void CheckParam(List<string> problems, string what, ParamSpec spec, int value)
    {
        switch (spec.Type)
        {
            case ParamType.AreaId:
                if (Doc.Scenario.AreaIndex(value) < 0) problems.Add(what + " names missing area " + value);
                break;
            case ParamType.TriggerId:
                if (Doc.Scenario.TriggerIndex(value) < 0) problems.Add(what + " names missing trigger " + value);
                break;
            case ParamType.Tag:
                if (value != 0 && !HasTag(value)) problems.Add(what + " names tag " + value + ", which nothing carries");
                break;
            case ParamType.PlayerId:
                if (value >= Doc.Config.Players.Length) problems.Add(what + " names player " + value + ", which does not exist");
                break;
            case ParamType.DefId:
                if (value >= 0 && !Data.IsValidDef(value)) problems.Add(what + " names an unknown def");
                break;
            case ParamType.TechId:
                if (value < 0 || value >= Data.TechCount) problems.Add(what + " names an unknown tech");
                break;
            case ParamType.EffectGroupId:
                if (value < 0 || value >= Doc.Scenario.EffectGroups.Count)
                    problems.Add(what + " names missing effect group " + value);
                break;
        }
    }

    private bool HasTag(int tag)
    {
        for (int i = 0; i < Doc.Entities.Count; i++)
            if (Doc.Entities[i].Tag == tag) return true;

        // A tag can also be created at runtime by a SpawnUnits effect.
        for (int t = 0; t < Doc.Scenario.Triggers.Count; t++)
            for (int e = 0; e < Doc.Scenario.Triggers[t].Effects.Count; e++)
            {
                EffectDef fx = Doc.Scenario.Triggers[t].Effects[e];
                if (fx.Kind == EffectKind.SpawnUnits && fx.P.D == tag) return true;
            }
        return false;
    }
}
