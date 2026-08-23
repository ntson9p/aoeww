using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>One entity as the renderer sees it. Plain data, copied at a tick boundary.</summary>
public struct RenderEntity
{
    public int Slot;
    public int Spawn;
    public int DefId;
    public int PlayerId;

    public Vector2 PosPrev;
    public Vector2 PosCurr;
    public Vector2 Facing;

    public float HpFrac;
    public float BuildFrac;

    public byte Kind;        // EntityKind
    public byte Role;        // UnitRole
    public byte SuppState;
    public byte DigState;
    public byte DeployState;

    public bool Complete;
    public bool Garrisoned;
    public bool VisibleToLocal;

    public float Radius;
    public int FootW;
    public int FootH;
    public int GarrisonCount;
}

/// <summary>
/// The presentation's view of one tick (M6-T1).
///
/// Nodes NEVER hold live <see cref="Entity"/> references across ticks: everything arrives here
/// by value at a tick boundary, and the renderer interpolates between PosPrev and PosCurr. That
/// rule is what keeps the sim free to recycle slots without the view noticing.
/// </summary>
public sealed class RenderSnapshot
{
    public int Tick;

    public RenderEntity[] Entities = new RenderEntity[256];
    public int Count;

    // Local player HUD scalars.
    public int LocalPlayer;
    public readonly int[] Stock = new int[SimConstants.RES_COUNT];
    public int PopUsed;
    public int PopCap;
    public int Phase;
    public int IdleWorkers;
    public bool VictoryDecided;
    public int WinningTeam = -1;

    // Fog, straight from the sim's bitsets. The renderer MASKS, it never decides visibility.
    public ulong[] Visible = System.Array.Empty<ulong>();
    public ulong[] Explored = System.Array.Empty<ulong>();
    public int MapW;
    public int MapH;
    public int MapVersion;

    public readonly List<SimEvent> Events = new();

    public void EnsureCapacity(int slots)
    {
        if (Entities.Length >= slots) return;
        int n = Entities.Length;
        while (n < slots) n *= 2;
        Entities = new RenderEntity[n];
    }

    /// <summary>
    /// Copies the render-relevant slice of sim state. Called once, immediately after Tick() —
    /// the single legal moment to read sim collections directly.
    /// </summary>
    public void CaptureFrom(Sim sim, GameData data, int localPlayer, RenderSnapshot? previous)
    {
        SimState s = sim.State;
        Tick = s.Tick;
        LocalPlayer = localPlayer;
        MapW = s.Map.W;
        MapH = s.Map.H;
        MapVersion = s.Map.MapVersion;

        EnsureCapacity(s.Entities.Count + 1);
        Count = 0;

        Player local = s.Players[Mathf.Clamp(localPlayer, 0, s.Players.Length - 1)];

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;

            EntityDef def = data.Def(e.DefId);

            RenderEntity r = default;
            r.Slot = slot;
            r.Spawn = e.Id.Spawn;
            r.DefId = e.DefId;
            r.PlayerId = e.PlayerId;
            r.PosCurr = FixConvert.ToPixels(e.Pos);
            r.PosPrev = r.PosCurr;
            r.Facing = new Vector2(FixConvert.ToFloat(e.Facing.X), FixConvert.ToFloat(e.Facing.Y));
            r.Kind = (byte)def.Kind;
            r.Role = (byte)def.Role;
            r.Radius = FixConvert.ToFloat(def.Radius) * FixConvert.TILE_PX;
            r.Garrisoned = !e.GarrisonedIn.IsNone;

            int maxHp = EffStats.MaxHp(s, data, e);
            r.HpFrac = maxHp > 0 ? Mathf.Clamp(e.Hp / (float)maxHp, 0f, 1f) : 1f;

            if (e.Combat != null)
            {
                r.SuppState = (byte)e.Combat.SuppState;
                r.DigState = (byte)e.Combat.DigState;
                r.DeployState = (byte)e.Combat.DeployState;
            }

            if (e.Building != null)
            {
                r.Complete = e.Building.Complete;
                r.FootW = e.Building.FootprintW;
                r.FootH = e.Building.FootprintH;
                r.BuildFrac = e.Building.BuildTotalTicks > 0
                    ? Mathf.Clamp(e.Building.BuildProgressTicks / (float)e.Building.BuildTotalTicks, 0f, 1f)
                    : 1f;
            }
            else
            {
                r.Complete = true;
                r.FootW = 1;
                r.FootH = 1;
                r.BuildFrac = 1f;
            }

            if (e.Garrison != null) r.GarrisonCount = e.Garrison.Occupants.Count;

            // Visibility is the SIM's answer, copied verbatim. The renderer only masks with it.
            int tile = e.Pos.TileY * s.Map.W + e.Pos.TileX;
            r.VisibleToLocal = e.PlayerId == localPlayer || local.IsVisible(tile);

            Entities[Count++] = r;
        }

        // Interpolation source: carry last tick's position for anything that existed then.
        if (previous != null) CarryPreviousPositions(previous);

        // Stock and population.
        for (int i = 0; i < SimConstants.RES_COUNT; i++) Stock[i] = local.Stock[i];
        PopUsed = local.PopUsed;
        PopCap = local.PopCap;
        Phase = local.Phase;
        VictoryDecided = s.Victory.Decided;
        WinningTeam = s.Victory.WinningTeam;

        IdleWorkers = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != localPlayer) continue;
            if (e.Econ != null && e.Econ.IdleTicks > SimConstants.SIM_TPS) IdleWorkers++;
        }

        // Fog bitsets (copied, not aliased: the sim rewrites them in place).
        if (Visible.Length != local.Visible.Length)
        {
            Visible = new ulong[local.Visible.Length];
            Explored = new ulong[local.Explored.Length];
        }
        System.Array.Copy(local.Visible, Visible, Visible.Length);
        System.Array.Copy(local.Explored, Explored, Explored.Length);

        // Drain the write-only event channel.
        Events.Clear();
        s.Events.CopyTo(Events);
    }

    private void CarryPreviousPositions(RenderSnapshot previous)
    {
        // Both lists are in ascending slot order, so one merge pass matches them.
        int j = 0;
        for (int i = 0; i < Count; i++)
        {
            int slot = Entities[i].Slot;
            while (j < previous.Count && previous.Entities[j].Slot < slot) j++;
            if (j < previous.Count && previous.Entities[j].Slot == slot
                && previous.Entities[j].Spawn == Entities[i].Spawn)
            {
                Entities[i].PosPrev = previous.Entities[j].PosCurr;
            }
        }
    }

    public bool IsTileVisible(int tx, int ty)
    {
        if (tx < 0 || ty < 0 || tx >= MapW || ty >= MapH) return false;
        int index = ty * MapW + tx;
        int word = index >> 6;
        if (word >= Visible.Length) return false;
        return (Visible[word] & (1UL << (index & 63))) != 0;
    }

    public bool IsTileExplored(int tx, int ty)
    {
        if (tx < 0 || ty < 0 || tx >= MapW || ty >= MapH) return false;
        int index = ty * MapW + tx;
        int word = index >> 6;
        if (word >= Explored.Length) return false;
        return (Explored[word] & (1UL << (index & 63))) != 0;
    }
}
