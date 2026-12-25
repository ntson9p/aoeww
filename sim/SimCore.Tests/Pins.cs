using System;
using System.Buffers;
using System.IO;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Pinned constants (golden hashes, the RNG sequence) live in text files next to the tests.
///
/// They ship as <c>PENDING</c> because they can only be produced by RUNNING the code, and this
/// codebase was first written under a no-execution constraint. A pinned file is authoritative;
/// a PENDING one makes the test pass with a loud console warning instead of failing for a
/// reason the developer cannot act on. Run <c>simcli pin --write</c> once to fill them in.
/// </summary>
public static class Pins
{
    public const string Pending = "PENDING";

    /// <summary>Token/comment delimiters in a pin file, cached per CA1870.</summary>
    private static readonly SearchValues<char> TokenBreak = SearchValues.Create(" \t\r\n#");

    public static string Directory()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "pins");
        if (System.IO.Directory.Exists(local)) return local;

        DirectoryInfo? cur = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && cur != null; i++)
        {
            string candidate = Path.Combine(cur.FullName, "sim", "SimCore.Tests", "pins");
            if (System.IO.Directory.Exists(candidate)) return candidate;
            cur = cur.Parent;
        }
        return local;
    }

    /// <summary>Returns the pinned text, or null when the pin has not been recorded yet.</summary>
    public static string? Read(string fileName)
    {
        string path = Path.Combine(Directory(), fileName);
        if (!File.Exists(path)) return null;
        string text = File.ReadAllText(path).Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith(Pending, StringComparison.Ordinal)) return null;
        return text;
    }

    public static ulong? ReadHex64(string fileName)
    {
        string? text = Read(fileName);
        if (text == null) return null;

        // Take the first whitespace-delimited token, tolerating trailing comments.
        int cut = text.AsSpan().IndexOfAny(TokenBreak);
        if (cut > 0) text = text.Substring(0, cut);
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);

        ulong value;
        if (!ulong.TryParse(text, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out value)) return null;
        return value;
    }

    public static void WarnPending(string fileName, string actualValue)
    {
        Console.WriteLine("PIN NOT RECORDED: " + fileName + " is PENDING. Observed value this run: " + actualValue);
        Console.WriteLine("  Record it with: dotnet run --project sim/SimCli -- pin --write");
    }
}
