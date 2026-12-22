using System.Runtime.CompilerServices;

namespace Immutive.StructuralView.Engine;

// 符号付きでも宣言幅の符号ビットだけを扱い、上位ビットに符号を拡張しない。
internal static class FlagBits<T> where T : struct, Enum
{
    internal static ulong Read(T value) => Unsafe.SizeOf<T>() switch
    {
        1 => Unsafe.BitCast<T, byte>(value),
        2 => Unsafe.BitCast<T, ushort>(value),
        4 => Unsafe.BitCast<T, uint>(value),
        _ => Unsafe.BitCast<T, ulong>(value)
    };

    internal static T FromBits(ulong bits) => Unsafe.SizeOf<T>() switch
    {
        1 => Unsafe.BitCast<byte, T>(unchecked((byte)bits)),
        2 => Unsafe.BitCast<ushort, T>(unchecked((ushort)bits)),
        4 => Unsafe.BitCast<uint, T>(unchecked((uint)bits)),
        _ => Unsafe.BitCast<ulong, T>(bits)
    };

    internal static CatalogShape Describe() => new(typeof(T), CatalogKind.Set,
        KeyType: typeof(T), Element: static () => new(typeof(T), CatalogKind.Scalar));
}
