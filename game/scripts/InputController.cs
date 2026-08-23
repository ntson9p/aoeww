using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Input to Commands (M6-T2). Every handler in this file ends in exactly one thing:
/// <c>_runner.Queue(command)</c>. Presentation never calls a Sim mutator, and never predicts a
/// sim effect to fake responsiveness — the click marker is cosmetic, the order lands when the
/// sim says it lands.
///
/// The control scheme is AoE2:DE's: smart right-click, box select, control groups, A-move,
/// stances, patrol, dig in.
/// </summary>
public partial class InputController : Node2D
{
    public SimRunner Runner = null!;
    public WorldRenderer World = null!;
    public Hud Hud = null!;

    private readonly List<EntityId> _selection = new();
    private readonly List<EntityId>[] _controlGroups = new List<EntityId>[10];

    private bool _boxSelecting;
    private Vector2 _boxStart;

    /// <summary>Pending order modifier: A-move, patrol, or a building placement.</summary>
    private enum PendingOrder { None, AttackMove, Patrol, Place }
    private PendingOrder _pending;
    private int _placeDefId = -1;

    public IReadOnlyList<EntityId> Selection => _selection;

    public override void _Ready()
    {
        for (int i = 0; i < _controlGroups.Length; i++) _controlGroups[i] = new List<EntityId>();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Runner == null || Runner.Sim == null) return;

        InputEventMouseButton mb = @event as InputEventMouseButton;
        if (mb != null) { HandleMouseButton(mb); return; }

        InputEventMouseMotion mm = @event as InputEventMouseMotion;
        if (mm != null && _boxSelecting)
        {
            World.DragBox = new Rect2(_boxStart, GetGlobalMousePosition() - _boxStart);
            return;
        }

        InputEventKey key = @event as InputEventKey;
        if (key != null && key.Pressed && !key.Echo) HandleKey(key);
    }

    // ---------------------------------------------------------------- mouse ---

    private void HandleMouseButton(InputEventMouseButton mb)
    {
        Vector2 world = GetGlobalMousePosition();

        if (mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                if (_pending == PendingOrder.AttackMove) { IssueAttackMove(world); return; }
                if (_pending == PendingOrder.Patrol) { IssuePatrol(world); return; }
                if (_pending == PendingOrder.Place) { IssuePlacement(world); return; }

                _boxSelecting = true;
                _boxStart = world;
                World.DragBox = new Rect2(world, Vector2.Zero);
            }
            else if (_boxSelecting)
            {
                _boxSelecting = false;
                World.DragBox = null;
                Rect2 box = new Rect2(_boxStart, world - _boxStart).Abs();

                bool additive = Input.IsKeyPressed(Key.Shift);
                if (box.Size.Length() < 6f) SelectAt(world, additive);
                else SelectInBox(box, additive);
            }
            return;
        }

        if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
        {
            if (_pending != PendingOrder.None) { _pending = PendingOrder.None; _placeDefId = -1; return; }
            SmartRightClick(world, Input.IsKeyPressed(Key.Shift));
        }
    }

    /// <summary>
    /// The AoE2 contract: one button, context from whatever is under the cursor.
    /// Enemy = attack, resource = gather, own building = garrison or repair, ground = move.
    /// </summary>
    private void SmartRightClick(Vector2 world, bool queued)
    {
        if (_selection.Count == 0) return;

        int targetSlot = PickEntityAt(world);
        EntityId[] units = _selection.ToArray();

        if (targetSlot >= 0)
        {
            Entity target = Runner.Sim.State.Entities[targetSlot]!;
            EntityDef def = Runner.Data.Def(target.DefId);

            if (Runner.Sim.State.IsEnemy(Runner.LocalPlayer, target.PlayerId))
            {
                Runner.Queue(new AttackTargetCommand { Units = units, Target = target.Id, Queued = queued });
                Hud?.Flash("Attack");
                return;
            }

            if (target.Node != null && target.Node.Remaining > 0)
            {
                Runner.Queue(new GatherCommand { Units = units, Node = target.Id, Queued = queued });
                Hud?.Flash("Gather");
                return;
            }

            if (target.PlayerId == Runner.LocalPlayer && def.Kind == EntityKind.Building)
            {
                if (target.Garrison != null && target.Garrison.Capacity > 0)
                {
                    Runner.Queue(new GarrisonCommand { Units = units, Target = target.Id });
                    Hud?.Flash("Garrison");
                    return;
                }
                if (target.Building != null && !target.Building.Complete)
                {
                    Runner.Queue(new BuildCommand
                    {
                        Units = units,
                        DefId = target.DefId,
                        TileX = target.Building.OriginX,
                        TileY = target.Building.OriginY,
                    });
                    Hud?.Flash("Build");
                    return;
                }
                Runner.Queue(new AbilityCommand { Units = units, Ability = AbilityId.Repair, Target = target.Id });
                Hud?.Flash("Repair");
                return;
            }
        }

        Runner.Queue(new MoveCommand
        {
            Units = units,
            Target = FixConvert.ToSim(world),
            Kind = MoveOrderKind.Move,
            Formation = Formation.Line,
            Queued = queued,
        });
    }

    private void IssueAttackMove(Vector2 world)
    {
        _pending = PendingOrder.None;
        if (_selection.Count == 0) return;
        Runner.Queue(new MoveCommand
        {
            Units = _selection.ToArray(),
            Target = FixConvert.ToSim(world),
            Kind = MoveOrderKind.AttackMove,
            Formation = Formation.Line,
        });
        Hud?.Flash("Attack-move");
    }

    private void IssuePatrol(Vector2 world)
    {
        _pending = PendingOrder.None;
        if (_selection.Count == 0) return;
        Runner.Queue(new MoveCommand
        {
            Units = _selection.ToArray(),
            Target = FixConvert.ToSim(world),
            Kind = MoveOrderKind.Patrol,
        });
        Hud?.Flash("Patrol");
    }

    private void IssuePlacement(Vector2 world)
    {
        if (_placeDefId < 0) { _pending = PendingOrder.None; return; }

        Vector2I tile = FixConvert.ToTile(world);
        EntityDef def = Runner.Data.Def(_placeDefId);
        int w = def.Build != null ? def.Build.FootprintW : 1;
        int h = def.Build != null ? def.Build.FootprintH : 1;

        Runner.Queue(new BuildCommand
        {
            Units = _selection.ToArray(),
            DefId = _placeDefId,
            TileX = tile.X - w / 2,
            TileY = tile.Y - h / 2,
        });
        Hud?.Flash("Build " + def.Id);

        // Shift keeps the placement tool active, exactly like AoE2's wall dragging.
        if (!Input.IsKeyPressed(Key.Shift)) { _pending = PendingOrder.None; _placeDefId = -1; }
    }

    public void BeginPlacement(int defId)
    {
        _placeDefId = defId;
        _pending = PendingOrder.Place;
    }

    // ------------------------------------------------------------- keyboard ---

    private void HandleKey(InputEventKey key)
    {
        EntityId[] units = _selection.ToArray();

        // Keys reach here through the rebindable table (M11-T4), never as literals: the layout
        // is data, and moving attack-move to A has to move it everywhere at once.
        switch (Hotkeys.ActionFor(key.Keycode))
        {
            case GameAction.Cancel:
                _pending = PendingOrder.None;
                _placeDefId = -1;
                _selection.Clear();
                SyncSelectionToRenderer();
                break;

            // A-move and patrol arm a pending order; the next left click places it.
            case GameAction.AttackMove:
                _pending = PendingOrder.AttackMove;
                Hud?.Flash("Attack-move: pick a target point");
                break;
            case GameAction.Patrol:
                _pending = PendingOrder.Patrol;
                Hud?.Flash("Patrol: pick a point");
                break;

            case GameAction.StanceStandGround:
                if (units.Length > 0) Runner.Queue(new SetStanceCommand { Units = units, Stance = Stance.StandGround });
                break;
            case GameAction.StanceAggressive:
                if (units.Length > 0) Runner.Queue(new SetStanceCommand { Units = units, Stance = Stance.Aggressive });
                break;
            case GameAction.StanceDefensive:
                if (units.Length > 0) Runner.Queue(new SetStanceCommand { Units = units, Stance = Stance.Defensive });
                break;
            case GameAction.Stop:
                if (units.Length > 0) Runner.Queue(new StopCommand { Units = units });
                break;
            case GameAction.DigIn:
                if (units.Length > 0) Runner.Queue(new DigInCommand { Units = units, DigIn = true });
                break;
            case GameAction.Ungarrison:
                if (units.Length > 0) Runner.Queue(new UngarrisonCommand { Units = units });
                break;
            case GameAction.WhistleCharge:
                if (units.Length > 0)
                    Runner.Queue(new AbilityCommand { Units = units, Ability = AbilityId.WhistleCharge });
                break;
            case GameAction.Delete:
                if (units.Length > 0) Runner.Queue(new DeleteCommand { Units = units });
                break;

            case GameAction.CenterOnSelection:
                CenterOnSelection();
                break;

            case GameAction.IdleWorker:
                CycleIdleWorker();
                break;

            default:
                HandleControlGroups(key);
                break;
        }
    }

    private void HandleControlGroups(InputEventKey key)
    {
        int group = -1;
        if (key.Keycode >= Key.Key0 && key.Keycode <= Key.Key9) group = (int)key.Keycode - (int)Key.Key0;
        if (group < 0) return;

        if (Input.IsKeyPressed(Key.Ctrl))
        {
            _controlGroups[group].Clear();
            _controlGroups[group].AddRange(_selection);
            Hud?.Flash("Group " + group + " set (" + _selection.Count + ")");
            return;
        }

        if (Input.IsKeyPressed(Key.Shift))
        {
            for (int i = 0; i < _controlGroups[group].Count; i++)
                if (!_selection.Contains(_controlGroups[group][i])) _selection.Add(_controlGroups[group][i]);
        }
        else
        {
            _selection.Clear();
            _selection.AddRange(_controlGroups[group]);
        }
        PruneSelection();
        SyncSelectionToRenderer();
    }

    // ------------------------------------------------------------ selection ---

    private int PickEntityAt(Vector2 world)
    {
        RenderSnapshot snap = Runner.Snapshot;
        int best = -1;
        float bestDist = float.MaxValue;

        for (int i = 0; i < snap.Count; i++)
        {
            ref RenderEntity e = ref snap.Entities[i];
            if (!e.VisibleToLocal || e.Garrisoned) continue;
            if (e.Kind == (byte)EntityKind.Projectile || e.Kind == (byte)EntityKind.GasCloud) continue;

            float reach = e.Kind == (byte)EntityKind.Building
                ? Mathf.Max(e.FootW, e.FootH) * FixConvert.TILE_PX * 0.5f
                : Mathf.Max(8f, e.Radius);

            float dist = e.PosCurr.DistanceTo(world);
            if (dist > reach) continue;
            if (dist < bestDist) { bestDist = dist; best = e.Slot; }
        }
        return best;
    }

    private void SelectAt(Vector2 world, bool additive)
    {
        if (!additive) _selection.Clear();

        int slot = PickEntityAt(world);
        if (slot >= 0)
        {
            Entity e = Runner.Sim.State.Entities[slot]!;
            if (!_selection.Contains(e.Id)) _selection.Add(e.Id);
        }
        SyncSelectionToRenderer();
    }

    /// <summary>Box select prefers OWN units, exactly like AoE2 — dragging over a battle selects yours.</summary>
    private void SelectInBox(Rect2 box, bool additive)
    {
        if (!additive) _selection.Clear();

        RenderSnapshot snap = Runner.Snapshot;
        bool anyOwn = false;
        for (int i = 0; i < snap.Count; i++)
        {
            ref RenderEntity e = ref snap.Entities[i];
            if (e.PlayerId != Runner.LocalPlayer) continue;
            if (e.Kind != (byte)EntityKind.Unit) continue;
            if (!box.HasPoint(e.PosCurr)) continue;
            anyOwn = true;
            break;
        }

        for (int i = 0; i < snap.Count; i++)
        {
            ref RenderEntity e = ref snap.Entities[i];
            if (!e.VisibleToLocal || e.Garrisoned) continue;
            if (e.Kind == (byte)EntityKind.Projectile || e.Kind == (byte)EntityKind.GasCloud) continue;
            if (anyOwn && (e.PlayerId != Runner.LocalPlayer || e.Kind != (byte)EntityKind.Unit)) continue;
            if (!box.HasPoint(e.PosCurr)) continue;

            EntityId id = new EntityId(e.Slot, e.Spawn);
            if (!_selection.Contains(id)) _selection.Add(id);
            if (_selection.Count >= SimConstants.MAX_SELECTION) break;
        }
        SyncSelectionToRenderer();
    }

    private void PruneSelection()
    {
        for (int i = _selection.Count - 1; i >= 0; i--)
        {
            Entity e;
            if (!Runner.Sim.State.TryGetAlive(_selection[i], out e)) _selection.RemoveAt(i);
        }
    }

    public void SyncSelectionToRenderer()
    {
        PruneSelection();
        World.Selected.Clear();
        for (int i = 0; i < _selection.Count; i++) World.Selected.Add(_selection[i].Slot);
        Hud?.OnSelectionChanged(_selection);
    }

    private void CenterOnSelection()
    {
        if (_selection.Count == 0) return;
        Entity e;
        if (!Runner.Sim.State.TryGetAlive(_selection[0], out e)) return;
        CameraController? cam = World.Camera as CameraController;
        cam?.CenterOn(FixConvert.ToPixels(e.Pos));
    }

    /// <summary>The idle-Laborer button, AoE2's most-pressed key.</summary>
    private void CycleIdleWorker()
    {
        SimState s = Runner.Sim.State;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != Runner.LocalPlayer) continue;
            if (e.Econ == null || e.Econ.IdleTicks <= SimConstants.SIM_TPS) continue;

            _selection.Clear();
            _selection.Add(e.Id);
            SyncSelectionToRenderer();
            CameraController? cam = World.Camera as CameraController;
            cam?.CenterOn(FixConvert.ToPixels(e.Pos));
            return;
        }
        Hud?.Flash("No idle workers");
    }

    public override void _Process(double delta)
    {
        // A selected unit that died must leave the selection promptly, or the command card lies.
        if (Runner?.Sim != null && Engine.GetProcessFrames() % 10 == 0) SyncSelectionToRenderer();
    }
}
