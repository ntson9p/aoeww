using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// All loaded content, immutable after <see cref="DataLoader"/> finishes.
///
/// Def ids are assigned by ORDINAL SORT of the string ids across every content file, so the
/// mapping is reproducible on any machine. <see cref="DataChecksum"/> covers every numeric
/// field and participates in the multiplayer handshake and the replay header: mismatched
/// mods can never silently desync.
/// </summary>
public sealed class GameData
{
    /// <summary>Sorted by <see cref="EntityDef.Id"/> (ordinal). Index == DefId.</summary>
    public EntityDef[] Defs = System.Array.Empty<EntityDef>();

    /// <summary>Sorted by id (ordinal). Index == TechId.</summary>
    public TechDef[] Techs = System.Array.Empty<TechDef>();

    /// <summary>Sorted by id (ordinal). Index == FactionId.</summary>
    public FactionDef[] Factions = System.Array.Empty<FactionDef>();

    /// <summary>Sorted by id (ordinal). Index == ScriptId.</summary>
    public MapScriptDef[] MapScripts = System.Array.Empty<MapScriptDef>();

    public ulong DataChecksum;

    public int DefCount => Defs.Length;
    public int TechCount => Techs.Length;

    // --- precomputed convenience lists (built once at load; never mutated) ------

    /// <summary>Def ids of every building, ascending.</summary>
    public int[] BuildingDefIds = System.Array.Empty<int>();

    /// <summary>Def ids of every trainable unit, ascending.</summary>
    public int[] UnitDefIds = System.Array.Empty<int>();

    /// <summary>Def id per <see cref="UnitRole"/> for singleton roles, or -1. Used by systems that need "the HQ def".</summary>
    public int[] RoleDefId = System.Array.Empty<int>();

    public EntityDef Def(int defId) => Defs[defId];

    public bool IsValidDef(int defId) => defId >= 0 && defId < Defs.Length;

    /// <summary>Load-time / editor helper. Binary search over the ordinal-sorted id array.</summary>
    public int DefId(string id)
    {
        int lo = 0, hi = Defs.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int c = string.CompareOrdinal(Defs[mid].Id, id);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    public int TechIdOf(string id)
    {
        int lo = 0, hi = Techs.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int c = string.CompareOrdinal(Techs[mid].Id, id);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    public int FactionIdOf(string id)
    {
        for (int i = 0; i < Factions.Length; i++)
            if (string.Equals(Factions[i].Id, id, System.StringComparison.Ordinal)) return i;
        return -1;
    }

    public int MapScriptIdOf(string id)
    {
        for (int i = 0; i < MapScripts.Length; i++)
            if (string.Equals(MapScripts[i].Id, id, System.StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Def id registered for a singleton role (HQ, Billets, Farm, ...), or -1.</summary>
    public int DefForRole(UnitRole role)
    {
        int i = (int)role;
        if (RoleDefId.Length == 0 || i < 0 || i >= RoleDefId.Length) return -1;
        return RoleDefId[i];
    }

    internal void BuildIndices()
    {
        List<int> buildings = new();
        List<int> units = new();
        RoleDefId = new int[64];
        for (int i = 0; i < RoleDefId.Length; i++) RoleDefId[i] = -1;

        for (int i = 0; i < Defs.Length; i++)
        {
            EntityDef d = Defs[i];
            if (d.Kind == EntityKind.Building) buildings.Add(i);
            else if (d.Kind == EntityKind.Unit) units.Add(i);

            int r = (int)d.Role;
            if (r > 0 && r < RoleDefId.Length && RoleDefId[r] < 0) RoleDefId[r] = i;
        }
        BuildingDefIds = buildings.ToArray();
        UnitDefIds = units.ToArray();
    }
}

/// <summary>Outcome of a data load. Errors are collected, never thrown mid-parse.</summary>
public sealed class DataLoadResult
{
    public GameData? Data;
    public List<string> Errors = new();
    public List<string> Warnings = new();
    public bool Ok => Errors.Count == 0 && Data != null;
}
