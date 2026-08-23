namespace Entrenched.Sim;

/// <summary>
/// Gas and smoke clouds (M4-T6). Clouds are STATIC: no wind drift. That was considered and
/// rejected in DESIGN 8.5 because hidden drift state is unreadable for the player and adds
/// nothing but determinism risk. The content toggle that renames gas to Incendiary is purely a
/// presentation concern — the sim id stays "gas".
/// </summary>
public static class CloudSystem
{
    public static void SpawnGas(SimState s, GameData d, FixVec2 pos, int ownerPlayer)
    {
        int defId = d.DefId("gas_cloud");
        if (defId < 0) return;

        EntityId id = s.SpawnEntity(defId, ownerPlayer, pos);
        if (id.IsNone) return;
        Entity e = s.Entities[id.Slot]!;
        e.Hp = 1;
        e.Gas = new GasState
        {
            Radius = SimConstants.GAS_CLOUD_RADIUS,
            TtlTicks = SimConstants.GAS_CLOUD_TTL_TICKS,
            IsSmoke = false,
            OwnerPlayer = ownerPlayer,
        };
        s.Events.Emit(SimEventKind.GasSpawn, pos, id.Slot, ownerPlayer, 0);
    }

    public static void SpawnSmoke(SimState s, GameData d, FixVec2 pos, int ownerPlayer)
    {
        int defId = d.DefId("smoke_cloud");
        if (defId < 0) return;

        EntityId id = s.SpawnEntity(defId, ownerPlayer, pos);
        if (id.IsNone) return;
        Entity e = s.Entities[id.Slot]!;
        e.Hp = 1;

        GasState g = new GasState
        {
            Radius = SimConstants.SMOKE_RADIUS,
            TtlTicks = SimConstants.SMOKE_TTL_TICKS,
            IsSmoke = true,
            OwnerPlayer = ownerPlayer,
        };

        // Stamp the smoke into the tile counters and remember exactly which tiles, so expiry
        // decrements the same set even if the map changed in between.
        MapGrid map = s.Map;
        int r = g.Radius.CeilToInt();
        Fix64 radiusSq = g.Radius * g.Radius;
        for (int y = pos.TileY - r; y <= pos.TileY + r; y++)
        {
            for (int x = pos.TileX - r; x <= pos.TileX + r; x++)
            {
                if (!map.InBounds(x, y)) continue;
                if (FixVec2.DistanceSquared(FixVec2.TileCenter(x, y), pos) > radiusSq) continue;
                int index = y * map.W + x;
                if (map.SmokeCount[index] < 255) map.SmokeCount[index]++;
                g.StampedTiles.Add(index);
            }
        }

        e.Gas = g;
        s.Events.Emit(SimEventKind.SmokeSpawn, pos, id.Slot, ownerPlayer, 0);
    }

    /// <summary>Ages every cloud and applies gas effects. Called by StatusSystem, in slot order.</summary>
    public static void Update(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            GasState? g = e.Gas;
            if (g == null) continue;
            if (e.PendingDestroy) continue;

            g.TtlTicks--;
            if (g.TtlTicks <= 0)
            {
                Unstamp(s, g);
                e.PendingDestroy = true;
                continue;
            }

            if (g.IsSmoke) continue;
            ApplyGas(s, d, e, g);
        }
    }

    private static void Unstamp(SimState s, GasState g)
    {
        MapGrid map = s.Map;
        for (int i = 0; i < g.StampedTiles.Count; i++)
        {
            int index = g.StampedTiles[i];
            if (index < 0 || index >= map.SmokeCount.Length) continue;
            if (map.SmokeCount[index] > 0) map.SmokeCount[index]--;
        }
        g.StampedTiles.Clear();
    }

    /// <summary>
    /// Gas pulses every 10 ticks. Masks turn a terror weapon into a managed nuisance — the
    /// historical arc, built into the tech tree (DESIGN 8.5). Clouds never stack: the per-unit
    /// LastGasTick guard means standing in two clouds is no worse than standing in one.
    /// </summary>
    private static void ApplyGas(SimState s, GameData d, Entity cloud, GasState g)
    {
        if (s.Tick % SimConstants.GAS_PULSE_PERIOD_TICKS != 0) return;

        Fix64 radiusSq = g.Radius * g.Radius;
        int r = g.Radius.CeilToInt();
        int cx = cloud.Pos.TileX, cy = cloud.Pos.TileY;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    EntityDef def = d.Def(t.DefId);
                    if (!def.IsPersonnel) continue;              // ignores buildings and vehicles
                    CombatState? c = t.Combat;
                    if (c == null) continue;
                    if (c.LastGasTick == s.Tick) continue;       // no stacking
                    if (FixVec2.DistanceSquared(t.Pos, cloud.Pos) > radiusSq) continue;

                    c.LastGasTick = s.Tick;
                    bool masked = s.Players[t.PlayerId].Mods.HasFlag(PlayerFlag.GasMasks);

                    if (masked)
                    {
                        Suppression.Add(s, d, t, SimConstants.SUPP_GAIN_GAS_PER_PULSE_MASKED, cloud.Pos);
                        if (s.Tick - c.LastGasDamageTick >= SimConstants.GAS_MASKED_DAMAGE_PERIOD_TICKS)
                        {
                            c.LastGasDamageTick = s.Tick;
                            ArmorIgnoringDamage(s, d, t, 1, cloud.PlayerId);
                        }
                    }
                    else
                    {
                        Suppression.Add(s, d, t, SimConstants.SUPP_GAIN_GAS_PER_PULSE, cloud.Pos);
                        c.LastGasDamageTick = s.Tick;
                        ArmorIgnoringDamage(s, d, t, 1, cloud.PlayerId);
                    }
                }
            }
        }
    }

    /// <summary>Gas bypasses armor entirely — that is what makes it terrifying before masks exist.</summary>
    private static void ArmorIgnoringDamage(SimState s, GameData d, Entity t, int amount, int attackerPlayer)
    {
        DamageCalc.ApplyDamage(s, d, t, amount, attackerPlayer);
    }
}
