using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Entrenched.Sim;

namespace Entrenched.Cli;

// From inside Entrenched.Cli the bare name `Sim` binds to the NAMESPACE Entrenched.Sim:
// enclosing-namespace lookup beats the using-import above. The alias must live INSIDE the
// namespace declaration -- one placed with the usings above still loses to the namespace.
using Sim = Entrenched.Sim.Sim;

/// <summary>
/// The headless runner. Everything the sim can do without a window: the determinism gate,
/// replay verification, save inspection, performance measurement, content validation and
/// AI-versus-AI batches.
///
/// Exit codes: 0 pass, 1 fail. tools/gate.ps1 depends on that contract.
/// </summary>
public static class Program
{
    /// <summary>Hoisted so the mod-list split does not allocate a fresh array per call.</summary>
    private static readonly char[] ModListSeparators = { ';', ',' };

    public static int Main(string[] args)
    {
        if (args.Length == 0) { PrintUsage(); return 1; }

        string verb = args[0];
        try
        {
            switch (verb)
            {
                case "determinism": return Determinism(args);
                case "replay": return Replay(args);
                case "hash": return Hash(args);
                case "perf": return Perf(args);
                case "validate": return Validate(args);
                case "pin": return Pin(args);
                case "ai-battle": return AiBattle(args);
                case "diff": return Diff(args);
                case "scenario": return RunScenario(args);
                case "soak": return Soak(args);
                case "locale": return LocaleCheck(args);
                case "version":
                    Console.WriteLine("SimCore " + SimInfo.Version + " (state v" + SimInfo.StateVersion +
                                      ", net v" + SimInfo.NetVersion + ")");
                    return 0;
                default:
                    Console.WriteLine("unknown verb '" + verb + "'");
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("simcli failed: " + ex.Message);
            Console.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("simcli <verb> [options]");
        Console.WriteLine();
        Console.WriteLine("  determinism [--seed N] [--ticks N] [--update-golden]");
        Console.WriteLine("        runs the gate scenario twice, verifies save/load and replay, prints the hash");
        Console.WriteLine("  replay <file> [--verify]        replay a recording, report the first divergent tick");
        Console.WriteLine("  hash <save>                     print the state hash of a save file");
        Console.WriteLine("  perf [--ticks N] [--units N]    per-phase timing and per-tick allocation");
        Console.WriteLine("  validate [--data DIR] [--mods a;b]  load and validate content (+ mod overlays)");
        Console.WriteLine("        add --no-lint-fail to report power-budget outliers without failing");
        Console.WriteLine("  pin [--write]                   print (or record) the pinned constants");
        Console.WriteLine("  ai-battle --p1 <faction:difficulty> --p2 <...> [--games N] [--map ID]");
        Console.WriteLine("  diff <a.state> <b.state>        first differing field between two saves");
        Console.WriteLine("  scenario <file> [--ticks N]     load and run a scenario headlessly");
        Console.WriteLine("  soak [--matches N] [--minutes N] [--cap N] [--save-every N]");
        Console.WriteLine("        looped AI battles with paired-seed and save/load twins (M11-T3)");
        Console.WriteLine("  locale [--language en]          missing and unused locale keys (M11-T6)");
        Console.WriteLine("  version");
    }

    // ------------------------------------------------------------ arguments ---

    private static string? Option(string[] args, string name)
    {
        for (int i = 1; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.Ordinal)) return args[i + 1];
        return null;
    }

    private static bool Flag(string[] args, string name)
    {
        for (int i = 1; i < args.Length; i++)
            if (string.Equals(args[i], name, StringComparison.Ordinal)) return true;
        return false;
    }

    private static int IntOption(string[] args, string name, int fallback)
    {
        string? raw = Option(args, name);
        int v;
        if (raw != null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
        return fallback;
    }

    private static ulong UlongOption(string[] args, string name, ulong fallback)
    {
        string? raw = Option(args, name);
        ulong v;
        if (raw != null && ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
        return fallback;
    }

    // ----------------------------------------------------------- repo paths ---

    public static string RepoRoot()
    {
        DirectoryInfo? cur = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 10 && cur != null; i++)
        {
            if (File.Exists(Path.Combine(cur.FullName, "Entrenched.sln"))) return cur.FullName;
            cur = cur.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    public static string DataDirectory(string[] args)
    {
        string? explicitDir = Option(args, "--data");
        if (explicitDir != null) return explicitDir;
        return Path.Combine(RepoRoot(), "data");
    }

    // ---------------------------------------------------------- determinism ---

    private static int Determinism(string[] args)
    {
        ulong seed = UlongOption(args, "--seed", 20260824);
        int ticks = IntOption(args, "--ticks", GateScenario.DEFAULT_TICKS);

        Console.WriteLine("gate scenario: seed " + seed + ", " + ticks + " ticks, " +
                          GateScenario.PLAYERS + " players on " + GateScenario.MAP_SIZE + "^2");

        GameData data = GateScenario.BuildData();
        Console.WriteLine("data checksum: " + data.DataChecksum.ToString("X16"));

        bool ok = true;

        Stopwatch sw = Stopwatch.StartNew();
        GateScenario.RunResult a = GateScenario.Run(data, seed, ticks);
        long firstMs = sw.ElapsedMilliseconds;

        sw.Restart();
        GateScenario.RunResult b = GateScenario.Run(data, seed, ticks);
        long secondMs = sw.ElapsedMilliseconds;

        int divergedAt = -1;
        for (int t = 0; t < a.PerTickHash.Length && t < b.PerTickHash.Length; t++)
        {
            if (a.PerTickHash[t] != b.PerTickHash[t]) { divergedAt = t; break; }
        }

        if (divergedAt >= 0)
        {
            Console.WriteLine("FAIL two-runs-identical: diverged at tick " + divergedAt);
            Console.WriteLine("  run A " + a.PerTickHash[divergedAt].ToString("X16") +
                              "   run B " + b.PerTickHash[divergedAt].ToString("X16"));
            ok = false;
        }
        else
        {
            Console.WriteLine("PASS two-runs-identical  (" + firstMs + " ms / " + secondMs + " ms)");
        }

        // Replay verification.
        byte[] replayBytes = a.Replay.ToBytes(a.FinalHash, ticks);
        ReplayFile file = ReplayFile.FromBytes(replayBytes);
        if (!file.Ok)
        {
            Console.WriteLine("FAIL replay parse: " + file.Error);
            ok = false;
        }
        else
        {
            ReplayVerifyResult verdict = ReplayPlayer.Play(data, file, true);
            if (verdict.Ok) Console.WriteLine("PASS replay-identical    (" + file.Records.Count + " command records)");
            else
            {
                Console.WriteLine("FAIL replay-identical: first divergence at tick " + verdict.FirstDivergentTick);
                Console.WriteLine("  expected " + verdict.ExpectedHash.ToString("X16") +
                                  "   got " + verdict.ActualHash.ToString("X16"));
                ok = false;
            }
        }

        // Save / load continuation.
        if (SaveLoadMatches(data, seed, ticks / 2, ticks)) Console.WriteLine("PASS save-load-identical");
        else { Console.WriteLine("FAIL save-load-identical"); ok = false; }

        string hex = a.FinalHash.ToString("X16");
        Console.WriteLine("final hash: " + hex);

        // Golden hash.
        string goldenPath = Path.Combine(RepoRoot(), "sim", "SimCore.Tests", "pins", "golden_hash.txt");
        if (Flag(args, "--update-golden"))
        {
            WritePin(goldenPath, hex,
                "Final StateHash of GateScenario.Run(seed " + seed + ", " + ticks + " ticks).");
            Console.WriteLine("golden hash recorded in " + goldenPath);
        }
        else if (ticks == GateScenario.DEFAULT_TICKS)
        {
            string? pinned = ReadPin(goldenPath);
            if (pinned == null) Console.WriteLine("NOTE golden hash is PENDING; record it with --update-golden");
            else if (!string.Equals(pinned, hex, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("FAIL golden-hash: expected " + pinned + ", got " + hex);
                Console.WriteLine("  If a sim change legitimately caused this, update the pin IN THE SAME COMMIT");
                Console.WriteLine("  with a one-line justification. Never weaken the check.");
                ok = false;
            }
            else Console.WriteLine("PASS golden-hash");
        }

        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }

    private static bool SaveLoadMatches(GameData data, ulong seed, int saveAt, int total)
    {
        MatchConfig cfg = GateScenario.BuildConfig(seed);

        Sim reference = new Sim(data, cfg);
        for (int i = 0; i < total; i++) reference.Tick();
        ulong referenceHash = reference.StateHash();

        Sim twin = new Sim(data, cfg);
        for (int i = 0; i < saveAt; i++) twin.Tick();

        byte[] saved;
        using (MemoryStream ms = new MemoryStream()) { twin.Save(ms); saved = ms.ToArray(); }

        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(saved)) loaded = Sim.Load(data, ms);
        if (!loaded.Ok) { Console.WriteLine("  load error: " + loaded.Error); return false; }

        for (int i = saveAt; i < total; i++) loaded.Sim!.Tick();
        return loaded.Sim!.StateHash() == referenceHash;
    }

    // --------------------------------------------------------------- replay ---

    private static int Replay(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: simcli replay <file> [--verify]"); return 1; }
        string path = args[1];
        if (!File.Exists(path)) { Console.WriteLine("no such file: " + path); return 1; }

        ReplayFile file;
        using (FileStream fs = File.OpenRead(path)) file = ReplayFile.Read(fs);
        if (!file.Ok) { Console.WriteLine("bad replay: " + file.Error); return 1; }

        Console.WriteLine("replay: " + file.Records.Count + " command records, " +
                          file.CheckpointTicks.Count + " checkpoints, final tick " + file.FinalTick);

        GameData data = LoadDataForReplay(args, file);
        ReplayVerifyResult verdict = ReplayPlayer.Play(data, file, Flag(args, "--verify"));

        if (verdict.Error.Length > 0) { Console.WriteLine("FAIL " + verdict.Error); return 1; }

        Console.WriteLine("final hash: " + verdict.FinalHash.ToString("X16") +
                          " (recorded " + file.FinalHash.ToString("X16") + ")");

        if (verdict.Ok) { Console.WriteLine("PASS"); return 0; }

        Console.WriteLine("FAIL first divergence at tick " + verdict.FirstDivergentTick);
        Console.WriteLine("  expected " + verdict.ExpectedHash.ToString("X16") +
                          "   got " + verdict.ActualHash.ToString("X16"));
        return 1;
    }

    private static GameData LoadDataForReplay(string[] args, ReplayFile file)
    {
        GameData gate = GateScenario.BuildData();
        if (gate.DataChecksum == file.DataChecksum) return gate;

        string dir = DataDirectory(args);
        if (Directory.Exists(dir))
        {
            DataLoadResult result = DataLoader.Load(new FileDataProvider(dir));
            if (result.Data != null) return result.Data;
        }
        return gate;
    }

    // ----------------------------------------------------------------- hash ---

    private static int Hash(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: simcli hash <save>"); return 1; }
        string path = args[1];
        if (!File.Exists(path)) { Console.WriteLine("no such file: " + path); return 1; }

        GameData data = GateScenario.BuildData();
        SimLoadResult loaded;
        using (FileStream fs = File.OpenRead(path)) loaded = Sim.Load(data, fs);

        if (!loaded.Ok)
        {
            // Retry against shipped content: a save from a real match uses data/, not the gate roster.
            string dir = DataDirectory(args);
            if (Directory.Exists(dir))
            {
                DataLoadResult content = DataLoader.Load(new FileDataProvider(dir));
                if (content.Data != null)
                {
                    using (FileStream fs = File.OpenRead(path)) loaded = Sim.Load(content.Data, fs);
                }
            }
        }

        if (!loaded.Ok) { Console.WriteLine("FAIL " + loaded.Error); return 1; }

        Console.WriteLine("tick " + loaded.Sim!.State.Tick + "  hash " + loaded.Sim.StateHash().ToString("X16"));
        return 0;
    }

    // ----------------------------------------------------------------- perf ---

    private static int Perf(string[] args)
    {
        int ticks = IntOption(args, "--ticks", 2000);
        int unitsPerPlayer = IntOption(args, "--units", 200);
        ulong seed = UlongOption(args, "--seed", 1);

        GameData data = GateScenario.BuildData();
        MatchConfig cfg = GateScenario.BuildConfig(seed);
        cfg.MapWidth = 220;
        cfg.MapHeight = 220;
        cfg.PopCap = 4000;

        Sim sim = new Sim(data, cfg);
        int blob = data.DefId("blob");

        SimRng script = new SimRng(seed, 99);
        List<Command> batch = new List<Command>();
        for (int p = 0; p < GateScenario.PLAYERS; p++)
        {
            for (int i = 0; i < unitsPerPlayer; i++)
            {
                batch.Add(new DebugSpawnCommand
                {
                    PlayerId = p,
                    TargetPlayer = p,
                    DefId = blob,
                    Pos = FixVec2.TileCenter(2 + script.NextInt(216), 2 + script.NextInt(216)),
                    Count = 1,
                });
            }
        }
        sim.SubmitCommands(0, batch);

        // Warm up the JIT and the caches before measuring.
        for (int i = 0; i < 50; i++) sim.Tick();

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch sw = Stopwatch.StartNew();
        long[] tickMicros = new long[ticks];

        for (int i = 0; i < ticks; i++)
        {
            long start = sw.ElapsedTicks;
            sim.Tick();
            tickMicros[i] = (sw.ElapsedTicks - start) * 1000000 / Stopwatch.Frequency;
        }

        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Array.Sort(tickMicros);
        long total = 0;
        for (int i = 0; i < ticks; i++) total += tickMicros[i];

        int liveUnits = 0;
        for (int slot = 0; slot < sim.State.Entities.Count; slot++)
            if (sim.State.Entities[slot] != null) liveUnits++;

        Console.WriteLine("map 220^2, " + (GateScenario.PLAYERS * unitsPerPlayer) + " units spawned, " +
                          liveUnits + " entities live, " + ticks + " ticks");
        Console.WriteLine("  avg   " + (total / ticks) / 1000.0 + " ms");
        Console.WriteLine("  p50   " + tickMicros[ticks / 2] / 1000.0 + " ms");
        Console.WriteLine("  p99   " + tickMicros[ticks * 99 / 100] / 1000.0 + " ms");
        Console.WriteLine("  max   " + tickMicros[ticks - 1] / 1000.0 + " ms");
        Console.WriteLine("  alloc " + (allocAfter - allocBefore) / ticks + " bytes/tick (target: 0 steady state)");
        Console.WriteLine("budget (ground rules 9): 8 ms/tick at 1600 units on a mid-tier 2020 CPU");
        return 0;
    }

    // ------------------------------------------------------------- validate ---

    /// <summary>
    /// Campaigns are content too: a mission that names a scenario nobody can load is a broken
    /// build, and finding that out from a player is the expensive way.
    /// </summary>
    private static int ValidateCampaigns(FileDataProvider provider, GameData data)
    {
        List<string> errors = new List<string>();
        List<CampaignDef> campaigns = CampaignLoader.LoadAll(provider, errors);

        int missions = 0;
        for (int i = 0; i < campaigns.Count; i++)
        {
            missions += campaigns[i].Missions.Count;
            CampaignLoader.Validate(provider, data, campaigns[i], errors);
        }

        Console.WriteLine("  campaigns " + campaigns.Count + " (" + missions + " missions)");
        for (int i = 0; i < errors.Count; i++) Console.WriteLine("ERROR " + errors[i]);
        return errors.Count;
    }

    private static int Validate(string[] args)
    {
        string dir = DataDirectory(args);
        Console.WriteLine("validating " + dir);

        if (!Directory.Exists(dir)) { Console.WriteLine("FAIL no such directory"); return 1; }

        // Mod overlays stack in enable order, last wins per id (M9-T4). Validating WITH the mods
        // is the only validation that means anything for a modded install.
        List<IDataProvider> overlays = new List<IDataProvider>();
        string? modList = Option(args, "--mods");
        if (modList != null)
        {
            string[] mods = modList.Split(ModListSeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < mods.Length; i++)
            {
                string modDir = mods[i].Trim();
                if (!Path.IsPathRooted(modDir)) modDir = Path.Combine(RepoRoot(), "mods", modDir);
                if (!Directory.Exists(modDir)) { Console.WriteLine("FAIL no such mod: " + modDir); return 1; }
                Console.WriteLine("  overlay " + (i + 1) + ": " + modDir);
                overlays.Add(new FileDataProvider(modDir));
            }
        }

        DataLoadResult result = DataLoader.Load(new FileDataProvider(dir), overlays);
        for (int i = 0; i < result.Warnings.Count; i++) Console.WriteLine("WARN  " + result.Warnings[i]);
        for (int i = 0; i < result.Errors.Count; i++) Console.WriteLine("ERROR " + result.Errors[i]);

        if (!result.Ok) { Console.WriteLine("FAIL " + result.Errors.Count + " error(s)"); return 1; }

        GameData data = result.Data!;
        Console.WriteLine("  defs      " + data.DefCount + " (" + data.UnitDefIds.Length + " units, " +
                          data.BuildingDefIds.Length + " buildings)");
        Console.WriteLine("  techs     " + data.TechCount);
        Console.WriteLine("  factions  " + data.Factions.Length);
        Console.WriteLine("  maps      " + data.MapScripts.Length);
        Console.WriteLine("  checksum  " + data.DataChecksum.ToString("X16"));

        int lintFailures = PowerBudgetLint(data);

        int campaignErrors = ValidateCampaigns(new FileDataProvider(dir), data);
        if (campaignErrors > 0)
        {
            Console.WriteLine("FAIL " + campaignErrors + " campaign error(s)");
            return 1;
        }

        // The linter is CI-blocking by design (plan M11-T2): a silently suppressed outlier is
        // the failure mode it exists to prevent. --no-lint-fail is for the one case where the
        // curve itself is being re-fitted and the numbers are known to be in flux.
        if (lintFailures > 0 && !Flag(args, "--no-lint-fail"))
        {
            Console.WriteLine("FAIL " + lintFailures + " unit(s) off the cost curve without a budgetException");
            return 1;
        }

        Console.WriteLine("PASS");
        return 0;
    }

    /// <summary>
    /// The power-budget linter (M11-T2). It lints PRICING SANITY, not balance: the matrix does
    /// balance, and this catches the typo that made a unit cost a tenth of what it should.
    ///
    /// The "curve" is the MEDIAN power-per-cost index of the unit's own role class. Fitting to
    /// the shipped data rather than to a hand-written table means the reference moves when the
    /// designer moves a whole class on purpose, and stays put when one unit drifts — which is
    /// exactly the difference the linter is trying to detect. The median rather than the mean,
    /// because one badly mispriced unit would drag a mean far enough to hide itself.
    ///
    /// Deviation over 20% warns; over 40% fails the build UNLESS the def carries a written
    /// `budgetException`. A flagged-and-justified outlier (the Railway Gun) is fine; a silently
    /// suppressed one is not, which is why the exception field holds a sentence.
    /// </summary>
    private static int PowerBudgetLint(GameData data)
    {
        const int WarnPercent = 20;
        const int FailPercent = 40;

        // Index per def, and the budget CLASS each belongs to. Classes are coarser than roles
        // on purpose: a class with two members cannot have a median that means anything, and
        // most roles in this roster have two members.
        int[] index = new int[data.DefCount];
        int[] budgetClass = new int[data.DefCount];
        for (int i = 0; i < data.DefCount; i++) { index[i] = -1; budgetClass[i] = -1; }

        for (int i = 0; i < data.DefCount; i++)
        {
            EntityDef def = data.Def(i);
            if (def.Kind != EntityKind.Unit || !def.IsMilitary) continue;
            if (def.Weapon == null || def.VsValue <= 0) continue;

            int damage = 0;
            for (int c = 0; c < ArmorClasses.Count; c++) damage += def.Weapon.Attacks[c];
            if (damage <= 0) continue;

            int cooldown = SimMath.Max(1, def.Weapon.CooldownTicks);

            // Power is sustained damage times durability: the two things a cost has to buy.
            int power = damage * SimConstants.SIM_TPS / cooldown * def.Hp / 10;
            if (power <= 0) continue;

            int cls = BudgetClassOf(def.Role);
            if (cls < 0) continue;

            index[i] = power * 100 / def.VsValue;
            budgetClass[i] = cls;
        }

        int warnings = 0, failures = 0, linted = 0;

        for (int r = 0; r < BudgetClassNames.Length; r++)
        {
            List<int> sample = new List<int>();
            for (int i = 0; i < data.DefCount; i++)
                if (budgetClass[i] == r && index[i] > 0) sample.Add(index[i]);

            if (sample.Count == 0) continue;
            if (sample.Count < 3)
            {
                // Two points do not make a curve, and calling one of them an outlier would be
                // arithmetic rather than analysis.
                Console.WriteLine("  lint: " + BudgetClassNames[r] + " has only " + sample.Count +
                                  " comparable unit(s); no curve fitted");
                continue;
            }

            sample.Sort();
            int median = sample[sample.Count / 2];
            if (median <= 0) continue;

            for (int i = 0; i < data.DefCount; i++)
            {
                if (budgetClass[i] != r || index[i] <= 0) continue;
                linted++;

                int deviation = SimMath.Abs(index[i] - median) * 100 / median;
                if (deviation < WarnPercent) continue;

                EntityDef def = data.Def(i);
                string line = def.Id + ": power/cost " + index[i] + " vs " + BudgetClassNames[r] +
                              " median " + median + " (" + deviation + "% off)";

                if (deviation >= FailPercent && def.BudgetException.Length == 0)
                {
                    Console.WriteLine("LINT-FAIL " + line);
                    Console.WriteLine("          add a budgetException saying WHY, or fix the cost");
                    failures++;
                }
                else if (deviation >= FailPercent)
                {
                    Console.WriteLine("LINT-OK   " + line + " — " + def.BudgetException);
                }
                else
                {
                    Console.WriteLine("LINT-WARN " + line);
                    warnings++;
                }
            }
        }

        Console.WriteLine("  power-budget lint: " + linted + " unit(s) checked, " +
                          warnings + " warning(s), " + failures + " failure(s)");
        return failures;
    }

    private static readonly string[] BudgetClassNames =
    {
        "infantry", "support weapon", "mounted", "armour", "artillery",
    };

    /// <summary>
    /// Which cost curve a role is judged against, or -1 for roles that have no comparable peers
    /// (workers, medics, balloons — nothing to compare a supply truck's power to).
    /// </summary>
    private static int BudgetClassOf(UnitRole role)
    {
        switch (role)
        {
            case UnitRole.Infantry:
            case UnitRole.Grenadier:
            case UnitRole.Sniper:
                return 0;
            case UnitRole.MachineGun:
            case UnitRole.AntiTank:
            case UnitRole.Mortar:
                return 1;
            case UnitRole.Cavalry:
            case UnitRole.ArmoredCar:
                return 2;
            case UnitRole.Tank:
                return 3;
            case UnitRole.Artillery:
            case UnitRole.RailwayGun:
                return 4;
            default:
                return -1;
        }
    }

    // ------------------------------------------------------------------ pin ---

    private static int Pin(string[] args)
    {
        bool write = Flag(args, "--write");
        string pinsDir = Path.Combine(RepoRoot(), "sim", "SimCore.Tests", "pins");
        if (write) Directory.CreateDirectory(pinsDir);

        // 1. The RNG sequence.
        SimRng rng = new SimRng(42);
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(rng.NextUInt().ToString("X8", CultureInfo.InvariantCulture));
        }
        string rngLine = sb.ToString();
        Console.WriteLine("rng_pcg32   " + rngLine);
        if (write)
            WritePin(Path.Combine(pinsDir, "rng_pcg32.txt"), rngLine,
                     "First 8 outputs of new SimRng(42). Changing the algorithm invalidates every replay.");

        // 2. The golden hash.
        GameData data = GateScenario.BuildData();
        GateScenario.RunResult run = GateScenario.Run(data, 20260824, GateScenario.DEFAULT_TICKS, false);
        string golden = run.FinalHash.ToString("X16");
        Console.WriteLine("golden_hash " + golden);
        if (write)
            WritePin(Path.Combine(pinsDir, "golden_hash.txt"), golden,
                     "Final StateHash of GateScenario.Run(seed 20260824, " + GateScenario.DEFAULT_TICKS + " ticks).");

        Console.WriteLine("data_checksum " + data.DataChecksum.ToString("X16"));
        if (!write) Console.WriteLine("(pass --write to record these into sim/SimCore.Tests/pins/)");
        return 0;
    }

    private static void WritePin(string path, string value, string note)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine(value);
        sb.AppendLine("# " + note);
        sb.AppendLine("# Recorded by: simcli pin --write");
        sb.AppendLine("# When a legitimate sim change moves this, update it IN THE SAME COMMIT with a");
        sb.AppendLine("# one-line justification. Never weaken the test instead.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString());
    }

    private static string? ReadPin(string path)
    {
        if (!File.Exists(path)) return null;
        string[] lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("PENDING", StringComparison.Ordinal)) return null;
            return line;
        }
        return null;
    }

    // ------------------------------------------------------------ ai-battle ---

    private static int AiBattle(string[] args)
    {
        string p1 = Option(args, "--p1") ?? "germany:captain";
        string p2 = Option(args, "--p2") ?? "france:captain";
        int games = IntOption(args, "--games", 5);
        string mapId = Option(args, "--map") ?? "picardy";
        int capMinutes = IntOption(args, "--cap", 60);
        string? csvPath = Option(args, "--csv");

        string dir = DataDirectory(args);
        DataLoadResult content = DataLoader.Load(new FileDataProvider(dir));
        if (!content.Ok)
        {
            for (int i = 0; i < content.Errors.Count; i++) Console.WriteLine("ERROR " + content.Errors[i]);
            return 1;
        }
        GameData data = content.Data!;

        StringBuilder csv = new StringBuilder();
        csv.AppendLine("game,seed,winner,kind,minutes,p1_pop,p2_pop,p1_army,p2_army,desync");

        int p1Wins = 0, p2Wins = 0, draws = 0, desyncs = 0;

        for (int g = 0; g < games; g++)
        {
            ulong seed = (ulong)(1000 + g * 7919);
            MatchConfig cfg = BuildAiConfig(data, p1, p2, mapId, seed);

            Sim sim = new Sim(data, cfg);
            int capTicks = capMinutes * SimConstants.TICKS_PER_MINUTE;
            while (!sim.State.Victory.Decided && sim.State.Tick < capTicks) sim.Tick();

            // Paired-seed re-run: an identical config must produce an identical final hash.
            Sim twin = new Sim(data, cfg);
            while (twin.State.Tick < sim.State.Tick) twin.Tick();
            bool desync = twin.StateHash() != sim.StateHash();
            if (desync) desyncs++;

            int winner = sim.State.Victory.Decided ? sim.State.Victory.WinningTeam : -1;
            if (winner == 0) p1Wins++;
            else if (winner == 1) p2Wins++;
            else draws++;

            csv.AppendLine(g + "," + seed + "," + winner + "," + (int)sim.State.Victory.Kind + "," +
                           (sim.State.Tick / SimConstants.TICKS_PER_MINUTE) + "," +
                           sim.State.Players[0].PopUsed + "," + sim.State.Players[1].PopUsed + "," +
                           AiStrategy.OwnArmyValue(sim.State, data, 0) + "," +
                           AiStrategy.OwnArmyValue(sim.State, data, 1) + "," +
                           (desync ? 1 : 0));

            Console.WriteLine("game " + g + ": winner team " + winner + " after " +
                              (sim.State.Tick / SimConstants.TICKS_PER_MINUTE) + " min" +
                              (desync ? "  *** DESYNC ***" : ""));
        }

        Console.WriteLine();
        Console.WriteLine(p1 + " " + p1Wins + " - " + p2Wins + " " + p2 + "   (draws " + draws + ")");
        Console.WriteLine("desyncs: " + desyncs);

        if (csvPath != null) { File.WriteAllText(csvPath, csv.ToString()); Console.WriteLine("csv: " + csvPath); }

        return desyncs == 0 ? 0 : 1;
    }

    /// <summary>
    /// The soak run (M11-T3): looped AI battles over rotating maps, factions and player counts,
    /// with a paired-seed twin and a save/load fuzz twin on every match.
    ///
    /// The three failures it exists to catch are the three the plan names: a desync (the twin
    /// hash diverges), a save/load bug (the fuzz twin diverges from the uninterrupted run), and
    /// a leak (managed heap growth across matches). It reports every one of them and keeps
    /// going, because a soak that stops at the first fault tells you about one fault.
    ///
    /// Duration is given in MATCHES, not hours: a run has to be reproducible, and a wall-clock
    /// budget makes the workload depend on the machine that ran it. --minutes is available for
    /// the overnight case and simply stops starting new matches once the budget is spent.
    /// </summary>
    private static int Soak(string[] args)
    {
        int matches = IntOption(args, "--matches", 20);
        int budgetMinutes = IntOption(args, "--minutes", 0);
        int capMinutes = IntOption(args, "--cap", 45);
        int saveEverySeconds = IntOption(args, "--save-every", 30);
        ulong seed0 = (ulong)IntOption(args, "--seed", 20260824);
        bool quiet = Flag(args, "--quiet");

        string dir = DataDirectory(args);
        DataLoadResult content = DataLoader.Load(new FileDataProvider(dir));
        if (!content.Ok)
        {
            for (int i = 0; i < content.Errors.Count; i++) Console.WriteLine("ERROR " + content.Errors[i]);
            return 1;
        }
        GameData data = content.Data!;

        if (data.Factions.Length == 0) { Console.WriteLine("FAIL no factions"); return 1; }
        if (data.MapScripts.Length == 0) { Console.WriteLine("FAIL no map scripts"); return 1; }

        AiDifficulty[] difficulties =
        {
            AiDifficulty.Sergeant, AiDifficulty.Captain, AiDifficulty.General, AiDifficulty.Marshal,
        };
        int[] sizes = { 112, 144, 188 };
        int[] playerCounts = { 2, 4, 8 };

        long startedMs = Environment.TickCount64;
        long budgetMs = (long)budgetMinutes * 60L * 1000L;

        int desyncs = 0, saveFaults = 0, exceptions = 0, played = 0;
        long baselineBytes = 0;

        Console.WriteLine("soak: " + matches + " matches, cap " + capMinutes + " min each" +
                          (budgetMinutes > 0 ? ", wall budget " + budgetMinutes + " min" : ""));

        for (int m = 0; m < matches; m++)
        {
            if (budgetMs > 0 && Environment.TickCount64 - startedMs > budgetMs)
            {
                Console.WriteLine("soak: wall-clock budget spent after " + played + " matches");
                break;
            }

            ulong seed = seed0 + (ulong)(m * 7919);
            int players = playerCounts[m % playerCounts.Length];
            int size = sizes[(m / playerCounts.Length) % sizes.Length];
            string mapId = data.MapScripts[m % data.MapScripts.Length].Id;

            MatchConfig cfg = BuildSoakConfig(data, players, size, mapId, seed, difficulties, m);

            try
            {
                SoakResult result = RunSoakMatch(data, cfg, capMinutes, saveEverySeconds);
                played++;

                if (result.Desync) desyncs++;
                if (result.SaveFault) saveFaults++;

                if (!quiet || result.Desync || result.SaveFault)
                {
                    Console.WriteLine("  match " + m + ": " + players + "p " + size + "^2 " + mapId +
                                      " seed " + seed + " -> tick " + result.Ticks +
                                      " hash " + result.Hash.ToString("X16") +
                                      (result.Desync ? "  *** DESYNC ***" : "") +
                                      (result.SaveFault ? "  *** SAVE/LOAD DIVERGED at tick " +
                                                          result.SaveFaultTick + " ***" : ""));
                }
            }
            catch (Exception ex)
            {
                exceptions++;
                Console.WriteLine("  match " + m + ": *** EXCEPTION *** " + ex.GetType().Name + ": " + ex.Message);
            }

            // Managed heap after a full collect. The sim allocates during setup and should be
            // flat between matches; a rising floor is the leak this run is looking for.
            long bytes = GC.GetTotalMemory(true);
            if (m == 0) baselineBytes = bytes;
            if (!quiet)
                Console.WriteLine("    heap " + (bytes / 1024) + " KB (" +
                                  ((bytes - baselineBytes) / 1024) + " KB vs first match)");
        }

        long finalBytes = GC.GetTotalMemory(true);
        long growthKb = (finalBytes - baselineBytes) / 1024;

        Console.WriteLine();
        Console.WriteLine("matches played  " + played);
        Console.WriteLine("desyncs         " + desyncs);
        Console.WriteLine("save faults     " + saveFaults);
        Console.WriteLine("exceptions      " + exceptions);
        Console.WriteLine("heap growth     " + growthKb + " KB");

        bool leaking = played >= 4 && growthKb > 8192;
        if (leaking) Console.WriteLine("WARN heap grew more than 8 MB across the run; check for retained state");

        if (desyncs == 0 && saveFaults == 0 && exceptions == 0)
        {
            Console.WriteLine("PASS");
            return 0;
        }

        Console.WriteLine("FAIL");
        return 1;
    }

    private struct SoakResult
    {
        public int Ticks;
        public ulong Hash;
        public bool Desync;
        public bool SaveFault;
        public int SaveFaultTick;
    }

    /// <summary>
    /// Runs one match three ways at once: the reference run, a paired-seed twin, and a twin that
    /// is saved and reloaded every N seconds of game time. All three must agree tick for tick.
    /// </summary>
    private static SoakResult RunSoakMatch(GameData data, MatchConfig cfg, int capMinutes, int saveEverySeconds)
    {
        SoakResult result = default;
        result.SaveFaultTick = -1;

        int capTicks = capMinutes * SimConstants.TICKS_PER_MINUTE;
        int saveEveryTicks = Math.Max(1, saveEverySeconds * SimConstants.SIM_TPS);

        Sim reference = new Sim(data, cfg);
        Sim fuzz = new Sim(data, cfg.Clone());

        while (!reference.State.Victory.Decided && reference.State.Tick < capTicks)
        {
            reference.Tick();
            fuzz.Tick();

            if (fuzz.State.Tick % saveEveryTicks != 0) continue;

            // Save, reload into a fresh Sim, and keep playing on the reloaded one. A save format
            // bug shows up as a hash divergence within a few ticks of the reload, which is why
            // the comparison happens every cycle rather than only at the end.
            byte[] saved;
            using (MemoryStream stream = new MemoryStream())
            {
                fuzz.Save(stream);
                saved = stream.ToArray();
            }

            SimLoadResult loaded;
            using (MemoryStream stream = new MemoryStream(saved)) loaded = Sim.Load(data, stream);

            if (!loaded.Ok)
            {
                // A save that will not load is the same class of fault as one that loads wrong.
                if (!result.SaveFault)
                {
                    result.SaveFault = true;
                    result.SaveFaultTick = reference.State.Tick;
                }
                continue;
            }

            fuzz = loaded.Sim!;

            if (fuzz.StateHash() == reference.StateHash()) continue;
            if (!result.SaveFault)
            {
                result.SaveFault = true;
                result.SaveFaultTick = reference.State.Tick;
            }
        }

        Sim twin = new Sim(data, cfg.Clone());
        while (twin.State.Tick < reference.State.Tick) twin.Tick();

        result.Ticks = reference.State.Tick;
        result.Hash = reference.StateHash();
        result.Desync = twin.StateHash() != result.Hash;
        return result;
    }

    private static MatchConfig BuildSoakConfig(GameData data, int players, int size, string mapId,
                                               ulong seed, AiDifficulty[] difficulties, int rotation)
    {
        MatchConfig cfg = new MatchConfig
        {
            MapWidth = size,
            MapHeight = size,
            Seed = seed,
            MapScriptId = data.MapScriptIdOf(mapId),
            PopCap = 200,
            VictoryConquest = true,
            VictoryMonument = true,
            VictorySupplyControl = true,
        };

        cfg.Players = new PlayerSetup[players];
        for (int i = 0; i < players; i++)
        {
            PlayerSetup p = default;
            p.FactionId = (rotation + i) % data.Factions.Length;
            p.Team = i % 2;
            p.ColorIndex = i;
            p.IsAi = true;
            p.AiDifficulty = difficulties[(rotation + i) % difficulties.Length];
            cfg.Players[i] = p;
        }
        return cfg;
    }

    /// <summary>
    /// The localization check (M11-T6): every key the game will ever show a player must exist in
    /// the locale file, and every string in the locale file should be reachable.
    ///
    /// Missing keys are an ERROR because they reach the player as bracketed key names. Unused
    /// keys are only a warning: a translator wants to know, but a string that is no longer shown
    /// hurts nobody, and cutting it is a content decision rather than a build failure.
    /// </summary>
    private static int LocaleCheck(string[] args)
    {
        string dir = DataDirectory(args);
        string language = Option(args, "--language") ?? "en";

        DataLoadResult content = DataLoader.Load(new FileDataProvider(dir));
        if (!content.Ok)
        {
            for (int i = 0; i < content.Errors.Count; i++) Console.WriteLine("ERROR " + content.Errors[i]);
            return 1;
        }
        GameData data = content.Data!;
        FileDataProvider provider = new FileDataProvider(dir);

        HashSet<string> present = ReadLocaleKeys(dir, language);
        if (present.Count == 0)
        {
            Console.WriteLine("FAIL data/locale/" + language + ".json has no strings");
            return 1;
        }

        HashSet<string> required = new HashSet<string>();
        List<string> errors = new List<string>();

        for (int f = 0; f < data.Factions.Length; f++) required.Add(data.Factions[f].NameKey);

        List<string> campaignErrors = new List<string>();
        List<CampaignDef> campaigns = CampaignLoader.LoadAll(provider, campaignErrors);
        for (int i = 0; i < campaignErrors.Count; i++) errors.Add(campaignErrors[i]);

        for (int c = 0; c < campaigns.Count; c++)
        {
            CampaignDef campaign = campaigns[c];
            required.Add(campaign.NameKey);
            required.Add(campaign.DescriptionKey);

            for (int m = 0; m < campaign.Missions.Count; m++)
            {
                MissionDef mission = campaign.Missions[m];
                required.Add(mission.BriefingKey);
                required.Add(mission.HistoricalKey);
                required.Add("mission." + mission.Id + ".name");
                for (int s = 0; s < mission.SlidesBefore.Count; s++) required.Add(mission.SlidesBefore[s]);
                for (int s = 0; s < mission.SlidesAfter.Count; s++) required.Add(mission.SlidesAfter[s]);

                string text;
                if (!provider.TryRead(mission.ScenarioPath, out text)) continue;

                ScenarioDoc doc = ScenarioLoader.Load(text, data);
                CollectLocaleKeys(doc, required);
            }
        }

        // Standalone scenarios ship with the game too, and their text has to be translated.
        IReadOnlyList<string> scenarios = provider.ListJson("scenarios");
        for (int i = 0; i < scenarios.Count; i++)
        {
            string text;
            if (!provider.TryRead(scenarios[i], out text)) continue;
            ScenarioDoc doc = ScenarioLoader.Load(text, data);
            CollectLocaleKeys(doc, required);
        }

        List<string> missing = new List<string>();
        foreach (string key in required)
        {
            if (key.Length == 0) continue;
            if (!present.Contains(key)) missing.Add(key);
        }
        missing.Sort(StringComparer.Ordinal);

        List<string> unused = new List<string>();
        foreach (string key in present)
            if (!required.Contains(key)) unused.Add(key);
        unused.Sort(StringComparer.Ordinal);

        Console.WriteLine("locale " + language + ": " + present.Count + " strings, " +
                          required.Count + " keys referenced");

        for (int i = 0; i < unused.Count; i++) Console.WriteLine("WARN  unused string '" + unused[i] + "'");
        for (int i = 0; i < missing.Count; i++) Console.WriteLine("ERROR missing key '" + missing[i] + "'");
        for (int i = 0; i < errors.Count; i++) Console.WriteLine("ERROR " + errors[i]);

        if (missing.Count > 0 || errors.Count > 0)
        {
            Console.WriteLine("FAIL " + (missing.Count + errors.Count) + " problem(s)");
            return 1;
        }

        Console.WriteLine("PASS");
        return 0;
    }

    /// <summary>Locale keys a scenario will show, found through the trigger schema.</summary>
    private static void CollectLocaleKeys(ScenarioDoc doc, HashSet<string> into)
    {
        for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
        {
            TriggerDef trigger = doc.Scenario.Triggers[t];

            for (int c = 0; c < trigger.Conditions.Count; c++)
            {
                TriggerSpec spec = TriggerSchema.Condition(trigger.Conditions[c].Kind);
                AddLocaleParam(into, spec.A, trigger.Conditions[c].P.A);
                AddLocaleParam(into, spec.B, trigger.Conditions[c].P.B);
                AddLocaleParam(into, spec.C, trigger.Conditions[c].P.C);
                AddLocaleParam(into, spec.D, trigger.Conditions[c].P.D);
            }

            for (int e = 0; e < trigger.Effects.Count; e++)
            {
                TriggerSpec spec = TriggerSchema.Effect(trigger.Effects[e].Kind);
                AddLocaleParam(into, spec.A, trigger.Effects[e].P.A);
                AddLocaleParam(into, spec.B, trigger.Effects[e].P.B);
                AddLocaleParam(into, spec.C, trigger.Effects[e].P.C);
                AddLocaleParam(into, spec.D, trigger.Effects[e].P.D);
            }
        }
    }

    private static void AddLocaleParam(HashSet<string> into, ParamSpec spec, int value)
    {
        if (spec.Type != ParamType.LocaleKey || value == 0) return;
        into.Add(value.ToString(CultureInfo.InvariantCulture));
    }

    private static HashSet<string> ReadLocaleKeys(string dataDir, string language)
    {
        HashSet<string> keys = new HashSet<string>();
        string path = Path.Combine(dataDir, "locale", language + ".json");
        if (!File.Exists(path)) return keys;

        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }))
        {
            JsonElement strings;
            if (!doc.RootElement.TryGetProperty("strings", out strings)) return keys;
            if (strings.ValueKind != JsonValueKind.Object) return keys;
            foreach (JsonProperty entry in strings.EnumerateObject()) keys.Add(entry.Name);
        }
        return keys;
    }

    private static MatchConfig BuildAiConfig(GameData data, string p1, string p2, string mapId, ulong seed)
    {
        MatchConfig cfg = new MatchConfig
        {
            MapWidth = 144,
            MapHeight = 144,
            Seed = seed,
            MapScriptId = data.MapScriptIdOf(mapId),
            PopCap = 200,
            VictoryConquest = true,
            VictoryMonument = false,
            VictorySupplyControl = false,
        };
        cfg.Players = new PlayerSetup[2];
        cfg.Players[0] = ParseSlot(data, p1, 0);
        cfg.Players[1] = ParseSlot(data, p2, 1);
        return cfg;
    }

    private static PlayerSetup ParseSlot(GameData data, string spec, int team)
    {
        string faction = spec;
        string difficulty = "captain";
        int colon = spec.IndexOf(':');
        if (colon > 0) { faction = spec.Substring(0, colon); difficulty = spec.Substring(colon + 1); }

        PlayerSetup p = default;
        p.FactionId = data.FactionIdOf(faction);
        p.Team = team;
        p.ColorIndex = team;
        p.IsAi = true;

        AiDifficulty parsed;
        p.AiDifficulty = Enum.TryParse<AiDifficulty>(difficulty, true, out parsed) ? parsed : AiDifficulty.Captain;
        return p;
    }

    // -------------------------------------------------------------- scenario ---

    /// <summary>
    /// Loads a scenario and runs it headlessly (M9/M10). This is the fastest way to know a
    /// mission is not broken: it exercises the whole data path — content, scenario format,
    /// placement, triggers, victory — without opening a window.
    /// </summary>
    private static int RunScenario(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: simcli scenario <file> [--ticks N]"); return 1; }

        string path = args[1];
        if (!File.Exists(path))
        {
            string candidate = Path.Combine(DataDirectory(args), "scenarios", path);
            if (File.Exists(candidate)) path = candidate;
            else { Console.WriteLine("no such scenario: " + path); return 1; }
        }

        DataLoadResult content = DataLoader.Load(new FileDataProvider(DataDirectory(args)));
        if (!content.Ok)
        {
            for (int i = 0; i < content.Errors.Count; i++) Console.WriteLine("ERROR " + content.Errors[i]);
            return 1;
        }
        GameData data = content.Data!;

        ScenarioDoc doc = ScenarioLoader.Load(File.ReadAllText(path), data);
        if (!doc.Ok)
        {
            for (int i = 0; i < doc.Errors.Count; i++) Console.WriteLine("ERROR " + doc.Errors[i]);
            Console.WriteLine("FAIL " + doc.Errors.Count + " scenario error(s)");
            return 1;
        }

        Console.WriteLine("scenario '" + doc.Id + "'");
        Console.WriteLine("  map        " + doc.Config.MapWidth + "x" + doc.Config.MapHeight +
                          " seed " + doc.Config.Seed);
        Console.WriteLine("  players    " + doc.Config.PlayerCount);
        Console.WriteLine("  entities   " + doc.Entities.Count);
        Console.WriteLine("  areas      " + doc.Scenario.Areas.Count);
        Console.WriteLine("  triggers   " + doc.Scenario.Triggers.Count);
        Console.WriteLine("  checksum   " + doc.Scenario.Checksum.ToString("X16"));

        Sim sim = new Sim(data, doc.Config);
        ScenarioLoader.ApplyTo(sim, data, doc);

        int ticks = IntOption(args, "--ticks", 20 * SimConstants.TICKS_PER_MINUTE);
        int fired = 0;

        for (int t = 0; t < ticks && !sim.State.Victory.Decided; t++) sim.Tick();

        for (int i = 0; i < sim.State.Triggers.Count; i++) if (sim.State.Triggers[i].Fired) fired++;

        Console.WriteLine();
        Console.WriteLine("ran " + sim.State.Tick + " ticks (" +
                          (sim.State.Tick / SimConstants.TICKS_PER_MINUTE) + " min)");
        Console.WriteLine("  triggers fired  " + fired + "/" + sim.State.Triggers.Count);
        Console.WriteLine("  victory         " + (sim.State.Victory.Decided
                            ? "team " + sim.State.Victory.WinningTeam + " by " + sim.State.Victory.Kind
                            : "undecided"));
        Console.WriteLine("  final hash      " + sim.StateHash().ToString("X16"));

        // A mission where nothing ever fires is almost always broken rather than subtle.
        if (sim.State.Triggers.Count > 0 && fired == 0)
        {
            Console.WriteLine("WARN no trigger fired in " + ticks + " ticks — check the conditions");
        }

        Console.WriteLine("PASS");
        return 0;
    }

    // ------------------------------------------------------------------ diff ---

    /// <summary>
    /// M8-T5's forensics tool: the first differing FIELD between two saves. It reuses the exact
    /// serializer field order, so the dump can never drift away from the binary format.
    /// </summary>
    private static int Diff(string[] args)
    {
        if (args.Length < 3) { Console.WriteLine("usage: simcli diff <a.state> <b.state>"); return 1; }

        byte[] a = File.ReadAllBytes(args[1]);
        byte[] b = File.ReadAllBytes(args[2]);

        int limit = Math.Min(a.Length, b.Length);
        int firstByte = -1;
        for (int i = 0; i < limit; i++) if (a[i] != b[i]) { firstByte = i; break; }

        if (firstByte < 0 && a.Length == b.Length) { Console.WriteLine("identical"); return 0; }
        if (firstByte < 0) firstByte = limit;

        Console.WriteLine("first differing byte at offset " + firstByte +
                          " (a=" + a.Length + " bytes, b=" + b.Length + " bytes)");

        GameData data = GateScenario.BuildData();
        string labelA = DescribeAt(data, a, firstByte);
        string labelB = DescribeAt(data, b, firstByte);
        Console.WriteLine("  a: " + labelA);
        Console.WriteLine("  b: " + labelB);
        return 1;
    }

    private static string DescribeAt(GameData data, byte[] bytes, int offset)
    {
        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(bytes)) loaded = Sim.Load(data, ms);
        if (!loaded.Ok) return "unreadable (" + loaded.Error + ")";

        SimState s = loaded.Sim!.State;
        StringBuilder sb = new StringBuilder();
        sb.Append("tick ").Append(s.Tick);
        sb.Append(", rng ").Append(s.Rng.State.ToString("X16"));
        sb.Append(", nextSpawn ").Append(s.NextSpawnId);
        sb.Append(", entities ").Append(s.Entities.Count);
        sb.Append(", mapVersion ").Append(s.Map.MapVersion);
        return sb.ToString();
    }
}
