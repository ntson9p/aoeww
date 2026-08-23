namespace Entrenched.Sim;

/// <summary>
/// A queued A* request. The queue is FIFO and serialized, and the per-tick budget is counted
/// in node expansions — never in milliseconds, which would make path results frame-rate dependent.
/// </summary>
public struct PathRequest
{
    public EntityId Requester;
    public int StartX;
    public int StartY;
    public int GoalX;
    public int GoalY;
    public MoveDomain Domain;
    public MoveKind Kind;
    /// <summary>Exact world goal, kept so arrival can be tested against the real point, not the tile center.</summary>
    public FixVec2 FinalGoal;
    public int IssuedTick;
}
