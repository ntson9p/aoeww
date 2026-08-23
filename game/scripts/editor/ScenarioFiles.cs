using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Where scenarios live and how they are packed for sharing (M9-T1 / M9-T5).
///
/// Sharing v1 IS a file: <c>.ewscn</c> is a zip holding <c>scenario.json</c>, a generated
/// <c>preview.png</c> and an optional <c>locale/en.json</c>. Keeping the interface at "share =
/// file" is what lets Workshop and mod.io stay post-1.0 without redesigning anything: the
/// multiplayer lobby transfers the same bytes.
/// </summary>
public static class ScenarioFiles
{
    public const string Extension = ".json";
    public const string PackageExtension = ".ewscn";

    /// <summary>Documents/Entrenched/scenarios, created on demand; user:// if there is no Documents.</summary>
    public static string ScenarioDirectory()
    {
        string root;
        try
        {
            root = OS.GetSystemDir(OS.SystemDir.Documents);
        }
        catch (System.Exception)
        {
            root = "";
        }

        if (string.IsNullOrEmpty(root)) root = ProjectSettings.GlobalizePath("user://");

        string dir = Path.Combine(root, "Entrenched", "scenarios");
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (IOException)
        {
            dir = ProjectSettings.GlobalizePath("user://");
        }
        return dir;
    }

    public static string PathFor(string name, string extension)
    {
        string safe = Sanitize(name);
        if (safe.Length == 0) safe = "untitled";
        return Path.Combine(ScenarioDirectory(), safe + extension);
    }

    /// <summary>Ids become file names, so anything a path cannot hold becomes an underscore.</summary>
    public static string Sanitize(string name)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
            sb.Append(ok ? c : '_');
        }
        return sb.ToString();
    }

    public static List<string> ListScenarios()
    {
        List<string> names = new List<string>();
        try
        {
            string dir = ScenarioDirectory();
            string[] files = Directory.GetFiles(dir, "*" + Extension);
            for (int i = 0; i < files.Length; i++) names.Add(Path.GetFileNameWithoutExtension(files[i]));
            string[] packages = Directory.GetFiles(dir, "*" + PackageExtension);
            for (int i = 0; i < packages.Length; i++) names.Add(Path.GetFileName(packages[i]));
        }
        catch (IOException)
        {
            // A missing or unreadable folder is an empty list, not a crash on the way to the editor.
        }
        names.Sort(System.StringComparer.Ordinal);
        return names;
    }

    // -------------------------------------------------------------- plain files ---

    public static bool SaveJson(ScenarioDoc doc, GameData data, string path, out string error)
    {
        error = "";
        try
        {
            File.WriteAllText(path, ScenarioWriter.Write(doc, data));
            return true;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (System.UnauthorizedAccessException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static ScenarioDoc? LoadJson(string path, GameData data, out string error)
    {
        error = "";
        try
        {
            ScenarioDoc doc = ScenarioLoader.Load(File.ReadAllText(path), data);
            if (doc.Ok) return doc;
            error = doc.Errors.Count > 0 ? doc.Errors[0] : "unknown scenario error";
            return null;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    // ------------------------------------------------------------- .ewscn packs ---

    /// <summary>
    /// Packs a scenario for sharing. The preview is generated from the document's own tiles, so
    /// a pack always looks like the map it contains — there is no separate screenshot step to
    /// forget.
    /// </summary>
    public static bool Export(ScenarioDoc doc, GameData data, string path, out string error)
    {
        error = "";
        try
        {
            if (File.Exists(path)) File.Delete(path);

            using (FileStream stream = new FileStream(path, FileMode.CreateNew))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "scenario.json", System.Text.Encoding.UTF8.GetBytes(ScenarioWriter.Write(doc, data)));

                byte[]? preview = RenderPreviewPng(doc);
                if (preview != null) WriteEntry(zip, "preview.png", preview);

                string localePath = Path.Combine(ScenarioDirectory(), Sanitize(doc.Id) + ".locale.json");
                if (File.Exists(localePath)) WriteEntry(zip, "locale/en.json", File.ReadAllBytes(localePath));
            }
            return true;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (System.UnauthorizedAccessException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static ScenarioDoc? Import(string path, GameData data, out string error)
    {
        error = "";
        try
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry? entry = zip.GetEntry("scenario.json");
                if (entry == null) { error = "package has no scenario.json"; return null; }

                string json;
                using (StreamReader reader = new StreamReader(entry.Open()))
                {
                    json = reader.ReadToEnd();
                }

                ZipArchiveEntry? locale = zip.GetEntry("locale/en.json");
                ScenarioDoc doc = ScenarioLoader.Load(json, data);
                if (!doc.Ok)
                {
                    error = doc.Errors.Count > 0 ? doc.Errors[0] : "unknown scenario error";
                    return null;
                }

                // A shared mission carries its own strings; drop them beside the scenario so the
                // locale lookup finds them exactly as it would for a hand-authored mission.
                if (locale != null)
                {
                    using (Stream source = locale.Open())
                    using (FileStream target = new FileStream(
                        Path.Combine(ScenarioDirectory(), Sanitize(doc.Id) + ".locale.json"), FileMode.Create))
                    {
                        source.CopyTo(target);
                    }
                }
                return doc;
            }
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return null;
        }
        catch (InvalidDataException ex)
        {
            error = "not a valid .ewscn package: " + ex.Message;
            return null;
        }
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] bytes)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using (Stream stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>One pixel per tile, capped so a 220-square map still makes a small thumbnail.</summary>
    private static byte[]? RenderPreviewPng(ScenarioDoc doc)
    {
        ScenarioTiles? tiles = doc.Tiles;
        if (tiles == null || tiles.W <= 0 || tiles.H <= 0) return null;

        Image image = Image.CreateEmpty(tiles.W, tiles.H, false, Image.Format.Rgba8);
        for (int y = 0; y < tiles.H; y++)
        {
            for (int x = 0; x < tiles.W; x++)
            {
                int i = y * tiles.W + x;
                Color color = PreviewColor((TerrainType)tiles.Terrain[i]);
                float lift = 1.0f + tiles.Elevation[i] * 0.045f;
                image.SetPixel(x, y, new Color(color.R * lift, color.G * lift, color.B * lift));
            }
        }

        for (int i = 0; i < doc.Entities.Count; i++)
        {
            PlacedEntity e = doc.Entities[i];
            if (e.TileX < 0 || e.TileY < 0 || e.TileX >= tiles.W || e.TileY >= tiles.H) continue;
            image.SetPixel(e.TileX, e.TileY, FixConvert.ColorFor(e.Player));
        }

        return image.SavePngToBuffer();
    }

    private static Color PreviewColor(TerrainType terrain)
    {
        switch (terrain)
        {
            case TerrainType.Mud: return new Color(0.34f, 0.29f, 0.22f);
            case TerrainType.Forest: return new Color(0.19f, 0.28f, 0.17f);
            case TerrainType.Water: return new Color(0.16f, 0.26f, 0.38f);
            case TerrainType.Road: return new Color(0.44f, 0.40f, 0.33f);
            case TerrainType.OilSeep: return new Color(0.14f, 0.13f, 0.16f);
            case TerrainType.OreField: return new Color(0.33f, 0.30f, 0.34f);
            case TerrainType.Chalk: return new Color(0.56f, 0.55f, 0.48f);
            default: return new Color(0.36f, 0.42f, 0.26f);
        }
    }
}
