using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Entrenched.Sim;

/// <summary>
/// Turns JSON content into an immutable <see cref="GameData"/>.
///
/// Load-time code, so LINQ-free discipline and allocation discipline are relaxed here — but
/// two rules are absolute:
///   1. Fixed-point values arrive as quoted strings (see <see cref="JsonHelp.GetFix"/>).
///   2. Def ids are assigned by ordinal sort across ALL content files, so the mapping is
///      identical on every machine and the checksum is meaningful.
/// Unknown cross-references are load errors, never runtime surprises.
/// </summary>
public static class DataLoader
{
    private struct RawDef
    {
        public string Id;
        public JsonElement Element;
        public EntityKind Kind;
        public string SourceFile;
        /// <summary>0 is base content; 1+ are mod overlays, in enable order. Higher wins.</summary>
        public int Layer;
    }

    public static DataLoadResult Load(IDataProvider provider)
        => Load(provider, System.Array.Empty<IDataProvider>());

    /// <summary>
    /// Loads base content with mod overlays stacked on top (M9-T4).
    ///
    /// Merging is PER ID, not per file: an overlay entry with an existing id REPLACES that def,
    /// and a new id ADDS one. That is what lets a balance mod ship a three-line units.json.
    /// The resulting DataChecksum differs from vanilla, which is exactly what the multiplayer
    /// handshake needs - modded data plays only with identical mods.
    /// </summary>
    public static DataLoadResult Load(IDataProvider provider, IReadOnlyList<IDataProvider> overlays)
    {
        DataLoadResult result = new DataLoadResult();
        List<string> errors = result.Errors;
        GameData data = new GameData();

        List<JsonDocument> docs = new();
        try
        {
            // ---------------------------------------------------- armor classes ---
            ValidateArmorClasses(provider, docs, errors);

            // ------------------------------------------------------- collect defs ---
            List<IDataProvider> layers = new List<IDataProvider>();
            layers.Add(provider);
            for (int i = 0; i < overlays.Count; i++) layers.Add(overlays[i]);

            List<RawDef> raw = new();
            for (int layer = 0; layer < layers.Count; layer++)
            {
                CollectDefs(layers[layer], docs, raw, errors, "units.json", "units", EntityKind.Unit, layer);
                CollectDefs(layers[layer], docs, raw, errors, "buildings.json", "buildings", EntityKind.Building, layer);
                CollectDefs(layers[layer], docs, raw, errors, "projectiles.json", "projectiles", EntityKind.Projectile, layer);
                CollectDefs(layers[layer], docs, raw, errors, "nodes.json", "nodes", EntityKind.ResourceNode, layer);
                CollectDefs(layers[layer], docs, raw, errors, "clouds.json", "clouds", EntityKind.GasCloud, layer);
            }

            // Sort by (id, layer) so the highest layer for each id lands last, then keep only that
            // one. A duplicate WITHIN a layer is still a content error, not an override.
            raw.Sort(CompareRaw);
            raw = Collapse(raw, errors, "def");

            data.Defs = new EntityDef[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                EntityDef d = ParseDef(raw[i].Element, raw[i].Id, raw[i].Kind, errors);
                d.DefId = i;
                data.Defs[i] = d;
            }

            // ------------------------------------------------------------ techs ---
            List<RawDef> rawTechs = new();
            for (int layer = 0; layer < layers.Count; layer++)
                CollectDefs(layers[layer], docs, rawTechs, errors, "techs.json", "techs", EntityKind.Prop, layer);
            rawTechs.Sort(CompareRaw);
            rawTechs = Collapse(rawTechs, errors, "tech");
            data.Techs = new TechDef[rawTechs.Count];
            for (int i = 0; i < rawTechs.Count; i++)
            {
                TechDef t = new TechDef { Id = rawTechs[i].Id, TechId = i };
                data.Techs[i] = t;
            }

            // ------------------------------------------------------- resolve refs ---
            for (int i = 0; i < raw.Count; i++) ResolveDefRefs(data, data.Defs[i], raw[i].Element, errors);
            for (int i = 0; i < rawTechs.Count; i++) ParseTech(data, data.Techs[i], rawTechs[i].Element, errors);

            // --------------------------------------------------------- factions ---
            LoadFactions(layers, docs, data, errors);

            // ------------------------------------------------------- map scripts ---
            LoadMapScripts(layers, docs, data, errors);

            data.BuildIndices();
            data.DataChecksum = ComputeChecksum(data);
            result.Data = data;
        }
        catch (JsonException ex)
        {
            errors.Add("JSON parse failure: " + ex.Message);
        }
        catch (IOException ex)
        {
            errors.Add("IO failure while loading data: " + ex.Message);
        }
        finally
        {
            for (int i = 0; i < docs.Count; i++) docs[i].Dispose();
        }

        return result;
    }

    // =========================================================================================

    private static void ValidateArmorClasses(IDataProvider provider, List<JsonDocument> docs, List<string> errors)
    {
        string text;
        if (!provider.TryRead("armor_classes.json", out text))
        {
            // Not fatal: the enum is the source of truth. A missing file just means no override check.
            return;
        }
        JsonDocument doc = JsonDocument.Parse(text, JsonHelp.Options);
        docs.Add(doc);
        JsonElement rootEl = doc.RootElement;
        JsonElement arr;
        if (!JsonHelp.TryProp(rootEl, "classes", out arr) || arr.ValueKind != JsonValueKind.Array)
        {
            errors.Add("armor_classes.json: expected a 'classes' array.");
            return;
        }
        int idx = 0;
        foreach (JsonElement el in arr.EnumerateArray())
        {
            string name = el.GetString() ?? "";
            if (idx >= ArmorClasses.Count)
            {
                errors.Add("armor_classes.json: more classes than the compiled ArmorClass enum (" + ArmorClasses.Count + ").");
                break;
            }
            if (!string.Equals(name, ArmorClasses.Names[idx], System.StringComparison.Ordinal))
            {
                errors.Add("armor_classes.json: class " + idx + " is '" + name + "' but the enum says '" +
                           ArmorClasses.Names[idx] + "'. The order is a wire contract; changing it is a StateVersion bump.");
            }
            idx++;
        }
        if (idx != ArmorClasses.Count)
            errors.Add("armor_classes.json: expected exactly " + ArmorClasses.Count + " classes, found " + idx + ".");
    }

    private static int CompareRaw(RawDef a, RawDef b)
    {
        int c = string.CompareOrdinal(a.Id, b.Id);
        if (c != 0) return c;
        return a.Layer.CompareTo(b.Layer);
    }

    /// <summary>Keeps the highest layer per id; a duplicate inside one layer is a content error.</summary>
    private static List<RawDef> Collapse(List<RawDef> sorted, List<string> errors, string what)
    {
        List<RawDef> kept = new List<RawDef>(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            bool lastOfId = i == sorted.Count - 1
                            || !string.Equals(sorted[i].Id, sorted[i + 1].Id, System.StringComparison.Ordinal);

            if (!lastOfId && sorted[i].Layer == sorted[i + 1].Layer)
                errors.Add("duplicate " + what + " id '" + sorted[i].Id + "' within one content layer (" +
                           sorted[i].SourceFile + " and " + sorted[i + 1].SourceFile + ")");

            if (lastOfId) kept.Add(sorted[i]);
        }
        return kept;
    }

    private static void CollectDefs(IDataProvider provider, List<JsonDocument> docs, List<RawDef> into,
                                    List<string> errors, string file, string arrayName, EntityKind kind,
                                    int layer)
    {
        string text;
        if (!provider.TryRead(file, out text)) return;

        JsonDocument doc = JsonDocument.Parse(text, JsonHelp.Options);
        docs.Add(doc);

        JsonElement root = doc.RootElement;
        JsonElement arr;
        if (root.ValueKind == JsonValueKind.Array) arr = root;
        else if (!JsonHelp.TryProp(root, arrayName, out arr) || arr.ValueKind != JsonValueKind.Array)
        {
            errors.Add(file + ": expected an array, or an object with an '" + arrayName + "' array.");
            return;
        }

        foreach (JsonElement el in arr.EnumerateArray())
        {
            string id = JsonHelp.GetString(el, "id");
            if (id.Length == 0)
            {
                errors.Add(file + ": an entry has no 'id'.");
                continue;
            }
            RawDef r;
            r.Id = id;
            r.Element = el;
            r.Kind = kind;
            r.SourceFile = file;
            r.Layer = layer;
            into.Add(r);
        }
    }

    // ------------------------------------------------------------------- defs ---

    private static EntityDef ParseDef(JsonElement el, string id, EntityKind kind, List<string> errors)
    {
        string ctx = "def '" + id + "'";
        EntityDef d = new EntityDef();
        d.Id = id;
        d.Kind = kind;
        d.Phase = JsonHelp.GetInt(el, "phase", 1);
        d.Hp = JsonHelp.GetInt(el, "hp", kind == EntityKind.Projectile ? 1 : 10);
        if (d.Hp <= 0 && kind != EntityKind.Projectile)
        {
            errors.Add(ctx + ": hp must be positive.");
            d.Hp = 1;
        }
        d.Radius = JsonHelp.GetFix(el, "radius", Fix64.FromMilli(400), errors, ctx);
        d.Los = JsonHelp.GetInt(el, "los", 6);
        if (d.Los > SimConstants.MAX_LOS_RADIUS) d.Los = SimConstants.MAX_LOS_RADIUS;

        d.Domain = ParseDomain(JsonHelp.GetString(el, "domain", kind == EntityKind.Unit ? "Foot" : "Static"));
        d.Speed = JsonHelp.GetFix(el, "speed", Fix64.Zero, errors, ctx);
        d.SpeedPerTick = Fix64.PerSecondToPerTick(d.Speed, SimConstants.SIM_TPS);

        d.Role = ParseRole(JsonHelp.GetString(el, "role", "None"), ctx, errors);
        d.Flags = ParseFlags(el, ctx, errors);
        if (JsonHelp.GetBool(el, "personnel")) d.Flags |= DefFlag.Personnel;
        if (kind == EntityKind.Unit && d.Domain != MoveDomain.Foot) d.Flags |= DefFlag.SuppressionImmune;
        if ((d.Flags & DefFlag.Personnel) != 0) d.Flags &= ~DefFlag.SuppressionImmune;

        d.PopCost = JsonHelp.GetInt(el, "popCost", kind == EntityKind.Unit ? 1 : 0);
        d.TrainTicks = JsonHelp.GetInt(el, "trainTicks", 0);
        JsonHelp.ReadCost(el, "cost", d.Cost);
        d.ProducerId = JsonHelp.GetString(el, "building");
        d.UpgradeToId = JsonHelp.GetString(el, "upgradeTo");
        d.Tier = JsonHelp.GetInt(el, "tier", 0);
        d.TargetPriority = JsonHelp.GetInt(el, "targetPriority", 100);
        d.BudgetException = JsonHelp.GetString(el, "budgetException");

        JsonHelp.ReadClassTable(el, "armor", d.Armor, d.HasArmorClass, errors, ctx);
        // AoE2 rule: every def lists the two base channels so that base damage always applies.
        d.HasArmorClass[(int)ArmorClass.Ballistic] = true;
        d.HasArmorClass[(int)ArmorClass.Blast] = true;

        d.GatherRate = JsonHelp.GetFix(el, "gatherRate", Fix64.Zero, errors, ctx);
        d.GatherRatePerTick = Fix64.PerSecondToPerTick(d.GatherRate, SimConstants.SIM_TPS);
        d.CarryCap = JsonHelp.GetInt(el, "carryCap", SimConstants.CARRY_CAP);
        d.BuildRate = JsonHelp.GetFix(el, "buildRate", Fix64.Zero, errors, ctx);
        d.BuildRatePerTick = Fix64.PerSecondToPerTick(d.BuildRate, SimConstants.SIM_TPS);

        JsonElement w;
        if (JsonHelp.TryProp(el, "weapon", out w) && w.ValueKind == JsonValueKind.Object)
        {
            WeaponDef weapon = new WeaponDef();
            weapon.Range = JsonHelp.GetFix(w, "range", Fix64.One, errors, ctx + ".weapon");
            weapon.MinRange = JsonHelp.GetFix(w, "minRange", Fix64.Zero, errors, ctx + ".weapon");
            weapon.WindupTicks = JsonHelp.GetInt(w, "windupTicks", 0);
            weapon.CooldownTicks = JsonHelp.GetInt(w, "cooldownTicks", 20);
            weapon.ProjectileId = JsonHelp.GetString(w, "projectile");
            weapon.Accuracy = JsonHelp.GetInt(w, "accuracy", 100);
            weapon.Indirect = JsonHelp.GetBool(w, "indirect");
            weapon.ArcCos = JsonHelp.GetFix(w, "arcCos", Fix64.FromInt(-1), errors, ctx + ".weapon");
            JsonHelp.ReadClassTable(w, "attacks", weapon.Attacks, null, errors, ctx + ".weapon");
            d.Weapon = weapon;
        }

        JsonElement dep;
        if (JsonHelp.TryProp(el, "deploy", out dep) && dep.ValueKind == JsonValueKind.Object)
        {
            d.Deploy = new DeployDef
            {
                SetupTicks = JsonHelp.GetInt(dep, "setupTicks", 60),
                PackTicks = JsonHelp.GetInt(dep, "packTicks", 20),
            };
        }

        if (kind == EntityKind.Projectile)
        {
            ProjectileBlock p = new ProjectileBlock();
            p.Kind = ParseProjectileKind(JsonHelp.GetString(el, "projectileKind", "Bullet"));
            p.Speed = JsonHelp.GetFix(el, "projectileSpeed", Fix64.FromInt(20), errors, ctx);
            p.SpeedPerTick = Fix64.PerSecondToPerTick(p.Speed, SimConstants.SIM_TPS);
            p.SuppressionPulse = JsonHelp.GetInt(el, "suppressionPulse", 0);
            p.SuppressionRadius = JsonHelp.GetFix(el, "suppressionRadius", Fix64.One, errors, ctx);
            p.MaxLifetimeTicks = JsonHelp.GetInt(el, "maxLifetimeTicks", 400);
            JsonElement blast;
            if (JsonHelp.TryProp(el, "blast", out blast) && blast.ValueKind == JsonValueKind.Object)
            {
                p.Blast = new BlastDef
                {
                    Radius = JsonHelp.GetFix(blast, "radius", Fix64.One, errors, ctx + ".blast"),
                    Craters = JsonHelp.GetBool(blast, "craters"),
                };
            }
            d.Projectile = p;
        }

        if (kind == EntityKind.Building)
        {
            BuildingBlock b = new BuildingBlock();
            b.FootprintW = JsonHelp.GetInt(el, "footprintW", 1);
            b.FootprintH = JsonHelp.GetInt(el, "footprintH", 1);
            b.BuildTicks = JsonHelp.GetInt(el, "buildTicks", 100);
            b.GarrisonCap = JsonHelp.GetInt(el, "garrisonCap", 0);
            b.Enclosed = JsonHelp.GetBool(el, "enclosed", true);
            b.PopProvided = JsonHelp.GetInt(el, "popProvided", 0);
            b.GarrisonFireCap = JsonHelp.GetInt(el, "garrisonFireCap", 0);
            b.TrainIds = JsonHelp.GetStringList(el, "trains");
            b.TechIds = JsonHelp.GetStringList(el, "techs");

            List<string> drops = JsonHelp.GetStringList(el, "dropOff");
            for (int i = 0; i < drops.Count; i++)
            {
                int r = JsonHelp.ResourceIndex(drops[i]);
                if (r < 0) errors.Add(ctx + ": unknown dropOff resource '" + drops[i] + "'.");
                else b.DropOff[r] = true;
            }

            string terr = JsonHelp.GetString(el, "requiresTerrain");
            if (terr.Length > 0) b.RequiresTerrain = ParseTerrain(terr, ctx, errors);

            if (b.PopProvided > 0) d.Flags |= DefFlag.ProvidesPop;
            if (b.GarrisonFireCap > 0) d.Flags |= DefFlag.GarrisonFire;
            if (!b.Enclosed) d.Flags |= DefFlag.OpenWorks;
            d.Build = b;
        }

        if (kind == EntityKind.ResourceNode)
        {
            NodeBlock n = new NodeBlock();
            n.Kind = ParseNodeKind(JsonHelp.GetString(el, "nodeKind", "None"));
            int res = JsonHelp.ResourceIndex(JsonHelp.GetString(el, "resource", "food"));
            n.Resource = res < 0 ? SimConstants.RES_FOOD : res;
            n.Amount = JsonHelp.GetInt(el, "amount", 100);
            n.Herdable = JsonHelp.GetBool(el, "herdable");
            d.Node = n;
        }

        d.VsValue = ComputeVsValue(d);
        return d;
    }

    private static void ResolveDefRefs(GameData data, EntityDef d, JsonElement el, List<string> errors)
    {
        string ctx = "def '" + d.Id + "'";

        if (d.ProducerId.Length > 0)
        {
            d.ProducerDefId = data.DefId(d.ProducerId);
            if (d.ProducerDefId < 0) errors.Add(ctx + ": unknown producer building '" + d.ProducerId + "'.");
        }
        if (d.UpgradeToId.Length > 0)
        {
            d.UpgradeToDefId = data.DefId(d.UpgradeToId);
            if (d.UpgradeToDefId < 0) errors.Add(ctx + ": unknown upgrade target '" + d.UpgradeToId + "'.");
        }
        if (d.Weapon != null && d.Weapon.ProjectileId.Length > 0)
        {
            d.Weapon.ProjectileDefId = data.DefId(d.Weapon.ProjectileId);
            if (d.Weapon.ProjectileDefId < 0)
                errors.Add(ctx + ": unknown projectile '" + d.Weapon.ProjectileId + "'.");
        }
        if (d.Build != null)
        {
            for (int i = 0; i < d.Build.TrainIds.Count; i++)
            {
                int id = data.DefId(d.Build.TrainIds[i]);
                if (id < 0) errors.Add(ctx + ": trains unknown def '" + d.Build.TrainIds[i] + "'.");
                else d.Build.TrainDefIds.Add(id);
            }
            for (int i = 0; i < d.Build.TechIds.Count; i++)
            {
                int id = data.TechIdOf(d.Build.TechIds[i]);
                if (id < 0) errors.Add(ctx + ": offers unknown tech '" + d.Build.TechIds[i] + "'.");
                else d.Build.TechDefIds.Add(id);
            }
        }
    }

    // ------------------------------------------------------------------ techs ---

    private static void ParseTech(GameData data, TechDef t, JsonElement el, List<string> errors)
    {
        string ctx = "tech '" + t.Id + "'";
        t.Phase = JsonHelp.GetInt(el, "phase", 1);
        t.BuildingId = JsonHelp.GetString(el, "building");
        if (t.BuildingId.Length > 0)
        {
            t.BuildingDefId = data.DefId(t.BuildingId);
            if (t.BuildingDefId < 0) errors.Add(ctx + ": unknown research building '" + t.BuildingId + "'.");
        }
        JsonHelp.ReadCost(el, "costs", t.Cost);
        t.ResearchTicks = JsonHelp.GetInt(el, "researchTicks", 100);
        t.AdvancesToPhase = JsonHelp.GetInt(el, "advancesToPhase", -1);

        t.RequiresIds = JsonHelp.GetStringList(el, "requires");
        for (int i = 0; i < t.RequiresIds.Count; i++)
        {
            int id = data.TechIdOf(t.RequiresIds[i]);
            if (id < 0) errors.Add(ctx + ": unknown prerequisite tech '" + t.RequiresIds[i] + "'.");
            else t.RequiresTechIds.Add(id);
        }

        JsonElement effects;
        if (JsonHelp.TryProp(el, "effects", out effects) && effects.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement e in effects.EnumerateArray())
            {
                TechEffect? fx = ParseEffect(data, e, ctx, errors);
                if (fx != null) t.Effects.Add(fx);
            }
        }
    }

    /// <summary>
    /// Effect shapes (shared by techs and faction bonuses):
    ///   { "kind":"statDelta", "selector":"class:Personnel", "stat":"attack.Ballistic", "delta":1 }
    ///   { "kind":"rateMul",   "selector":"role:Laborer",    "rate":"workRate", "factor":"1.15" }
    ///   { "kind":"flag",      "flag":"GasMasks" }
    ///   { "kind":"replaceDef","from":"line_infantry_1", "to":"line_infantry_2" }
    ///   { "kind":"unlock",    "selector":"def:heavy_tank" }
    ///   { "kind":"grantResource", "resource":"steel", "amount":100 }
    ///   { "kind":"popBonus",  "amount":3 }
    /// </summary>
    private static TechEffect? ParseEffect(GameData data, JsonElement e, string ctx, List<string> errors)
    {
        string kind = JsonHelp.GetString(e, "kind");
        TechEffect fx = new TechEffect();

        switch (kind)
        {
            case "statDelta":
                fx.Kind = TechEffectKind.StatDelta;
                fx.TargetDefIds = ResolveSelector(data, JsonHelp.GetString(e, "selector", "all"), ctx, errors);
                fx.StatSlot = ParseStatSlot(JsonHelp.GetString(e, "stat"), ctx, errors);
                fx.Delta = JsonHelp.GetInt(e, "delta");
                break;
            case "rateMul":
                fx.Kind = TechEffectKind.RateMul;
                fx.TargetDefIds = ResolveSelector(data, JsonHelp.GetString(e, "selector", "all"), ctx, errors);
                fx.RateSlot = ParseRateSlot(JsonHelp.GetString(e, "rate"), ctx, errors);
                fx.Factor = JsonHelp.GetFix(e, "factor", Fix64.One, errors, ctx);
                break;
            case "flag":
                fx.Kind = TechEffectKind.Flag;
                fx.Flag = ParsePlayerFlag(JsonHelp.GetString(e, "flag"), ctx, errors);
                fx.FlagValue = JsonHelp.GetBool(e, "value", true);
                break;
            case "replaceDef":
                fx.Kind = TechEffectKind.ReplaceDef;
                fx.ReplaceFromDefId = data.DefId(JsonHelp.GetString(e, "from"));
                fx.ReplaceToDefId = data.DefId(JsonHelp.GetString(e, "to"));
                if (fx.ReplaceFromDefId < 0 || fx.ReplaceToDefId < 0)
                    errors.Add(ctx + ": replaceDef references an unknown def.");
                break;
            case "unlock":
                fx.Kind = TechEffectKind.Unlock;
                fx.TargetDefIds = ResolveSelector(data, JsonHelp.GetString(e, "selector", "all"), ctx, errors);
                break;
            case "grantResource":
                fx.Kind = TechEffectKind.GrantResource;
                fx.Resource = JsonHelp.ResourceIndex(JsonHelp.GetString(e, "resource", "food"));
                fx.Amount = JsonHelp.GetInt(e, "amount");
                break;
            case "popBonus":
                fx.Kind = TechEffectKind.PopBonus;
                fx.Amount = JsonHelp.GetInt(e, "amount");
                break;
            case "phaseDelta":
            {
                fx.Kind = TechEffectKind.PhaseDelta;
                fx.Delta = JsonHelp.GetInt(e, "delta", -1);

                string selector = JsonHelp.GetString(e, "selector");
                if (selector.Length > 0) fx.TargetDefIds = ResolveSelector(data, selector, ctx, errors);

                List<string> techIds = JsonHelp.GetStringList(e, "techs");
                List<int> resolved = new List<int>();
                for (int i = 0; i < techIds.Count; i++)
                {
                    int id = data.TechIdOf(techIds[i]);
                    if (id < 0) errors.Add(ctx + ": phaseDelta names unknown tech '" + techIds[i] + "'.");
                    else resolved.Add(id);
                }
                fx.TargetTechIds = resolved.ToArray();
                break;
            }
            default:
                errors.Add(ctx + ": unknown effect kind '" + kind + "'.");
                return null;
        }
        return fx;
    }

    /// <summary>Selectors resolve to explicit def-id arrays HERE, at load time. Never at runtime.</summary>
    private static int[] ResolveSelector(GameData data, string selector, string ctx, List<string> errors)
    {
        List<int> ids = new();
        if (string.Equals(selector, "all", System.StringComparison.Ordinal))
        {
            for (int i = 0; i < data.Defs.Length; i++) ids.Add(i);
            return ids.ToArray();
        }

        int colon = selector.IndexOf(':');
        if (colon < 0)
        {
            errors.Add(ctx + ": malformed selector '" + selector + "'.");
            return System.Array.Empty<int>();
        }
        string head = selector.Substring(0, colon);
        string arg = selector.Substring(colon + 1);

        switch (head)
        {
            case "def":
            {
                int id = data.DefId(arg);
                if (id < 0) errors.Add(ctx + ": selector references unknown def '" + arg + "'.");
                else ids.Add(id);
                break;
            }
            case "role":
            {
                UnitRole role;
                if (!System.Enum.TryParse<UnitRole>(arg, true, out role))
                {
                    errors.Add(ctx + ": unknown role '" + arg + "' in selector.");
                    break;
                }
                for (int i = 0; i < data.Defs.Length; i++)
                    if (data.Defs[i].Role == role) ids.Add(i);
                break;
            }
            case "class":
            {
                if (string.Equals(arg, "Personnel", System.StringComparison.Ordinal))
                {
                    for (int i = 0; i < data.Defs.Length; i++)
                        if (data.Defs[i].IsPersonnel) ids.Add(i);
                    break;
                }
                int c = ArmorClasses.IndexOf(arg);
                if (c < 0) { errors.Add(ctx + ": unknown armor class '" + arg + "' in selector."); break; }
                for (int i = 0; i < data.Defs.Length; i++)
                    if (data.Defs[i].HasArmorClass[c]) ids.Add(i);
                break;
            }
            case "kind":
            {
                EntityKind k;
                if (!System.Enum.TryParse<EntityKind>(arg, true, out k))
                {
                    errors.Add(ctx + ": unknown entity kind '" + arg + "' in selector.");
                    break;
                }
                for (int i = 0; i < data.Defs.Length; i++)
                    if (data.Defs[i].Kind == k) ids.Add(i);
                break;
            }
            case "domain":
            {
                MoveDomain dm;
                if (!System.Enum.TryParse<MoveDomain>(arg, true, out dm))
                {
                    errors.Add(ctx + ": unknown domain '" + arg + "' in selector.");
                    break;
                }
                for (int i = 0; i < data.Defs.Length; i++)
                    if (data.Defs[i].Domain == dm) ids.Add(i);
                break;
            }
            default:
                errors.Add(ctx + ": unknown selector head '" + head + "'.");
                break;
        }
        return ids.ToArray();
    }

    // -------------------------------------------------------------- factions ---

    private static void LoadFactions(List<IDataProvider> layers, List<JsonDocument> docs, GameData data, List<string> errors)
    {
        List<FactionDef> factions = new();
        List<JsonElement> elements = new();

        for (int layer = 0; layer < layers.Count; layer++)
        {
            IDataProvider provider = layers[layer];
            IReadOnlyList<string> files = provider.ListJson("factions");
            for (int i = 0; i < files.Count; i++)
            {
                string text;
                if (!provider.TryRead(files[i], out text)) continue;
                JsonDocument doc = JsonDocument.Parse(text, JsonHelp.Options);
                docs.Add(doc);
                JsonElement el = doc.RootElement;
                string id = JsonHelp.GetString(el, "id");
                if (id.Length == 0) { errors.Add(files[i] + ": faction has no id."); continue; }

                // An overlay entry with an existing id replaces that faction outright.
                int existing = -1;
                for (int k = 0; k < factions.Count; k++)
                    if (string.Equals(factions[k].Id, id, System.StringComparison.Ordinal)) existing = k;

                FactionDef f = new FactionDef { Id = id, NameKey = JsonHelp.GetString(el, "nameKey", id) };
                if (existing >= 0) { factions[existing] = f; elements[existing] = el; }
                else { factions.Add(f); elements.Add(el); }
            }
        }

        // Sort both lists together by ordinal id so FactionId assignment is reproducible.
        for (int i = 1; i < factions.Count; i++)
        {
            FactionDef f = factions[i];
            JsonElement e = elements[i];
            int j = i - 1;
            while (j >= 0 && string.CompareOrdinal(factions[j].Id, f.Id) > 0)
            {
                factions[j + 1] = factions[j];
                elements[j + 1] = elements[j];
                j--;
            }
            factions[j + 1] = f;
            elements[j + 1] = e;
        }

        data.Factions = factions.ToArray();
        for (int i = 0; i < data.Factions.Length; i++)
        {
            data.Factions[i].FactionId = i;
            ParseFaction(data, data.Factions[i], elements[i], errors);
        }
    }

    private static void ParseFaction(GameData data, FactionDef f, JsonElement el, List<string> errors)
    {
        string ctx = "faction '" + f.Id + "'";

        JsonElement bonuses;
        if (JsonHelp.TryProp(el, "bonuses", out bonuses) && bonuses.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement e in bonuses.EnumerateArray())
            {
                TechEffect? fx = ParseEffect(data, e, ctx, errors);
                if (fx != null) f.Bonuses.Add(fx);
            }
        }

        f.RemovedTechIds = JsonHelp.GetStringList(el, "removesTechs");
        for (int i = 0; i < f.RemovedTechIds.Count; i++)
        {
            int id = data.TechIdOf(f.RemovedTechIds[i]);
            if (id < 0) errors.Add(ctx + ": removes unknown tech '" + f.RemovedTechIds[i] + "'.");
            else f.RemovedTechIndices.Add(id);
        }

        f.RemovedDefIds = JsonHelp.GetStringList(el, "removesUnits");
        for (int i = 0; i < f.RemovedDefIds.Count; i++)
        {
            int id = data.DefId(f.RemovedDefIds[i]);
            if (id < 0) errors.Add(ctx + ": removes unknown def '" + f.RemovedDefIds[i] + "'.");
            else f.RemovedDefIndices.Add(id);
        }

        f.UniqueUnitId = JsonHelp.GetString(el, "uniqueUnit");
        if (f.UniqueUnitId.Length > 0)
        {
            f.UniqueUnitDefId = data.DefId(f.UniqueUnitId);
            if (f.UniqueUnitDefId < 0) errors.Add(ctx + ": unknown unique unit '" + f.UniqueUnitId + "'.");
        }

        JsonElement ai;
        if (JsonHelp.TryProp(el, "ai", out ai) && ai.ValueKind == JsonValueKind.Object)
        {
            JsonElement ratios;
            if (JsonHelp.TryProp(ai, "gatherRatio", out ratios) && ratios.ValueKind == JsonValueKind.Object)
            {
                for (int phase = 1; phase <= 4; phase++)
                {
                    JsonElement pr;
                    string key = "phase" + phase;
                    if (!JsonHelp.TryProp(ratios, key, out pr) || pr.ValueKind != JsonValueKind.Object) continue;
                    int b = (phase - 1) * SimConstants.RES_COUNT;
                    f.GatherRatio[b + SimConstants.RES_FOOD] = JsonHelp.GetInt(pr, "food");
                    f.GatherRatio[b + SimConstants.RES_WOOD] = JsonHelp.GetInt(pr, "wood");
                    f.GatherRatio[b + SimConstants.RES_STEEL] = JsonHelp.GetInt(pr, "steel");
                    f.GatherRatio[b + SimConstants.RES_FUEL] = JsonHelp.GetInt(pr, "fuel");
                }
            }

            JsonElement weights;
            if (JsonHelp.TryProp(ai, "strategyWeights", out weights) && weights.ValueKind == JsonValueKind.Object)
            {
                f.StrategyWeights[0] = JsonHelp.GetInt(weights, "boom", 20);
                f.StrategyWeights[1] = JsonHelp.GetInt(weights, "pressure", 20);
                f.StrategyWeights[2] = JsonHelp.GetInt(weights, "allIn", 20);
                f.StrategyWeights[3] = JsonHelp.GetInt(weights, "defend", 20);
                f.StrategyWeights[4] = JsonHelp.GetInt(weights, "tech", 20);
            }

            JsonElement opening;
            if (JsonHelp.TryProp(ai, "opening", out opening) && opening.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement g in opening.EnumerateArray())
                {
                    AiOpeningGoal goal = default;
                    string what = JsonHelp.GetString(g, "what");
                    string target = JsonHelp.GetString(g, "id");
                    goal.Count = JsonHelp.GetInt(g, "count", 1);

                    if (string.Equals(what, "train", System.StringComparison.Ordinal))
                    {
                        goal.Kind = 0; goal.DefOrTechId = data.DefId(target);
                    }
                    else if (string.Equals(what, "build", System.StringComparison.Ordinal))
                    {
                        goal.Kind = 1; goal.DefOrTechId = data.DefId(target);
                    }
                    else if (string.Equals(what, "research", System.StringComparison.Ordinal))
                    {
                        goal.Kind = 2; goal.DefOrTechId = data.TechIdOf(target);
                    }
                    else if (string.Equals(what, "phase", System.StringComparison.Ordinal))
                    {
                        goal.Kind = 3; goal.DefOrTechId = JsonHelp.GetInt(g, "phase", 2);
                    }
                    else
                    {
                        errors.Add(ctx + ": unknown opening goal kind '" + what + "'.");
                        continue;
                    }

                    if (goal.Kind != 3 && goal.DefOrTechId < 0)
                    {
                        errors.Add(ctx + ": opening goal references unknown id '" + target + "'.");
                        continue;
                    }

                    string trigger = JsonHelp.GetString(g, "when", "now");
                    if (string.Equals(trigger, "workers", System.StringComparison.Ordinal)) goal.TriggerKind = 1;
                    else if (string.Equals(trigger, "phase", System.StringComparison.Ordinal)) goal.TriggerKind = 2;
                    else if (string.Equals(trigger, "tick", System.StringComparison.Ordinal)) goal.TriggerKind = 3;
                    else goal.TriggerKind = 0;
                    goal.TriggerValue = JsonHelp.GetInt(g, "value", 0);

                    f.Opening.Add(goal);
                }
            }

            JsonElement counters;
            if (JsonHelp.TryProp(ai, "counters", out counters) && counters.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement c in counters.EnumerateArray())
                {
                    int seen = data.DefId(JsonHelp.GetString(c, "seen"));
                    int want = data.DefId(JsonHelp.GetString(c, "want"));
                    if (seen < 0 || want < 0) { errors.Add(ctx + ": counter entry references an unknown def."); continue; }
                    f.CounterSeen.Add(seen);
                    f.CounterWant.Add(want);
                }
            }
        }
    }

    // ------------------------------------------------------------ map scripts ---

    private static void LoadMapScripts(List<IDataProvider> layers, List<JsonDocument> docs, GameData data, List<string> errors)
    {
        List<MapScriptDef> scripts = new();

        for (int layer = 0; layer < layers.Count; layer++)
        {
            IDataProvider provider = layers[layer];
            IReadOnlyList<string> files = provider.ListJson("maps");
            for (int i = 0; i < files.Count; i++)
            {
                string text;
                if (!provider.TryRead(files[i], out text)) continue;
                JsonDocument doc = JsonDocument.Parse(text, JsonHelp.Options);
                docs.Add(doc);
                JsonElement el = doc.RootElement;
                string id = JsonHelp.GetString(el, "id");
                if (id.Length == 0) { errors.Add(files[i] + ": map script has no id."); continue; }

                MapScriptDef m = new MapScriptDef { Id = id };
                string ctx = "map '" + id + "'";

                JsonElement sizes;
                if (JsonHelp.TryProp(el, "sizes", out sizes) && sizes.ValueKind == JsonValueKind.Object)
                {
                    m.Size1v1 = JsonHelp.GetInt(sizes, "1v1", 144);
                    m.Size4v4 = JsonHelp.GetInt(sizes, "4v4", 220);
                }

                JsonElement ring;
                if (JsonHelp.TryProp(el, "playerRing", out ring) && ring.ValueKind == JsonValueKind.Object)
                {
                    m.PlayerRingRadiusFrac = JsonHelp.GetFix(ring, "radiusFrac", Fix64.FromMilli(380), errors, ctx);
                    m.PlayerRingJitterTiles = JsonHelp.GetInt(ring, "jitterTiles", 4);
                }

                ReadFeatures(data, el, "perPlayer", m.PerPlayer, ctx, errors);
                ReadFeatures(data, el, "global", m.Global, ctx, errors);

                JsonElement elev;
                if (JsonHelp.TryProp(el, "elevation", out elev) && elev.ValueKind == JsonValueKind.Object)
                {
                    m.ElevationAmplitude = JsonHelp.GetInt(elev, "amplitude", 3);
                    m.ElevationFeatureSize = JsonHelp.GetInt(elev, "featureSize", 24);
                }
                m.Biome = JsonHelp.GetString(el, "biome", "picardy");
                m.Mirror = JsonHelp.GetBool(el, "mirror", true);

                int existing = -1;
                for (int k = 0; k < scripts.Count; k++)
                    if (string.Equals(scripts[k].Id, id, System.StringComparison.Ordinal)) existing = k;
                if (existing >= 0) scripts[existing] = m; else scripts.Add(m);
            }
        }

        scripts.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        data.MapScripts = scripts.ToArray();
        for (int i = 0; i < data.MapScripts.Length; i++) data.MapScripts[i].ScriptId = i;
    }

    private static void ReadFeatures(GameData data, JsonElement el, string name, List<MapFeature> into,
                                     string ctx, List<string> errors)
    {
        JsonElement arr;
        if (!JsonHelp.TryProp(el, name, out arr) || arr.ValueKind != JsonValueKind.Array) return;

        foreach (JsonElement f in arr.EnumerateArray())
        {
            MapFeature mf = default;
            string kind = JsonHelp.GetString(f, "kind");
            switch (kind)
            {
                case "ore": mf.Kind = 0; break;
                case "berries": mf.Kind = 1; break;
                case "forestBlob": mf.Kind = 2; break;
                case "railJunction": mf.Kind = 3; break;
                case "oilSeep": mf.Kind = 4; break;
                case "cattle": mf.Kind = 5; break;
                case "deer": mf.Kind = 6; break;
                default:
                    errors.Add(ctx + ": unknown map feature kind '" + kind + "'.");
                    continue;
            }
            string defId = JsonHelp.GetString(f, "def");
            mf.DefId = defId.Length > 0 ? data.DefId(defId) : -1;
            if (defId.Length > 0 && mf.DefId < 0) errors.Add(ctx + ": feature references unknown def '" + defId + "'.");

            mf.Count = JsonHelp.GetInt(f, "count", 1);
            mf.MinR = JsonHelp.GetInt(f, "minR", 6);
            mf.MaxR = JsonHelp.GetInt(f, "maxR", 16);
            mf.Tiles = JsonHelp.GetInt(f, "tiles", 40);
            string placement = JsonHelp.GetString(f, "placement", "annulus");
            if (string.Equals(placement, "centerBand", System.StringComparison.Ordinal)) mf.Placement = 1;
            else if (string.Equals(placement, "midRing", System.StringComparison.Ordinal)) mf.Placement = 2;
            else mf.Placement = 0;
            mf.Mirror = JsonHelp.GetBool(f, "mirror", true);
            into.Add(mf);
        }
    }

    // ------------------------------------------------------------- checksum ---

    /// <summary>
    /// FNV-1a over every def's numeric content in def-id order. Two installs with different
    /// content produce different checksums, which the M8 handshake and replay header reject.
    /// </summary>
    public static ulong ComputeChecksum(GameData data)
    {
        Fnv1a64Stream hash = new Fnv1a64Stream();
        using (BinaryWriter w = new BinaryWriter(hash, System.Text.Encoding.UTF8, true))
        {
            w.Write(SimInfo.StateVersion);
            w.Write(data.Defs.Length);
            for (int i = 0; i < data.Defs.Length; i++)
            {
                EntityDef d = data.Defs[i];
                w.Write(d.Id);
                w.Write((byte)d.Kind);
                w.Write((byte)d.Role);
                w.Write((uint)d.Flags);
                w.Write(d.Phase);
                w.Write(d.Hp);
                w.Write(d.Radius.Raw);
                w.Write(d.Los);
                w.Write((byte)d.Domain);
                w.Write(d.SpeedPerTick.Raw);
                w.Write(d.PopCost);
                w.Write(d.TrainTicks);
                for (int c = 0; c < SimConstants.RES_COUNT; c++) w.Write(d.Cost[c]);
                w.Write(d.ProducerDefId);
                w.Write(d.UpgradeToDefId);
                w.Write(d.Tier);
                for (int c = 0; c < ArmorClasses.Count; c++) { w.Write(d.Armor[c]); w.Write(d.HasArmorClass[c]); }
                w.Write(d.GatherRatePerTick.Raw);
                w.Write(d.CarryCap);
                w.Write(d.BuildRatePerTick.Raw);
                w.Write(d.TargetPriority);

                w.Write(d.Weapon != null);
                if (d.Weapon != null)
                {
                    WeaponDef wd = d.Weapon;
                    w.Write(wd.Range.Raw); w.Write(wd.MinRange.Raw);
                    w.Write(wd.WindupTicks); w.Write(wd.CooldownTicks);
                    w.Write(wd.ProjectileDefId); w.Write(wd.Accuracy);
                    w.Write(wd.ArcCos.Raw); w.Write(wd.Indirect);
                    for (int c = 0; c < ArmorClasses.Count; c++) w.Write(wd.Attacks[c]);
                }

                w.Write(d.Deploy != null);
                if (d.Deploy != null) { w.Write(d.Deploy.SetupTicks); w.Write(d.Deploy.PackTicks); }

                w.Write(d.Projectile != null);
                if (d.Projectile != null)
                {
                    ProjectileBlock p = d.Projectile;
                    w.Write((byte)p.Kind); w.Write(p.SpeedPerTick.Raw);
                    w.Write(p.SuppressionPulse); w.Write(p.SuppressionRadius.Raw);
                    w.Write(p.MaxLifetimeTicks);
                    w.Write(p.Blast != null);
                    if (p.Blast != null) { w.Write(p.Blast.Radius.Raw); w.Write(p.Blast.Craters); }
                }

                w.Write(d.Build != null);
                if (d.Build != null)
                {
                    BuildingBlock b = d.Build;
                    w.Write(b.FootprintW); w.Write(b.FootprintH); w.Write(b.BuildTicks);
                    w.Write(b.GarrisonCap); w.Write(b.Enclosed); w.Write(b.PopProvided);
                    w.Write(b.GarrisonFireCap); w.Write(b.RequiresTerrain);
                    for (int c = 0; c < SimConstants.RES_COUNT; c++) w.Write(b.DropOff[c]);
                    w.Write(b.TrainDefIds.Count);
                    for (int c = 0; c < b.TrainDefIds.Count; c++) w.Write(b.TrainDefIds[c]);
                }

                w.Write(d.Node != null);
                if (d.Node != null)
                {
                    w.Write((byte)d.Node.Kind); w.Write(d.Node.Resource);
                    w.Write(d.Node.Amount); w.Write(d.Node.Herdable);
                }
            }

            w.Write(data.Techs.Length);
            for (int i = 0; i < data.Techs.Length; i++)
            {
                TechDef t = data.Techs[i];
                w.Write(t.Id);
                w.Write(t.Phase);
                w.Write(t.BuildingDefId);
                w.Write(t.ResearchTicks);
                w.Write(t.AdvancesToPhase);
                for (int c = 0; c < SimConstants.RES_COUNT; c++) w.Write(t.Cost[c]);
                w.Write(t.Effects.Count);
                for (int c = 0; c < t.Effects.Count; c++)
                {
                    TechEffect fx = t.Effects[c];
                    w.Write((byte)fx.Kind);
                    w.Write(fx.StatSlot); w.Write(fx.Delta);
                    w.Write(fx.RateSlot); w.Write(fx.Factor.Raw);
                    w.Write((byte)fx.Flag); w.Write(fx.FlagValue);
                    w.Write(fx.ReplaceFromDefId); w.Write(fx.ReplaceToDefId);
                    w.Write(fx.Resource); w.Write(fx.Amount);
                    w.Write(fx.TargetDefIds.Length);
                    for (int k = 0; k < fx.TargetDefIds.Length; k++) w.Write(fx.TargetDefIds[k]);
                    w.Write(fx.TargetTechIds.Length);
                    for (int k = 0; k < fx.TargetTechIds.Length; k++) w.Write(fx.TargetTechIds[k]);
                }
            }

            w.Write(data.Factions.Length);
            for (int i = 0; i < data.Factions.Length; i++)
            {
                FactionDef f = data.Factions[i];
                w.Write(f.Id);
                w.Write(f.UniqueUnitDefId);
                w.Write(f.Bonuses.Count);
                w.Write(f.RemovedTechIndices.Count);
                w.Write(f.RemovedDefIndices.Count);
            }
        }
        return hash.Hash;
    }

    // ---------------------------------------------------------------- parsing ---

    private static MoveDomain ParseDomain(string s)
    {
        if (string.Equals(s, "Wheeled", System.StringComparison.OrdinalIgnoreCase)) return MoveDomain.Wheeled;
        if (string.Equals(s, "Tracked", System.StringComparison.OrdinalIgnoreCase)) return MoveDomain.Tracked;
        if (string.Equals(s, "Static", System.StringComparison.OrdinalIgnoreCase)) return MoveDomain.Static;
        return MoveDomain.Foot;
    }

    private static UnitRole ParseRole(string s, string ctx, List<string> errors)
    {
        UnitRole role;
        if (System.Enum.TryParse<UnitRole>(s, true, out role)) return role;
        errors.Add(ctx + ": unknown role '" + s + "'.");
        return UnitRole.None;
    }

    private static ProjectileKind ParseProjectileKind(string s)
    {
        ProjectileKind k;
        if (System.Enum.TryParse<ProjectileKind>(s, true, out k)) return k;
        return ProjectileKind.Bullet;
    }

    private static ResourceNodeKind ParseNodeKind(string s)
    {
        ResourceNodeKind k;
        if (System.Enum.TryParse<ResourceNodeKind>(s, true, out k)) return k;
        return ResourceNodeKind.None;
    }

    private static int ParseTerrain(string s, string ctx, List<string> errors)
    {
        TerrainType t;
        if (System.Enum.TryParse<TerrainType>(s, true, out t)) return (int)t;
        errors.Add(ctx + ": unknown terrain '" + s + "'.");
        return -1;
    }

    private static PlayerFlag ParsePlayerFlag(string s, string ctx, List<string> errors)
    {
        PlayerFlag f;
        if (System.Enum.TryParse<PlayerFlag>(s, true, out f) && f != PlayerFlag.Count) return f;
        errors.Add(ctx + ": unknown player flag '" + s + "'.");
        return PlayerFlag.GasMasks;
    }

    private static DefFlag ParseFlags(JsonElement el, string ctx, List<string> errors)
    {
        DefFlag flags = DefFlag.None;
        List<string> names = JsonHelp.GetStringList(el, "flags");
        for (int i = 0; i < names.Count; i++)
        {
            DefFlag f;
            if (System.Enum.TryParse<DefFlag>(names[i], true, out f)) flags |= f;
            else errors.Add(ctx + ": unknown def flag '" + names[i] + "'.");
        }
        return flags;
    }

    /// <summary>"attack.Ballistic", "armor.Blast", "hp", "range", "los", "accuracy", "cooldown", "minRange", "popCost".</summary>
    private static int ParseStatSlot(string s, string ctx, List<string> errors)
    {
        int dot = s.IndexOf('.');
        if (dot > 0)
        {
            string head = s.Substring(0, dot);
            string cls = s.Substring(dot + 1);
            int c = ArmorClasses.IndexOf(cls);
            if (c < 0) { errors.Add(ctx + ": unknown armor class '" + cls + "' in stat '" + s + "'."); return -1; }
            if (string.Equals(head, "attack", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.Attack(c);
            if (string.Equals(head, "armor", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.Armor(c);
            errors.Add(ctx + ": unknown stat head '" + head + "'.");
            return -1;
        }
        if (string.Equals(s, "hp", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.MaxHp;
        if (string.Equals(s, "range", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.Range;
        if (string.Equals(s, "minRange", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.MinRange;
        if (string.Equals(s, "los", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.Los;
        if (string.Equals(s, "accuracy", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.Accuracy;
        if (string.Equals(s, "cooldown", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.CooldownTicks;
        if (string.Equals(s, "popCost", System.StringComparison.OrdinalIgnoreCase)) return StatSlot.PopCost;
        errors.Add(ctx + ": unknown stat '" + s + "'.");
        return -1;
    }

    private static int ParseRateSlot(string s, string ctx, List<string> errors)
    {
        if (string.Equals(s, "speed", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.Speed;
        if (string.Equals(s, "workRate", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.WorkRate;
        if (string.Equals(s, "trainSpeed", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.TrainSpeed;
        if (string.Equals(s, "buildSpeed", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.BuildSpeed;
        if (string.Equals(s, "researchSpeed", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.ResearchSpeed;
        if (string.Equals(s, "cost", System.StringComparison.OrdinalIgnoreCase)) return RateSlot.CostMultiplier;
        errors.Add(ctx + ": unknown rate '" + s + "'.");
        return -1;
    }

    /// <summary>
    /// Villager-second value (DESIGN 4.2): Steel is weighted 1.6x because Steel income is
    /// slower and riskier, exactly as gold is in AoE2. Used by the AI's power estimates and
    /// by the M11 power-budget linter.
    /// </summary>
    private static int ComputeVsValue(EntityDef d)
    {
        int food = d.Cost[SimConstants.RES_FOOD];
        int wood = d.Cost[SimConstants.RES_WOOD];
        int steel = d.Cost[SimConstants.RES_STEEL];
        int fuel = d.Cost[SimConstants.RES_FUEL];
        return food + wood + (steel * 16 / 10) + (fuel * 20 / 10);
    }
}
