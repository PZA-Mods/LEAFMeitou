// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Atomic publication of the extra-capsule key applied to a native cape / garment driver: a 16-byte ExtraCapsKey struct written in place
// can tear if read on another thread without a lock. Publishing an immutable box through Volatile.Read / Volatile.Write is a single
// atomic reference read/write, allocates nothing for readers, and allocates a box only when the native capsules are actually set again.

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>Immutable snapshot of the extra capsule set last applied to a native driver or cape.</summary>
internal sealed class ExtraCapsBox
{
    public readonly ExtraCapsKey Key;
    public readonly object? LegacyKey;
    public readonly bool IsLegacy;
    public readonly bool HasPack;
    /// <summary>The reference written to ClothChar.ExtraKey with this snapshot (lets lock-free readers notice direct external field writes).</summary>
    public readonly object? Published;

    ExtraCapsBox(ExtraCapsKey key, object? legacyKey, bool isLegacy, bool hasPack, object? published)
    {
        Key = key; LegacyKey = legacyKey; IsLegacy = isLegacy; HasPack = hasPack; Published = published;
    }

    public static ExtraCapsBox Typed(ExtraCapsKey key, bool hasPack, object? published = null) =>
        new(key, null, false, hasPack, published);

    public static ExtraCapsBox Legacy(object? legacyKey, bool hasPack, object? published = null) =>
        new(default, legacyKey, true, hasPack, published);
}

/// <summary>Single atomic reference slot holding an immutable ExtraCapsBox (lock-free Volatile read on the hot path).</summary>
internal sealed class ExtraCapsSlot
{
    ExtraCapsBox? _box;
    public ExtraCapsBox? Current => Volatile.Read(ref _box);
    public void Publish(ExtraCapsBox box) => Volatile.Write(ref _box, box);
}
