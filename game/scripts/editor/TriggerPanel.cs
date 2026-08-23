using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The trigger editor (M9-T3), whose forms are GENERATED from <see cref="TriggerSchema"/>.
///
/// There is deliberately no hand-written panel per condition or effect: the schema says a
/// parameter is a player, a def or a tick count, and this panel turns that into the right
/// widget. Adding a trigger type therefore stays "a schema row plus a case" — nobody has to
/// remember to come back here.
/// </summary>
public partial class TriggerPanel : VBoxContainer
{
    public EditorDoc Document = null!;

    /// <summary>Raised when an edit needs the map view to redraw (an area or point changed).</summary>
    public event System.Action? Changed;

    private ItemList _triggerList = null!;
    private ItemList _conditionList = null!;
    private ItemList _effectList = null!;
    private OptionButton _newCondition = null!;
    private OptionButton _newEffect = null!;
    private CheckBox _enabled = null!;
    private CheckBox _loop = null!;
    private Label _summary = null!;
    private VBoxContainer _paramForm = null!;

    private int _trigger = -1;
    private int _condition = -1;
    private int _effect = -1;
    private bool _editingEffect;

    /// <summary>Suppresses write-back while the panel is repopulating its own widgets.</summary>
    private bool _rebuilding;

    public override void _Ready()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;

        AddChild(new Label { Text = "TRIGGERS" });

        _triggerList = NewList(110);
        _triggerList.ItemSelected += index =>
        {
            _trigger = (int)index;
            _condition = -1;
            _effect = -1;
            RefreshTrigger();
        };
        AddChild(_triggerList);

        HBoxContainer triggerButtons = new HBoxContainer();
        triggerButtons.AddChild(NewButton("Add", () =>
        {
            Document.BeginEdit();
            Document.AddTrigger();
            _trigger = Document.Doc.Scenario.Triggers.Count - 1;
            Refresh();
        }));
        triggerButtons.AddChild(NewButton("Remove", () =>
        {
            if (_trigger < 0) return;
            Document.BeginEdit();
            Document.RemoveTrigger(_trigger);
            _trigger = -1;
            Refresh();
        }));
        AddChild(triggerButtons);

        HBoxContainer flags = new HBoxContainer();
        _enabled = new CheckBox { Text = "enabled" };
        _enabled.Toggled += pressed =>
        {
            if (_rebuilding || _trigger < 0) return;
            Document.BeginEdit();
            Document.Doc.Scenario.Triggers[_trigger].StartEnabled = pressed;
            Refresh();
        };
        _loop = new CheckBox { Text = "loop" };
        _loop.Toggled += pressed =>
        {
            if (_rebuilding || _trigger < 0) return;
            Document.BeginEdit();
            Document.Doc.Scenario.Triggers[_trigger].Loop = pressed;
            Refresh();
        };
        flags.AddChild(_enabled);
        flags.AddChild(_loop);
        AddChild(flags);

        AddChild(new Label { Text = "Conditions (all must hold)" });
        _conditionList = NewList(90);
        _conditionList.ItemSelected += index =>
        {
            _condition = (int)index;
            _editingEffect = false;
            RebuildParamForm();
        };
        AddChild(_conditionList);

        HBoxContainer conditionRow = new HBoxContainer();
        _newCondition = new OptionButton();
        foreach (ConditionKind kind in System.Enum.GetValues<ConditionKind>())
            _newCondition.AddItem(TriggerSchema.Condition(kind).Name);
        _newCondition.Selected = 0;
        _newCondition.CustomMinimumSize = new Vector2(190, 0);
        conditionRow.AddChild(_newCondition);
        conditionRow.AddChild(NewButton("+", AddCondition));
        conditionRow.AddChild(NewButton("-", () =>
        {
            if (_trigger < 0 || _condition < 0) return;
            Document.BeginEdit();
            Document.Doc.Scenario.Triggers[_trigger].Conditions.RemoveAt(_condition);
            _condition = -1;
            Refresh();
        }));
        AddChild(conditionRow);

        AddChild(new Label { Text = "Effects (in order)" });
        _effectList = NewList(90);
        _effectList.ItemSelected += index =>
        {
            _effect = (int)index;
            _editingEffect = true;
            RebuildParamForm();
        };
        AddChild(_effectList);

        HBoxContainer effectRow = new HBoxContainer();
        _newEffect = new OptionButton();
        foreach (EffectKind kind in System.Enum.GetValues<EffectKind>())
            _newEffect.AddItem(TriggerSchema.Effect(kind).Name);
        _newEffect.Selected = 0;
        _newEffect.CustomMinimumSize = new Vector2(190, 0);
        effectRow.AddChild(_newEffect);
        effectRow.AddChild(NewButton("+", AddEffect));
        effectRow.AddChild(NewButton("-", () =>
        {
            if (_trigger < 0 || _effect < 0) return;
            Document.BeginEdit();
            Document.Doc.Scenario.Triggers[_trigger].Effects.RemoveAt(_effect);
            _effect = -1;
            Refresh();
        }));
        effectRow.AddChild(NewButton("^", () => MoveEffect(-1)));
        effectRow.AddChild(NewButton("v", () => MoveEffect(1)));
        AddChild(effectRow);

        _summary = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _summary.CustomMinimumSize = new Vector2(300, 54);
        AddChild(_summary);

        _paramForm = new VBoxContainer();
        AddChild(_paramForm);

        Refresh();
    }

    // ------------------------------------------------------------------ list fill ---

    public void Refresh()
    {
        _rebuilding = true;

        _triggerList.Clear();
        List<TriggerDef> triggers = Document.Doc.Scenario.Triggers;
        for (int i = 0; i < triggers.Count; i++)
        {
            TriggerDef t = triggers[i];
            string label = "#" + t.Id + "  " + t.Conditions.Count + "c/" + t.Effects.Count + "e";
            if (!t.StartEnabled) label += "  (disabled)";
            if (t.Loop) label += "  (loop)";
            _triggerList.AddItem(label);
        }
        if (_trigger >= triggers.Count) _trigger = -1;
        if (_trigger >= 0) _triggerList.Select(_trigger);

        _rebuilding = false;
        RefreshTrigger();
    }

    private void RefreshTrigger()
    {
        _rebuilding = true;

        _conditionList.Clear();
        _effectList.Clear();

        if (_trigger >= 0 && _trigger < Document.Doc.Scenario.Triggers.Count)
        {
            TriggerDef t = Document.Doc.Scenario.Triggers[_trigger];
            _enabled.ButtonPressed = t.StartEnabled;
            _loop.ButtonPressed = t.Loop;

            for (int i = 0; i < t.Conditions.Count; i++)
                _conditionList.AddItem(Describe(TriggerSchema.Condition(t.Conditions[i].Kind), t.Conditions[i].P));
            for (int i = 0; i < t.Effects.Count; i++)
                _effectList.AddItem(Describe(TriggerSchema.Effect(t.Effects[i].Kind), t.Effects[i].P));

            if (_condition >= t.Conditions.Count) _condition = -1;
            if (_effect >= t.Effects.Count) _effect = -1;
            if (_condition >= 0) _conditionList.Select(_condition);
            if (_effect >= 0) _effectList.Select(_effect);
        }

        _rebuilding = false;
        RebuildParamForm();
        if (Changed != null) Changed();
    }

    /// <summary>One-line summary: the kind plus its non-zero parameters, so the list reads.</summary>
    private static string Describe(TriggerSpec spec, TriggerParam p)
    {
        string text = spec.Name;
        text = Append(text, spec.A, p.A);
        text = Append(text, spec.B, p.B);
        text = Append(text, spec.C, p.C);
        text = Append(text, spec.D, p.D);
        if (spec.UsesPoint && (p.Point.X.Raw != 0 || p.Point.Y.Raw != 0))
            text += "  " + spec.PointLabel + " " + p.Point.TileX + "," + p.Point.TileY;
        return text;
    }

    private static string Append(string text, ParamSpec spec, int value)
    {
        if (spec.Type == ParamType.Unused || value == 0) return text;
        return text + "  " + spec.Label + " " + value;
    }

    // ------------------------------------------------------------------- editing ---

    private void AddCondition()
    {
        if (_trigger < 0) return;
        ConditionKind[] kinds = System.Enum.GetValues<ConditionKind>();
        int pick = Mathf.Clamp(_newCondition.Selected, 0, kinds.Length - 1);

        Document.BeginEdit();
        ConditionDef def = default;
        def.Kind = kinds[pick];
        Document.Doc.Scenario.Triggers[_trigger].Conditions.Add(def);
        _condition = Document.Doc.Scenario.Triggers[_trigger].Conditions.Count - 1;
        _editingEffect = false;
        Refresh();
    }

    private void AddEffect()
    {
        if (_trigger < 0) return;
        EffectKind[] kinds = System.Enum.GetValues<EffectKind>();
        int pick = Mathf.Clamp(_newEffect.Selected, 0, kinds.Length - 1);

        Document.BeginEdit();
        EffectDef def = default;
        def.Kind = kinds[pick];
        Document.Doc.Scenario.Triggers[_trigger].Effects.Add(def);
        _effect = Document.Doc.Scenario.Triggers[_trigger].Effects.Count - 1;
        _editingEffect = true;
        Refresh();
    }

    /// <summary>Effect ORDER is meaningful — they run top to bottom in one pass.</summary>
    private void MoveEffect(int delta)
    {
        if (_trigger < 0 || _effect < 0) return;
        List<EffectDef> effects = Document.Doc.Scenario.Triggers[_trigger].Effects;
        int target = _effect + delta;
        if (target < 0 || target >= effects.Count) return;

        Document.BeginEdit();
        EffectDef moved = effects[_effect];
        effects[_effect] = effects[target];
        effects[target] = moved;
        _effect = target;
        Refresh();
    }

    // ------------------------------------------------------- generated parameters ---

    private void RebuildParamForm()
    {
        foreach (Node child in _paramForm.GetChildren()) child.QueueFree();

        if (_trigger < 0 || _trigger >= Document.Doc.Scenario.Triggers.Count)
        {
            _summary.Text = "Select or add a trigger.";
            return;
        }

        TriggerDef trigger = Document.Doc.Scenario.Triggers[_trigger];
        TriggerSpec spec;
        TriggerParam param;

        if (_editingEffect)
        {
            if (_effect < 0 || _effect >= trigger.Effects.Count) { _summary.Text = "Select an effect."; return; }
            spec = TriggerSchema.Effect(trigger.Effects[_effect].Kind);
            param = trigger.Effects[_effect].P;
        }
        else
        {
            if (_condition < 0 || _condition >= trigger.Conditions.Count) { _summary.Text = "Select a condition."; return; }
            spec = TriggerSchema.Condition(trigger.Conditions[_condition].Kind);
            param = trigger.Conditions[_condition].P;
        }

        _summary.Text = spec.Summary;

        AddParamRow(spec.A, 0, param.A);
        AddParamRow(spec.B, 1, param.B);
        AddParamRow(spec.C, 2, param.C);
        AddParamRow(spec.D, 3, param.D);

        if (!spec.UsesPoint) return;

        HBoxContainer row = new HBoxContainer();
        row.AddChild(NewCaption(spec.PointLabel + " (tile)"));
        row.AddChild(NewIntBox(param.Point.TileX, 0, 1024, value => WritePoint(value, -1)));
        row.AddChild(NewIntBox(param.Point.TileY, 0, 1024, value => WritePoint(-1, value)));
        _paramForm.AddChild(row);
    }

    private void AddParamRow(ParamSpec spec, int slot, int value)
    {
        if (spec.Type == ParamType.Unused) return;

        HBoxContainer row = new HBoxContainer();
        row.AddChild(NewCaption(spec.Label));
        row.AddChild(BuildWidget(spec, value, written => WriteParam(slot, written)));
        _paramForm.AddChild(row);
    }

    /// <summary>The schema-to-widget mapping. This method IS "schema-generated UI".</summary>
    private Control BuildWidget(ParamSpec spec, int value, System.Action<int> write)
    {
        switch (spec.Type)
        {
            case ParamType.Bool:
            {
                CheckBox box = new CheckBox { ButtonPressed = value != 0 };
                box.Toggled += pressed => { if (!_rebuilding) write(pressed ? 1 : 0); };
                return box;
            }

            case ParamType.Comparison:
                return NewChoice(new[] { "at least", "at most" }, value, write);

            case ParamType.ResourceId:
                return NewChoice(new[] { "food", "wood", "steel", "fuel" }, value, write);

            case ParamType.Phase:
                return NewChoice(new[] { "-", "1 Mobilization", "2 Entrenchment", "3 Total War", "4 Breakthrough" },
                                 value, write);

            case ParamType.Difficulty:
                return NewChoice(System.Enum.GetNames<AiDifficulty>(), value, write);

            case ParamType.AiMode:
                return NewChoice(System.Enum.GetNames<AiMode>(), value, write);

            case ParamType.DefId:
                return NewIdChoice(DefNames(), DefIds(), value, write);

            case ParamType.TechId:
                return NewIdChoice(TechNames(), TechIds(), value, write);

            case ParamType.PlayerId:
                return NewIntBox(value, -1, Mathf.Max(0, Document.Doc.Config.Players.Length - 1), write);

            case ParamType.Percent:
                return NewIntBox(value, 0, 100, write);

            case ParamType.Ticks:
                // Ticks, always — the sim has no wall clock. 20 ticks is one second.
                return NewIntBox(value, 0, 1000000, write);

            default:
                return NewIntBox(value, -1, 1000000, write);
        }
    }

    private void WriteParam(int slot, int value)
    {
        if (_rebuilding || _trigger < 0) return;
        TriggerDef trigger = Document.Doc.Scenario.Triggers[_trigger];

        Document.BeginEdit("param:" + _trigger + ":" + (_editingEffect ? "e" : "c") +
                           ":" + (_editingEffect ? _effect : _condition) + ":" + slot);

        if (_editingEffect)
        {
            EffectDef def = trigger.Effects[_effect];
            def.P = WriteSlot(def.P, slot, value);
            trigger.Effects[_effect] = def;
        }
        else
        {
            ConditionDef def = trigger.Conditions[_condition];
            def.P = WriteSlot(def.P, slot, value);
            trigger.Conditions[_condition] = def;
        }

        RefreshListsOnly();
    }

    private static TriggerParam WriteSlot(TriggerParam p, int slot, int value)
    {
        if (slot == 0) p.A = value;
        else if (slot == 1) p.B = value;
        else if (slot == 2) p.C = value;
        else p.D = value;
        return p;
    }

    /// <summary>Pass -1 for the coordinate that is not changing.</summary>
    private void WritePoint(int tileX, int tileY)
    {
        if (_rebuilding || _trigger < 0) return;
        TriggerDef trigger = Document.Doc.Scenario.Triggers[_trigger];

        Document.BeginEdit("point:" + _trigger + ":" + (_editingEffect ? "e" : "c") +
                           ":" + (_editingEffect ? _effect : _condition));

        if (_editingEffect)
        {
            EffectDef def = trigger.Effects[_effect];
            def.P.Point = MovePoint(def.P.Point, tileX, tileY);
            trigger.Effects[_effect] = def;
        }
        else
        {
            ConditionDef def = trigger.Conditions[_condition];
            def.P.Point = MovePoint(def.P.Point, tileX, tileY);
            trigger.Conditions[_condition] = def;
        }

        RefreshListsOnly();
        if (Changed != null) Changed();
    }

    private static FixVec2 MovePoint(FixVec2 point, int tileX, int tileY)
    {
        int x = tileX >= 0 ? tileX : point.TileX;
        int y = tileY >= 0 ? tileY : point.TileY;
        return FixVec2.TileCenter(x, y);
    }

    /// <summary>Updates the summary lists without tearing down the form the user is typing into.</summary>
    private void RefreshListsOnly()
    {
        _rebuilding = true;

        TriggerDef trigger = Document.Doc.Scenario.Triggers[_trigger];
        for (int i = 0; i < trigger.Conditions.Count && i < _conditionList.ItemCount; i++)
            _conditionList.SetItemText(i, Describe(TriggerSchema.Condition(trigger.Conditions[i].Kind), trigger.Conditions[i].P));
        for (int i = 0; i < trigger.Effects.Count && i < _effectList.ItemCount; i++)
            _effectList.SetItemText(i, Describe(TriggerSchema.Effect(trigger.Effects[i].Kind), trigger.Effects[i].P));

        _rebuilding = false;
    }

    // -------------------------------------------------------------- widget makers ---

    private ItemList NewList(int height)
    {
        ItemList list = new ItemList();
        list.CustomMinimumSize = new Vector2(300, height);
        list.AllowReselect = true;
        return list;
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(38, 0);
        button.Pressed += () => pressed();
        return button;
    }

    private static Label NewCaption(string text)
    {
        Label label = new Label { Text = text };
        label.CustomMinimumSize = new Vector2(120, 0);
        return label;
    }

    private SpinBox NewIntBox(int value, int min, int max, System.Action<int> write)
    {
        SpinBox box = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Value = value };
        box.CustomMinimumSize = new Vector2(90, 0);
        box.ValueChanged += v => { if (!_rebuilding) write((int)v); };
        return box;
    }

    private OptionButton NewChoice(string[] names, int value, System.Action<int> write)
    {
        OptionButton option = new OptionButton();
        for (int i = 0; i < names.Length; i++) option.AddItem(names[i]);
        option.Selected = Mathf.Clamp(value, 0, names.Length - 1);
        option.CustomMinimumSize = new Vector2(150, 0);
        option.ItemSelected += index => { if (!_rebuilding) write((int)index); };
        return option;
    }

    /// <summary>A picker whose item order is not its value: index 0 is "(any)" = -1.</summary>
    private OptionButton NewIdChoice(string[] names, int[] ids, int value, System.Action<int> write)
    {
        OptionButton option = new OptionButton();
        for (int i = 0; i < names.Length; i++) option.AddItem(names[i]);

        int selected = 0;
        for (int i = 0; i < ids.Length; i++) if (ids[i] == value) selected = i;
        option.Selected = selected;
        option.CustomMinimumSize = new Vector2(190, 0);
        option.ItemSelected += index =>
        {
            if (_rebuilding) return;
            int slot = (int)index;
            write(slot >= 0 && slot < ids.Length ? ids[slot] : -1);
        };
        return option;
    }

    private string[] _defNames = System.Array.Empty<string>();
    private int[] _defIds = System.Array.Empty<int>();
    private string[] _techNames = System.Array.Empty<string>();
    private int[] _techIds = System.Array.Empty<int>();

    private string[] DefNames() { BuildIdCaches(); return _defNames; }
    private int[] DefIds() { BuildIdCaches(); return _defIds; }
    private string[] TechNames() { BuildIdCaches(); return _techNames; }
    private int[] TechIds() { BuildIdCaches(); return _techIds; }

    private void BuildIdCaches()
    {
        if (_defNames.Length > 0) return;

        GameData data = Document.Data;
        _defNames = new string[data.DefCount + 1];
        _defIds = new int[data.DefCount + 1];
        _defNames[0] = "(any)";
        _defIds[0] = -1;
        for (int i = 0; i < data.DefCount; i++)
        {
            _defNames[i + 1] = data.Def(i).Id;
            _defIds[i + 1] = i;
        }

        _techNames = new string[data.TechCount];
        _techIds = new int[data.TechCount];
        for (int i = 0; i < data.TechCount; i++)
        {
            _techNames[i] = data.Techs[i].Id;
            _techIds[i] = i;
        }
    }
}
