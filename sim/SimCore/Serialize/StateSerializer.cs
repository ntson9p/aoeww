using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Entrenched.Sim;

/// <summary>
/// One code path for saves AND for hashing (M2-T6).
///
/// Field order below is the format. Evolution is append-only: a new field goes at the END of
/// its owner's block and bumps <see cref="SimInfo.StateVersion"/>. Pre-1.0 the reader rejects
/// older versions outright — there are no migrations.
///
/// If a field is not written here, it is not hashed, which means it can silently diverge in
/// multiplayer. When you add state, you extend this file in the same commit. No exceptions.
/// </summary>
public static class StateSerializer
{
    public const uint MAGIC = 0x31535745; // "EWS1" little-endian

    // =============================================================== WRITE ===

    public static void Write(SimState s, GameData data, Stream stream)
    {
        using (BinaryWriter w = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            w.Write(MAGIC);
            w.Write(SimInfo.StateVersion);
            w.Write(data.DataChecksum);

            w.Write(s.Tick);
            w.Write(s.Rng.State);
            w.Write(s.Rng.Inc);
            w.Write(s.NextSpawnId);

            WriteConfig(w, s.Config);
            WriteMap(w, s.Map);

            w.Write(s.Players.Length);
            for (int i = 0; i < s.Players.Length; i++) WritePlayer(w, s.Players[i]);

            w.Write(s.Entities.Count);
            for (int slot = 0; slot < s.Entities.Count; slot++)
            {
                Entity? e = s.Entities[slot];
                if (e == null) { w.Write((byte)0); continue; }
                w.Write((byte)1);
                WriteEntity(w, e);
            }

            w.Write(s.FreeSlots.Count);
            for (int i = 0; i < s.FreeSlots.Count; i++) w.Write(s.FreeSlots[i]);

            WritePathQueue(w, s.PathQueue);
            WriteFlowCache(w, s.FlowCache);
            WriteMarket(w, s.Market);
            WriteVictory(w, s.Victory);

            w.Write(s.AiStates.Length);
            for (int i = 0; i < s.AiStates.Length; i++) WriteAi(w, s.AiStates[i]);

            w.Write(s.Stats.Count);
            for (int i = 0; i < s.Stats.Count; i++)
            {
                StatSample x = s.Stats[i];
                w.Write(x.Tick); w.Write(x.PlayerId); w.Write(x.PopUsed);
                w.Write(x.ArmyValue); w.Write(x.EcoWorkers); w.Write(x.TotalResources);
            }

            WriteTags(w, s.Tags);

            w.Write(s.Triggers.Count);
            for (int i = 0; i < s.Triggers.Count; i++)
            {
                TriggerRuntime t = s.Triggers[i];
                w.Write(t.TriggerId); w.Write(t.Enabled); w.Write(t.Fired);
                w.Write(t.Armed); w.Write(t.LastFiredTick);
            }

            w.Write(s.Countdowns.Count);
            for (int i = 0; i < s.Countdowns.Count; i++)
            {
                ScenarioCountdown c = s.Countdowns[i];
                w.Write(c.Id); w.Write(c.TicksLeft); w.Write(c.Expired); w.Write(c.LabelKey);
            }
        }
    }

    private static void WriteVec(BinaryWriter w, FixVec2 v) { w.Write(v.X.Raw); w.Write(v.Y.Raw); }
    private static void WriteId(BinaryWriter w, EntityId id) { w.Write(id.Slot); w.Write(id.Spawn); }

    private static void WriteIntArray(BinaryWriter w, int[] a)
    {
        w.Write(a.Length);
        for (int i = 0; i < a.Length; i++) w.Write(a[i]);
    }

    private static void WriteFixArray(BinaryWriter w, Fix64[] a)
    {
        w.Write(a.Length);
        for (int i = 0; i < a.Length; i++) w.Write(a[i].Raw);
    }

    private static void WriteBoolArray(BinaryWriter w, bool[] a)
    {
        w.Write(a.Length);
        for (int i = 0; i < a.Length; i++) w.Write(a[i]);
    }

    private static void WriteConfig(BinaryWriter w, MatchConfig c)
    {
        w.Write(c.MapWidth);
        w.Write(c.MapHeight);
        w.Write(c.Seed);
        w.Write(c.MapScriptId);
        w.Write(c.Players.Length);
        for (int i = 0; i < c.Players.Length; i++)
        {
            PlayerSetup p = c.Players[i];
            w.Write(p.FactionId); w.Write(p.Team); w.Write(p.StartPosIndex);
            w.Write(p.IsAi); w.Write((byte)p.AiDifficulty); w.Write(p.ColorIndex);
        }
        w.Write(c.PopCap);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(c.StartingStock[i]);
        w.Write(c.StartingPhase);
        w.Write(c.VictoryConquest);
        w.Write(c.VictoryMonument);
        w.Write(c.VictorySupplyControl);
        w.Write(c.RevealMap);
        w.Write(c.DevCheats);
        w.Write(c.IsScenario);
        w.Write(c.ScenarioChecksum);
    }

    private static void WriteMap(BinaryWriter w, MapGrid m)
    {
        w.Write(m.W);
        w.Write(m.H);
        w.Write(m.MapVersion);
        int n = m.W * m.H;
        for (int i = 0; i < n; i++) w.Write(m.Terrain[i]);
        for (int i = 0; i < n; i++) w.Write(m.Flags[i]);
        for (int i = 0; i < n; i++) w.Write(m.Elevation[i]);
        for (int i = 0; i < n; i++) w.Write(m.OccupantSlot[i]);
        for (int i = 0; i < n; i++) w.Write(m.SmokeCount[i]);
    }

    private static void WritePlayer(BinaryWriter w, Player p)
    {
        w.Write(p.Index);
        w.Write(p.FactionId);
        w.Write(p.Team);
        w.Write(p.Alive);
        w.Write(p.Resigned);
        w.Write(p.Dropped);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(p.Stock[i]);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(p.Trickle[i].Raw);
        w.Write(p.PopUsed);
        w.Write(p.PopCap);
        w.Write(p.PopProvided);
        w.Write(p.Phase);
        w.Write(p.AdvancingPhase);

        w.Write(p.Visible.Length);
        for (int i = 0; i < p.Visible.Length; i++) w.Write(p.Visible[i]);
        for (int i = 0; i < p.Explored.Length; i++) w.Write(p.Explored[i]);

        WriteIntArray(w, p.Mods.StatDelta);
        WriteFixArray(w, p.Mods.RateMul);
        WriteBoolArray(w, p.Mods.Flags);
        WriteBoolArray(w, p.Mods.TechDone);
        WriteBoolArray(w, p.Mods.TechLocked);
        WriteBoolArray(w, p.Mods.DefAllowed);
        WriteIntArray(w, p.Mods.TechPhaseDelta);

        w.Write(p.IsAi);
        w.Write((byte)p.AiDifficulty);
        w.Write((byte)p.AiMode);

        w.Write(p.JunctionsHeld);
        w.Write(p.HqCount);
        w.Write(p.MilitaryProductionCount);
        w.Write(p.MilitaryUnitCount);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(p.TotalGathered[i]);
        w.Write(p.UnitsLost);
        w.Write(p.UnitsKilled);
    }

    private static void WriteEntity(BinaryWriter w, Entity e)
    {
        WriteId(w, e.Id);
        w.Write(e.PlayerId);
        w.Write(e.DefId);
        WriteVec(w, e.Pos);
        WriteVec(w, e.Facing);
        w.Write(e.Hp);
        w.Write((byte)e.Stance);
        w.Write(e.SpawnTick);
        w.Write(e.PendingDestroy);
        WriteId(w, e.GarrisonedIn);

        // Sub-states, each with a presence byte, in a fixed order.
        w.Write((byte)(e.Move != null ? 1 : 0));
        if (e.Move != null)
        {
            MoveState m = e.Move;
            w.Write(m.Waypoints.Count);
            for (int i = 0; i < m.Waypoints.Count; i++) WriteVec(w, m.Waypoints[i]);
            w.Write(m.WaypointIdx);
            WriteVec(w, m.FinalGoal);
            w.Write((byte)m.Kind);
            w.Write(m.PathMapVersion);
            w.Write(m.StuckTicks);
            w.Write(m.RepathCooldown);
            w.Write(m.RepathAttempts);
            w.Write(m.StuckReferenceDist.Raw);
            WriteId(w, m.FollowTarget);
            WriteVec(w, m.FormationOffset);
            w.Write(m.FlowFieldId);
            w.Write(m.UseFlow);
            w.Write(m.GroupSpeedCap.Raw);
            w.Write(m.WaitingForPath);
            w.Write(m.MovedThisTick);
            WriteVec(w, m.PatrolAnchor);
            w.Write(m.PatrolReturning);
            WriteVec(w, m.LeashAnchor);
        }

        w.Write((byte)(e.Combat != null ? 1 : 0));
        if (e.Combat != null)
        {
            CombatState c = e.Combat;
            WriteId(w, c.Target);
            WriteVec(w, c.GroundTarget);
            w.Write(c.HasGroundTarget);
            w.Write(c.TargetIsManual);
            w.Write(c.WindupLeft);
            w.Write(c.CooldownLeft);
            w.Write((byte)c.AmmoMode);
            w.Write(c.Suppression);
            w.Write((byte)c.SuppState);
            WriteVec(w, c.LastSuppressorPos);
            w.Write(c.LastSuppressedTick);
            w.Write((byte)c.DigState);
            w.Write(c.DigProgress);
            w.Write((byte)c.DeployState);
            w.Write(c.DeployProgress);
            w.Write(c.ChargeTicksLeft);
            w.Write(c.ChargeCooldown);
            w.Write(c.LastGasTick);
            w.Write(c.LastGasDamageTick);
            w.Write(c.Facing4);
            w.Write(c.FacingChangeProgress);
            w.Write(c.CaptureCandidate);
            w.Write(c.CaptureProgress);
        }

        w.Write((byte)(e.Garrison != null ? 1 : 0));
        if (e.Garrison != null)
        {
            GarrisonState g = e.Garrison;
            w.Write(g.Occupants.Count);
            for (int i = 0; i < g.Occupants.Count; i++) WriteId(w, g.Occupants[i]);
            w.Write(g.Capacity);
            w.Write(g.Enclosed);
            WriteVec(w, g.EjectPoint);
            w.Write(g.HasEjectPoint);
        }

        w.Write((byte)(e.Projectile != null ? 1 : 0));
        if (e.Projectile != null)
        {
            ProjectileState p = e.Projectile;
            WriteVec(w, p.Vel);
            WriteVec(w, p.AimPoint);
            WriteId(w, p.IntendedTarget);
            WriteId(w, p.Shooter);
            w.Write((byte)p.Kind);
            for (int i = 0; i < ArmorClasses.Count; i++) w.Write(p.Attack[i]);
            w.Write(p.ElevationAtFire);
            w.Write(p.LifetimeTicks);
            w.Write(p.WillMiss);
        }

        w.Write((byte)(e.Gas != null ? 1 : 0));
        if (e.Gas != null)
        {
            GasState g = e.Gas;
            w.Write(g.Radius.Raw);
            w.Write(g.TtlTicks);
            w.Write(g.IsSmoke);
            w.Write(g.OwnerPlayer);
            w.Write(g.StampedTiles.Count);
            for (int i = 0; i < g.StampedTiles.Count; i++) w.Write(g.StampedTiles[i]);
        }

        w.Write((byte)(e.Econ != null ? 1 : 0));
        if (e.Econ != null)
        {
            EconState c = e.Econ;
            w.Write((byte)c.GatherKind);
            WriteId(w, c.TargetNode);
            w.Write(c.Carried.Raw);
            w.Write(c.CarryCap);
            WriteId(w, c.DropOff);
            WriteId(w, c.WorkTarget);
            w.Write(c.Repairing);
            w.Write(c.CarriedResource);
            w.Write(c.IdleTicks);
            w.Write(c.WireCutProgress);
            w.Write(c.WireCutTile);
        }

        w.Write((byte)(e.Building != null ? 1 : 0));
        if (e.Building != null)
        {
            BuildingState b = e.Building;
            w.Write(b.BuildProgressTicks);
            w.Write(b.BuildTotalTicks);
            w.Write(b.Complete);
            w.Write(b.FootprintW);
            w.Write(b.FootprintH);
            w.Write(b.OriginX);
            w.Write(b.OriginY);
            w.Write(b.BuildersThisTick);
            w.Write(b.BuildAccumulator.Raw);
            for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(b.PaidCost[i]);
            w.Write(b.TrenchLineId);
        }

        w.Write((byte)(e.Production != null ? 1 : 0));
        if (e.Production != null)
        {
            ProductionState p = e.Production;
            w.Write(p.Queue.Count);
            for (int i = 0; i < p.Queue.Count; i++) w.Write(p.Queue[i]);
            w.Write(p.ProgressTicks);
            WriteVec(w, p.Rally);
            w.Write(p.HasRally);
            WriteId(w, p.RallyTarget);
            w.Write(p.HousedWaiting);
        }

        w.Write((byte)(e.Node != null ? 1 : 0));
        if (e.Node != null)
        {
            NodeState n = e.Node;
            w.Write((byte)n.Kind);
            w.Write(n.Resource);
            w.Write(n.Remaining);
            w.Write(n.AutoReseed);
            w.Write(n.Herdable);
            w.Write(n.WorkerCount);
        }

        w.Write((byte)(e.Capture != null ? 1 : 0));
        if (e.Capture != null)
        {
            CaptureState c = e.Capture;
            w.Write(c.OwnerCandidate);
            w.Write(c.Progress);
            w.Write(c.Contested);
            w.Write(c.TrickleAccumulator.Raw);
        }

        w.Write((byte)(e.Trade != null ? 1 : 0));
        if (e.Trade != null)
        {
            TradeState t = e.Trade;
            WriteId(w, t.HomeExchange);
            WriteId(w, t.RemoteExchange);
            w.Write(t.Outbound);
            w.Write(t.RouteDistanceTiles.Raw);
        }
    }

    private static void WritePathQueue(BinaryWriter w, List<PathRequest> q)
    {
        w.Write(q.Count);
        for (int i = 0; i < q.Count; i++)
        {
            PathRequest p = q[i];
            WriteId(w, p.Requester);
            w.Write(p.StartX); w.Write(p.StartY);
            w.Write(p.GoalX); w.Write(p.GoalY);
            w.Write((byte)p.Domain);
            w.Write((byte)p.Kind);
            WriteVec(w, p.FinalGoal);
            w.Write(p.IssuedTick);
        }
    }

    private static void WriteFlowCache(BinaryWriter w, FlowFieldCache c)
    {
        w.Write(c.NextId);
        w.Write(c.Fields.Count);
        for (int i = 0; i < c.Fields.Count; i++)
        {
            FlowField f = c.Fields[i];
            w.Write(f.Id);
            w.Write(f.GoalKey);
            w.Write(f.GoalTile);
            w.Write((byte)f.Domain);
            w.Write(f.BuiltMapVersion);
            w.Write(f.LastUsedTick);
            w.Write(f.Built);
            w.Write(f.Integration.Length);
            for (int k = 0; k < f.Integration.Length; k++) w.Write(f.Integration[k]);
            for (int k = 0; k < f.Dir.Length; k++) w.Write(f.Dir[k]);
        }
        w.Write(c.BuildQueue.Count);
        for (int i = 0; i < c.BuildQueue.Count; i++)
        {
            w.Write(c.BuildQueue[i]);
            w.Write(c.BuildQueueGoalTile[i]);
            w.Write(c.BuildQueueDomain[i]);
        }
    }

    private static void WriteMarket(BinaryWriter w, MarketState m)
    {
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(m.Price[i]);
    }

    private static void WriteVictory(BinaryWriter w, VictoryState v)
    {
        w.Write(v.Decided);
        w.Write(v.WinningTeam);
        w.Write((byte)v.Kind);
        WriteIntArray(w, v.MonumentCountdown);
        WriteIntArray(w, v.SupplyCountdown);
        w.Write(v.DefeatedPlayers.Count);
        for (int i = 0; i < v.DefeatedPlayers.Count; i++) w.Write(v.DefeatedPlayers[i]);
    }

    private static void WriteAi(BinaryWriter w, AiPlayerState a)
    {
        w.Write(a.PlayerId);
        w.Write(a.Active);
        w.Write(a.OpeningIndex);
        w.Write(a.OpeningExhausted);
        w.Write((byte)a.Strategy);
        w.Write(a.StrategyHoldThinks);
        WriteIntArray(w, a.StrategyScore);
        WriteIntArray(w, a.DesiredWorkers);

        w.Write(a.Squads.Count);
        for (int i = 0; i < a.Squads.Count; i++)
        {
            AiSquad sq = a.Squads[i];
            w.Write(sq.Id);
            w.Write(sq.Members.Count);
            for (int k = 0; k < sq.Members.Count; k++) WriteId(w, sq.Members[k]);
            w.Write((byte)sq.State);
            WriteVec(w, sq.Objective);
            WriteVec(w, sq.StagingPoint);
            w.Write(sq.IsRaid);
            WriteVec(w, sq.LastIssuedObjective);
            w.Write(sq.HasIssuedOrder);
            w.Write(sq.LastOrderTick);
        }
        w.Write(a.NextSquadId);
        w.Write(a.LastAttackTick);

        w.Write(a.DesiredDefIds.Count);
        for (int i = 0; i < a.DesiredDefIds.Count; i++) { w.Write(a.DesiredDefIds[i]); w.Write(a.DesiredCounts[i]); }

        w.Write(a.KnownEnemyBuildings.Count);
        for (int i = 0; i < a.KnownEnemyBuildings.Count; i++)
        {
            AiMemoryEntry m = a.KnownEnemyBuildings[i];
            w.Write(m.DefId); w.Write(m.Tile); w.Write(m.LastSeenTick); w.Write(m.OwnerPlayer);
        }

        w.Write(a.SeenEnemyDefIds.Count);
        for (int i = 0; i < a.SeenEnemyDefIds.Count; i++)
        {
            w.Write(a.SeenEnemyDefIds[i]); w.Write(a.SeenEnemyCounts[i]); w.Write(a.SeenEnemyTicks[i]);
        }

        w.Write(a.ThreatW);
        w.Write(a.ThreatH);
        WriteIntArray(w, a.ThreatMap);

        WriteId(w, a.Scout);
        w.Write(a.ScoutWaypointIndex);
        w.Write(a.ScoutWaypoints.Count);
        for (int i = 0; i < a.ScoutWaypoints.Count; i++) WriteVec(w, a.ScoutWaypoints[i]);

        w.Write(a.StagingPoints.Count);
        for (int i = 0; i < a.StagingPoints.Count; i++) WriteVec(w, a.StagingPoints[i]);

        w.Write(a.MicroActionsThisSecond);
        w.Write(a.LastThinkTick);
    }

    private static void WriteTags(BinaryWriter w, TagMap t)
    {
        w.Write(t.TagIds.Count);
        for (int i = 0; i < t.TagIds.Count; i++)
        {
            w.Write(t.TagIds[i]);
            List<EntityId> list = t.Entities[i];
            w.Write(list.Count);
            for (int k = 0; k < list.Count; k++) WriteId(w, list[k]);
        }
    }

    // ================================================================ READ ===

    public static SimState? Read(Stream stream, GameData data, out string error)
    {
        error = "";
        try
        {
            using (BinaryReader r = new BinaryReader(stream, Encoding.UTF8, true))
            {
                uint magic = r.ReadUInt32();
                if (magic != MAGIC) { error = "not an Entrenched save (bad magic)"; return null; }
                int version = r.ReadInt32();
                if (version != SimInfo.StateVersion)
                {
                    error = "save state version " + version + " does not match this build (" + SimInfo.StateVersion + ")";
                    return null;
                }
                ulong checksum = r.ReadUInt64();
                if (checksum != data.DataChecksum)
                {
                    error = "save was made with different game data (checksum mismatch)";
                    return null;
                }

                SimState s = new SimState();
                s.Tick = r.ReadInt32();
                SimRng rng = default;
                rng.State = r.ReadUInt64();
                rng.Inc = r.ReadUInt64();
                s.Rng = rng;
                s.NextSpawnId = r.ReadInt32();

                s.Config = ReadConfig(r);
                s.Map = ReadMap(r);

                int playerCount = r.ReadInt32();
                s.Players = new Player[playerCount];
                for (int i = 0; i < playerCount; i++) s.Players[i] = ReadPlayer(r, data);

                int slotCount = r.ReadInt32();
                s.Entities = new List<Entity?>(slotCount);
                for (int slot = 0; slot < slotCount; slot++)
                {
                    byte present = r.ReadByte();
                    if (present == 0) { s.Entities.Add(null); continue; }
                    s.Entities.Add(ReadEntity(r));
                }

                int freeCount = r.ReadInt32();
                s.FreeSlots = new List<int>(freeCount);
                for (int i = 0; i < freeCount; i++) s.FreeSlots.Add(r.ReadInt32());

                s.PathQueue = ReadPathQueue(r);
                s.FlowCache = ReadFlowCache(r);
                s.Market = ReadMarket(r);
                s.Victory = ReadVictory(r);

                int aiCount = r.ReadInt32();
                s.AiStates = new AiPlayerState[aiCount];
                for (int i = 0; i < aiCount; i++) s.AiStates[i] = ReadAi(r);

                int statCount = r.ReadInt32();
                s.Stats = new List<StatSample>(statCount);
                for (int i = 0; i < statCount; i++)
                {
                    StatSample x = default;
                    x.Tick = r.ReadInt32(); x.PlayerId = r.ReadInt32(); x.PopUsed = r.ReadInt32();
                    x.ArmyValue = r.ReadInt32(); x.EcoWorkers = r.ReadInt32(); x.TotalResources = r.ReadInt32();
                    s.Stats.Add(x);
                }

                s.Tags = ReadTags(r);

                int trigCount = r.ReadInt32();
                s.Triggers = new List<TriggerRuntime>(trigCount);
                for (int i = 0; i < trigCount; i++)
                {
                    TriggerRuntime t = default;
                    t.TriggerId = r.ReadInt32(); t.Enabled = r.ReadBoolean(); t.Fired = r.ReadBoolean();
                    t.Armed = r.ReadBoolean(); t.LastFiredTick = r.ReadInt32();
                    s.Triggers.Add(t);
                }

                int cdCount = r.ReadInt32();
                s.Countdowns = new List<ScenarioCountdown>(cdCount);
                for (int i = 0; i < cdCount; i++)
                {
                    ScenarioCountdown c = default;
                    c.Id = r.ReadInt32(); c.TicksLeft = r.ReadInt32();
                    c.Expired = r.ReadBoolean(); c.LabelKey = r.ReadInt32();
                    s.Countdowns.Add(c);
                }

                return s;
            }
        }
        catch (EndOfStreamException)
        {
            error = "save is truncated";
            return null;
        }
        catch (IOException ex)
        {
            error = "IO error reading save: " + ex.Message;
            return null;
        }
    }

    private static FixVec2 ReadVec(BinaryReader r)
    {
        long x = r.ReadInt64();
        long y = r.ReadInt64();
        return new FixVec2(Fix64.FromRaw(x), Fix64.FromRaw(y));
    }

    private static EntityId ReadId(BinaryReader r)
    {
        int slot = r.ReadInt32();
        int spawn = r.ReadInt32();
        return new EntityId(slot, spawn);
    }

    private static int[] ReadIntArray(BinaryReader r)
    {
        int n = r.ReadInt32();
        int[] a = new int[n];
        for (int i = 0; i < n; i++) a[i] = r.ReadInt32();
        return a;
    }

    private static Fix64[] ReadFixArray(BinaryReader r)
    {
        int n = r.ReadInt32();
        Fix64[] a = new Fix64[n];
        for (int i = 0; i < n; i++) a[i] = Fix64.FromRaw(r.ReadInt64());
        return a;
    }

    private static bool[] ReadBoolArray(BinaryReader r)
    {
        int n = r.ReadInt32();
        bool[] a = new bool[n];
        for (int i = 0; i < n; i++) a[i] = r.ReadBoolean();
        return a;
    }

    private static MatchConfig ReadConfig(BinaryReader r)
    {
        MatchConfig c = new MatchConfig();
        c.MapWidth = r.ReadInt32();
        c.MapHeight = r.ReadInt32();
        c.Seed = r.ReadUInt64();
        c.MapScriptId = r.ReadInt32();
        int n = r.ReadInt32();
        c.Players = new PlayerSetup[n];
        for (int i = 0; i < n; i++)
        {
            PlayerSetup p = default;
            p.FactionId = r.ReadInt32(); p.Team = r.ReadInt32(); p.StartPosIndex = r.ReadInt32();
            p.IsAi = r.ReadBoolean(); p.AiDifficulty = (AiDifficulty)r.ReadByte(); p.ColorIndex = r.ReadInt32();
            c.Players[i] = p;
        }
        c.PopCap = r.ReadInt32();
        c.StartingStock = new int[SimConstants.RES_COUNT];
        for (int i = 0; i < SimConstants.RES_COUNT; i++) c.StartingStock[i] = r.ReadInt32();
        c.StartingPhase = r.ReadInt32();
        c.VictoryConquest = r.ReadBoolean();
        c.VictoryMonument = r.ReadBoolean();
        c.VictorySupplyControl = r.ReadBoolean();
        c.RevealMap = r.ReadBoolean();
        c.DevCheats = r.ReadBoolean();
        c.IsScenario = r.ReadBoolean();
        c.ScenarioChecksum = r.ReadUInt64();
        return c;
    }

    private static MapGrid ReadMap(BinaryReader r)
    {
        int w = r.ReadInt32();
        int h = r.ReadInt32();
        MapGrid m = new MapGrid(w, h);
        m.MapVersion = r.ReadInt32();
        int n = w * h;
        for (int i = 0; i < n; i++) m.Terrain[i] = r.ReadByte();
        for (int i = 0; i < n; i++) m.Flags[i] = r.ReadByte();
        for (int i = 0; i < n; i++) m.Elevation[i] = r.ReadSByte();
        for (int i = 0; i < n; i++) m.OccupantSlot[i] = r.ReadInt32();
        for (int i = 0; i < n; i++) m.SmokeCount[i] = r.ReadByte();
        return m;
    }

    private static Player ReadPlayer(BinaryReader r, GameData data)
    {
        Player p = new Player();
        p.Index = r.ReadInt32();
        p.FactionId = r.ReadInt32();
        p.Team = r.ReadInt32();
        p.Alive = r.ReadBoolean();
        p.Resigned = r.ReadBoolean();
        p.Dropped = r.ReadBoolean();
        for (int i = 0; i < SimConstants.RES_COUNT; i++) p.Stock[i] = r.ReadInt32();
        for (int i = 0; i < SimConstants.RES_COUNT; i++) p.Trickle[i] = Fix64.FromRaw(r.ReadInt64());
        p.PopUsed = r.ReadInt32();
        p.PopCap = r.ReadInt32();
        p.PopProvided = r.ReadInt32();
        p.Phase = r.ReadInt32();
        p.AdvancingPhase = r.ReadBoolean();

        int words = r.ReadInt32();
        p.Visible = new ulong[words];
        p.Explored = new ulong[words];
        for (int i = 0; i < words; i++) p.Visible[i] = r.ReadUInt64();
        for (int i = 0; i < words; i++) p.Explored[i] = r.ReadUInt64();

        p.Mods = new PlayerModifiers(data.DefCount, data.TechCount);
        p.Mods.StatDelta = ReadIntArray(r);
        p.Mods.RateMul = ReadFixArray(r);
        p.Mods.Flags = ReadBoolArray(r);
        p.Mods.TechDone = ReadBoolArray(r);
        p.Mods.TechLocked = ReadBoolArray(r);
        p.Mods.DefAllowed = ReadBoolArray(r);
        p.Mods.TechPhaseDelta = ReadIntArray(r);

        p.IsAi = r.ReadBoolean();
        p.AiDifficulty = (AiDifficulty)r.ReadByte();
        p.AiMode = (AiMode)r.ReadByte();

        p.JunctionsHeld = r.ReadInt32();
        p.HqCount = r.ReadInt32();
        p.MilitaryProductionCount = r.ReadInt32();
        p.MilitaryUnitCount = r.ReadInt32();
        for (int i = 0; i < SimConstants.RES_COUNT; i++) p.TotalGathered[i] = r.ReadInt32();
        p.UnitsLost = r.ReadInt32();
        p.UnitsKilled = r.ReadInt32();
        return p;
    }

    private static Entity ReadEntity(BinaryReader r)
    {
        Entity e = new Entity();
        e.Id = ReadId(r);
        e.PlayerId = r.ReadInt32();
        e.DefId = r.ReadInt32();
        e.Pos = ReadVec(r);
        e.Facing = ReadVec(r);
        e.Hp = r.ReadInt32();
        e.Stance = (Stance)r.ReadByte();
        e.SpawnTick = r.ReadInt32();
        e.PendingDestroy = r.ReadBoolean();
        e.GarrisonedIn = ReadId(r);

        if (r.ReadByte() != 0)
        {
            MoveState m = new MoveState();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) m.Waypoints.Add(ReadVec(r));
            m.WaypointIdx = r.ReadInt32();
            m.FinalGoal = ReadVec(r);
            m.Kind = (MoveKind)r.ReadByte();
            m.PathMapVersion = r.ReadInt32();
            m.StuckTicks = r.ReadInt32();
            m.RepathCooldown = r.ReadInt32();
            m.RepathAttempts = r.ReadInt32();
            m.StuckReferenceDist = Fix64.FromRaw(r.ReadInt64());
            m.FollowTarget = ReadId(r);
            m.FormationOffset = ReadVec(r);
            m.FlowFieldId = r.ReadInt32();
            m.UseFlow = r.ReadBoolean();
            m.GroupSpeedCap = Fix64.FromRaw(r.ReadInt64());
            m.WaitingForPath = r.ReadBoolean();
            m.MovedThisTick = r.ReadBoolean();
            m.PatrolAnchor = ReadVec(r);
            m.PatrolReturning = r.ReadBoolean();
            m.LeashAnchor = ReadVec(r);
            e.Move = m;
        }

        if (r.ReadByte() != 0)
        {
            CombatState c = new CombatState();
            c.Target = ReadId(r);
            c.GroundTarget = ReadVec(r);
            c.HasGroundTarget = r.ReadBoolean();
            c.TargetIsManual = r.ReadBoolean();
            c.WindupLeft = r.ReadInt32();
            c.CooldownLeft = r.ReadInt32();
            c.AmmoMode = (AmmoMode)r.ReadByte();
            c.Suppression = r.ReadInt32();
            c.SuppState = (SuppressionState)r.ReadByte();
            c.LastSuppressorPos = ReadVec(r);
            c.LastSuppressedTick = r.ReadInt32();
            c.DigState = (DigState)r.ReadByte();
            c.DigProgress = r.ReadInt32();
            c.DeployState = (DeployState)r.ReadByte();
            c.DeployProgress = r.ReadInt32();
            c.ChargeTicksLeft = r.ReadInt32();
            c.ChargeCooldown = r.ReadInt32();
            c.LastGasTick = r.ReadInt32();
            c.LastGasDamageTick = r.ReadInt32();
            c.Facing4 = r.ReadByte();
            c.FacingChangeProgress = r.ReadInt32();
            c.CaptureCandidate = r.ReadInt32();
            c.CaptureProgress = r.ReadInt32();
            e.Combat = c;
        }

        if (r.ReadByte() != 0)
        {
            GarrisonState g = new GarrisonState();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) g.Occupants.Add(ReadId(r));
            g.Capacity = r.ReadInt32();
            g.Enclosed = r.ReadBoolean();
            g.EjectPoint = ReadVec(r);
            g.HasEjectPoint = r.ReadBoolean();
            e.Garrison = g;
        }

        if (r.ReadByte() != 0)
        {
            ProjectileState p = new ProjectileState();
            p.Vel = ReadVec(r);
            p.AimPoint = ReadVec(r);
            p.IntendedTarget = ReadId(r);
            p.Shooter = ReadId(r);
            p.Kind = (ProjectileKind)r.ReadByte();
            for (int i = 0; i < ArmorClasses.Count; i++) p.Attack[i] = r.ReadInt32();
            p.ElevationAtFire = r.ReadInt32();
            p.LifetimeTicks = r.ReadInt32();
            p.WillMiss = r.ReadBoolean();
            e.Projectile = p;
        }

        if (r.ReadByte() != 0)
        {
            GasState g = new GasState();
            g.Radius = Fix64.FromRaw(r.ReadInt64());
            g.TtlTicks = r.ReadInt32();
            g.IsSmoke = r.ReadBoolean();
            g.OwnerPlayer = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) g.StampedTiles.Add(r.ReadInt32());
            e.Gas = g;
        }

        if (r.ReadByte() != 0)
        {
            EconState c = new EconState();
            c.GatherKind = (GatherKind)r.ReadByte();
            c.TargetNode = ReadId(r);
            c.Carried = Fix64.FromRaw(r.ReadInt64());
            c.CarryCap = r.ReadInt32();
            c.DropOff = ReadId(r);
            c.WorkTarget = ReadId(r);
            c.Repairing = r.ReadBoolean();
            c.CarriedResource = r.ReadInt32();
            c.IdleTicks = r.ReadInt32();
            c.WireCutProgress = r.ReadInt32();
            c.WireCutTile = r.ReadInt32();
            e.Econ = c;
        }

        if (r.ReadByte() != 0)
        {
            BuildingState b = new BuildingState();
            b.BuildProgressTicks = r.ReadInt32();
            b.BuildTotalTicks = r.ReadInt32();
            b.Complete = r.ReadBoolean();
            b.FootprintW = r.ReadInt32();
            b.FootprintH = r.ReadInt32();
            b.OriginX = r.ReadInt32();
            b.OriginY = r.ReadInt32();
            b.BuildersThisTick = r.ReadInt32();
            b.BuildAccumulator = Fix64.FromRaw(r.ReadInt64());
            for (int i = 0; i < SimConstants.RES_COUNT; i++) b.PaidCost[i] = r.ReadInt32();
            b.TrenchLineId = r.ReadInt32();
            e.Building = b;
        }

        if (r.ReadByte() != 0)
        {
            ProductionState p = new ProductionState();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) p.Queue.Add(r.ReadInt32());
            p.ProgressTicks = r.ReadInt32();
            p.Rally = ReadVec(r);
            p.HasRally = r.ReadBoolean();
            p.RallyTarget = ReadId(r);
            p.HousedWaiting = r.ReadBoolean();
            e.Production = p;
        }

        if (r.ReadByte() != 0)
        {
            NodeState n = new NodeState();
            n.Kind = (ResourceNodeKind)r.ReadByte();
            n.Resource = r.ReadInt32();
            n.Remaining = r.ReadInt32();
            n.AutoReseed = r.ReadBoolean();
            n.Herdable = r.ReadBoolean();
            n.WorkerCount = r.ReadInt32();
            e.Node = n;
        }

        if (r.ReadByte() != 0)
        {
            CaptureState c = new CaptureState();
            c.OwnerCandidate = r.ReadInt32();
            c.Progress = r.ReadInt32();
            c.Contested = r.ReadBoolean();
            c.TrickleAccumulator = Fix64.FromRaw(r.ReadInt64());
            e.Capture = c;
        }

        if (r.ReadByte() != 0)
        {
            TradeState t = new TradeState();
            t.HomeExchange = ReadId(r);
            t.RemoteExchange = ReadId(r);
            t.Outbound = r.ReadBoolean();
            t.RouteDistanceTiles = Fix64.FromRaw(r.ReadInt64());
            e.Trade = t;
        }

        return e;
    }

    private static List<PathRequest> ReadPathQueue(BinaryReader r)
    {
        int n = r.ReadInt32();
        List<PathRequest> q = new List<PathRequest>(n);
        for (int i = 0; i < n; i++)
        {
            PathRequest p = default;
            p.Requester = ReadId(r);
            p.StartX = r.ReadInt32(); p.StartY = r.ReadInt32();
            p.GoalX = r.ReadInt32(); p.GoalY = r.ReadInt32();
            p.Domain = (MoveDomain)r.ReadByte();
            p.Kind = (MoveKind)r.ReadByte();
            p.FinalGoal = ReadVec(r);
            p.IssuedTick = r.ReadInt32();
            q.Add(p);
        }
        return q;
    }

    private static FlowFieldCache ReadFlowCache(BinaryReader r)
    {
        FlowFieldCache c = new FlowFieldCache();
        c.NextId = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            FlowField f = new FlowField();
            f.Id = r.ReadInt32();
            f.GoalKey = r.ReadInt64();
            f.GoalTile = r.ReadInt32();
            f.Domain = (MoveDomain)r.ReadByte();
            f.BuiltMapVersion = r.ReadInt32();
            f.LastUsedTick = r.ReadInt32();
            f.Built = r.ReadBoolean();
            int len = r.ReadInt32();
            f.Allocate(len);
            for (int k = 0; k < len; k++) f.Integration[k] = r.ReadUInt16();
            for (int k = 0; k < len; k++) f.Dir[k] = r.ReadByte();
            c.Fields.Add(f);
        }
        int qn = r.ReadInt32();
        for (int i = 0; i < qn; i++)
        {
            c.BuildQueue.Add(r.ReadInt64());
            c.BuildQueueGoalTile.Add(r.ReadInt32());
            c.BuildQueueDomain.Add(r.ReadByte());
        }
        return c;
    }

    private static MarketState ReadMarket(BinaryReader r)
    {
        MarketState m = new MarketState();
        for (int i = 0; i < SimConstants.RES_COUNT; i++) m.Price[i] = r.ReadInt32();
        return m;
    }

    private static VictoryState ReadVictory(BinaryReader r)
    {
        VictoryState v = new VictoryState();
        v.Decided = r.ReadBoolean();
        v.WinningTeam = r.ReadInt32();
        v.Kind = (VictoryKind)r.ReadByte();
        v.MonumentCountdown = ReadIntArray(r);
        v.SupplyCountdown = ReadIntArray(r);
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) v.DefeatedPlayers.Add(r.ReadInt32());
        return v;
    }

    private static AiPlayerState ReadAi(BinaryReader r)
    {
        AiPlayerState a = new AiPlayerState();
        a.PlayerId = r.ReadInt32();
        a.Active = r.ReadBoolean();
        a.OpeningIndex = r.ReadInt32();
        a.OpeningExhausted = r.ReadBoolean();
        a.Strategy = (AiPosture)r.ReadByte();
        a.StrategyHoldThinks = r.ReadInt32();
        a.StrategyScore = ReadIntArray(r);
        a.DesiredWorkers = ReadIntArray(r);

        int squads = r.ReadInt32();
        for (int i = 0; i < squads; i++)
        {
            AiSquad sq = new AiSquad();
            sq.Id = r.ReadInt32();
            int mn = r.ReadInt32();
            for (int k = 0; k < mn; k++) sq.Members.Add(ReadId(r));
            sq.State = (SquadState)r.ReadByte();
            sq.Objective = ReadVec(r);
            sq.StagingPoint = ReadVec(r);
            sq.IsRaid = r.ReadBoolean();
            sq.LastIssuedObjective = ReadVec(r);
            sq.HasIssuedOrder = r.ReadBoolean();
            sq.LastOrderTick = r.ReadInt32();
            a.Squads.Add(sq);
        }
        a.NextSquadId = r.ReadInt32();
        a.LastAttackTick = r.ReadInt32();

        int dn = r.ReadInt32();
        for (int i = 0; i < dn; i++) { a.DesiredDefIds.Add(r.ReadInt32()); a.DesiredCounts.Add(r.ReadInt32()); }

        int kb = r.ReadInt32();
        for (int i = 0; i < kb; i++)
        {
            AiMemoryEntry m = default;
            m.DefId = r.ReadInt32(); m.Tile = r.ReadInt32();
            m.LastSeenTick = r.ReadInt32(); m.OwnerPlayer = r.ReadInt32();
            a.KnownEnemyBuildings.Add(m);
        }

        int se = r.ReadInt32();
        for (int i = 0; i < se; i++)
        {
            a.SeenEnemyDefIds.Add(r.ReadInt32());
            a.SeenEnemyCounts.Add(r.ReadInt32());
            a.SeenEnemyTicks.Add(r.ReadInt32());
        }

        a.ThreatW = r.ReadInt32();
        a.ThreatH = r.ReadInt32();
        a.ThreatMap = ReadIntArray(r);

        a.Scout = ReadId(r);
        a.ScoutWaypointIndex = r.ReadInt32();
        int sw = r.ReadInt32();
        for (int i = 0; i < sw; i++) a.ScoutWaypoints.Add(ReadVec(r));

        int sp = r.ReadInt32();
        for (int i = 0; i < sp; i++) a.StagingPoints.Add(ReadVec(r));

        a.MicroActionsThisSecond = r.ReadInt32();
        a.LastThinkTick = r.ReadInt32();
        return a;
    }

    private static TagMap ReadTags(BinaryReader r)
    {
        TagMap t = new TagMap();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            int tag = r.ReadInt32();
            int count = r.ReadInt32();
            List<EntityId> list = new List<EntityId>(count);
            for (int k = 0; k < count; k++) list.Add(ReadId(r));
            t.TagIds.Add(tag);
            t.Entities.Add(list);
        }
        return t;
    }
}
