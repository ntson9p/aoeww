using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Attract mode (M11-T3): an AI-vs-AI match with a camera that tours the fighting, used as the
/// four-hour presentation soak and as the menu-idle demo.
///
/// It drives the camera and NOTHING else. There is no privileged path into the simulation here:
/// the match is an ordinary AI match, which is what makes the soak measure the real renderer.
/// The camera choice is deliberately made from PRESENTATION state (the snapshot) using its own
/// random stream, so a soak run does not perturb the sim by so much as one RNG draw.
/// </summary>
public partial class AttractDirector : Node
{
    public SimRunner Runner = null!;
    public CameraController Camera = null!;

    /// <summary>Seconds between camera moves.</summary>
    public float DwellSeconds = 9f;

    private double _sinceMove;
    private ulong _rng = 0x9E3779B97F4A7C15UL;

    public override void _Process(double delta)
    {
        if (Runner == null || Camera == null || Runner.Sim == null) return;

        _sinceMove += delta;
        if (_sinceMove < DwellSeconds) return;
        _sinceMove = 0;

        Vector2 target;
        if (!PickInterestingPoint(out target)) return;
        Camera.CenterOn(target);
    }

    /// <summary>
    /// Prefers a place where two players' units are close together, and falls back to any unit
    /// at all. An attract camera that sits on an empty corner is a soak that renders nothing.
    /// </summary>
    private bool PickInterestingPoint(out Vector2 point)
    {
        point = Vector2.Zero;
        RenderSnapshot snap = Runner.Snapshot;
        if (snap.Count == 0) return false;

        int bestIndex = -1;
        int bestScore = -1;

        // Sample rather than scan: at 1,600 units a full pairwise pass every nine seconds is
        // wasted work, and a dozen samples find a fight just as reliably.
        for (int attempt = 0; attempt < 24; attempt++)
        {
            int i = (int)(NextRandom() % (ulong)snap.Count);
            RenderEntity e = snap.Entities[i];
            if (e.Kind != (byte)EntityKind.Unit) continue;

            int score = 0;
            for (int k = 0; k < snap.Count; k += 7)
            {
                RenderEntity other = snap.Entities[k];
                if (other.PlayerId == e.PlayerId) continue;
                if (other.PosCurr.DistanceSquaredTo(e.PosCurr) > 400f * 400f) continue;
                score++;
            }

            if (score <= bestScore) continue;
            bestScore = score;
            bestIndex = i;
        }

        if (bestIndex < 0) bestIndex = (int)(NextRandom() % (ulong)snap.Count);
        point = snap.Entities[bestIndex].PosCurr;
        return true;
    }

    /// <summary>xorshift64*, local to the camera. Never the sim rng — that would be an input.</summary>
    private ulong NextRandom()
    {
        _rng ^= _rng >> 12;
        _rng ^= _rng << 25;
        _rng ^= _rng >> 27;
        return _rng * 0x2545F4914F6CDD1DUL;
    }
}
