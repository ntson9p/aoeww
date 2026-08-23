namespace Entrenched.Sim;

/// <summary>
/// The one place an entity gets its sub-states. Everything that creates an entity — production,
/// DebugSpawn, map generation, scenario placement, trigger effects — funnels through here, so
/// a unit spawned by a trigger is indistinguishable from one that walked out of a barracks.
/// </summary>
public static class EntitySetup
{
    public static void InitializeUnit(SimState s, GameData d, Entity e, EntityDef def)
    {
        e.Hp = EffStats.MaxHp(s, d, e);

        // Facing must never be zero after spawn: MG, pillbox and trench arcs depend on it.
        FixVec2 center = FixVec2.TileCenter(s.Map.W / 2, s.Map.H / 2);
        e.Facing = (center - e.Pos).NormalizedOr(FixVec2.UnitX);

        bool needsCombat = def.Weapon != null || def.IsPersonnel || def.Deploy != null;
        if (needsCombat && e.Combat == null) e.Combat = new CombatState();

        bool worker = (def.Flags & (DefFlag.CanGather | DefFlag.CanBuild | DefFlag.CanRepair)) != 0;
        if (worker && e.Econ == null) e.Econ = new EconState { CarryCap = def.CarryCap };

        if (def.Role == UnitRole.SupplyTruck && e.Trade == null) e.Trade = new TradeState();

        e.Stance = def.IsMilitary ? Stance.Aggressive : Stance.Defensive;
    }

    /// <summary>
    /// Creates a building. <paramref name="asFoundation"/> starts it at 1 HP with construction
    /// pending; false completes it immediately (map generation, scenario placement).
    /// </summary>
    public static EntityId SpawnBuilding(SimState s, GameData d, int defId, int playerIndex,
                                         int originX, int originY, bool asFoundation, byte facing4)
    {
        EntityDef def = d.Def(defId);
        if (def.Build == null) return EntityId.None;

        int w = def.Build.FootprintW;
        int h = def.Build.FootprintH;
        FixVec2 center = new FixVec2(Fix64.FromInt(originX) + Fix64.MulDiv(Fix64.FromInt(w), 1, 2),
                                     Fix64.FromInt(originY) + Fix64.MulDiv(Fix64.FromInt(h), 1, 2));

        EntityId id = s.SpawnEntity(defId, playerIndex, center);
        if (id.IsNone) return id;
        Entity b = s.Entities[id.Slot]!;

        BuildingState bs = new BuildingState
        {
            FootprintW = w,
            FootprintH = h,
            OriginX = originX,
            OriginY = originY,
            BuildTotalTicks = SimMath.Max(1, def.Build.BuildTicks),
            Complete = !asFoundation,
            BuildProgressTicks = asFoundation ? 0 : def.Build.BuildTicks,
        };
        b.Building = bs;

        bool blocking = (def.Flags & DefFlag.Blocking) != 0;
        s.Map.StampFootprint(originX, originY, w, h, id.Slot, blocking);

        if (def.Build.TrainDefIds.Count > 0 || def.Build.TechDefIds.Count > 0 || def.Role == UnitRole.Hq)
            b.Production = new ProductionState();

        if (def.Weapon != null || def.Role == UnitRole.Trench || def.Role == UnitRole.Crossing)
            b.Combat = new CombatState { Facing4 = facing4 };

        if (def.Role == UnitRole.RailJunction) b.Capture = new CaptureState();

        if (def.Node != null)
        {
            b.Node = new NodeState
            {
                Kind = def.Node.Kind,
                Resource = def.Node.Resource,
                Remaining = def.Node.Amount,
                Herdable = def.Node.Herdable,
            };
        }

        b.Facing = TrenchSystem.Facing4ToVec(facing4);

        if (asFoundation)
        {
            b.Hp = 1;
        }
        else
        {
            EconomySystem.Complete(s, d, b, bs);
        }
        return id;
    }

    /// <summary>Creates a neutral resource node (trees, ore, berries, oil, cattle, deer).</summary>
    public static EntityId SpawnNode(SimState s, GameData d, int defId, int tileX, int tileY)
    {
        EntityDef def = d.Def(defId);
        EntityId id = s.SpawnEntity(defId, s.GaiaPlayerIndex, FixVec2.TileCenter(tileX, tileY));
        if (id.IsNone) return id;

        Entity n = s.Entities[id.Slot]!;
        n.Hp = SimMath.Max(1, def.Hp);
        n.Facing = FixVec2.UnitX;
        n.Node = new NodeState
        {
            Kind = def.Node != null ? def.Node.Kind : ResourceNodeKind.None,
            Resource = def.Node != null ? def.Node.Resource : SimConstants.RES_FOOD,
            Remaining = def.Node != null ? def.Node.Amount : 0,
            Herdable = def.Node != null && def.Node.Herdable,
        };

        int index = tileY * s.Map.W + tileX;
        if (index >= 0 && index < s.Map.OccupantSlot.Length) s.Map.OccupantSlot[index] = id.Slot;

        if (n.Node.Kind == ResourceNodeKind.Tree)
            s.Map.SetFlags(tileX, tileY, (byte)(TileFlag.BlockedStatic | TileFlag.Forest), TileFlag.None);
        else if (n.Node.Kind == ResourceNodeKind.OreField)
            s.Map.SetFlags(tileX, tileY, TileFlag.NoBuild, TileFlag.None);
        // Oil seeps are TERRAIN, not entities: the Derrick is built on the seep tile and becomes
        // the gatherable node itself (DESIGN 4.1, "like an AoE2 gold mine with a building gate").

        return id;
    }
}
