using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// THE FOG FIREWALL (M7-T1).
///
/// The only way an AI manager may learn anything about an enemy. Every query here filters
/// through the owning player's own vision bitset, and remembered information decays exactly
/// like a human's would. "Just read enemy stock to tune difficulty" is the most tempting
/// violation in this codebase — it is never allowed, at any difficulty. Only Marshal cheats,
/// and only on income, and the UI says so.
/// </summary>
public static class Perception
{
    /// <summary>Enemy entities standing on tiles this player can currently see. Ascending slot order.</summary>
    public static void VisibleEnemies(SimState s, GameData d, int playerIndex, List<int> outSlots)
    {
        outSlots.Clear();
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;
            if (!s.IsEnemy(playerIndex, e.PlayerId)) continue;
            if (!VisionSystem.IsEntityVisibleTo(s, e, playerIndex)) continue;
            outSlots.Add(slot);
        }
    }

    /// <summary>Own entities, ascending slot order. Full information — it is our own army.</summary>
    public static void OwnEntities(SimState s, int playerIndex, List<int> outSlots)
    {
        outSlots.Clear();
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.PlayerId != playerIndex) continue;
            if (e.Projectile != null || e.Gas != null) continue;
            outSlots.Add(slot);
        }
    }

    /// <summary>
    /// Refreshes memory from what is visible right now, and forgets what has gone stale:
    /// a remembered building whose tile is now visible and empty is gone; anything unrefreshed
    /// for three sim-minutes is forgotten.
    /// </summary>
    public static void UpdateMemory(SimState s, GameData d, AiPlayerState ai)
    {
        int playerIndex = ai.PlayerId;
        MapGrid map = s.Map;

        // Forget stale entries, and entries we can see are no longer there.
        for (int i = ai.KnownEnemyBuildings.Count - 1; i >= 0; i--)
        {
            AiMemoryEntry m = ai.KnownEnemyBuildings[i];
            if (s.Tick - m.LastSeenTick > SimConstants.AI_MEMORY_TTL_TICKS)
            {
                ai.KnownEnemyBuildings.RemoveAt(i);
                continue;
            }
            if (!s.Players[playerIndex].IsVisible(m.Tile)) continue;
            int slot = map.OccupantSlot[m.Tile];
            if (slot < 0 || s.Entities[slot] == null) ai.KnownEnemyBuildings.RemoveAt(i);
        }

        // Decay last-seen army counts.
        for (int i = ai.SeenEnemyTicks.Count - 1; i >= 0; i--)
        {
            if (s.Tick - ai.SeenEnemyTicks[i] <= SimConstants.AI_MEMORY_TTL_TICKS) continue;
            ai.SeenEnemyDefIds.RemoveAt(i);
            ai.SeenEnemyCounts.RemoveAt(i);
            ai.SeenEnemyTicks.RemoveAt(i);
        }

        // Decay the threat map by 10% per second.
        if (s.Tick % SimConstants.SIM_TPS == 0)
            for (int i = 0; i < ai.ThreatMap.Length; i++) ai.ThreatMap[i] = ai.ThreatMap[i] * 9 / 10;

        List<int> seen = s.Scratch.Slots;
        VisibleEnemies(s, d, playerIndex, seen);

        for (int i = 0; i < seen.Count; i++)
        {
            Entity e = s.Entities[seen[i]]!;
            EntityDef def = d.Def(e.DefId);
            int tile = e.Pos.TileY * map.W + e.Pos.TileX;

            if (def.Kind == EntityKind.Building)
            {
                RememberBuilding(ai, def.DefId, tile, s.Tick, e.PlayerId);
            }
            else if (def.Kind == EntityKind.Unit)
            {
                RememberUnit(ai, e.DefId, s.Tick);
                AddThreat(ai, s.Map, e.Pos, SimMath.Max(1, def.VsValue / 10));
            }
        }
    }

    private static void RememberBuilding(AiPlayerState ai, int defId, int tile, int tick, int owner)
    {
        for (int i = 0; i < ai.KnownEnemyBuildings.Count; i++)
        {
            if (ai.KnownEnemyBuildings[i].Tile != tile) continue;
            AiMemoryEntry updated = ai.KnownEnemyBuildings[i];
            updated.DefId = defId;
            updated.LastSeenTick = tick;
            updated.OwnerPlayer = owner;
            ai.KnownEnemyBuildings[i] = updated;
            return;
        }
        AiMemoryEntry m = default;
        m.DefId = defId;
        m.Tile = tile;
        m.LastSeenTick = tick;
        m.OwnerPlayer = owner;
        ai.KnownEnemyBuildings.Add(m);
    }

    private static void RememberUnit(AiPlayerState ai, int defId, int tick)
    {
        for (int i = 0; i < ai.SeenEnemyDefIds.Count; i++)
        {
            if (ai.SeenEnemyDefIds[i] != defId) continue;
            if (ai.SeenEnemyTicks[i] == tick) { ai.SeenEnemyCounts[i]++; return; }
            ai.SeenEnemyCounts[i] = 1;
            ai.SeenEnemyTicks[i] = tick;
            return;
        }
        ai.SeenEnemyDefIds.Add(defId);
        ai.SeenEnemyCounts.Add(1);
        ai.SeenEnemyTicks.Add(tick);
    }

    public static void AddThreat(AiPlayerState ai, MapGrid map, FixVec2 pos, int amount)
    {
        if (ai.ThreatMap.Length == 0) return;
        int cx = pos.TileX / SimConstants.AI_THREAT_CELL;
        int cy = pos.TileY / SimConstants.AI_THREAT_CELL;
        if (cx < 0 || cy < 0 || cx >= ai.ThreatW || cy >= ai.ThreatH) return;
        ai.ThreatMap[cy * ai.ThreatW + cx] += amount;
    }

    public static int ThreatAt(AiPlayerState ai, FixVec2 pos)
    {
        if (ai.ThreatMap.Length == 0) return 0;
        int cx = pos.TileX / SimConstants.AI_THREAT_CELL;
        int cy = pos.TileY / SimConstants.AI_THREAT_CELL;
        if (cx < 0 || cy < 0 || cx >= ai.ThreatW || cy >= ai.ThreatH) return 0;
        return ai.ThreatMap[cy * ai.ThreatW + cx];
    }

    /// <summary>Total remembered enemy army value (VS), decayed. Never reads unseen state.</summary>
    public static int RememberedEnemyValue(SimState s, GameData d, AiPlayerState ai)
    {
        int total = 0;
        for (int i = 0; i < ai.SeenEnemyDefIds.Count; i++)
        {
            int defId = ai.SeenEnemyDefIds[i];
            if (!d.IsValidDef(defId)) continue;
            total += d.Def(defId).VsValue * ai.SeenEnemyCounts[i];
        }
        return total;
    }
}
