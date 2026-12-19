using EvilHop.Assets;
using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Assets;

/// <summary>
/// Concrete <see cref="PayloadAsset"/> implementation over EvilHop 0.9.0.
/// Stores canonical payload bytes in <see cref="PayloadAsset"/> directly without
/// duplicating the backing buffer while keeping a synchronized <see cref="byte"/>
/// array view for allocation-free reads and reference-equality caches (such as
/// <see cref="AssetRenderWareModel"/> atomic flags).
/// </summary>
internal sealed class EvilHopPayloadAsset : PayloadAsset
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Data")]
    private static extern void SetBackingData(PayloadAsset asset, ReadOnlyMemory<byte> data);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_dataChecksum")]
    private static extern ref uint? GetDataChecksumField(PayloadAsset asset);

    private byte[] cachedBytes = [];

    public bool IsNull { get; private set; }

    public EvilHopPayloadAsset(AssetType assetType, byte[] data = null) : base(assetType)
    {
        SetBytes(data);
    }

    public byte[] GetBytes() => cachedBytes;

    public int ByteLength => cachedBytes.Length;

    public void SetBytes(byte[] data)
    {
        IsNull = data == null;
        byte[] normalized = data ?? [];
        SetBackingData(this, normalized);
        GetDataChecksumField(this) = null;
        cachedBytes = normalized;
    }
}

/// <summary>
/// Implemented by transitional legacy assets whose raw payload bytes are canonically backed by
/// an EvilHop <see cref="PayloadAsset"/>, enabling direct <see cref="AssetSession"/> commits
/// without redundant serialization copies or <see cref="EmptyAsset"/> wrapping.
/// </summary>
internal interface IPayloadBackedAsset
{
    PayloadAsset BackingPayloadAsset { get; }
}

/// <summary>
/// Helpers for reading and mutating raw payload bytes on any EvilHop <see cref="PayloadAsset"/>
/// using EvilHop 0.9.0's public <see cref="PayloadAsset.SaveTo(Stream)"/> and
/// <see cref="PayloadAsset.LoadFrom(Stream)"/> APIs.
/// </summary>
public static class PayloadAssetExtensions
{
    public static byte[] GetPayloadBytes(this PayloadAsset payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload is EvilHopPayloadAsset managed)
            return managed.GetBytes();

        using var stream = new MemoryStream();
        payload.SaveTo(stream);
        return stream.ToArray();
    }

    public static void SetPayloadBytes(this PayloadAsset payload, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload is EvilHopPayloadAsset managed)
        {
            managed.SetBytes(data);
            return;
        }

        using var stream = new MemoryStream(data ?? [], writable: false);
        payload.LoadFrom(stream);
    }

    public static int GetPayloadByteLength(this PayloadAsset payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload is EvilHopPayloadAsset managed)
            return managed.ByteLength;

        using var stream = new MemoryStream();
        payload.SaveTo(stream);
        return checked((int)stream.Length);
    }
}
