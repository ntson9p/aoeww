namespace Entrenched.Sim;

/// <summary>
/// Run-length + Base64 codec for the explicit tile arrays an EDITOR-authored map carries
/// (M9-T1). A hand-painted 220x220 map is 48 400 tiles per layer; as raw Base64 that is 64 KB
/// per layer, and terrain painted in brush strokes is overwhelmingly runs, so RLE usually
/// shrinks it by one to two orders of magnitude while staying byte-exact.
///
/// Stream format: pairs of <c>[value][count]</c>, count 1..255, concatenated, then Base64.
/// Byte-exact and order-preserving, so two machines that decode the same string get the same
/// map — which is the whole point, since the map is part of the determinism contract.
/// </summary>
public static class RleCodec
{
    /// <summary>Encodes a byte layer. Never throws; a null or empty layer encodes to "".</summary>
    public static string Encode(byte[]? values)
    {
        if (values == null || values.Length == 0) return "";

        // Worst case (no runs at all) is two bytes per input byte.
        byte[] packed = new byte[values.Length * 2];
        int n = 0;

        int i = 0;
        while (i < values.Length)
        {
            byte value = values[i];
            int run = 1;
            while (i + run < values.Length && values[i + run] == value && run < 255) run++;
            packed[n++] = value;
            packed[n++] = (byte)run;
            i += run;
        }

        return System.Convert.ToBase64String(packed, 0, n);
    }

    /// <summary>Encodes an elevation layer. sbyte is reinterpreted, not clamped.</summary>
    public static string EncodeSigned(sbyte[]? values)
    {
        if (values == null || values.Length == 0) return "";
        byte[] raw = new byte[values.Length];
        for (int i = 0; i < values.Length; i++) raw[i] = (byte)values[i];
        return Encode(raw);
    }

    /// <summary>
    /// Decodes into a buffer of exactly <paramref name="expectedLength"/> bytes.
    /// Returns false — never throws — when the text is malformed or the wrong length, because
    /// a corrupt scenario must be a load ERROR the player can read, not an exception mid-match.
    /// </summary>
    public static bool TryDecode(string? text, int expectedLength, out byte[] values)
    {
        values = System.Array.Empty<byte>();
        if (text == null || text.Length == 0 || expectedLength <= 0) return false;

        byte[] packed;
        try
        {
            packed = System.Convert.FromBase64String(text);
        }
        catch (System.FormatException)
        {
            return false;
        }

        if ((packed.Length & 1) != 0) return false;

        byte[] result = new byte[expectedLength];
        int written = 0;
        for (int i = 0; i < packed.Length; i += 2)
        {
            byte value = packed[i];
            int run = packed[i + 1];
            if (run == 0) return false;
            if (written + run > expectedLength) return false;
            for (int k = 0; k < run; k++) result[written + k] = value;
            written += run;
        }

        if (written != expectedLength) return false;
        values = result;
        return true;
    }

    /// <summary>Decodes an elevation layer written by <see cref="EncodeSigned"/>.</summary>
    public static bool TryDecodeSigned(string? text, int expectedLength, out sbyte[] values)
    {
        values = System.Array.Empty<sbyte>();
        byte[] raw;
        if (!TryDecode(text, expectedLength, out raw)) return false;

        sbyte[] result = new sbyte[expectedLength];
        for (int i = 0; i < expectedLength; i++) result[i] = (sbyte)raw[i];
        values = result;
        return true;
    }
}
