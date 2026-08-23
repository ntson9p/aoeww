namespace Entrenched.Sim;

/// <summary>
/// Rail Junctions (M5-T7, DESIGN 4.4) — new mechanic #3, the relic analog.
///
/// Proximity capture, no carrier unit, no micro tax: keep ONLY your military inside radius 6
/// for 30 seconds. Contested freezes the bar; abandoned decays it. Each held junction trickles
/// Steel and counts toward the Supply Control victory.
/// </summary>
public static class JunctionSystem
{
    public static void Run(SimState s, GameData d)
    {
        for (int i = 0; i < s.Players.Length; i++) s.Players[i].JunctionsHeld = 0;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            CaptureState? cap = e.Capture;
            if (cap == null) continue;

            UpdateOne(s, d, e, cap);

            if (e.PlayerId >= 0 && e.PlayerId < s.Players.Length && e.PlayerId != s.GaiaPlayerIndex)
            {
                Player owner = s.Players[e.PlayerId];
                owner.JunctionsHeld++;

                Fix64 perTick = Fix64.PerSecondToPerTick(SimConstants.JUNCTION_TRICKLE_PER_SECOND, SimConstants.SIM_TPS);
                Trickle.AccrueToPlayer(owner, SimConstants.RES_STEEL, perTick);
            }
        }
    }

    private static void UpdateOne(SimState s, GameData d, Entity junction, CaptureState cap)
    {
        Fix64 radius = SimConstants.JUNCTION_CAPTURE_RADIUS;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        int cx = junction.Pos.TileX, cy = junction.Pos.TileY;

        int presentPlayer = -1;
        bool contested = false;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    EntityDef tdef = d.Def(t.DefId);
                    if (tdef.Kind != EntityKind.Unit) continue;
                    if (!tdef.IsMilitary) continue;
                    if (t.PlayerId == s.GaiaPlayerIndex) continue;
                    if (FixVec2.DistanceSquared(t.Pos, junction.Pos) > radiusSq) continue;

                    if (presentPlayer < 0) presentPlayer = t.PlayerId;
                    else if (presentPlayer != t.PlayerId && !s.IsAllyOrSelf(presentPlayer, t.PlayerId)) contested = true;
                }
            }
        }

        cap.Contested = contested;
        if (contested) return;                       // progress freezes while both sides are present

        if (presentPlayer < 0)
        {
            // Abandoned: decay toward neutral.
            if (cap.Progress > 0)
            {
                cap.Progress -= SimConstants.JUNCTION_DECAY_PER_TICK;
                if (cap.Progress <= 0)
                {
                    cap.Progress = 0;
                    cap.OwnerCandidate = -1;
                }
            }
            return;
        }

        if (presentPlayer == junction.PlayerId)
        {
            cap.Progress = SimConstants.JUNCTION_CAPTURE_TICKS;
            cap.OwnerCandidate = presentPlayer;
            return;
        }

        if (cap.OwnerCandidate != presentPlayer)
        {
            cap.OwnerCandidate = presentPlayer;
            cap.Progress = 0;
        }

        cap.Progress++;
        if (cap.Progress >= SimConstants.JUNCTION_CAPTURE_TICKS)
        {
            junction.PlayerId = presentPlayer;
            cap.Progress = SimConstants.JUNCTION_CAPTURE_TICKS;
            s.Events.Emit(SimEventKind.JunctionCaptured, junction.Pos, junction.Id.Slot, presentPlayer, 0);
        }
    }
}
