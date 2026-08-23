namespace Entrenched.Sim;

/// <summary>
/// Death policy (M4-T7). Runs in ascending slot order, after every system that could have
/// dealt damage this tick.
///
/// Building destruction unstamps the footprint (which bumps MapVersion), enclosed buildings
/// kill their garrison and open works eject theirs, and dying units drop out of garrisons,
/// production queues and AI squads before their slot is recycled.
/// </summary>
public static class DeathSystem
{
    public static void Run(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (e.Hp <= 0) e.PendingDestroy = true;
            if (!e.PendingDestroy) continue;

            EntityDef def = d.Def(e.DefId);

            if (e.Projectile == null && e.Gas == null)
            {
                s.Events.Emit(SimEventKind.Death, e.Pos, e.Id.Slot, e.DefId, e.PlayerId);
                if (def.Kind == EntityKind.Building) s.Events.Emit(SimEventKind.BuildingFall, e.Pos, e.DefId, e.PlayerId, 0);
            }

            // Garrison policy: enclosed buildings kill their occupants (AoE2); open works eject.
            if (e.Garrison != null)
            {
                if (e.Garrison.Enclosed) TrenchSystem.KillGarrison(s, d, e);
                else TrenchSystem.EjectAll(s, d, e);
            }

            // Leave whatever we were inside.
            if (!e.GarrisonedIn.IsNone)
            {
                Entity holder;
                if (s.TryGet(e.GarrisonedIn, out holder) && holder.Garrison != null)
                {
                    for (int i = 0; i < holder.Garrison.Occupants.Count; i++)
                    {
                        if (holder.Garrison.Occupants[i] == e.Id) { holder.Garrison.Occupants.RemoveAt(i); break; }
                    }
                }
                e.GarrisonedIn = EntityId.None;
            }

            // Footprint / tile bookkeeping.
            if (def.Kind == EntityKind.Building && e.Building != null)
            {
                bool blocking = (def.Flags & DefFlag.Blocking) != 0;
                s.Map.UnstampFootprint(e.Building.OriginX, e.Building.OriginY,
                                       e.Building.FootprintW, e.Building.FootprintH, blocking);
                if (def.Role == UnitRole.Trench || def.Role == UnitRole.Crossing)
                    s.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.None, (byte)(TileFlag.TrenchLine | TileFlag.Crossing));
                if (def.Role == UnitRole.Wire)
                    s.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.None, TileFlag.Wire);
            }
            else if (def.Kind == EntityKind.ResourceNode)
            {
                // A felled tree stops blocking; a spent mine simply disappears.
                if (def.Node != null && def.Node.Kind == ResourceNodeKind.Tree)
                    s.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.None, (byte)(TileFlag.BlockedStatic | TileFlag.Forest));
                int index = e.Pos.TileY * s.Map.W + e.Pos.TileX;
                if (index >= 0 && index < s.Map.OccupantSlot.Length && s.Map.OccupantSlot[index] == slot)
                {
                    s.Map.OccupantSlot[index] = -1;
                    s.Map.MapVersion++;
                }
            }

            // Population and tallies.
            if (def.Kind == EntityKind.Unit && e.PlayerId >= 0 && e.PlayerId < s.Players.Length)
            {
                Player p = s.Players[e.PlayerId];
                p.PopUsed -= def.PopCost;
                if (p.PopUsed < 0) p.PopUsed = 0;
                p.UnitsLost++;
            }
            if (def.Kind == EntityKind.Building && (def.Flags & DefFlag.ProvidesPop) != 0
                && e.Building != null && e.Building.Complete
                && e.PlayerId >= 0 && e.PlayerId < s.Players.Length)
            {
                Player p = s.Players[e.PlayerId];
                p.PopProvided -= def.Build != null ? def.Build.PopProvided : 0;
                if (p.PopProvided < 0) p.PopProvided = 0;
            }

            DropReferences(s, e.Id);
            s.DestroyEntity(slot);
        }
    }

    /// <summary>
    /// Clears every stored reference to a dying entity. Commands hold EntityIds and resolve
    /// late, so they need no cleanup — but path requests, AI squads and scenario tags do.
    /// </summary>
    private static void DropReferences(SimState s, EntityId id)
    {
        for (int i = s.PathQueue.Count - 1; i >= 0; i--)
            if (s.PathQueue[i].Requester == id) s.PathQueue.RemoveAt(i);

        for (int a = 0; a < s.AiStates.Length; a++)
        {
            AiPlayerState ai = s.AiStates[a];
            if (ai == null) continue;
            if (ai.Scout == id) ai.Scout = EntityId.None;
            for (int q = 0; q < ai.Squads.Count; q++)
            {
                System.Collections.Generic.List<EntityId> members = ai.Squads[q].Members;
                for (int m = members.Count - 1; m >= 0; m--)
                    if (members[m] == id) members.RemoveAt(m);
            }
        }

        for (int t = 0; t < s.Tags.Entities.Count; t++)
        {
            System.Collections.Generic.List<EntityId> list = s.Tags.Entities[t];
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] == id) list.RemoveAt(i);
        }
    }
}
