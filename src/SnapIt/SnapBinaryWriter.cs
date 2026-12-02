using System.Buffers;

namespace SnapIt;

/// <summary>Writes <paramref name="value"/> as bytes for <c>SnapBinary(value, writer)</c> (design.md §6.4).</summary>
public delegate void SnapBinaryWriter<in T>(IBufferWriter<byte> writer, T value);
