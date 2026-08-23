using System;
using System.IO;

namespace Entrenched.Sim;

/// <summary>
/// A write-only Stream that hashes instead of storing.
///
/// The whole point: hashing IS serialization. <c>Sim.StateHash()</c> runs the same
/// <see cref="StateSerializer"/> code path a save runs, into this stream, so the hash and the
/// save format can never drift apart — and a field you forgot to serialize is a field that
/// silently drops out of the hash, which the save/load test then catches.
/// </summary>
public sealed class Fnv1a64Stream : Stream
{
    public const ulong OFFSET_BASIS = 14695981039346656037UL;
    public const ulong PRIME = 1099511628211UL;

    public ulong Hash { get; private set; } = OFFSET_BASIS;

    public long BytesWritten { get; private set; }

    public void Reset()
    {
        Hash = OFFSET_BASIS;
        BytesWritten = 0;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ulong h = Hash;
        for (int i = 0; i < count; i++)
        {
            h ^= buffer[offset + i];
            h *= PRIME;
        }
        Hash = h;
        BytesWritten += count;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ulong h = Hash;
        for (int i = 0; i < buffer.Length; i++)
        {
            h ^= buffer[i];
            h *= PRIME;
        }
        Hash = h;
        BytesWritten += buffer.Length;
    }

    public override void WriteByte(byte value)
    {
        Hash ^= value;
        Hash *= PRIME;
        BytesWritten++;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => BytesWritten;

    public override long Position
    {
        get { return BytesWritten; }
        set { throw new NotSupportedException(); }
    }

    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>Convenience for hashing loose byte sequences (data checksums, replay headers).</summary>
    public static ulong HashBytes(byte[] data)
    {
        ulong h = OFFSET_BASIS;
        for (int i = 0; i < data.Length; i++)
        {
            h ^= data[i];
            h *= PRIME;
        }
        return h;
    }

    /// <summary>FNV-1a over the UTF-8 bytes of a string. Used for data ids; never for ordering.</summary>
    public static ulong HashString(string s)
    {
        ulong h = OFFSET_BASIS;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            h ^= (byte)(c & 0xFF);
            h *= PRIME;
            h ^= (byte)((c >> 8) & 0xFF);
            h *= PRIME;
        }
        return h;
    }
}
