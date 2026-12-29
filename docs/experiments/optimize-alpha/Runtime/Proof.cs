using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Immutive.Optimize;

// A deliberately closed grammar for two Release IL shapes. Match the entire
// stream, including branches and operand kinds. Metadata indices vary between
// builds, so resolve every one and compare the actual framework members.
internal static class Proof
{
    internal static OptimizationKind Classify(MethodInfo method) => Check(method, out _);

    internal static (char A, char B, bool Guarded) Separators(MethodInfo method) =>
        Check(method, out var plan) == OptimizationKind.FirstSegment
            ? plan : throw new ArgumentException("Unrecognized segment method.", nameof(method));

    private static OptimizationKind Check(MethodInfo method, out (char A, char B, bool Guarded) separators)
    {
        separators = default;
        try
        {
            const MethodAttributes allowed = MethodAttributes.MemberAccessMask |
                MethodAttributes.Static | MethodAttributes.HideBySig;
            if (method is null || method.GetType() != ((Func<string?,bool>)string.IsNullOrEmpty).Method.GetType() ||
                !method.IsStatic || (method.Attributes & ~allowed) != 0 ||
                method.MethodImplementationFlags != MethodImplAttributes.IL ||
                method.CallingConvention != CallingConventions.Standard || method.IsGenericMethod ||
                method.DeclaringType is not { IsGenericType: false } || method.Module.Assembly.IsDynamic ||
                method.IsDefined(typeof(UnmanagedCallersOnlyAttribute), false) ||
                method.GetParameters() is not [var input] || input.ParameterType != typeof(string) ||
                !Plain(input) || !Plain(method.ReturnParameter) ||
                method.GetMethodBody() is not { LocalVariables.Count: 0, ExceptionHandlingClauses.Count: 0 } body ||
                body.GetILAsByteArray() is not { } il)
                return OptimizationKind.Unsupported;

            var module = method.Module;
            if (method.ReturnType == typeof(string))
            {
                if (TrySegment(module, il, out separators))
                    return OptimizationKind.FirstSegment;
            }
            else if (IsNumber(module, il, method.ReturnType))
                return OptimizationKind.InvariantNumber;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException
            or BadImageFormatException or TypeLoadException or MemberAccessException or IOException
            or System.Security.SecurityException)
        {
            // No available body, unsupported runtime or unresolved dependency.
        }
        return OptimizationKind.Unsupported;
    }

    // Operand of an already matched five-byte instruction.
    private static int Token(ReadOnlySpan<byte> instruction) =>
        BinaryPrimitives.ReadInt32LittleEndian(instruction[1..]);

    // ldarg.0, [ldc.i4 NumberStyles], call InvariantCulture, call Parse, ret.
    // We only cache successful calls, so the original always validates the style.
    private static bool IsNumber(Module module, ReadOnlySpan<byte> il, Type result)
    {
        if ((result != typeof(int) && result != typeof(long) && result != typeof(double) && result != typeof(decimal)) ||
            il is not [0x02, .. var style, 0x28, _,_,_,0x0a, 0x28, _,_,_,0x0a, 0x2a])
            return false;
        bool styled = !style.IsEmpty;
        if (styled && (!ReadConstant(ref style, out _) || !style.IsEmpty)) return false;
        Type[] parameters = styled
            ? [typeof(string), typeof(NumberStyles), typeof(IFormatProvider)]
            : [typeof(string), typeof(IFormatProvider)];
        return module.ResolveMethod(Token(il[^11..])) ==
                   typeof(CultureInfo).GetProperty(nameof(CultureInfo.InvariantCulture))!.GetMethod &&
               module.ResolveMethod(Token(il[^6..])) == result.GetMethod(nameof(int.Parse), parameters);
    }

    private static bool TrySegment(Module module, ReadOnlySpan<byte> il,
        out (char A, char B, bool Guarded) plan)
    {
        plan = default;
        // Match both the ternary and the early-return form of the same guard.
        // brtrue.s must land precisely on the final ldarg.0; ret.
        bool guarded = true;
        if (il is [0x02, 0x28, _,_,_,0x0a, 0x2d, var jump, .., 0x02, 0x2a] &&
            jump <= 127 && jump == il.Length - 10 &&
            module.ResolveMethod(Token(il[1..])) == ((Func<string?,bool>)string.IsNullOrEmpty).Method)
            il = il[8..^2];
        else if (il is [0x02, 0x28, _,_,_,0x0a, 0x2c, 0x02, 0x02, 0x2a, ..] &&
            module.ResolveMethod(Token(il[1..])) == ((Func<string?,bool>)string.IsNullOrEmpty).Method)
            il = il[10..];
        else guarded = false;

        // Split with no options always returns at least one segment.
        if (il is [.., 0x16, 0x9a, 0x2a]) il = il[..^3]; // [0]; ret
        else if (il is [.., 0x28, _,_,_,0x2b, 0x2a])
        {
            var first = module.ResolveMethod(Token(il[^6..]));
            if (first != ((Func<IEnumerable<string>,string?>)Enumerable.FirstOrDefault).Method &&
                first != ((Func<IEnumerable<string>,string>)Enumerable.First).Method)
                return false;
            il = il[..^6];
        }
        else return false;

        if (il is not [0x02, .. var args, 0x6f, _,_,_,0x0a] ||
            !ReadSeparators(module, ref args, out var type, out char a, out char b)) return false;
        Type[]? parameters = args switch
        {
            [] when type == typeof(char[]) => [type],
            [0x18] when type == typeof(char[]) => [type, typeof(int)], // count=2
            [0x16] => [type, typeof(StringSplitOptions)], // None
            [0x18, 0x16] => [type, typeof(int), typeof(StringSplitOptions)], // count=2, None
            _ => null
        };
        if (parameters is null || typeof(string).GetMethod(nameof(string.Split), parameters) is not { } split ||
            module.ResolveMethod(Token(il[^5..])) != split) return false;
        plan = (a, b, guarded);
        return true;
    }

    private static bool ReadSeparators(Module module, ref ReadOnlySpan<byte> args,
        out Type type, out char a, out char b)
    {
        type = typeof(char);
        a = b = default;
        if (args is [0x17 or 0x18, 0x8d, _,_,_,0x01, ..]) // new char[1 or 2]
        {
            if (module.ResolveType(Token(args[1..])) != typeof(char)) return false;
            type = typeof(char[]);
            bool pair = args[0] == 0x18;
            args = args[6..];
            if (!ReadElement(ref args, 0x16, out a)) return false;
            if (pair) return ReadElement(ref args, 0x17, out b);
            b = a;
            return true;
        }
        if (args is [0x72, _,_,_,0x70, ..]) // one-character string literal
        {
            if (module.ResolveString(Token(args)) is not [var c]) return false;
            type = typeof(string);
            a = b = c;
            args = args[5..];
            return true;
        }
        if (!ReadConstant(ref args, out int value)) return false;
        a = b = (char)value;
        return true;
    }

    // dup; ldc.i4 index; ldc.i4 value; stelem.i2. Roslyn omits zero stores.
    private static bool ReadElement(ref ReadOnlySpan<byte> args, byte index, out char c)
    {
        c = default;
        if (args is not [0x25, var i, ..] || i != index) return true;
        args = args[2..];
        if (!ReadConstant(ref args, out int value) || args is not [0x9d, ..]) return false;
        c = (char)value;
        args = args[1..];
        return true;
    }

    private static bool ReadConstant(ref ReadOnlySpan<byte> args, out int value)
    {
        value = -1;
        if (args is [>= 0x16 and <= 0x1e, ..]) { value = args[0] - 0x16; args = args[1..]; }
        else if (args is [0x1f, <= 127, ..]) { value = args[1]; args = args[2..]; }
        else if (args is [0x20, _,_,0,0, ..]) { value = Token(args); args = args[5..]; }
        return value >= 0;
    }

    private static bool Plain(ParameterInfo p) => p.Attributes == ParameterAttributes.None &&
        p.GetRequiredCustomModifiers().Length == 0 && p.GetOptionalCustomModifiers().Length == 0;
}
